using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>A read classified as a drop.</summary>
internal sealed class DriveDropException : Exception
{
    public DriveDropException(DriveFailureKind kind) => Kind = kind;

    public DriveFailureKind Kind { get; }
}

/// <summary>The presence guard did not bring the disc back.</summary>
internal sealed class ReadingStoppedException : Exception
{
    public ReadingStoppedException(PartReadEnd end) => End = end;

    public PartReadEnd End { get; }
}

/// <summary>What reading one track produced. The audio is in the working file unless nothing was read.</summary>
internal sealed record TrackReading(bool AnyRead, IReadOnlyList<FlaggedRegion> Regions);

/// <summary>
/// Changes the recovered and hard-to-read regions the disc record holds for a track. Returning
/// the item as given leaves the record alone.
/// </summary>
internal delegate Task ChangeSpots(int track, Func<DiscItem, DiscItem> change);

/// <summary>Reads the audio tracks of one disc into working files, for one call to the pipeline.</summary>
internal sealed class DiscReader
{
    private const int ChunkSectors = 26;
    private const int SectorBytes = 2352;
    private const int Retries = 8;
    private const int SectorAttempts = 2;
    private const int ElsewherePlaces = 3;
    private const int ElsewhereSectors = (2_000_000 + SectorBytes - 1) / SectorBytes;
    private const int StretchSectors = 750;
    private const int DropsBeforeSkip = 3;
    private const int FirstSkipSectors = 75;
    private const int SlowGivenUpBeforeSkip = 2;
    private const int MaxSlowSkipSectors = 30 * 75;
    private static readonly TimeSpan SlowFailureAfter = TimeSpan.FromSeconds(10);
    private const int EightSpeedKbPerSec = 1411; // 8x
    private const int FourSpeedKbPerSec = 706; // 4x
    private const int DriveBestSpeedKbPerSec = 0xFFFF;
    private const int CleanSectorsToStepUp = 30 * 75;
    private const double PlaybackKbPerSec = 176.4;
    private const double NearFull = 0.9;
    private static readonly TimeSpan CheckpointDue = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DiskFullInterval = TimeSpan.FromSeconds(5);

    private readonly IDiscHandlerContext _context;
    private readonly IWorkingFiles _working;
    private readonly IFileSystem _fs;
    private readonly IClock _clock;
    private readonly IPipelineEvents _events;
    private readonly IDiagnostics _diagnostics;
    private readonly ChangeSpots _changeSpots;
    private readonly object _folderGate;
    private readonly CancellationToken _cancellation;
    private readonly IReadOnlyList<TocTrack> _audioTracks;

    /// <summary>Disc sectors read successfully, for the read from elsewhere.</summary>
    private readonly bool[] _good;

    // Read speed. The level in force is kept in the track's checkpoint.
    /// <summary>What the drive was last asked for, or null when that is not known.</summary>
    private ReadSpeedLevel? _requested;

    private bool _requestAccepted;

    /// <summary>The drive accepted the level in force.</summary>
    private bool _levelAccepted;

    /// <summary>A damaged chunk is being read again, at 4x whatever the level.</summary>
    private bool _holding;

    /// <summary>The next chunk read is the first sector of a pass.</summary>
    private bool _passStarting;

    /// <summary>Audio read with no problem since the level last changed.</summary>
    private int _cleanSinceChange;

    private bool _confirmNeeded;
    private volatile bool _dropped;
    private CancellationTokenSource? _pause;

    // Read speed, measured over the whole disc.
    private readonly ReadSpeedMeter _meter;
    private bool _speedsAsked;
    private double? _maximum;
    private double? _best;

    /// <summary>A damaged spot has been re-read since the last progress report.</summary>
    private bool _rereading;

    /// <summary>The next chunk read starts or resumes a pass.</summary>
    private bool _announcePass;

    /// <summary>
    /// Asked when a first pass that stored no silence has ended and a second is due. True takes the
    /// track as checked without it.
    /// </summary>
    public Func<Task<bool>>? AfterFirstPass { get; set; }

    // The track being read.
    private string? _ahead;
    private TocTrack _track = null!;
    private string _pcm = "";
    private string _state = "";
    private bool _verify;
    private TrackCheckpoint _checkpoint = new();
    private DateTimeOffset _lastCheckpoint;
    private ChunkWork? _work;

    public DiscReader(
        IDiscHandlerContext context,
        IReadOnlyList<TocTrack> audioTracks,
        IWorkingFiles working,
        IFileSystem fileSystem,
        IClock clock,
        IPipelineEvents events,
        IDiagnostics diagnostics,
        object folderGate,
        ChangeSpots changeSpots,
        CancellationToken cancellationToken)
    {
        _changeSpots = changeSpots;
        _context = context;
        _audioTracks = audioTracks;
        _working = working;
        _fs = fileSystem;
        _clock = clock;
        _events = events;
        _diagnostics = diagnostics;
        _folderGate = folderGate;
        _cancellation = cancellationToken;
        _meter = new ReadSpeedMeter(clock);
        _good = new bool[audioTracks.Count == 0 ? 0 : audioTracks.Max(t => t.StartSector + t.LengthSectors)];
    }

    private DiscIdentity Disc => _context.DiscIdentity;

    /// <summary>Marks audio a previous run read successfully.</summary>
    public void AddGoodAudio(TocTrack track, IReadOnlyList<FlaggedRegion> regions)
    {
        Array.Fill(_good, true, track.StartSector, track.LengthSectors);
        foreach (var region in regions.Where(r => r.Kind == FlaggedRegionKind.Unreadable))
            Array.Fill(_good, false, track.StartSector + region.StartSector, region.LengthSectors);
    }


    /// <summary>Takes what the checkpoints on disk say about the disc as a whole.</summary>
    public void Resume(IEnumerable<string> statePaths)
    {
        foreach (var path in statePaths)
        {
            var checkpoint = Load(path);
            if (checkpoint is null) continue;
            _confirmNeeded = true;
        }
    }

    public void OnDropped(object? sender, EventArgs e)
    {
        _dropped = true;
        try
        {
            _pause?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the pause had just ended
        }
    }

