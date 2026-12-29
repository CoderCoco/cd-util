using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>One track the stages work on, with the working files it is read into.</summary>
internal sealed class ReadJob
{
    public required TocTrack Track { get; init; }
    public required string Pcm { get; init; }
    public required string State { get; init; }
    public required bool Verify { get; init; }

    /// <summary>What was read ahead of the track to compare the one before it.</summary>
    public string? Ahead { get; init; }

    /// <summary>Carry on from the checkpoint on disk, where there is one.</summary>
    public bool Resume { get; init; }

    /// <summary>The track is read again, and has files a skip is to keep.</summary>
    public bool Again { get; init; }

    public TrackCheckpoint? Checkpoint;

    public bool FirstDone => Checkpoint is { } c && (c.Pass == ReadPass.Second || c.NextSector >= Track.LengthSectors);
}

/// <summary>Where the stages stand.</summary>
internal sealed record StagePosition(
    ReadStage Stage, int Round, int TracksRead, int TracksTotal, int TracksLeft, int UnsettledSpots, int ReadsDone, int ReadsLeft)
{
    public bool OnlyStallingSpots { get; init; }

    public IReadOnlyDictionary<int, SecondReadSoFar>? SecondReads { get; init; }
}

/// <summary>What the pipeline decides and records as the stages go by.</summary>
internal interface IStageHooks
{
    /// <summary>A track is about to be read for the first time.</summary>
    Task StartingAsync(ReadJob job);

    Task FirstReadDoneAsync(ReadJob job);

    /// <summary>The parts of the track the second read covers, as start and end sectors.</summary>
    IReadOnlyList<int[]> SecondRanges(ReadJob job);

    bool Proven(ReadJob job);

    Task StageEndedAsync(ReadStage stage, int round, IReadOnlyList<ReadJob> jobs);

    /// <summary>A chunk of the first read has been read or given up.</summary>
    Task ChunkReadAsync(IReadOnlyList<ReadJob> jobs);

    /// <summary>The person has asked to stop here.</summary>
    bool EndRequested { get; }

    void Progress(StagePosition position);
}

internal sealed partial class DiscReader
{
    private const int Rounds = 8;

    private readonly SemaphoreSlim _audioGate;

    /// <summary>Sectors the drive has delivered, and what that stood at when each spot was last read.</summary>
    private long _delivered;

    /// <summary>Those of them delivered after the first read.</summary>
    // @spec RIP-214
    private long _readAgain;

    private readonly Dictionary<(string Pcm, int Start), long> _lastRead = new();

    /// <summary>Disc sectors not to be read while reading elsewhere: the unsettled spots.</summary>
    private readonly HashSet<int> _avoid = new();

    private TocTrack? _prefer;

    /// <summary>The spot being re-read in a round.</summary>
    private Spot? _spot;

    private ReadStage _stage;
    private int _round;
    private int _readsDone;

