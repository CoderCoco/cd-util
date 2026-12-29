using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// The rip pipeline: reads a disc's audio tracks into working files and turns them into
/// library files on background workers.
/// </summary>
public sealed partial class AudioRipPipeline : IRipPipeline
{
    private readonly IWorkingFiles _working;
    private readonly IDiscRecordStore _record;
    private readonly ILibrary _library;
    private readonly INaming _naming;
    private readonly IMp3Encoder _mp3;
    private readonly IFlacEncoder _flac;
    private readonly IFileSystem _fs;
    private readonly IClock _clock;
    private readonly ISystemInfo _system;
    private readonly IPipelineEvents _events;
    private readonly IDiagnostics _diagnostics;
    private readonly IRipCheck _ripCheck;

    private readonly object _gate = new();

    /// <summary>Held while a working folder is created or removed, so one cannot undo the other.</summary>
    private readonly object _folderGate = new();

    private readonly Dictionary<DiscIdentity, DiscProgress> _discs = new();

    /// <summary>The reader of each disc being read, to be asked to jump or skip.</summary>
    private readonly Dictionary<DiscIdentity, DiscReader> _readers = new();
    private int _generation;

    public AudioRipPipeline(
        IWorkingFiles workingFiles,
        IDiscRecordStore discRecord,
        ILibrary library,
        INaming naming,
        IMp3Encoder mp3Encoder,
        IFlacEncoder flacEncoder,
        IFileSystem fileSystem,
        IClock clock,
        ISystemInfo systemInfo,
        IPipelineEvents events,
        IDiagnostics diagnostics,
        IRipCheck ripCheck,
        IDiscRepair discRepair)
    {
        _ripCheck = ripCheck;
        _discRepair = discRepair;
        _working = workingFiles;
        _record = discRecord;
        _library = library;
        _naming = naming;
        _mp3 = mp3Encoder;
        _flac = flacEncoder;
        _fs = fileSystem;
        _clock = clock;
        _system = systemInfo;
        _events = events;
        _diagnostics = diagnostics;

        // @spec RIP-088
        _library.SaveFolderReachable += (_, _) => ResumeHeld();
        _library.FreeSpaceIncreased += (_, _) => ResumeHeld();
        if (workingFiles is WorkingFiles working) working.DiscDeleted += Forget;
    }

    // @spec RIP-149, RIP-150, RIP-151
    // @spec RIP-174, RIP-175, RIP-176, RIP-177
    // @spec RIP-010, RIP-012, RIP-014, RIP-015, RIP-080, RIP-082, RIP-090, RIP-095, RIP-120, RIP-121, RIP-124
    /// <summary>
    /// Asked at the start of each reading: how few retries of its own the drive is to be held to,
    /// or null to leave the drive as it is.
    /// </summary>
    public Func<CancellationToken, Task<int?>>? DriveRetryLimit { get; init; }

    /// <summary>Whether the settings allow repairs the graphics card, asked as each try starts; null for not.</summary>
    public Func<CancellationToken, Task<bool>>? RepairOnCard { get; init; }

    /// <summary>What holds encoding, repair and sound learning to a share of the PC; null runs them as they come.</summary>
    public IHeavyWork? Heavy { get; init; }

    private Task<T> RunHeavyAsync<T>(string what, DiscIdentity disc, Func<Task<T>> work, CancellationToken cancellationToken) =>
        Heavy is { } heavy ? heavy.RunAsync(what, disc, work, cancellationToken) : work();

    /// <summary>What works out a best guess in place: audio, the part's first and end frame, how far a sample must stand out.</summary>
    internal Action<short[], int, int, double> Guesser { get; init; } = BestGuess.Fill;

    /// <summary>Works out an AI guess with a disc's learnt sound.</summary>
    internal Action<short[], int, int, double, SoundModel?> AiGuesser { get; init; } = BestGuess.Fill;

    /// <summary>How many steps learning a disc's sound takes.</summary>
    internal int LearnSteps { get; init; } = SoundModel.Steps;

