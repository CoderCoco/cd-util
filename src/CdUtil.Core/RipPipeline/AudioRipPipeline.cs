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

    private readonly object _gate = new();

    /// <summary>Held while a working folder is created or removed, so one cannot undo the other.</summary>
    private readonly object _folderGate = new();

    private readonly Dictionary<DiscIdentity, DiscProgress> _discs = new();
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
        IDiagnostics diagnostics)
    {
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
    // @spec RIP-010, RIP-012, RIP-014, RIP-015, RIP-080, RIP-082, RIP-090, RIP-095, RIP-120, RIP-121, RIP-124
    public async Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        var disc = context.DiscIdentity;
        var entry = _record.Get(disc) ?? throw new InvalidOperationException("The disc has no record entry.");
        var rereading = context.Mode is ReadMode.RipAgain or ReadMode.TryThoseAgain;
        var startingOver = context.Mode == ReadMode.StartOver;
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

        var reader = new DiscReader(context, audio, _working, _fs, _clock, _events, _diagnostics, _folderGate,
            (track, change) => ChangeRecoveredAsync(disc, track, change, cancellationToken), cancellationToken);
        context.PresenceGuard.Dropped += reader.OnDropped;
        if (startingOver) reader.RestoreSpeed();
        var completed = false;
        try
        {
            var items = AudioItems(disc).ToDictionary(i => i.TrackNumber!.Value);
            foreach (var track in audio)
                if (items.TryGetValue(track.Number, out var item) && item.State is ItemState.Read or ItemState.Placed or ItemState.Failed)
                    reader.AddGoodAudio(track, item.FlaggedRegions);

            if (context.Mode == ReadMode.Normal)
            {
                reader.Resume(audio.Where(t => items.ContainsKey(t.Number)).Select(t => StatePath(disc, t.Number)));
                foreach (var item in items.Values.Where(i => i.State == ItemState.Read))
                    Queue(new Job(disc, item.TrackNumber!.Value, PcmPath(disc, item.TrackNumber!.Value)), replace: false);
            }

            foreach (var track in audio)
            {
                if (!items.TryGetValue(track.Number, out var item)) continue;
                if (rereading)
                {
                    var flagged = item.FlaggedRegions.Count > 0 || item.State == ItemState.Unreadable;
                    if (context.Mode == ReadMode.TryThoseAgain && !flagged) continue;
                    await ReadAgainAsync(reader, disc, context.Mode, entry.VerifyOn, track, item, generation, cancellationToken);
                }
                else if (item.State is ItemState.Pending or ItemState.Reading)
                {
                    await ReadFirstTimeAsync(reader, disc, entry.VerifyOn, track, item, cancellationToken);
                }
            }

            completed = true;
            return new PartReadResult(PartReadEnd.PartRead, null);
        }
        catch (ReadingStoppedException stopped)
        {
            return new PartReadResult(stopped.End, null);
        }
        // @spec RIP-095
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Log(LogLevel.Error, "RipPipeline", disc, "Reading stopped, the working files cannot be written: " + error);
            return new PartReadResult(PartReadEnd.StoppedByError, "The working files cannot be written: " + error.Message);
        }
        finally
        {
            context.PresenceGuard.Dropped -= reader.OnDropped;
            if (rereading) EndReread(disc, generation, completed);
            if (completed) CheckComplete(disc);
        }
    }

    /// <summary>Everything held for the disc that is not in the library, and its record of having been read.</summary>
    private async Task DiscardAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        // Cancels the queued work, waits for what is running, and deletes the folder. The rip
        // pipeline runs before File-disc copy, so nothing newly copied is there to lose.
        await _working.DeleteDiscAsync(disc, cancellationToken);

        foreach (var item in AudioItems(disc).Where(i => i.State != ItemState.Pending).ToList())
        {
            await UpdateItemAsync(disc, item.TrackNumber!.Value, i => i with
            {
                State = ItemState.Pending,
                Checked = false,
                FlaggedRegions = Array.Empty<FlaggedRegion>(),
                RecoveredRegions = Array.Empty<RecoveredRegion>(),
                LibraryFilesOutdated = i.LibraryFiles.Count > 0,
            }, cancellationToken);
        }
    }

    // @spec RIP-013, RIP-025, RIP-031, RIP-046, RIP-080
    private async Task ReadFirstTimeAsync(
        DiscReader reader, DiscIdentity disc, bool verify, TocTrack track, DiscItem item, CancellationToken cancellationToken)
    {
        var pcm = PcmPath(disc, track.Number);
        var state = StatePath(disc, track.Number);
        var resume = item.State == ItemState.Reading;
        if (!resume)
        {
            DeleteIfExists(state);
            await UpdateItemAsync(disc, track.Number, i => i with { State = ItemState.Reading }, cancellationToken);
        }

        var reading = await reader.ReadTrackAsync(track, pcm, state, verify, resume);
        if (!reading.AnyRead)
        {
            await UpdateItemAsync(disc, track.Number,
                i => i with { State = ItemState.Unreadable, Checked = false, FlaggedRegions = reading.Regions },
                cancellationToken);
            DeleteTrackFiles(disc, pcm);
            return;
        }

        await UpdateItemAsync(disc, track.Number,
            i => i with { State = ItemState.Read, Checked = verify && reading.Regions.Count == 0, FlaggedRegions = reading.Regions },
            cancellationToken);
        if (reading.Regions.Count > 0) _events.ItemFlagged(Ref(disc, track.Number));
        Queue(new Job(disc, track.Number, pcm) { Fresh = true }, replace: true);
    }

    // @spec RIP-120, RIP-121, RIP-122, RIP-123
    private async Task ReadAgainAsync(
        DiscReader reader, DiscIdentity disc, ReadMode mode, bool discVerify, TocTrack track, DiscItem item,
        int generation, CancellationToken cancellationToken)
    {
        DropCandidates(j => j.Disc == disc && j.Track == track.Number);
        var candidate = TrackPath(disc, track.Number, ".candidate.pcm");
        var state = TrackPath(disc, track.Number, ".candidate.state");
        DeleteIfExists(candidate);
        DeleteIfExists(state);

        var verify = mode == ReadMode.TryThoseAgain || discVerify;
        var completed = false;
        TrackReading reading;
        try
        {
            reading = await reader.ReadTrackAsync(track, candidate, state, verify, resume: false);
            completed = true;
        }
        finally
        {
            // @spec RIP-124
            if (!completed) DeleteTrackFiles(disc, candidate, state);
        }
        cancellationToken.ThrowIfCancellationRequested();

        var keep = reading.AnyRead;
        if (keep && mode == ReadMode.TryThoseAgain)
        {
            var existing = item.State == ItemState.Unreadable ? track.LengthSectors : item.FlaggedRegions.Sum(r => r.LengthSectors);
            keep = reading.Regions.Sum(r => r.LengthSectors) < existing;
        }
        if (!keep)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {track.Number}: read again, the existing files are kept");
            DeleteTrackFiles(disc, candidate, state);
            return;
        }

        var replacement = TrackPath(disc, track.Number, $".replacement-{generation}.pcm");
        _fs.MoveFile(candidate, replacement, replace: true);
        DeleteIfExists(state);
        Queue(new Job(disc, track.Number, replacement)
        {
            Candidate = true,
            Generation = generation,
            Regions = reading.Regions,
            Checked = verify && reading.Regions.Count == 0,
        }, replace: true);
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

    // @spec RIP-087
    public Task QueueUnplacedAsync(CancellationToken cancellationToken)
    {
        DeleteLeftovers();
        foreach (var entry in _record.GetWithItemsRead())
        {
            var disc = entry.Identity;
            var read = AudioItems(disc).Where(i => i.State == ItemState.Read).ToList();
            if (read.Count == 0) continue;
            lock (_gate) Progress(disc).Reported = false;
            foreach (var item in read)
                Queue(new Job(disc, item.TrackNumber!.Value, PcmPath(disc, item.TrackNumber!.Value)), replace: false);
        }
        return Task.CompletedTask;
    }

    // @spec RIP-094
    public async Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        foreach (var item in AudioItems(disc).Where(i => i.State == ItemState.Failed).ToList())
        {
            var track = item.TrackNumber!.Value;
            var pcm = PcmPath(disc, track);
            if (!_fs.FileExists(pcm)) continue;
            lock (_gate) Progress(disc).Reported = false;
            await UpdateItemAsync(disc, track, i => i with { State = ItemState.Read }, cancellationToken);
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

    private Task ChangeRecoveredAsync(
        DiscIdentity disc, int track, Func<IReadOnlyList<RecoveredRegion>, IReadOnlyList<RecoveredRegion>> change,
        CancellationToken cancellationToken)
    {
        var current = AudioItems(disc).FirstOrDefault(i => i.TrackNumber == track)?.RecoveredRegions;
        // An unchanged list is not worth rewriting the record for.
        if (current is null || ReferenceEquals(change(current), current) || (current.Count == 0 && change(current).Count == 0))
            return Task.CompletedTask;
        return UpdateItemAsync(disc, track, i => i with { RecoveredRegions = change(i.RecoveredRegions) }, cancellationToken);
    }

    // ---- part complete ----

    private DiscProgress Progress(DiscIdentity disc)
        => _discs.TryGetValue(disc, out var progress) ? progress : _discs[disc] = new DiscProgress();

    // @spec RIP-091, RIP-125
    private void CheckComplete(DiscIdentity disc)
    {
        var items = AudioItems(disc).ToList();
        if (items.Count == 0
            || items.Any(i => i.State is not (ItemState.Placed or ItemState.Unreadable or ItemState.Failed))) return;

        IDiscHandlerContext? context;
        lock (_gate)
        {
            var progress = Progress(disc);
            if (progress.Reported || progress.Rereading || _jobs.Values.Any(j => j.Disc == disc && j.Candidate)) return;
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
                        || name.Contains(".replacement-", StringComparison.OrdinalIgnoreCase)))
                {
                    DeleteIfExists(file);
                    DeleteFolderIfEmpty(folder);
                }
            }
            foreach (var item in AudioItems(disc).Where(i => i.State == ItemState.Placed).ToList())
            {
                var pcm = PcmPath(disc, item.TrackNumber!.Value);
                if (_fs.FileExists(pcm)) DeleteTrackFiles(disc, pcm);
            }
        }
    }

    private static ItemRef Ref(DiscIdentity disc, int track) => new(disc, PartKind.AudioTracks, track, null);

    private sealed class DiscProgress
    {
        public IDiscHandlerContext? Context;
        public bool Rereading;
        public bool Reported;
    }
}