    /// <summary>
    /// Works the tracks in stages: each read once, then the unproven ones again, then the spots
    /// whose reads differ, one re-read each per round.
    /// </summary>
    // @spec RIP-010, RIP-011, RIP-020, RIP-030, RIP-203
    public async Task ReadStagesAsync(IReadOnlyList<ReadJob> jobs, IStageHooks hooks)
    {
        foreach (var job in jobs)
        {
            job.Checkpoint = job.Resume ? Load(job.State) : null;
            if (job.Checkpoint is { SecondDone: false } c && job.FirstDone && c.Pass == ReadPass.Second && c.SecondRanges is null)
                c.SecondRanges = new List<int[]> { new[] { 0, job.Track.LengthSectors } };
        }

        Begin(ReadStage.FirstRead);
        foreach (var job in jobs)
        {
            if (job.FirstDone) continue;
            await hooks.StartingAsync(job);
            await ResilientAsync(job, resume => FirstReadAsync(job, resume, jobs, hooks));
            await hooks.FirstReadDoneAsync(job);
        }
        await hooks.StageEndedAsync(ReadStage.FirstRead, 0, jobs);

        Begin(ReadStage.SecondRead);
        var ended = hooks.EndRequested;
        foreach (var job in jobs)
        {
            if (ended) break;
            if (job.Checkpoint!.SecondDone) continue;
            await ResilientAsync(job, resume => SecondReadAsync(job, resume, jobs, hooks));
            ended = hooks.EndRequested;
        }
        if (!ended) await hooks.StageEndedAsync(ReadStage.SecondRead, 0, jobs);

        Begin(ReadStage.Rounds);
        while (!ended && jobs.Any(j => j.Checkpoint!.Spots.Count > 0))
        {
            // Spots that hung the drive wait until no other spot is left.
            // @spec RIP-212
            var spots = Unsettled(jobs);
            if (spots.Any(s => !s.Spot.SetAside)) spots = spots.Where(s => !s.Spot.SetAside).ToList();
            _round = spots.Min(s => s.Spot.Tries) + 1;
            _readsDone = 0;
            foreach (var (job, spot) in spots)
            {
                if (hooks.EndRequested) break;
                if (spot.Tries >= _round || !job.Checkpoint!.Spots.Contains(spot)) continue;
                await ResilientAsync(job, _ => RoundReadAsync(job, spot, jobs));
                _readsDone++;
                Tell(jobs, hooks);
            }
            ended = hooks.EndRequested;
            if (!ended) await hooks.StageEndedAsync(ReadStage.Rounds, _round, jobs);
        }

        if (ended) await EndEarlyAsync(jobs);
        Begin(ReadStage.Finish);
        Tell(jobs, hooks);
        await hooks.StageEndedAsync(ReadStage.Finish, 0, jobs);
    }

    private void Begin(ReadStage stage)
    {
        _stage = stage;
        _round = 0;
        _readsDone = 0;
        _spot = null;
        _prefer = null;
        _avoid.Clear();
    }

    private static List<(ReadJob Job, Spot Spot)> Unsettled(IReadOnlyList<ReadJob> jobs)
        => jobs.SelectMany(j => j.Checkpoint!.Spots.Select(s => (Job: j, Spot: s)))
            .OrderBy(x => x.Job.Track.StartSector + x.Spot.Start)
            .ToList();

    // @spec RIP-110, RIP-215
    private void Tell(IReadOnlyList<ReadJob> jobs, IStageHooks hooks)
    {
        static int Chunks(int sectors) => (sectors + ChunkSectors - 1) / ChunkSectors;

        var spots = jobs.Sum(j => j.Checkpoint?.Spots.Count ?? 0);
        var left = _stage switch
        {
            ReadStage.FirstRead => jobs.Sum(j => j.FirstDone ? 0 : Chunks(j.Track.LengthSectors - (j.Checkpoint?.NextSector ?? 0))),
            ReadStage.SecondRead => jobs.Sum(j => j.Checkpoint is { SecondDone: true } || hooks.Proven(j) ? 0
                : Chunks(j.Track.LengthSectors - (j.Checkpoint is { Pass: ReadPass.Second } c ? c.NextSector : 0))),
            ReadStage.Rounds => jobs.Sum(j => j.Checkpoint?.Spots.Sum(s => Math.Max(0, Rounds - s.Tries)) ?? 0),
            _ => 0,
        };
        var tracksLeft = _stage == ReadStage.SecondRead
            ? jobs.Count(j => j.Checkpoint is not { SecondDone: true } && !hooks.Proven(j))
            : jobs.Count(j => !j.FirstDone);
        hooks.Progress(new StagePosition(
            // A spot owed one last try would otherwise make a ninth round.
            _stage, Math.Min(_round, Rounds), jobs.Count(j => j.FirstDone), jobs.Count, tracksLeft, spots, _readsDone, left)
        {
            OnlyStallingSpots = _stage == ReadStage.Rounds && spots > 0
                && jobs.All(j => j.Checkpoint?.Spots.All(s => s.SetAside) ?? true),
            SecondReads = jobs.Select(j => (j.Track.Number, SoFar: SecondReadOf(j)))
                .Where(x => x.SoFar is not null)
                .ToDictionary(x => x.Number, x => x.SoFar!),
        });
    }