    public async Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        var disc = context.DiscIdentity;
        // @spec RIP-264
        await StopRetryAsync(disc);
        var entry = _record.Get(disc) ?? throw new InvalidOperationException("The disc has no record entry.");
        var rereading = context.Mode is ReadMode.RipAgain or ReadMode.TryThoseAgain;
        var startingOver = context.Mode == ReadMode.StartOver;
        // The clips of what a repair changed last until the disc is read again from the start.
        // @spec RIP-209
        if (context.Mode is ReadMode.StartOver or ReadMode.RipAgain) DeleteClips(disc);
        var trackAgain = context.Mode == ReadMode.TrackAgain;
        // A reading of the whole disc takes up a track's interrupted reading again with the rest.
        var continuing = trackAgain || context.Mode == ReadMode.Normal;
        var holdsBack = false;
        var toc = context.Description.TableOfContents.Value ?? entry.Description.TableOfContents.Value
            ?? throw new InvalidOperationException("The disc has no table of contents.");
        var audio = toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();

        if (startingOver) await DiscardAsync(disc, cancellationToken);

        lock (_gate)
        {
            var progress = Progress(disc);
            progress.Context = context;
            progress.Rereading = rereading;
            progress.Reported = false;
        }
        var generation = Interlocked.Increment(ref _generation);