    /// <summary>
    /// Reads one track into <paramref name="pcmPath"/>, continuing from the checkpoint at
    /// <paramref name="statePath"/> when <paramref name="resume"/>.
    /// </summary>
    // @spec RIP-011, RIP-064, RIP-065, RIP-066, RIP-067, RIP-095
    public async Task<TrackReading> ReadTrackAsync(
        TocTrack track, string pcmPath, string statePath, bool verify, bool resume, string? aheadPath = null)
    {
        _ahead = aheadPath;
        _track = track;
        _pcm = pcmPath;
        _state = statePath;
        _verify = verify;

        while (true)
        {
            try
            {
                await StartTrackAsync(resume);
                await ReadPassesAsync();
                return new TrackReading(_checkpoint.AnyRead, _checkpoint.Regions.ToList());
            }
            catch (FileSystemException error) when (error.Kind == FileFailureKind.VolumeFull)
            {
                // Low space is waited out; reading goes back to the last checkpoint.
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc, "Reading paused: the local disk is full");
                _events.ReadingPaused(Disc, WaitingReason.LocalDiskNearlyFull);
                _meter.Pause();
                await _clock.DelayAsync(DiskFullInterval, _cancellation);
                _meter.Resume();
                _events.ReadingResumed(Disc);
                _confirmNeeded = true;
                resume = true;
            }
        }
    }

    private async Task StartTrackAsync(bool resume)
    {
        _work = null;
        lock (_folderGate)
        {
            _fs.CreateFolder(_working.GetDiscFolder(Disc));
            if (!_fs.FileExists(_pcm)) _fs.OpenWrite(_pcm, WriteMode.Create).Dispose();
        }

        var loaded = resume ? Load(_state) : null;
        byte[]? ahead = null;
        var length = _fs.GetFileSize(_pcm);
        var needed = loaded is null ? 0L
            : (long)(loaded.Pass == ReadPass.First ? loaded.NextSector : _track.LengthSectors) * SectorBytes;
        if (loaded is null || length < needed || (loaded.Pass == ReadPass.Second && !_verify))
        {
            // Drop tallies and skip doubling belong to the disc and carry over between tracks.
            loaded = new TrackCheckpoint
            {
                DropCounts = _checkpoint.DropCounts,
                LastSkip = _checkpoint.LastSkip,
                CleanSectors = _checkpoint.CleanSectors,
            };
            needed = 0;
            // What was read ahead to compare the track before is this track's start.
            // @spec RIP-185
            if (_ahead is not null && _fs.FileExists(_ahead))
            {
                var sectors = (int)Math.Min(_fs.GetFileSize(_ahead) / SectorBytes, _track.LengthSectors);
                ahead = new byte[sectors * SectorBytes];
                using (var stream = _fs.OpenRead(_ahead)) stream.ReadExactly(ahead);
                loaded.NextSector = sectors;
                loaded.AnyRead = sectors > 0;
            }
        }
        else
        {
            loaded.ForgetFromNextSector();
            _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                $"Track {_track.Number}: resuming {loaded.Pass} pass at sector {loaded.NextSector}");
        }
        _checkpoint = loaded;
        _passStarting = _checkpoint.NextSector == 0 || ahead is not null;
        _holding = false;
        _cleanSinceChange = 0;
        _levelAccepted = false;

        // A track read from its first sector starts with no recovered or hard-to-read spots.
        // @spec RIP-162, RIP-171
        if (ahead is not null || _checkpoint is { Pass: ReadPass.First, NextSector: 0 })
            await _changeSpots(_track.Number, item => item.RecoveredRegions.Count == 0 && item.HardToReadRegions.Count == 0
                ? item
                : item with { RecoveredRegions = Array.Empty<RecoveredRegion>(), HardToReadRegions = Array.Empty<HardToReadRegion>() });
        else
            // The checkpoint is written first, so the record may be behind it after an interruption.
            await RecordHardToReadAsync();

        if (length != needed)
        {
            using var stream = _fs.OpenWrite(_pcm, WriteMode.OpenOrCreate);
            stream.SetLength(needed);
        }

        if (ahead is not null) WriteAudio(0, ahead);

        var readSoFar = _checkpoint.Pass == ReadPass.First ? _checkpoint.NextSector : _track.LengthSectors;
        for (var i = 0; i < readSoFar; i++)
            if (!_checkpoint.IsSilent(i)) _good[_track.StartSector + i] = true;

        await SaveCheckpointAsync();
        if (ahead is not null) _fs.DeleteFile(_ahead!);
        _announcePass = true;
    }

    /// <summary>
    /// Reads a few sectors outside the track being read into a file of their own, for a comparison.
    /// A read that fails is left at that: the comparison does without, and reading the sectors in
    /// their own turn deals with what is wrong.
    /// </summary>
    // @spec RIP-185
    public async Task<bool> ReadAsideAsync(int start, int count, string path)
    {
        await GateAsync();
        _cancellation.ThrowIfCancellationRequested();
        _meter.Pause();
        try
        {
            var result = await _context.Drive.ReadAudioAsync(start, count, _cancellation);
            if (result.Failure is not null)
            {
                _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                    $"Read of {count} sectors at disc sector {start} for comparing failed: {result.Failure.Kind}");
                return false;
            }
            using var stream = _fs.OpenWrite(path, WriteMode.Create);
            stream.Write(result.Value!, 0, result.Value!.Length);
            return true;
        }
        finally
        {
            _meter.Resume();
        }
    }

    // @spec RIP-020, RIP-030, RIP-072, RIP-152
    private async Task ReadPassesAsync()
    {
        while (true)
        {
            while (_checkpoint.NextSector < _track.LengthSectors)
            {
                await GateAsync();
                if (_passStarting)
                {
                    _passStarting = false;
                    await StartPassSpeedAsync();
                }
                if (_announcePass)
                {
                    _announcePass = false;
                    Report(new Activity(ActivityKind.PassStarted, _track.Number, Pass: _checkpoint.Pass));
                }

                var regions = _checkpoint.Regions.ToList();
                var hard = _checkpoint.HardRegions.Count;
                try
                {
                    if (_checkpoint.Pass == ReadPass.First) await FirstPassChunkAsync();
                    else await SecondPassChunkAsync();
                }
                catch (DriveDropException drop)
                {
                    await HandleDropAsync(drop.Kind);
                    continue;
                }

                ReportProgress();
                // @spec RIP-061
                var newHard = hard != _checkpoint.HardRegions.Count;
                if (newHard || !regions.SequenceEqual(_checkpoint.Regions)) await SaveCheckpointAsync();
                if (newHard) await RecordHardToReadAsync();
            }

            if (_checkpoint.Pass == ReadPass.Second || !_verify) break;
            // @spec RIP-185, RIP-186
            if (AfterFirstPass is not null
                && !_checkpoint.Regions.Any(r => r.Kind == FlaggedRegionKind.Unreadable)
                && await AfterFirstPass()) break;
            _checkpoint.Pass = ReadPass.Second;
            _checkpoint.NextSector = 0;
            // The last chunk of one pass and the first of the next are not consecutive.
            _checkpoint.SlowGivenUp = 0;
            _work = null;
            _announcePass = true;
            _passStarting = true;
            await SaveCheckpointAsync();
        }
        await SaveCheckpointAsync();
    }

    private void Report(Activity activity) => _events.ActivityReported(Disc, activity);

    /// <summary>Reports something about a spot of the track being read.</summary>
    private void ReportSpot(ActivityKind kind, int position, int? extraReads = null)
        => Report(new Activity(kind, _track.Number, position, extraReads));

    /// <summary>
    /// Reports that a chunk is about to be tried again. Only the first report for a chunk is one
    /// for the activity list; the rest keep the attempt number current.
    /// </summary>
    // @spec RIP-156, RIP-165
    private void ReportRetrying(ChunkWork work, int position)
    {
        var attempt = work.Unread + 2;
        Report(new Activity(
            ActivityKind.UnreadableRetrying,
            _track.Number,
            position,
            Attempt: attempt,
            // After a slow failure the attempt about to be made is the last.
            AttemptLimit: work.OneMoreOnly ? attempt : Retries + 1,
            FurtherRetry: work.RetryReported));
        work.RetryReported = true;
    }

    /// <summary>Reports a chunk read after attempts at it failed.</summary>
    // @spec RIP-167
    private void ReportReadAfterFailures(ChunkWork work, int position)
    {
        if (work.Unread == 0) return;
        Report(new Activity(ActivityKind.SpotRead, _track.Number, position, Attempt: work.Unread + 1));
        work.Unread = 0;
    }

    /// <summary>Records audio of the track as unreadable or unchecked.</summary>
    // @spec RIP-157
    private void Flag(FlaggedRegionKind kind, int start, int length, bool skipped)
    {
        _checkpoint.AddRegion(kind, start, length, skipped);
        ReportSpot(ActivityKind.RegionSkipped, start);
    }

    // @spec RIP-110, RIP-139, RIP-140
    private void ReportProgress()
    {
        _events.ItemProgress(
            new ItemRef(Disc, PartKind.AudioTracks, _track.Number, null),
            _checkpoint.Pass,
            100.0 * _checkpoint.NextSector / _track.LengthSectors);
        if (_meter.Speed() is { } speed)
            _events.ReadSpeedMeasured(Disc, new ReadSpeed(speed, _maximum, ReasonFor(speed), _best));
        _rereading = false;
    }

    // @spec RIP-143, RIP-144, RIP-145, RIP-146, RIP-159, RIP-160
    private SlowReadReason? ReasonFor(double speed)
    {
        if ((_best ?? _maximum) is not { } reference || speed >= NearFull * reference) return null;
        if (_rereading) return SlowReadReason.RereadingDamagedSpot;
        // A level known to be no slower than the disc's maximum explains nothing.
        if (_checkpoint.SpeedLevel != ReadSpeedLevel.DriveOwn && _levelAccepted
            && (_maximum is not { } most || KbPerSecOf(_checkpoint.SpeedLevel) / PlaybackKbPerSec < most))
            return SlowReadReason.SlowedAfterReadProblem;
        var limitedForDisc = _maximum is { } maximum && _best is { } best
            && maximum < NearFull * best && speed >= NearFull * maximum;
        return limitedForDisc ? SlowReadReason.DriveLimitedForDisc : SlowReadReason.DriveChoosing;
    }

    /// <summary>
    /// Returns the drive to its own speed and then asks it for its two speed figures, once; one
    /// it cannot say stays not known. A drive left set to a lower speed states that speed as the
    /// maximum for the disc, so it is put back first.
    /// </summary>
    // @spec RIP-142, RIP-151, RIP-178
    private async Task AskSpeedsAsync()
    {
        if (_speedsAsked) return;
        _speedsAsked = true;
        var restored = await _context.Drive.SetSpeedAsync(DriveBestSpeedKbPerSec, _cancellation);
        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
            restored is { Failure: null, Value: true } ? "Read speed returned to the drive's own" : "The drive did not return to its own speed");
        if (restored is { Failure: null })
        {
            _requested = ReadSpeedLevel.DriveOwn;
            _requestAccepted = restored.Value;
        }
        _maximum = Known("Maximum read speed", await _context.Drive.GetMaxReadSpeedAsync(_cancellation));
        _best = Known("Drive best read speed", await _context.Drive.GetBestReadSpeedAsync(_cancellation));
    }

    private double? Known(string name, DriveResult<int?> result)
    {
        var kbPerSec = result.Failure is null ? result.Value : null;
        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
            kbPerSec is null ? $"{name} not known" : $"{name} {kbPerSec} kB/s");
        return kbPerSec / PlaybackKbPerSec;
    }

    private ChunkWork Work(int position)
        => _work is { } work && work.Position == position ? work : _work = new ChunkWork(position);

    // @spec RIP-040, RIP-041, RIP-042, RIP-126, RIP-127, RIP-133, RIP-134, RIP-170, RIP-183
    private async Task FirstPassChunkAsync()
    {
        var position = _checkpoint.NextSector;
        var count = Math.Min(ChunkSectors, _track.LengthSectors - position);
        var start = _track.StartSector + position;
        var work = Work(position);

        while (!work.BySector && !work.GivenUp)
        {
            if (work.WasUnreadable) await HoldAtFourAsync();
            var (data, slow) = await ReadTimedAsync(start, count);
            if (data is not null)
            {
                WriteAudio(position, data);
                Cleanly(count);
                ReportReadAfterFailures(work, position);
                if (work.WasUnreadable) _checkpoint.AddHardRegion(position, count);
                break;
            }

            work.WasUnreadable = true;
            var lastAttempt = work.OneMoreOnly;
            if (slow) NoteSlowFailure(work);
            if (!lastAttempt && (slow || work.Failures < Retries)) ReportRetrying(work, position);

            // Nothing is declared unreadable unless a read elsewhere has succeeded since the failure.
            await ReadElsewhereAsync(start, count);
            work.Unread++;
            if (lastAttempt)
            {
                WriteAudio(position, new byte[count * SectorBytes]);
                Flag(FlaggedRegionKind.Unreadable, position, count, skipped: false);
                GiveUp(work, position, count);
            }
            else if (slow)
            {
                _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                    $"Track {_track.Number}: slow failure at sector {position}; one more attempt");
            }
            else if (++work.Failures > Retries)
            {
                work.BySector = true;
                work.Audio = new byte[count * SectorBytes];
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
                    $"Track {_track.Number}: chunk at sector {position} still unreadable; reading it sector by sector");
            }
            else
            {
                _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                    $"Track {_track.Number}: retry {work.Failures} of chunk at sector {position}");
            }
        }

        if (work.BySector)
        {
            // Said again when a drop has interrupted it.
            // @spec RIP-168
            ReportSpot(ActivityKind.ReadingBySector, position);
            await HoldAtFourAsync();
            while (work.Index < count)
            {
                var (data, slow) = await ReadTimedAsync(start + work.Index, 1);
                if (data is not null)
                {
                    data.CopyTo(work.Audio, work.Index * SectorBytes);
                    Cleanly(1);
                    work.Index++;
                    work.Attempts = 0;
                    continue;
                }

                if (slow) NoteSlowFailure(work);
                await ReadElsewhereAsync(start, count);
                if (slow)
                {
                    // The rest of the chunk is given up without being attempted.
                    GiveUp(work, position + work.Index, count - work.Index);
                    for (; work.Index < count; work.Index++) work.Silent.Add(work.Index);
                    break;
                }
                if (++work.Attempts < SectorAttempts) continue;
                work.Silent.Add(work.Index);
                work.Index++;
                work.Attempts = 0;
            }

            WriteAudio(position, work.Audio);
            if (!work.GivenUp && work.Silent.Count == 0)
            {
                ReportReadAfterFailures(work, position);
                _checkpoint.AddHardRegion(position, count);
            }
            // With some of the chunk lost, what was delivered around it is suspect too.
            if (work.Silent.Count > 0) AddHardRuns(work.Silent, position, count);
            foreach (var sector in work.Silent)
            {
                _checkpoint.AddRegion(FlaggedRegionKind.Unreadable, position + sector, 1, skipped: false);
                // Sectors side by side make one region, reported where it starts.
                if (!work.Silent.Contains(sector - 1)) ReportSpot(ActivityKind.RegionSkipped, position + sector);
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
                    $"Track {_track.Number}: unreadable sector {position + sector} stored as silence");
            }
        }

        FinishChunk(work, position, count);
        await SettleSpeedAsync(work, count);
    }

    /// <summary>Records each run of a chunk's sectors that were delivered as hard to read.</summary>
    private void AddHardRuns(IReadOnlyCollection<int> silent, int position, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (silent.Contains(i)) continue;
            var first = i;
            while (i + 1 < count && !silent.Contains(i + 1)) i++;
            _checkpoint.AddHardRegion(position + first, i + 1 - first);
        }
    }

    // @spec RIP-128
    private async Task SecondPassChunkAsync()
    {
        var position = _checkpoint.NextSector;
        var count = Math.Min(ChunkSectors, _track.LengthSectors - position);
        var work = Work(position);
        work.FirstPassSilent ??= Enumerable.Range(position, count).Select(_checkpoint.IsSilent).ToArray();

        while (work.Index < count && !work.GivenUp)
        {
            var first = position + work.Index;
            if (work.SegmentLength == 0)
            {
                // Sectors the first pass stored as silence are treated apart from the rest.
                work.SegmentSilent = _checkpoint.IsSilent(first);
                var length = 1;
                while (work.Index + length < count && _checkpoint.IsSilent(first + length) == work.SegmentSilent) length++;
                work.SegmentLength = length;
            }

            if (work.SegmentSilent) await RecoverSilenceAsync(work, first, position, count);
            else await CompareAsync(work, first, position, count);
            work.NextSegment();
        }

        if (work.GivenUp) RecordUnchecked(work, position, count);
        FinishChunk(work, position, count);
        await SettleSpeedAsync(work, count);
    }

    /// <summary>Records what the first pass read of a given-up chunk as unchecked.</summary>
    private void RecordUnchecked(ChunkWork work, int position, int count)
    {
        var silent = work.FirstPassSilent!;
        for (var i = 0; i < count;)
        {
            var end = i + 1;
            while (end < count && silent[end] == silent[i]) end++;
            if (!silent[i]) Flag(FlaggedRegionKind.Unchecked, position + i, end - i, skipped: false);
            i = end;
        }
    }

    /// <summary>Audio the current pass could not read and will not try again now.</summary>
    private void GiveUp(ChunkWork work, int sector, int sectors)
    {
        work.GivenUp = true;
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: gave up {sectors} sectors at sector {sector} after a slow failure ({_checkpoint.Pass} pass)");
    }

    // @spec RIP-126
    private void NoteSlowFailure(ChunkWork work)
    {
        work.OneMoreOnly = true;
        work.HadSlow = true;
        _checkpoint.SlowPassed = 0;
    }

    /// <summary>Moves past a chunk, and past more if the damage is taken to continue.</summary>
    // @spec RIP-129, RIP-130, RIP-131, RIP-135, RIP-136
    private void FinishChunk(ChunkWork work, int position, int count)
    {
        _checkpoint.NextSector = position + count;
        _work = null;

        if (work.GivenUp)
        {
            if (++_checkpoint.SlowGivenUp >= SlowGivenUpBeforeSkip) SkipAfterSlowFailures();
            return;
        }

        _checkpoint.SlowGivenUp = 0;
        if (work.HadSlow || _checkpoint.SlowSkip == 0) return;
        _checkpoint.SlowPassed += count;
        if (_checkpoint.SlowPassed < StretchSectors) return;
        _checkpoint.SlowSkip = 0;
        _checkpoint.SlowPassed = 0;
    }

    // @spec RIP-129, RIP-132, RIP-137
    private void SkipAfterSlowFailures()
    {
        var sectors = _checkpoint.SlowSkip == 0 ? FirstSkipSectors : Math.Min(_checkpoint.SlowSkip * 2, MaxSlowSkipSectors);
        var first = _checkpoint.NextSector;
        var length = Math.Min(sectors, _track.LengthSectors - first);
        if (length <= 0) return;

        LeaveOut(first, length, skippedForDrops: false);
        _checkpoint.SlowSkip = sectors;
        _checkpoint.SlowPassed = 0;
        // The skipped audio stands as a given-up chunk, so one more skips again at once.
        _checkpoint.SlowGivenUp = 1;
        _checkpoint.NextSector = first + length;
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: skipped {length} sectors at sector {first} after slow failures");
    }

    // @spec RIP-021, RIP-022, RIP-023, RIP-024, RIP-126, RIP-128, RIP-153, RIP-154, RIP-155, RIP-164, RIP-172, RIP-173
    private async Task CompareAsync(ChunkWork work, int first, int chunk, int chunkLength)
    {
        var length = work.SegmentLength;
        var start = _track.StartSector + first;
        var chunkStart = _track.StartSector + chunk;
        // Audio got with difficulty must be seen three times over, not twice.
        var hard = _checkpoint.OverlapsHardRegion(chunk, chunkLength);
        var needed = hard ? 3 : 2;

        if (work.Reads is null)
        {
            var stored = ReadStored(first, length);
            if (work.Unread > 0) await HoldAtFourAsync();
            var (data, slow) = await ReadTimedAsync(start, length);
            while (data is null)
            {
                var lastAttempt = work.OneMoreOnly;
                if (slow) NoteSlowFailure(work);
                if (!lastAttempt && (slow || work.Failures < Retries)) ReportRetrying(work, chunk);
                await ReadElsewhereAsync(chunkStart, chunkLength);
                work.Unread++;
                if (lastAttempt)
                {
                    GiveUp(work, first, length);
                    return;
                }
                if (!slow && ++work.Failures > Retries)
                {
                    Flag(FlaggedRegionKind.Unchecked, first, length, skipped: false);
                    _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
                        $"Track {_track.Number}: unchecked region at sector {first}, {length} sectors");
                    return;
                }
                _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                    $"Track {_track.Number}: retry {work.Failures} of chunk at sector {first} in the second pass");
                await HoldAtFourAsync();
                (data, slow) = await ReadTimedAsync(start, length);
            }

            work.OneMoreOnly = false;
            Cleanly(length);
            ReportReadAfterFailures(work, chunk);
            var same = data.AsSpan().SequenceEqual(stored);
            if (same && !hard) return;
            work.Reads = new List<byte[]> { stored, data };
            _rereading = true;
            if (!same) await NoteDifferenceAsync(work, first, chunk);
        }

        while (work.OneMoreOnly || work.ReReads < Retries)
        {
            // The further attempt after a slow failure can be a re-read beyond the eighth.
            // @spec RIP-166
            var reRead = work.ReReads + 1;
            Report(new Activity(
                ActivityKind.ReReadStarting, _track.Number, chunk, Attempt: reRead, AttemptLimit: Math.Max(Retries, reRead)));
            await ReadElsewhereAsync(chunkStart, chunkLength);
            // A chunk held to three reads whose reads all match so far is not damaged.
            if (work.Differed || work.Unread > 0) await HoldAtFourAsync();
            var (data, slow) = await ReadTimedAsync(start, length);
            work.ReReads++;
            if (data is null)
            {
                var lastAttempt = work.OneMoreOnly;
                if (slow) NoteSlowFailure(work);
                if (!lastAttempt)
                {
                    // Later tries are re-reads and are reported as such.
                    if (!work.RetryReported && (work.OneMoreOnly || work.ReReads < Retries)) ReportRetrying(work, chunk);
                    work.Unread++;
                    continue;
                }
                await ReadElsewhereAsync(chunkStart, chunkLength);
                GiveUp(work, first, length);
                return;
            }
            work.OneMoreOnly = false;
            ReportReadAfterFailures(work, chunk);
            _rereading = true;
            // Until some read differs, every one of them is the stored copy.
            if (!work.Differed && !data.AsSpan().SequenceEqual(work.Reads[0])) await NoteDifferenceAsync(work, first, chunk);
            if (work.Reads.Count(r => r.AsSpan().SequenceEqual(data)) >= needed - 1)
            {
                WriteAudio(first, data);
                _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                    $"Track {_track.Number}: sector {first} settled after {work.ReReads} re-reads");
                if (work.Differed)
                {
                    await RecordRecoveredAsync(chunk, chunkLength);
                    ReportSpot(ActivityKind.SpotSettled, chunk, work.ReReads);
                }
                return;
            }
            work.Reads.Add(data);
        }

        // Too few reads agreed, so every read that returned audio is in the list once, oldest first.
        WriteAudio(first, SampleVote.Combine(work.Reads));
        _checkpoint.AddVotedRegion(first, length, work.Reads.Count);
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: disagreement region at sector {first}, {length} sectors, voted over {work.Reads.Count} reads");
        // @spec RIP-155
        Report(new Activity(ActivityKind.DisagreementRecorded, _track.Number, chunk, VotedReads: work.Reads.Count));
    }

    /// <summary>Notes the first read of a chunk that differs from what is stored.</summary>
    private async Task NoteDifferenceAsync(ChunkWork work, int first, int chunk)
    {
        work.Differed = true;
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: the passes differ at sector {first}");
        ReportSpot(ActivityKind.PassesDiffer, chunk);
        await StepDownAsync(work);
    }

    // @spec RIP-161
    private Task RecordRecoveredAsync(int position, int length)
    {
        var region = new RecoveredRegion(position, length);
        // A chunk read again after a restart, or settled in two places, stays one region.
        return _changeSpots(_track.Number, item => item.RecoveredRegions.Contains(region)
            ? item
            : item with { RecoveredRegions = item.RecoveredRegions.Append(region).ToArray() });
    }

    // @spec RIP-170
    private Task RecordHardToReadAsync()
        => _changeSpots(_track.Number, item =>
        {
            var missing = _checkpoint.HardRegions.Except(item.HardToReadRegions).ToList();
            return missing.Count == 0
                ? item
                : item with { HardToReadRegions = item.HardToReadRegions.Concat(missing).ToArray() };
        });

    // @spec RIP-026, RIP-128
    private async Task RecoverSilenceAsync(ChunkWork work, int first, int chunk, int chunkLength)
    {
        var length = work.SegmentLength;
        _rereading = true;
        // @spec RIP-169
        ReportSpot(ActivityKind.TryingSilenceAgain, first);
        await HoldAtFourAsync();
        work.SectorReads ??= Enumerable.Range(0, length).Select(_ => new List<byte[]>()).ToArray();
        work.Recovered ??= new byte[length][];

        while (work.Round < Retries && work.Recovered.Any(r => r is null))
        {
            if (work.Round > 0) await ReadElsewhereAsync(_track.StartSector + chunk, chunkLength);
            while (work.Sector < length && !work.GivenUp)
            {
                var i = work.Sector;
                if (work.Recovered[i] is not null)
                {
                    work.Sector++;
                    continue;
                }
                var (data, slow) = await ReadTimedAsync(_track.StartSector + first + i, 1);
                if (data is null)
                {
                    var lastAttempt = work.OneMoreOnly;
                    if (slow) NoteSlowFailure(work);
                    if (lastAttempt)
                    {
                        await ReadElsewhereAsync(_track.StartSector + chunk, chunkLength);
                        GiveUp(work, first + i, length - i);
                    }
                    else if (slow) await ReadElsewhereAsync(_track.StartSector + chunk, chunkLength); // then this sector again
                    else work.Sector++;
                    continue;
                }
                work.OneMoreOnly = false;
                work.Sector++;
                if (work.SectorReads[i].Any(r => r.AsSpan().SequenceEqual(data))) work.Recovered[i] = data;
                else work.SectorReads[i].Add(data);
            }
            if (work.GivenUp) break;
            work.Sector = 0;
            work.Round++;
        }

        for (var i = 0; i < length; i++)
        {
            if (work.Recovered[i] is not { } audio) continue;
            WriteAudio(first + i, audio);
            _checkpoint.RemoveSilence(first + i);
            Cleanly(1);
            _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                $"Track {_track.Number}: sector {first + i} read in the second pass; silence replaced");
        }
    }

    /// <summary>Reads audio. Null means unreadable; a drop is thrown.</summary>
    private async Task<byte[]?> ReadAsync(int start, int count) => (await ReadTimedAsync(start, count)).Data;

    /// <summary>As <see cref="ReadAsync"/>, also saying whether an unreadable answer was a slow failure.</summary>
    // @spec RIP-050, RIP-126
    private async Task<(byte[]? Data, bool Slow)> ReadTimedAsync(int start, int count)
    {
        _cancellation.ThrowIfCancellationRequested();
        var asked = _clock.Now;
        var measuredFrom = _meter.Asked();
        var result = await _context.Drive.ReadAudioAsync(start, count, _cancellation);
        if (result.Failure is null)
        {
            _meter.Delivered(measuredFrom, count);
            Array.Fill(_good, true, start, count);
            await CheckpointIfDueAsync();
            return (result.Value!, false);
        }

        var slow = _clock.Now - asked >= SlowFailureAfter;

        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
            $"Read of {count} sectors at disc sector {start} failed: {result.Failure.Kind} ({result.Failure.WindowsErrorCode})");
        if (result.Failure.Kind != DriveFailureKind.Unreadable) throw new DriveDropException(result.Failure.Kind);
        _rereading = true;
        // Every read is made for the chunk in hand, those from elsewhere included.
        await StepDownAsync(_work!);
        await CheckpointIfDueAsync();
        return (null, slow);
    }

    /// <summary>
    /// Reads at least 2 MB from another part of the disc, preferring audio already read, so the
    /// drive's cache cannot answer the next read, and so the drive is shown to be working.
    /// </summary>
    // @spec RIP-022, RIP-043, RIP-044, RIP-047, RIP-048
    private async Task ReadElsewhereAsync(int excludeStart, int excludeCount)
    {
        var places = Places(excludeStart, excludeCount);
        if (places.Count == 0) return; // the disc has no other audio

        foreach (var pieces in places)
        {
            var sectors = 0;
            for (var i = 0; sectors < ElsewhereSectors; i++)
            {
                var (start, count) = pieces[i % pieces.Count];
                if (await ReadAsync(start, count) is null) break;
                sectors += count;
            }
            if (sectors >= ElsewhereSectors) return;
        }

        // Nothing can be read anywhere just now.
        throw new DriveDropException(DriveFailureKind.Unresponsive);
    }

    /// <summary>
    /// Up to 3 different places to read away from a chunk, each a run of pieces that is read round
    /// until enough has been read. Audio already read comes first and is not mixed with untried audio.
    /// </summary>
    private List<List<(int Start, int Count)>> Places(int excludeStart, int excludeCount)
    {
        bool Excluded(int s) => s >= excludeStart && s < excludeStart + excludeCount;
        static List<(int, int)> From(List<(int, int)> pieces, int first) => pieces.Skip(first).Concat(pieces.Take(first)).ToList();

        var places = new List<List<(int, int)>>();
        var good = Pieces(_audioTracks, s => _good[s] && !Excluded(s));
        if (good.Count >= ElsewherePlaces)
        {
            var spacing = Math.Max(1, Math.Min((ElsewhereSectors + ChunkSectors - 1) / ChunkSectors, good.Count / ElsewherePlaces));
            for (var place = 0; place < ElsewherePlaces; place++) places.Add(From(good, place * spacing));
            return places;
        }

        if (good.Count > 0) places.Add(good);
        var untried = Pieces(_audioTracks, s => !_good[s] && !Excluded(s));
        var more = Math.Min(ElsewherePlaces - places.Count, untried.Count);
        for (var place = 0; place < more; place++) places.Add(From(untried, place * untried.Count / more));
        return places;
    }

    private static List<(int Start, int Count)> Pieces(IReadOnlyList<TocTrack> tracks, Func<int, bool> include)
    {
        var pieces = new List<(int, int)>();
        foreach (var track in tracks)
        {
            var end = track.StartSector + track.LengthSectors;
            var start = track.StartSector;
            while (start < end)
            {
                if (!include(start))
                {
                    start++;
                    continue;
                }
                var count = 1;
                while (count < ChunkSectors && start + count < end && include(start + count)) count++;
                pieces.Add((start, count));
                start += count;
            }
        }
        return pieces;
    }

    /// <summary>
    /// Asks the drive for a speed, unless that is what it was last asked for. True when the drive
    /// accepted it.
    /// </summary>
    private static int KbPerSecOf(ReadSpeedLevel level) => level switch
    {
        ReadSpeedLevel.Eight => EightSpeedKbPerSec,
        ReadSpeedLevel.Four => FourSpeedKbPerSec,
        _ => DriveBestSpeedKbPerSec,
    };

    // @spec RIP-051
    private async Task<bool> RequestSpeedAsync(ReadSpeedLevel level, bool evenIfAsked = false)
    {
        if (!evenIfAsked && _requested == level) return _requestAccepted;
        var kbPerSec = KbPerSecOf(level);
        var result = await _context.Drive.SetSpeedAsync(kbPerSec, _cancellation);
        if (result.Failure is not null)
        {
            _requested = null;
            return false;
        }
        _requested = level;
        _requestAccepted = result.Value;
        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
            (result.Value ? "Read speed set to " : "The drive refused read speed ")
                + (level == ReadSpeedLevel.DriveOwn ? "the drive's own" : $"{kbPerSec} kB/s"));
        return result.Value;
    }

    /// <summary>Asks for the level in force, or for 4x while a damaged chunk is held there.</summary>
    private async Task ApplyLevelAsync()
        => _levelAccepted = await RequestSpeedAsync(_holding ? ReadSpeedLevel.Four : _checkpoint.SpeedLevel);

    // @spec RIP-179
    private async Task StartPassSpeedAsync()
    {
        _checkpoint.SpeedLevel = ReadSpeedLevel.DriveOwn;
        _cleanSinceChange = 0;
        _holding = false;
        _levelAccepted = await RequestSpeedAsync(ReadSpeedLevel.DriveOwn, evenIfAsked: true);
    }

    /// <summary>
    /// Takes a read problem at a chunk into the level without asking the drive. True when the
    /// level went down: once for a chunk at most, and never below 4x.
    /// </summary>
    // @spec RIP-050
    private bool LowerLevel(ChunkWork work)
    {
        _cleanSinceChange = 0;
        work.HadProblem = true;
        if (work.SteppedDown) return false;
        work.SteppedDown = true;
        if (_checkpoint.SpeedLevel == ReadSpeedLevel.Four) return false;
        _checkpoint.SpeedLevel++;
        return true;
    }

    // @spec RIP-050
    private async Task StepDownAsync(ChunkWork work)
    {
        if (LowerLevel(work)) await AnnounceLevelAsync(steppedUp: false);
    }

    /// <summary>Asks the drive for a level just changed to, and reports it where the drive accepts.</summary>
    // @spec RIP-158, RIP-182
    private async Task AnnounceLevelAsync(bool steppedUp)
    {
        await ApplyLevelAsync();
        if (_levelAccepted)
            Report(new Activity(ActivityKind.SpeedChanged, SpeedLevel: _checkpoint.SpeedLevel, SteppedUp: steppedUp));
    }

    /// <summary>A damaged chunk is re-read or retried slow and steady.</summary>
    // @spec RIP-181
    private async Task HoldAtFourAsync()
    {
        _holding = true;
        await RequestSpeedAsync(ReadSpeedLevel.Four);
    }

    /// <summary>
    /// A chunk has been settled or given up: the level in force is asked for again, and a chunk
    /// that gave no trouble counts toward stepping back up.
    /// </summary>
    // @spec RIP-180, RIP-181
    private async Task SettleSpeedAsync(ChunkWork work, int sectors)
    {
        if (_holding)
        {
            _holding = false;
            await ApplyLevelAsync();
        }

        if (work.HadProblem) return;
        _cleanSinceChange += sectors;
        if (_cleanSinceChange < CleanSectorsToStepUp || _checkpoint.SpeedLevel == ReadSpeedLevel.DriveOwn) return;
        _cleanSinceChange = 0;
        _checkpoint.SpeedLevel--;
        await AnnounceLevelAsync(steppedUp: true);
    }

    /// <summary>Notes audio of the track read successfully.</summary>
    private void Cleanly(int sectors)
    {
        _checkpoint.AnyRead = true;
        if (_checkpoint.LastSkip == 0) return;
        _checkpoint.CleanSectors += sectors;
        // @spec RIP-079
        if (_checkpoint.CleanSectors < StretchSectors) return;
        _checkpoint.LastSkip = 0;
        _checkpoint.CleanSectors = 0;
    }

    // @spec RIP-070, RIP-071, RIP-074, RIP-075, RIP-078
    private async Task HandleDropAsync(DriveFailureKind kind)
    {
        var position = _track.StartSector + _checkpoint.NextSector;
        var stretch = position / StretchSectors;
        var counts = _checkpoint.DropCounts;
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Drop ({kind}) at track {_track.Number} sector {_checkpoint.NextSector}");

        var skip = 0;
        if (_checkpoint.LastSkip > 0)
        {
            skip = _checkpoint.LastSkip * 2;
            counts.Remove(stretch);
        }
        else
        {
            counts[stretch] = counts.GetValueOrDefault(stretch) + 1;
            var own = counts[stretch];
            var neighbour = counts.GetValueOrDefault(stretch - 1) >= counts.GetValueOrDefault(stretch + 1) ? stretch - 1 : stretch + 1;
            if (own >= DropsBeforeSkip || own + counts.GetValueOrDefault(neighbour) >= DropsBeforeSkip)
            {
                skip = FirstSkipSectors;
                counts.Remove(stretch);
                if (own < DropsBeforeSkip) counts.Remove(neighbour);
            }
        }

        // The drive is not there to be asked; the level is taken up once the disc is back.
        var steppedDown = LowerLevel(Work(_checkpoint.NextSector));
        _checkpoint.CleanSectors = 0;
        if (skip > 0) Skip(skip);
        await SaveCheckpointAsync();
        await WaitForDiscAsync(kind, steppedDown);
    }

    // @spec RIP-069, RIP-076, RIP-077
    private void Skip(int sectors)
    {
        var first = _checkpoint.NextSector;
        var length = Math.Min(sectors, _track.LengthSectors - first);
        LeaveOut(first, length, skippedForDrops: true);
        _checkpoint.LastSkip = sectors;
        _checkpoint.NextSector = first + length;
        _work = null;
        _holding = false; // the chunk is given up
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: skipped {length} sectors at sector {first} after repeated drops");
        ReportProgress();
    }

    /// <summary>
    /// Records audio passed over unread: silence in the first pass, the first pass's audio kept in the second.
    /// </summary>
    private void LeaveOut(int first, int length, bool skippedForDrops)
    {
        if (_checkpoint.Pass == ReadPass.First)
        {
            WriteAudio(first, new byte[length * SectorBytes]);
            Flag(FlaggedRegionKind.Unreadable, first, length, skippedForDrops);
            return;
        }

        // Sectors already stored as silence keep their unreadable region.
        for (var i = first; i < first + length;)
        {
            var silent = _checkpoint.IsSilent(i);
            var end = i + 1;
            while (end < first + length && _checkpoint.IsSilent(end) == silent) end++;
            if (!silent) Flag(FlaggedRegionKind.Unchecked, i, end - i, skippedForDrops);
            i = end;
        }
    }

    /// <summary>Waits for the backlog limits, and confirms the disc after any pause.</summary>
    // @spec RIP-141
    private async Task GateAsync()
    {
        _meter.Pause();
        try
        {
            await PassGateAsync();
        }
        finally
        {
            _meter.Resume();
        }
    }

    private async Task PassGateAsync()
    {
        _dropped = false;
        bool paused;
        using (var pause = CancellationTokenSource.CreateLinkedTokenSource(_cancellation))
        {
            _pause = pause;
            try
            {
                var wait = _working.WaitUntilReadingMayProceedAsync(Disc, pause.Token);
                paused = !wait.IsCompleted;
                await wait;
            }
            catch (OperationCanceledException) when (_dropped && !_cancellation.IsCancellationRequested)
            {
                paused = true;
            }
            finally
            {
                _pause = null;
            }
        }

        if (paused) _announcePass = true;

        if (paused && _dropped)
        {
            await SaveCheckpointAsync();
            await WaitForDiscAsync(DriveFailureKind.DriveGone);
            await PassGateAsync();
            return;
        }

        if ((paused || _confirmNeeded) && !await _context.PresenceGuard.ConfirmDiscAsync(_cancellation))
        {
            await SaveCheckpointAsync();
            await WaitForDiscAsync(DriveFailureKind.MediaGone);
        }
        _confirmNeeded = false;

        await AskSpeedsAsync();


        // A track continued from its checkpoint is read at the level recorded there.
        // @spec RIP-178
        if (!_passStarting) await ApplyLevelAsync();
    }

    // @spec RIP-070, RIP-072, RIP-073, RIP-141
    private async Task WaitForDiscAsync(DriveFailureKind kind, bool steppedDown = false)
    {
        // Left paused if reading stops for good; the reader is not used again.
        _meter.Pause();
        var reason = kind switch
        {
            DriveFailureKind.DriveGone => WaitingReason.DriveDisconnected,
            DriveFailureKind.MediaGone => WaitingReason.DiscRemoved,
            _ => WaitingReason.DriveNotResponding,
        };
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc, $"Reading paused: {reason}");
        _events.ReadingPaused(Disc, reason);

        while (true)
        {
            var outcome = await _context.PresenceGuard.WaitForReturnAsync(_cancellation);
            if (outcome != PresenceOutcome.Returned)
            {
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc, $"Reading stopped: {outcome}");
                throw new ReadingStoppedException(outcome switch
                {
                    PresenceOutcome.Superseded => PartReadEnd.Superseded,
                    PresenceOutcome.Cancelled => PartReadEnd.Cancelled,
                    _ => PartReadEnd.GaveUp,
                });
            }
            if (await _context.PresenceGuard.ConfirmDiscAsync(_cancellation)) break;
            await _clock.DelayAsync(RetryInterval, _cancellation);
        }

        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc, "The disc is back; reading continues");
        _events.ReadingResumed(Disc);
        _announcePass = true;
        // A drive that reconnected has forgotten the speed asked for and is at its own.
        _requested = ReadSpeedLevel.DriveOwn;
        _requestAccepted = true;
        if (steppedDown) await AnnounceLevelAsync(steppedUp: false);
        else await ApplyLevelAsync();
        _meter.Resume();
    }

    private byte[] ReadStored(int sector, int count)
    {
        var data = new byte[count * SectorBytes];
        using var stream = _fs.OpenRead(_pcm);
        stream.Position = (long)sector * SectorBytes;
        stream.ReadExactly(data);
        return data;
    }

    private void WriteAudio(int sector, byte[] data)
    {
        using var stream = _fs.OpenWrite(_pcm, WriteMode.OpenOrCreate);
        stream.Position = (long)sector * SectorBytes;
        stream.Write(data, 0, data.Length);
    }

    // @spec RIP-060
    private Task CheckpointIfDueAsync()
        => _clock.Now - _lastCheckpoint >= CheckpointDue ? SaveCheckpointAsync() : Task.CompletedTask;

    // @spec RIP-060, RIP-062, RIP-063, RIP-192, RIP-193, RIP-194
    private async Task SaveCheckpointAsync()
    {
        using (var audio = _fs.OpenWrite(_pcm, WriteMode.OpenOrCreate))
            await _fs.FlushToDeviceAsync(audio, _cancellation);

        var temporary = _state + ".tmp";
        using (var stream = _fs.OpenWrite(temporary, WriteMode.Create))
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(_checkpoint);
            stream.Write(json, 0, json.Length);
            await _fs.FlushToDeviceAsync(stream, _cancellation);
        }
        _fs.MoveFile(temporary, _state, replace: true);
        _lastCheckpoint = _clock.Now;

        // The disc record follows the checkpoint, so that a vote is not taken for agreement meanwhile.
        await _changeSpots(_track.Number, item =>
            item.RegionsSoFar is { } soFar && soFar.SequenceEqual(_checkpoint.Regions)
                ? item
                : item with { RegionsSoFar = _checkpoint.Regions.ToArray() });
    }

    private TrackCheckpoint? Load(string path)
    {
        if (!_fs.FileExists(path)) return null;
        try
        {
            using var stream = _fs.OpenRead(path);
            return JsonSerializer.Deserialize<TrackCheckpoint>(stream);
        }
        catch (JsonException error)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc, "Checkpoint not readable, starting the track again: " + error.Message);
            return null;
        }
    }

    /// <summary>Progress on the chunk at one position, kept across drops so reads already made still count.</summary>
    private sealed class ChunkWork
    {
        public ChunkWork(int position) => Position = position;

        public int Position { get; }

        /// <summary>Sectors of the chunk dealt with: one at a time in the first pass, a segment at a time in the second.</summary>
        public int Index;

        public int Failures;
        public bool RetryReported;

        /// <summary>A drop, disagreement or unreadable answer happened at the chunk.</summary>
        public bool HadProblem;

        /// <summary>The chunk has had its one step down of the read speed.</summary>
        public bool SteppedDown;

        /// <summary>An attempt at the chunk was answered unreadable.</summary>
        public bool WasUnreadable;

        /// <summary>A read of the segment has differed from what is stored.</summary>
        public bool Differed;

        /// <summary>Unreadable answers since the chunk was last read, those cut short by a drop apart.</summary>
        public int Unread;

        // Slow failures.
        public bool OneMoreOnly;
        public bool HadSlow;
        public bool GivenUp;
        public bool[]? FirstPassSilent;

        // First pass, sector by sector.
        public bool BySector;
        public byte[] Audio = Array.Empty<byte>();
        public int Attempts;
        public readonly List<int> Silent = new();

        // Second pass.
        public int SegmentLength;
        public bool SegmentSilent;
        public List<byte[]>? Reads;
        public int ReReads;
        public List<byte[]>[]? SectorReads;
        public byte[]?[]? Recovered;
        public int Round;
        public int Sector;

        public void NextSegment()
        {
            Index += SegmentLength;
            SegmentLength = 0;
            Failures = 0;
            Unread = 0;
            Reads = null;
            ReReads = 0;
            Differed = false;
            SectorReads = null;
            Recovered = null;
            Round = 0;
            Sector = 0;
        }
    }
}