    /// <summary>How far the track's second read has got; null where none has begun.</summary>
    // @spec RIP-249
    internal static SecondReadSoFar? SecondReadOf(ReadJob job)
        => job is { Verify: true, Checkpoint: { SecondRanges.Count: > 0 } cp }
            ? new SecondReadSoFar(
                cp.SecondDone ? job.Track.LengthSectors : cp.Pass == ReadPass.Second ? cp.NextSector : 0,
                cp.Spots.Select(s => new UnsettledRange(s.Start, s.Length)).OrderBy(r => r.StartSector).ToArray())
            : null;

    /// <summary>Runs a step, waiting out a full local disk and carrying on from the last checkpoint.</summary>
    // @spec RIP-095
    private async Task ResilientAsync(ReadJob job, Func<bool, Task> step)
    {
        var resume = false;
        while (true)
        {
            try
            {
                await step(resume);
                return;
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
                if (Load(job.State) is { } saved) job.Checkpoint = saved;
            }
        }
    }

    /// <summary>Makes a track the one being read, where it was left.</summary>
    private void Use(ReadJob job)
    {
        var next = job.Checkpoint!;
        // Drop tallies and skip doubling belong to the disc and carry over between tracks.
        if (!ReferenceEquals(next, _checkpoint) && _track is not null)
        {
            next.DropCounts = _checkpoint.DropCounts;
            next.LastSkip = _checkpoint.LastSkip;
            next.CleanSectors = _checkpoint.CleanSectors;
        }
        _track = job.Track;
        _pcm = job.Pcm;
        _state = job.State;
        _verify = job.Verify;
        _again = job.Again;
        _checkpoint = next;
        _work = null;
        _holding = false;
        ForgetAsksForOtherTracks();
    }

    // @spec RIP-064, RIP-065, RIP-066, RIP-067, RIP-072, RIP-152
    private async Task FirstReadAsync(ReadJob job, bool resumeAfterPause, IReadOnlyList<ReadJob> jobs, IStageHooks hooks)
    {
        _ahead = job.Ahead;
        _track = job.Track;
        _pcm = job.Pcm;
        _state = job.State;
        _verify = job.Verify;
        _again = job.Again;
        ForgetAsksForOtherTracks();
        await StartTrackAsync(job.Resume || resumeAfterPause);
        job.Checkpoint = _checkpoint;

        while (_checkpoint.NextSector < _track.LengthSectors)
            await ChunkAsync(FirstPassChunkAsync, jobs, hooks);
        await SaveCheckpointAsync();
    }