        var reader = new DiscReader(context, audio, _working, _fs, _clock, _events, _diagnostics, _folderGate, _audioGate,
            (track, change) => ChangeSpotsAsync(disc, track, change, cancellationToken), cancellationToken);
        context.PresenceGuard.Dropped += reader.OnDropped;
        lock (_gate) _readers[disc] = reader;
        var completed = false;
        // @spec RIP-184
        var comparing = StartComparing(disc, toc);
        try
        {
            await reader.LimitDriveRetriesAsync(DriveRetryLimit is { } limit ? await limit(cancellationToken) : null);
            var items = AudioItems(disc).ToDictionary(i => i.TrackNumber!.Value);
            var again = items.Values.Where(i => continuing && i.ReadingAgain is { Result: null }).Select(i => i.TrackNumber!.Value).ToHashSet();
            // The track is still placed in the record, so the part must not look complete while it is read.
            holdsBack = again.Count > 0;
            if (holdsBack)
                lock (_gate) Progress(disc).Rereading = true;
            foreach (var track in audio)
                if (items.TryGetValue(track.Number, out var item) && item.State is ItemState.Read or ItemState.Placed or ItemState.Failed)
                    reader.AddGoodAudio(track, item.FlaggedRegions);

            if (context.Mode is ReadMode.Normal or ReadMode.StartOver)
            {
                reader.Resume(audio.Where(t => items.ContainsKey(t.Number)).Select(t => StatePath(disc, t.Number)));
                foreach (var item in items.Values.Where(i => i.State == ItemState.Read && i.ReadingAgain?.Result is null))
                    Queue(new Job(disc, item.TrackNumber!.Value, PcmPath(disc, item.TrackNumber!.Value)), replace: false);
            }

            else if (trackAgain)
            {
                reader.Resume(again.Select(t => TrackPath(disc, t, AgainState)));
            }

            foreach (var track in audio)
            {
                if (!items.TryGetValue(track.Number, out var item)) continue;
                if (again.Contains(track.Number))
                {
                    await ReadOneAgainAsync(reader, comparing, disc, entry.VerifyOn, track, item, generation, cancellationToken);
                }
                else if (trackAgain)
                {
                    continue;
                }
                else if (rereading)
                {
                    var flagged = item.FlaggedRegions.Count > 0 || item.State == ItemState.Unreadable;
                    var repaired = item is { FlaggedRegions.Count: > 0, Verdict.Kind: TrackVerdictKind.Matches };
                    // Nor one said to sound fine, nor one whose newer audio is still to be saved.
                    // @spec RIP-251
                    if (context.Mode == ReadMode.TryThoseAgain
                        && (!flagged || repaired || item.SoundsFine || AwaitsSave(disc, item))) continue;
                    if (item.ReadingAgain is not null) await ForgetReadingAgainAsync(disc, track.Number, cancellationToken);
                    await ReadAgainAsync(reader, comparing, disc, context.Mode, entry.VerifyOn, track, item, generation, cancellationToken);
                }
            }

            if (!trackAgain && !rereading)
                await ReadInStagesAsync(reader, comparing, _record.Get(disc)!, audio, cancellationToken);

            completed = true;
            return new PartReadResult(PartReadEnd.PartRead, null);
        }
        catch (ReadingStoppedException end)
        {
            return new PartReadResult(end.End, null);
        }
        // @spec RIP-095
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Log(LogLevel.Error, "RipPipeline", disc, "Reading stopped, the working files cannot be written: " + error);
            return new PartReadResult(PartReadEnd.StoppedByError, "The working files cannot be written: " + error.Message);
        }
        finally
        {
            lock (_gate) _readers.Remove(disc);
            reader.CloseAsks();
            await reader.RestoreDriveRetriesAsync();
            context.PresenceGuard.Dropped -= reader.OnDropped;
            if (cancellationToken.IsCancellationRequested) comparing?.Cancel.Cancel();
            if (rereading) EndReread(disc, generation, completed);
            else if (holdsBack)
                lock (_gate) Progress(disc).Rereading = false;
            if (completed) CheckComplete(disc);
        }
    }

    /// <summary>Everything held for the disc that is not in the library, and its record of having been read.</summary>
    private async Task DiscardAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        // Cancels the queued work, waits for what is running, and deletes the folder. The rip
        // pipeline runs before File-disc copy, so nothing newly copied is there to lose.
        await _working.DeleteDiscAsync(disc, cancellationToken);
        StopComparing(disc);
        await _record.UpdateAsync(disc, e => e.RipLookup is null ? e : e with { RipLookup = null }, cancellationToken);

        // @spec SES-352
        DeleteFolder(disc, GuessFiles.Folder(_system, disc));
        ForgetSound(disc);
        foreach (var item in AudioItems(disc).Where(i => i.State != ItemState.Pending).ToList())
        {
            await UpdateItemAsync(disc, item.TrackNumber!.Value, i => i with
            {
                State = ItemState.Pending,
                Checked = false,
                FlaggedRegions = Array.Empty<FlaggedRegion>(),
                RegionsSoFar = null,
                SecondRead = null,
                RecoveredRegions = Array.Empty<RecoveredRegion>(),
                HardToReadRegions = Array.Empty<HardToReadRegion>(),
    LibraryFilesOutdated = i.LibraryFiles.Count > 0,
                ReadingAgain = null,
                Verdict = null,
                SoundsFine = false,
                Skipped = false,
                Heard = null,
                Splits = null,
                // @spec SES-352
                Guesses = null,
                MarkedParts = null,
                StillChecking = false,
                Rebuilt = null,
                Attempts = null,
                ChosenAttempt = null,
            }, cancellationToken);
        }
        await _record.UpdateAsync(
            disc, e => e.Stage is null && e.Cleaning is null ? e : e with { Stage = null, Round = 0, Cleaning = null }, cancellationToken);
    }

    private void DeleteClips(DiscIdentity disc)
    {
        DeleteFolder(disc, AsReadClips.Folder(_system, disc));
        DeleteFolder(disc, AttemptFiles.Folder(_system, disc));
    }

    private void DeleteFolder(DiscIdentity disc, string folder)
    {
        try
        {
            if (_fs.DirectoryExists(folder)) _fs.DeleteFolder(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Could not delete {folder}: {error.Message}");
        }
    }

    // @spec RIP-120, RIP-121, RIP-122, RIP-123, RIP-195
    private async Task ReadAgainAsync(
        DiscReader reader, Comparing? comparing, DiscIdentity disc, ReadMode mode, bool discVerify, TocTrack track, DiscItem item,
        int generation, CancellationToken cancellationToken)
    {
        DropCandidates(j => j.Disc == disc && j.Track == track.Number);
        var candidate = TrackPath(disc, track.Number, ".candidate.pcm");
        var state = TrackPath(disc, track.Number, ".candidate.state");
        DeleteIfExists(candidate);
        DeleteIfExists(state);

        var verify = mode == ReadMode.TryThoseAgain || discVerify;
        var completed = false;
        var check = new TrackCheck();
        TrackReading reading;
        try
        {
            reading = await ReadOneAsync(reader, comparing, track, candidate, state, verify, resume: false, check);
            completed = true;
        }
        // @spec RIP-296
        catch (TrackSkippedException)
        {
            return;
        }
        finally
        {
            // @spec RIP-124
            if (!completed)
            {
                DeleteTrackFiles(disc, candidate, state);
                await ForgetRegionsSoFarAsync(disc, track.Number, CancellationToken.None);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        var keep = reading.AnyRead;
        var existing = item.State == ItemState.Unreadable ? track.LengthSectors : item.FlaggedRegions.Sum(r => r.LengthSectors);
        if (keep && mode == ReadMode.TryThoseAgain) keep = reading.Regions.Sum(r => r.LengthSectors) < existing;
        // Audio jumped over must not replace audio there was.
        // @spec RIP-297
        if (keep && reading.Jumped) keep = reading.Regions.Sum(r => r.LengthSectors) <= existing;
        if (!keep)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {track.Number}: read again, the existing files are kept");
            DeleteTrackFiles(disc, candidate, state);
            await ForgetRegionsSoFarAsync(disc, track.Number, cancellationToken);
            return;
        }

        // @spec RIP-187
        var verdict = check.Matched
            ?? (comparing is null ? null : await CompareNowAsync(reader, comparing, track, candidate, readAgain: true));

        var replacement = TrackPath(disc, track.Number, $".replacement-{generation}.pcm");
        _fs.MoveFile(candidate, replacement, replace: true);
        DeleteIfExists(state);
        Queue(new Job(disc, track.Number, replacement)
        {
            Candidate = true,
            Generation = generation,
            Regions = reading.Regions,
            Checked = verify && reading.Regions.Count == 0,
            Verdict = verdict,
        }, replace: true);
    }

    /// <summary>
    /// Reads one track again into working files of its own, which are kept until the new files
    /// are placed, so that an interrupted read carries on from its checkpoint.
    /// </summary>
    // @spec RIP-174, RIP-175, RIP-176, RIP-177
    private async Task ReadOneAgainAsync(
        DiscReader reader, Comparing? comparing, DiscIdentity disc, bool verify, TocTrack track, DiscItem item,
        int generation, CancellationToken cancellationToken)
    {
        var pcm = TrackPath(disc, track.Number, AgainPcm);
        var state = TrackPath(disc, track.Number, AgainState);
        var marker = item.ReadingAgain!;
        if (!marker.Started)
        {
            // Anything here is from an earlier request.
            DropCandidates(j => j.Disc == disc && j.Track == track.Number);
            DeleteTrackFiles(disc, pcm);
            if (marker.Deep && !await SeedDeepReadAsync(disc, track, item, pcm, state, cancellationToken))
            {
                await GotNothingAsync(disc, track.Number, pcm, cancellationToken);
                return;
            }
            marker = marker with { Started = true };
            await UpdateItemAsync(disc, track.Number, i => i with { ReadingAgain = marker }, cancellationToken);
        }

        var check = new TrackCheck();
        TrackReading reading;
        try
        {
            reading = await ReadOneAsync(reader, comparing, track, pcm, state, verify, resume: true, check);
        }
        // @spec RIP-296
        catch (TrackSkippedException)
        {
            await GotNothingAsync(disc, track.Number, pcm, cancellationToken);
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();
        // A deep read starts from the audio there is, so it has to leave less of it flagged.
        // @spec RIP-270
        if (!reading.AnyRead
            // @spec RIP-297
            || (reading.Jumped && reading.Regions.Sum(r => r.LengthSectors)
                > (item.State == ItemState.Unreadable ? track.LengthSectors : item.FlaggedRegions.Sum(r => r.LengthSectors)))
            || (marker.Deep && reading.Regions.Sum(r => r.LengthSectors) >= item.FlaggedRegions.Sum(r => r.LengthSectors)))
        {
            await GotNothingAsync(disc, track.Number, pcm, cancellationToken);
            return;
        }

        var verdict = check.Matched
            ?? (comparing is null ? null : await CompareNowAsync(reader, comparing, track, pcm, readAgain: true));
        var result = new ReadAgainResult(reading.Regions, verify && reading.Regions.Count == 0, verdict);
        await UpdateItemAsync(disc, track.Number, i => i with { ReadingAgain = marker with { Result = result } }, cancellationToken);
        QueueReadAgain(disc, track.Number, result, generation);
    }

    private async Task GotNothingAsync(DiscIdentity disc, int track, string pcm, CancellationToken cancellationToken)
    {
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc,
            $"Track {track}: nothing could be read again, the existing files are kept");
        await RestoreAsync(disc, track, cancellationToken);
        DeleteTrackFiles(disc, pcm);
        _events.ReadAgainGotNothing(disc, track);
    }

    /// <summary>
    /// Sets up a reading of just the given-up parts of a track: its saved audio as the copy to
    /// start from, and a checkpoint with those parts as spots for the rounds. False where the
    /// saved audio cannot be had.
    /// </summary>
    // @spec RIP-269
    private async Task<bool> SeedDeepReadAsync(
        DiscIdentity disc, TocTrack track, DiscItem item, string pcm, string state, CancellationToken cancellationToken)
    {
        // Audio not yet saved is in the working copy; saved audio comes back from its FLAC.
        var waiting = PcmPath(disc, track.Number);
        if (_fs.FileExists(waiting) && _fs.GetFileSize(waiting) == (long)track.LengthSectors * SectorBytes)
            await CopyAsync(waiting, pcm, cancellationToken);
        else if (!await RestoreAudioAsync(disc, track, item, pcm, cancellationToken)) return false;
        var checkpoint = TrackCheckpoint.ForDeepRead(track.LengthSectors, item.FlaggedRegions);
        using var stream = _fs.OpenWrite(state, WriteMode.Create);
        var json = JsonSerializer.SerializeToUtf8Bytes(checkpoint);
        stream.Write(json, 0, json.Length);
        await _fs.FlushToDeviceAsync(stream, cancellationToken);
        return true;
    }

    private async Task CopyAsync(string from, string to, CancellationToken cancellationToken)
    {
        using var source = _fs.OpenRead(from);
        using var target = _fs.OpenWrite(to, WriteMode.Create);
        await source.CopyToAsync(target, cancellationToken);
        await _fs.FlushToDeviceAsync(target, cancellationToken);
    }

    private void QueueReadAgain(DiscIdentity disc, int track, ReadAgainResult result, int generation)
    {
        // Audio still waiting from the earlier read must not be placed over the new.
        lock (_gate)
            if (_jobs.TryGetValue(PcmPath(disc, track), out var earlier) && !earlier.Committed)
            {
                earlier.Obsolete = true;
                _jobs.Remove(earlier.Pcm);
                if (_held.Remove(earlier)) _working.SetHeld(Ref(disc, track), false);
            }

        Queue(new Job(disc, track, TrackPath(disc, track, AgainPcm))
        {
            Candidate = true,
            Again = true,
            Generation = generation,
            Regions = result.FlaggedRegions,
            Checked = result.Checked,
            Verdict = result.Verdict,
        }, replace: true);
    }

    /// <summary>Puts a track's recorded state back as it was before it was asked to be read again.</summary>
    // @spec RIP-176
    private Task RestoreAsync(DiscIdentity disc, int track, CancellationToken cancellationToken)
        => UpdateItemAsync(disc, track, i => i.ReadingAgain is { } marker
            ? i with { RecoveredRegions = marker.RecoveredRegions, HardToReadRegions = marker.HardToReadRegions, ReadingAgain = null, RegionsSoFar = null }
            : i, cancellationToken);

    /// <summary>The whole disc is being read again, which takes the place of reading one track of it again.</summary>
    private async Task ForgetReadingAgainAsync(DiscIdentity disc, int track, CancellationToken cancellationToken)
    {
        DropCandidates(j => j.Disc == disc && j.Track == track);
        await UpdateItemAsync(disc, track, i => i with { ReadingAgain = null, RegionsSoFar = null }, cancellationToken);
        DeleteTrackFiles(disc, TrackPath(disc, track, AgainPcm));
    }

    // @spec RIP-124
    private void EndReread(DiscIdentity disc, int generation, bool completed)
    {
        if (!completed) DropCandidates(j => j.Disc == disc && j.Generation == generation);
        lock (_gate)
        {
            var progress = Progress(disc);
            progress.Rereading = false;
            if (completed) return;
            progress.Reported = true;
            progress.Context = null;
        }
    }

    // @spec RIP-087, RIP-177
    public async Task QueueUnplacedAsync(CancellationToken cancellationToken)
    {
        DeleteLeftovers();
        await QueueReadAgainUnplacedAsync(cancellationToken);
        await ForgetLostReadsAsync(cancellationToken);
        var held = _record.GetFinished().Concat(_record.GetReading()).Concat(_record.GetWithItemsRead()).ToList();
        foreach (var entry in _record.GetWithItemsRead())
        {
            var disc = entry.Identity;
            var read = AudioItems(disc).Where(i => i.State == ItemState.Read && i.ReadingAgain?.Result is null).ToList();
            if (read.Count == 0) continue;
            lock (_gate) Progress(disc).Reported = false;
            foreach (var item in read)
                Queue(new Job(disc, item.TrackNumber!.Value, PcmPath(disc, item.TrackNumber!.Value)), replace: false);
        }

        QueueOutdated(held);
        CompareUnfinished(held);
    }

    /// <summary>A whole-disc re-read the app closed on is not carried on, so what it recorded goes.</summary>
    // @spec RIP-195
    private async Task ForgetLostReadsAsync(CancellationToken cancellationToken)
    {
        var discs = _record.GetFinished().Concat(_record.GetReading()).Concat(_record.GetWithItemsRead())
            .Select(e => e.Identity).Distinct().ToList();
        foreach (var disc in discs)
            foreach (var item in AudioItems(disc).Where(i => i.ReadingAgain is null
                && i.State is not (ItemState.Reading or ItemState.Pending)).ToList())
                await ForgetRegionsSoFarAsync(disc, item.TrackNumber!.Value, cancellationToken);
    }

    /// <summary>Tracks that had been read again but not yet placed when the app closed.</summary>
    private async Task QueueReadAgainUnplacedAsync(CancellationToken cancellationToken)
    {
        var entries = _record.GetFinished().Concat(_record.GetReading()).Concat(_record.GetWithItemsRead())
            .DistinctBy(e => e.Identity).ToList();
        foreach (var disc in entries.Select(e => e.Identity))
        {
            foreach (var item in AudioItems(disc).Where(i => i.ReadingAgain?.Result is not null).ToList())
            {
                var track = item.TrackNumber!.Value;
                if (!_fs.FileExists(TrackPath(disc, track, AgainPcm)))
                {
                    // The new audio is gone, so it has to be read again.
                    await UpdateItemAsync(disc, track,
                        i => i with { ReadingAgain = i.ReadingAgain! with { Started = false, Result = null } }, cancellationToken);
                    continue;
                }

                lock (_gate) Progress(disc).Reported = false;
                QueueReadAgain(disc, track, item.ReadingAgain!.Result!, Interlocked.Increment(ref _generation));
            }
        }
    }

    private bool AwaitsSave(DiscIdentity disc, DiscItem item)
    {
        var pcm = PcmPath(disc, item.TrackNumber!.Value);
        lock (_gate)
            if (_jobs.ContainsKey(pcm)) return true;
        return item.State == ItemState.Failed && _fs.FileExists(pcm);
    }

    // @spec RIP-094
    public Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        SaveFailedAsync(disc, _ => true, cancellationToken);

    // @spec RIP-250
    public Task TryFailedTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) =>
        SaveFailedAsync(disc, i => i.TrackNumber == trackNumber, cancellationToken);

    private async Task SaveFailedAsync(DiscIdentity disc, Func<DiscItem, bool> wanted, CancellationToken cancellationToken)
    {
        foreach (var item in AudioItems(disc).Where(i => i.State == ItemState.Failed && wanted(i)).ToList())
        {
            var track = item.TrackNumber!.Value;
            var pcm = PcmPath(disc, track);
            if (!_fs.FileExists(pcm)) continue;
            lock (_gate) Progress(disc).Reported = false;
            // A file already there may hold earlier audio, so each is made again. Kept in the record,
            // so that a restart before it is done still makes them.
            await UpdateItemAsync(disc, track, i => i with
            {
                State = ItemState.Read,
                LibraryFilesOutdated = i.LibraryFiles.Count > 0,
            }, cancellationToken);
            Queue(new Job(disc, track, pcm), replace: true);
        }
    }

    // ---- the disc's record ----

    private IEnumerable<DiscItem> AudioItems(DiscIdentity disc)
        => _record.Get(disc)?.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items)
            ?? Enumerable.Empty<DiscItem>();

    private async Task UpdateItemAsync(DiscIdentity disc, int track, Func<DiscItem, DiscItem> change, CancellationToken cancellationToken)
    {
        var before = AudioItems(disc).FirstOrDefault(i => i.TrackNumber == track)?.State;
        await _record.UpdateAsync(disc, entry => entry with
        {
            Parts = entry.Parts
                .Select(p => p.Kind == PartKind.AudioTracks
                    ? p with { Items = p.Items.Select(i => i.TrackNumber == track ? change(i) : i).ToList() }
                    : p)
                .ToList(),
        }, cancellationToken);
        var after = AudioItems(disc).FirstOrDefault(i => i.TrackNumber == track)?.State;
        if (before != after) _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {track}: {before} -> {after}");
    }

    private Task ChangeSpotsAsync(
        DiscIdentity disc, int track, Func<DiscItem, DiscItem> change, CancellationToken cancellationToken)
    {
        var current = AudioItems(disc).FirstOrDefault(i => i.TrackNumber == track);
        // An unchanged item is not worth rewriting the record for.
        if (current is null || ReferenceEquals(change(current), current)) return Task.CompletedTask;
        return UpdateItemAsync(disc, track, change, cancellationToken);
    }

    // @spec RIP-195
    private Task ForgetRegionsSoFarAsync(DiscIdentity disc, int track, CancellationToken cancellationToken)
        => ChangeSpotsAsync(disc, track, i => i.RegionsSoFar is null ? i : i with { RegionsSoFar = null }, cancellationToken);

    // ---- part complete ----

    private DiscProgress Progress(DiscIdentity disc)
        => _discs.TryGetValue(disc, out var progress) ? progress : _discs[disc] = new DiscProgress();

    // @spec RIP-091, RIP-125
    private void CheckComplete(DiscIdentity disc)
    {
        var items = AudioItems(disc).ToList();
        // Files already placed may still be replaced while the disc is being read.
        if (_record.Get(disc) is { Stage: not null }) return;
        if (items.Count == 0
            || items.Any(i => i.State is not (ItemState.Placed or ItemState.Unreadable or ItemState.Failed))) return;

        IDiscHandlerContext? context;
        lock (_gate)
        {
            var progress = Progress(disc);
            if (progress.Reported || progress.Rereading
                || _jobs.Values.Any(j => j.Disc == disc && (j.Candidate || j.Update || j.Redo))) return;
            progress.Reported = true;
            context = progress.Context;
            progress.Context = null;
        }
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, "Audio tracks complete");
        _events.PartComplete(disc, PartKind.AudioTracks);
        context?.ReportPartComplete();
    }

    // ---- files ----

    private string TrackPath(DiscIdentity disc, int track, string suffix)
        => $@"{_working.GetDiscFolder(disc)}\track{track:00}{suffix}";

    // @spec RIP-001
    private string PcmPath(DiscIdentity disc, int track) => TrackPath(disc, track, ".pcm");

    private string StatePath(DiscIdentity disc, int track) => TrackPath(disc, track, ".state");

    private const string AgainPcm = ".again.pcm";
    private const string AgainState = ".again.state";

    private static string EncodedPath(string pcm, AudioFormat format)
        => pcm[..^".pcm".Length] + (format == AudioFormat.Mp3 ? ".mp3" : ".flac");

    private void DeleteIfExists(string path)
    {
        try
        {
            if (_fs.FileExists(path)) _fs.DeleteFile(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", null, $"Could not delete {path}: {error.Message}");
        }
    }

    /// <summary>Deletes a working audio file with what was made from it, then the folder if that leaves it empty.</summary>
    // @spec RIP-003, RIP-004
    private void DeleteTrackFiles(DiscIdentity disc, string pcm, params string[] others)
    {
        DeleteIfExists(pcm);
        DeleteMadeFrom(disc, pcm, others);
    }

    /// <summary>Deletes what was made from a working audio file, and keeps the audio.</summary>
    private void DeleteMadeFrom(DiscIdentity disc, string pcm, params string[] others)
    {
        DeleteIfExists(EncodedPath(pcm, AudioFormat.Flac));
        DeleteIfExists(EncodedPath(pcm, AudioFormat.Mp3));
        var state = pcm[..^".pcm".Length] + ".state";
        DeleteIfExists(state);
        DeleteIfExists(state + ".tmp");
        foreach (var other in others)
        {
            DeleteIfExists(other);
            DeleteIfExists(other + ".tmp");
        }
        DeleteFolderIfEmpty(_working.GetDiscFolder(disc));
    }

    private void DeleteFolderIfEmpty(string folder)
    {
        lock (_folderGate)
        {
            try
            {
                if (_fs.DirectoryExists(folder) && _fs.ListFiles(folder, recursive: true).Count == 0)
                    _fs.DeleteFolder(folder, recursive: true);
            }
            catch (IOException error)
            {
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", null, $"Could not delete {folder}: {error.Message}");
            }
        }
    }

    /// <summary>At start: candidates of a read that did not finish, and audio of tracks already placed.</summary>
    // @spec RIP-124
    private void DeleteLeftovers()
    {
        var root = _system.LocalDataFolder + @"\work";
        if (!_fs.DirectoryExists(root)) return;
        foreach (var folder in _fs.ListFolders(root))
        {
            var disc = new DiscIdentity(folder[(folder.LastIndexOf('\\') + 1)..]);
            bool replacing;
            lock (_gate) replacing = _jobs.Values.Any(j => j.Candidate && j.Disc == disc);
            if (replacing) continue;

            foreach (var file in _fs.ListFiles(folder, recursive: false))
            {
                var name = file[(file.LastIndexOf('\\') + 1)..];
                if (name.StartsWith("track", StringComparison.OrdinalIgnoreCase)
                    && (name.Contains(".candidate.", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".tail.pcm", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".flac.pcm", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".mp3.pcm", StringComparison.OrdinalIgnoreCase)
                        || name.Contains(".replacement-", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(RetryPcm, StringComparison.OrdinalIgnoreCase)))
                {
                    DeleteIfExists(file);
                    DeleteFolderIfEmpty(folder);
                }
            }
            // The audio of a disc whose reading has not ended is all still wanted.
            if (_record.Get(disc) is { Stage: not null }) continue;
            foreach (var item in AudioItems(disc).Where(i => i.State == ItemState.Placed && !i.LibraryFilesOutdated).ToList())
            {
                var pcm = PcmPath(disc, item.TrackNumber!.Value);
                if (_fs.FileExists(pcm) && !AudioNeeded(disc, item.TrackNumber!.Value)) DeleteTrackFiles(disc, pcm);
            }
        }
    }

    // @spec RIP-284
    public Task PassAsync(DiscIdentity disc, int track, PassRequest what)
    {
        DiscReader? reader;
        lock (_gate) _readers.TryGetValue(disc, out reader);
        return reader?.Ask(track, what) ?? Task.CompletedTask;
    }

    private static ItemRef Ref(DiscIdentity disc, int track) => new(disc, PartKind.AudioTracks, track, null);

    private sealed class DiscProgress
    {
        public IDiscHandlerContext? Context;
        public bool Rereading;
        public bool Reported;
    }
}