    /// <summary>One chunk of a pass, with what follows from a drop or a change to the record.</summary>
    private async Task ChunkAsync(Func<Task> read, IReadOnlyList<ReadJob> jobs, IStageHooks hooks)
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
            _passable = true;
            await read();
        }
        catch (PassAskedException)
        {
            _passable = false;
            await PassAsync(_checkpoint.NextSector);
            Tell(jobs, hooks);
            return;
        }
        catch (DriveDropException drop)
        {
            _passable = false;
            await HandleDropAsync(drop.Kind);
            if (_stage == ReadStage.FirstRead) await hooks.ChunkReadAsync(jobs);
            return;
        }

        _passable = false;
        _readsDone++;
        ReportProgress();
        Tell(jobs, hooks);
        if (_stage == ReadStage.FirstRead) await hooks.ChunkReadAsync(jobs);
        // @spec RIP-061
        var newHard = hard != _checkpoint.HardRegions.Count;
        if (newHard || !regions.SequenceEqual(_checkpoint.Regions)) await SaveCheckpointAsync();
        if (newHard) await RecordHardToReadAsync();
    }

    // @spec RIP-026, RIP-030, RIP-179, RIP-186, RIP-202
    private async Task SecondReadAsync(ReadJob job, bool resumeAfterPause, IReadOnlyList<ReadJob> jobs, IStageHooks hooks)
    {
        Use(job);
        var cp = _checkpoint;
        if (!job.Verify)
        {
            await RetrySilentAsync(hooks);
            cp.SecondDone = !hooks.EndRequested;
            await SaveCheckpointAsync();
            return;
        }

        if (cp.SecondRanges is null) cp.SecondRanges = hooks.SecondRanges(job).ToList();
        if (cp.SecondRanges.Count == 0)
        {
            cp.SecondDone = true;
            await SaveCheckpointAsync();
            return;
        }

        if (cp.Pass != ReadPass.Second)
        {
            cp.Pass = ReadPass.Second;
            cp.NextSector = cp.SecondRanges[0][0];
            // The last chunk of one pass and the first of the next are not consecutive.
            cp.SlowGivenUp = 0;
            _passStarting = true;
        }
        else
        {
            cp.ForgetFromNextSector();
            _passStarting = cp.NextSector == 0;
        }
        _cleanSinceChange = 0;
        _levelAccepted = false;
        _announcePass = true;
        await SaveCheckpointAsync();

        foreach (var range in cp.SecondRanges)
        {
            if (cp.NextSector < range[0]) cp.NextSector = range[0];
            while (cp.NextSector < range[1])
            {
                if (hooks.EndRequested) return;
                // What was jumped over is not asked for.
                // @spec RIP-290
                if (cp.Passed.FirstOrDefault(p => cp.NextSector >= p[0] && cp.NextSector < p[1]) is { } passed)
                {
                    cp.NextSector = passed[1];
                    continue;
                }
                var end = cp.Passed.Where(p => p[0] > cp.NextSector).Select(p => p[0]).Append(range[1]).Min();
                await ChunkAsync(() => SecondPassChunkAsync(end), jobs, hooks);
            }
            if (cp.Skipped) break;
        }
        cp.SecondDone = true;
        await SaveCheckpointAsync();
    }

    /// <summary>With Verify off, reads again only what the first read could not.</summary>
    // @spec RIP-030, RIP-040, RIP-041, RIP-042, RIP-134, RIP-183
    private async Task RetrySilentAsync(IStageHooks hooks)
    {
        var silent = _checkpoint.Regions.Where(r => r.Kind == FlaggedRegionKind.Unreadable && !r.SkippedForDrops).ToList();
        // What a slow failure left out had its one further attempt: it is not asked for again.
        var sectors = silent.SelectMany(r => Enumerable.Range(r.StartSector, r.LengthSectors))
            .Where(s => !_checkpoint.Slow.Any(range => s >= range[0] && s < range[1]))
            .OrderBy(s => s)
            .ToList();
        for (var next = 0; next < sectors.Count;)
        {
            var sector = sectors[next];
            var count = 1;
            while (count < ChunkSectors && next + count < sectors.Count && sectors[next + count] == sector + count) count++;
            next += count;
            while (true)
            {
                if (hooks.EndRequested) return;
                await GateAsync();
                try
                {
                    _passable = true;
                    await RetrySilentChunkAsync(sector, count);
                    _passable = false;
                    break;
                }
                catch (PassAskedException)
                {
                    _passable = false;
                    var from = await PassAsync(sector);
                    while (next < sectors.Count && sectors[next] < from) next++;
                    break;
                }
                catch (DriveDropException drop)
                {
                    _passable = false;
                    await HandleDropAsync(drop.Kind);
                }
            }
        }
    }

    private async Task RetrySilentChunkAsync(int position, int count)
    {
        var start = _track.StartSector + position;
        var work = Work(position);
        await HoldAtFourAsync();
        while (true)
        {
            var (data, slow) = await ReadTimedAsync(start, count);
            if (data is not null)
            {
                WriteAudio(position, data);
                for (var i = 0; i < count; i++) _checkpoint.RemoveSilence(position + i);
                _checkpoint.Changed = true;
                Cleanly(count);
                ReportReadAfterFailures(work, position);
                _checkpoint.AddHardRegion(position, count);
                await RecordHardToReadAsync();
                break;
            }

            var lastAttempt = work.OneMoreOnly;
            if (slow) NoteSlowFailure(work);
            if (!lastAttempt && (slow || work.Failures < Retries)) ReportRetrying(work, position);
            await ReadElsewhereAsync(start, count);
            work.Unread++;
            if (lastAttempt) break;
            if (slow || ++work.Failures <= Retries) continue;

            // Sector by sector, so that only what really cannot be read stays silent.
            ReportSpot(ActivityKind.ReadingBySector, position);
            var silent = new HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                byte[]? sector = null;
                for (var attempt = 0; attempt < SectorAttempts && sector is null; attempt++)
                {
                    var (read, slowSector) = await ReadTimedAsync(start + i, 1);
                    sector = read;
                    if (read is not null) continue;
                    await ReadElsewhereAsync(start, count);
                    if (!slowSector) continue;
                    for (var rest = i; rest < count; rest++) silent.Add(rest);
                    i = count;
                    break;
                }
                if (i >= count) break;
                if (sector is null)
                {
                    silent.Add(i);
                    continue;
                }
                WriteAudio(position + i, sector);
                _checkpoint.RemoveSilence(position + i);
                _checkpoint.Changed = true;
                Cleanly(1);
            }
            if (silent.Count > 0 && silent.Count < count)
            {
                AddHardRuns(silent, position, count);
                await RecordHardToReadAsync();
            }
            break;
        }

        _work = null;
        await SettleSpeedAsync(work, count);
        await SaveCheckpointAsync();
    }

    // ---- the rounds ----

    private string ReadsPath(int start) => $"{_pcm[..^".pcm".Length]}.spot{start}.reads";

    private void WriteReads(Spot spot, params byte[][] reads)
    {
        using var stream = _fs.OpenWrite(ReadsPath(spot.Start), WriteMode.Create);
        foreach (var read in reads) stream.Write(read, 0, read.Length);
    }

    private void AppendRead(Spot spot, byte[] read)
    {
        using var stream = _fs.OpenWrite(ReadsPath(spot.Start), WriteMode.OpenOrCreate);
        stream.Position = stream.Length - stream.Length % read.Length;
        stream.Write(read, 0, read.Length);
    }

    /// <summary>The reads made of a spot, oldest first; the stored copy where they have been lost.</summary>
    private List<byte[]> Reads(Spot spot)
    {
        var size = spot.Length * SectorBytes;
        var reads = new List<byte[]>();
        var path = ReadsPath(spot.Start);
        if (_fs.FileExists(path))
        {
            using var stream = _fs.OpenRead(path);
            for (var i = 0; i < stream.Length / size; i++)
            {
                var read = new byte[size];
                stream.ReadExactly(read);
                reads.Add(read);
            }
        }
        if (reads.Count == 0) reads.Add(ReadStored(spot.Start, spot.Length));
        return reads;
    }

    // @spec RIP-211
    private void SetAside(Spot spot)
    {
        if (spot.SetAside) return;
        spot.SetAside = true;
        _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
            $"Track {_track.Number}: set the spot at sector {spot.Start} aside until the others are done");
    }

    private void DropSpot(Spot spot)
    {
        _checkpoint.Spots.Remove(spot);
        _checkpoint.Settled = true;
        var path = ReadsPath(spot.Start);
        if (_fs.FileExists(path)) _fs.DeleteFile(path);
    }

    /// <summary>One re-read of one spot.</summary>
    // @spec RIP-021, RIP-022, RIP-023, RIP-126, RIP-128, RIP-154, RIP-155, RIP-164, RIP-166, RIP-172, RIP-173
    private async Task RoundReadAsync(ReadJob job, Spot spot, IReadOnlyList<ReadJob> jobs)
    {
        Use(job);
        _spot = spot;
        _prefer = job.Track;
        _avoid.Clear();
        foreach (var (other, s) in Unsettled(jobs))
            for (var i = 0; i < s.ChunkLength; i++) _avoid.Add(other.Track.StartSector + s.ChunkStart + i);
        try
        {
            GiveUpStalled();
            while (job.Checkpoint!.Spots.Contains(spot))
            {
                await GateAsync();
                try
                {
                    _passable = true;
                    await ReReadAsync(spot);
                    _passable = false;
                    break;
                }
                catch (PassAskedException)
                {
                    _passable = false;
                    await PassAsync(spot.Start);
                }
                catch (DriveDropException drop)
                {
                    _passable = false;
                    await HandleDropAsync(drop.Kind);
                    // Its own read did this, so the next spot is read instead.
                    if (spot.SetAside) break;
                }
            }
            Use(job);
            GiveUpStalled();
            await SaveCheckpointAsync();
        }
        finally
        {
            _spot = null;
            _prefer = null;
            _avoid.Clear();
            _work = null;
        }
    }

    private async Task ReReadAsync(Spot spot)
    {
        var start = _track.StartSector + spot.Start;
        var chunkStart = _track.StartSector + spot.ChunkStart;
        var work = Work(spot.ChunkStart);
        work.Unread = spot.Unread;
        work.OneMoreOnly = spot.OneMore;
        work.RetryReported = spot.RetryReported;

        var reRead = spot.Tries + 1;
        Report(new Activity(
            ActivityKind.ReReadStarting, _track.Number, spot.ChunkStart, Attempt: reRead, AttemptLimit: Math.Max(Retries, reRead)));
        // At least 2 MB comes off the disc between two reads of one chunk, so the drive's cache cannot answer.
        var key = (_pcm, spot.Start);
        // A spot kept from an earlier run was last read before anything delivered in this one.
        if (_delivered - _lastRead.GetValueOrDefault(key) < ElsewhereSectors)
            await ReadElsewhereAsync(chunkStart, spot.ChunkLength);
        // A chunk held to three reads whose reads all match so far is not damaged.
        if (spot.Differed || spot.Unread > 0) await HoldAtFourAsync();

        var (lead, tail) = RunUp(spot);
        byte[]? data;
        bool slow;
        try
        {
            var ranUp = await ReadAroundAsync(spot, spot.Start - lead, lead);
            (data, slow) = await ReadTimedAsync(start, spot.Length);
            if (data is null) spot.NoRunUp = true;
            else if (ranUp && !slow) await ReadAroundAsync(spot, spot.Start + spot.Length, tail);
        }
        catch (DriveDropException drop)
        {
            // The drive stopped answering, as against being pulled out or opened.
            if (drop.Kind == DriveFailureKind.Unresponsive) NoteStall(spot);
            spot.NoRunUp = true;
            SetAside(spot); // saved by the checkpoint the drop writes
            throw;
        }
        if (slow)
        {
            NoteStall(spot);
            SetAside(spot);
        }
        _rereading = true;
        spot.Tries++;
        _lastRead[key] = _delivered;

        if (data is null)
        {
            var lastAttempt = work.OneMoreOnly;
            if (slow) NoteSlowFailure(work);
            if (!lastAttempt && !spot.RetryReported && (slow || spot.Tries < Retries)) ReportRetrying(work, spot.ChunkStart);
            await ReadElsewhereAsync(chunkStart, spot.ChunkLength);
            if (lastAttempt)
            {
                GiveUp(work, spot.Start, spot.Length);
                Flag(FlaggedRegionKind.Unchecked, spot.Start, spot.Length, skipped: false, stalled: true);
                DropSpot(spot);
            }
            else
            {
                spot.Unread++;
                spot.OneMore = work.OneMoreOnly;
                spot.RetryReported = work.RetryReported;
                if (!spot.OneMore && spot.Tries >= Retries) Vote(spot);
            }
            await SettleSpeedAsync(work, spot.Length);
            return;
        }

        spot.OneMore = false;
        spot.Unread = 0;
        Cleanly(spot.Length);
        ReportReadAfterFailures(work, spot.ChunkStart);
        var reads = Reads(spot);
        // Until some read differs, every one of them is the stored copy.
        if (!spot.Differed && !data.AsSpan().SequenceEqual(reads[0])) await NoteDifferenceAsync(work, spot);

        if (reads.Count(r => r.AsSpan().SequenceEqual(data)) >= spot.Needed - 1)
        {
            if (!data.AsSpan().SequenceEqual(ReadStored(spot.Start, spot.Length)))
            {
                WriteAudio(spot.Start, data);
                _checkpoint.Changed = true;
            }
            _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc,
                $"Track {_track.Number}: sector {spot.Start} settled after {spot.Tries} re-reads");
            if (spot.Differed)
            {
                await RecordRecoveredAsync(spot.ChunkStart, spot.ChunkLength);
                ReportSpot(ActivityKind.SpotSettled, spot.ChunkStart, spot.Tries);
            }
            DropSpot(spot);
        }
        else
        {
            AppendRead(spot, data);
            if (spot.Tries >= Retries) Vote(spot);
        }
        await SettleSpeedAsync(work, spot.Length);
    }

    /// <summary>
    /// How many sectors to read before and after this re-read of a spot, so that each re-read comes
    /// at it differently. Nothing for a spot that has given real trouble, and neither reaches into
    /// audio that has.
    /// </summary>
    // @spec RIP-246, RIP-247, RIP-248
    private (int Lead, int Tail) RunUp(Spot spot)
    {
        if (!spot.Differed || spot.SetAside || spot.NoRunUp || spot.OneMore || spot.Unread > 0) return default;
        for (var s = spot.Start; s < spot.Start + spot.Length; s++)
            if (Troubled(spot, s)) return default;

        var lead = 0;
        var wanted = RunUpLeads[spot.Tries % RunUpLeads.Length];
        while (lead < wanted && spot.Start - lead - 1 >= 0 && !Troubled(spot, spot.Start - lead - 1)) lead++;
        var tail = 0;
        var end = spot.Start + spot.Length;
        wanted = RunUpTails[spot.Tries % RunUpTails.Length];
        while (tail < wanted && end + tail < _track.LengthSectors && !Troubled(spot, end + tail)) tail++;
        return (lead, tail);
    }

    /// <summary>Whether a sector of the track is one the drive has had, or may have had, real difficulty with.</summary>
    private bool Troubled(Spot spot, int sector)
        => _checkpoint.Slow.Any(r => sector >= r[0] && sector < r[1])
            || _checkpoint.Regions.Any(r => (r.Kind == FlaggedRegionKind.Unreadable || r.SkippedForDrops)
                && sector >= r.StartSector && sector < r.StartSector + r.LengthSectors)
            || _checkpoint.OverlapsHardRegion(sector, 1)
            || _checkpoint.DropCounts.ContainsKey((_track.StartSector + sector) / StretchSectors)
            || _checkpoint.Spots.Any(s => s != spot && (s.SetAside || s.NoRunUp || s.Unread > 0)
                && sector >= s.ChunkStart && sector < s.ChunkStart + s.ChunkLength);

    /// <summary>
    /// Reads audio around a spot, only to bring the drive to it; nothing is kept. False when a read
    /// failed, after which the spot is read alone.
    /// </summary>
    private async Task<bool> ReadAroundAsync(Spot spot, int first, int count)
    {
        for (var done = 0; done < count; done += ChunkSectors)
        {
            var (data, slow) = await ReadTimedAsync(_track.StartSector + first + done, Math.Min(ChunkSectors, count - done));
            if (data is not null) continue;
            spot.NoRunUp = true;
            if (slow)
            {
                NoteStall(spot);
                SetAside(spot);
            }
            return false;
        }
        return true;
    }

    /// <summary>Builds a spot that never settled by vote over the reads that returned audio, and flags it.</summary>
    // @spec RIP-023, RIP-155, RIP-163, RIP-164
    private void Vote(Spot spot, bool stalled = false)
    {
        var reads = Reads(spot);
        var audio = SampleVote.Combine(reads);
        if (!audio.AsSpan().SequenceEqual(ReadStored(spot.Start, spot.Length)))
        {
            WriteAudio(spot.Start, audio);
            _checkpoint.Changed = true;
        }
        _checkpoint.AddVotedRegion(spot.Start, spot.Length, reads.Count, stalled || spot.Stalls > 0);
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: disagreement region at sector {spot.Start}, {spot.Length} sectors, voted over {reads.Count} reads");
        Report(new Activity(ActivityKind.DisagreementRecorded, _track.Number, spot.ChunkStart, VotedReads: reads.Count));
        DropSpot(spot);
    }

    private void NoteStall(Spot spot)
    {
        spot.Stalls++;
        if (!spot.Deep) _checkpoint.StallSectors.Add(spot.Start);
    }

    /// <summary>
    /// Gives up the spots of the track that have stalled the drive as often as one may, and every
    /// spot of a damaged patch: where several stalls lie close together, what is left near them is
    /// not asked for again. A spot asked for by hand is held only to a far higher count of its own.
    /// </summary>
    // @spec RIP-266, RIP-267, RIP-268, RIP-271
    private void GiveUpStalled()
    {
        var stalls = _checkpoint.StallSectors.Order().ToList();
        var patches = new List<(int Start, int End)>();
        for (var i = 0; i + PatchStalls <= stalls.Count; i++)
        {
            var last = stalls[i + PatchStalls - 1];
            if (last - stalls[i] <= PatchReach) patches.Add((stalls[i] - PatchMargin, last + ChunkSectors + PatchMargin));
        }

        foreach (var spot in _checkpoint.Spots.ToList())
        {
            var inPatch = !spot.Deep && patches.Any(p => spot.Start < p.End && p.Start < spot.Start + spot.Length);
            if (!inPatch && spot.Stalls < (spot.Deep ? DeepSpotStalls : SpotStalls)) continue;

            _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
                $"Track {_track.Number}: gave up the spot at sector {spot.Start}, "
                + (inPatch ? "in a patch that stalls the drive" : $"which stalled the drive {spot.Stalls} times"));
            GiveUpSpot(spot);
        }
    }

    /// <summary>Re-reads a spot no more. Fewer reads than three are no vote: what is stored is kept.</summary>
    private void GiveUpSpot(Spot spot)
    {
        if (Reads(spot).Count >= 3) Vote(spot, stalled: true);
        else
        {
            Flag(FlaggedRegionKind.Unchecked, spot.Start, spot.Length, skipped: false, stalled: true);
            DropSpot(spot);
        }
    }

    /// <summary>A spot passed over for repeated drops keeps what is stored.</summary>
    private void SkipSpot(Spot spot, int sectors)
    {
        Flag(FlaggedRegionKind.Unchecked, spot.Start, spot.Length, skipped: true, stalled: true);
        _checkpoint.LastSkip = sectors;
        _holding = false;
        DropSpot(spot);
        _diagnostics.Log(LogLevel.Warning, "RipPipeline", Disc,
            $"Track {_track.Number}: skipped the spot at sector {spot.Start} after repeated drops");
    }

    /// <summary>No further reads: every spot takes the vote of what has been read of it.</summary>
    // @spec RIP-203
    private async Task EndEarlyAsync(IReadOnlyList<ReadJob> jobs)
    {
        foreach (var job in jobs.Where(j => j.Checkpoint!.Spots.Count > 0))
        {
            Use(job);
            foreach (var spot in job.Checkpoint!.Spots.ToList()) Vote(spot);
            await SaveCheckpointAsync();
        }
    }

    /// <summary>Forgets the reads of a track's spots, for a repair that has made them needless.</summary>
    public void DropSpots(ReadJob job)
    {
        foreach (var spot in job.Checkpoint!.Spots)
        {
            var path = $"{job.Pcm[..^".pcm".Length]}.spot{spot.Start}.reads";
            if (_fs.FileExists(path)) _fs.DeleteFile(path);
        }
        job.Checkpoint.Spots.Clear();
    }

    /// <summary>Writes a track's checkpoint after the pipeline has changed it.</summary>
    public async Task SaveAsync(ReadJob job)
    {
        Use(job);
        await SaveCheckpointAsync();
    }
}
