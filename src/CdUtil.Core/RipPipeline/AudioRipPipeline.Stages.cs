using System.Buffers.Binary;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// Reading a whole disc in stages: what is recorded and saved as each ends, repair between them,
/// stopping early, and flagging what an unfinished disc never settled.
/// </summary>
public sealed partial class AudioRipPipeline
{
    private const int WordsPerSector = SectorBytes / 2;

    private readonly IDiscRepair _discRepair;

    /// <summary>Held while working audio is written or copied, so the encoder never sees half a change.</summary>
    private readonly SemaphoreSlim _audioGate = new(1, 1);

    private readonly Dictionary<DiscIdentity, Reading> _readings = new();

    /// <summary>One reading of a whole disc under way.</summary>
    private sealed class Reading
    {
        public volatile bool EndRequested;
        public readonly TaskCompletionSource Ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // @spec RIP-254
    public string AttemptClip(DiscIdentity disc, int track, int attempt, RecoveredRegion place)
    {
        var path = AttemptFiles.ClipFor(_system, disc, track, attempt, place);
        return _fs.FileExists(path) ? path : "";
    }

    // @spec RIP-199, RIP-209
    public IReadOnlyList<string> AsReadFiles(DiscIdentity disc, int track, RebuiltInfo rebuilt)
        => rebuilt.Places.Select(p => AsReadClips.PathFor(_system, disc, track, p)).Select(path => _fs.FileExists(path) ? path : "").ToList();

    // @spec RIP-203
    public Task EndReadingEarlyAsync(DiscIdentity disc)
    {
        lock (_gate)
        {
            if (!_readings.TryGetValue(disc, out var reading)) return Task.CompletedTask;
            reading.EndRequested = true;
            return reading.Ended.Task;
        }
    }

    // @spec RIP-204
    public async Task FlagUnsettledAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (_record.Get(disc) is not { Stage: not null }) return;

        foreach (var item in AudioItems(disc).Where(i => i.State is ItemState.Read or ItemState.Placed or ItemState.Failed).ToList())
        {
            var track = item.TrackNumber!.Value;
            var checkpoint = LoadCheckpoint(disc, StatePath(disc, track));
            var regions = (checkpoint?.Regions ?? item.FlaggedRegions.ToList()).ToList();
            foreach (var spot in checkpoint?.Spots ?? new List<Spot>())
            {
                var reads = TrackPath(disc, track, $".spot{spot.Start}.reads");
                var count = _fs.FileExists(reads) ? (int)(_fs.GetFileSize(reads) / ((long)spot.Length * SectorBytes)) : 1;
                regions.Add(new FlaggedRegion(FlaggedRegionKind.Disagreement, spot.Start, spot.Length, SkippedForDrops: false, count));
            }

            await UpdateItemAsync(disc, track,
                i => i with { FlaggedRegions = regions, RegionsSoFar = null, StillChecking = false, Checked = i.Checked && regions.Count == 0 },
                cancellationToken);
            if (regions.Count > 0) _events.ItemFlagged(Ref(disc, track));
        }

        await _record.UpdateAsync(disc, e => e with { Stage = null, Round = 0 }, cancellationToken);
    }

    private TrackCheckpoint? LoadCheckpoint(DiscIdentity disc, string path)
    {
        if (!_fs.FileExists(path)) return null;
        try
        {
            using var stream = _fs.OpenRead(path);
            return System.Text.Json.JsonSerializer.Deserialize<TrackCheckpoint>(stream);
        }
        catch (System.Text.Json.JsonException error)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, "Checkpoint not readable: " + error.Message);
            return null;
        }
    }

    // ---- reading one track again ----

    /// <summary>One track on its own, through the same first read, second read and rounds.</summary>
    // @spec RIP-120, RIP-177
    private async Task<TrackReading> ReadOneAsync(
        DiscReader reader, Comparing? comparing, TocTrack track, string pcm, string state, bool verify, bool resume, TrackCheck check)
    {
        var job = new ReadJob { Track = track, Pcm = pcm, State = state, Verify = verify, Resume = resume };
        await reader.ReadStagesAsync(new[] { job }, new OneTrack(this, reader, comparing, check));
        var checkpoint = job.Checkpoint!;
        return new TrackReading(checkpoint.AnyRead, checkpoint.Regions.ToList());
    }

    private sealed class OneTrack : IStageHooks
    {
        private readonly AudioRipPipeline _pipeline;
        private readonly DiscReader _reader;
        private readonly Comparing? _comparing;
        private readonly TrackCheck _check;

        public OneTrack(AudioRipPipeline pipeline, DiscReader reader, Comparing? comparing, TrackCheck check)
        {
            _pipeline = pipeline;
            _reader = reader;
            _comparing = comparing;
            _check = check;
        }

        public bool EndRequested => false;

        public bool Proven(ReadJob job) => _check.Matched is not null;

        public Task StartingAsync(ReadJob job) => Task.CompletedTask;

        // @spec RIP-185, RIP-186
        public async Task FirstReadDoneAsync(ReadJob job)
        {
            if (_comparing is null || job.Checkpoint!.Regions.Any(r => r.Kind == FlaggedRegionKind.Unreadable)) return;
            var verdict = await _pipeline.CompareNowAsync(_reader, _comparing, job.Track, job.Pcm, readAgain: true);
            if (verdict is not { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve }) return;
            _check.Matched = verdict;
            _pipeline._events.ActivityReported(_comparing.Disc,
                new Activity(ActivityKind.MatchedOtherRips, job.Track.Number, Rips: verdict.Rips));
        }

        public IReadOnlyList<int[]> SecondRanges(ReadJob job)
            => Proven(job) ? Array.Empty<int[]>() : new[] { new[] { 0, job.Track.LengthSectors } };

        public Task StageEndedAsync(ReadStage stage, int round, IReadOnlyList<ReadJob> jobs) => Task.CompletedTask;

        public Task ChunkReadAsync(IReadOnlyList<ReadJob> jobs) => Task.CompletedTask;

        public void Progress(StagePosition position) { }
    }

    // ---- reading in stages ----

    /// <summary>
    /// The tracks of the disc the stages have work on: those still to be read, and those of a disc
    /// whose reading has not ended.
    /// </summary>
    // @spec RIP-015, RIP-205, RIP-206, RIP-207
    private async Task<List<ReadJob>> JobsAsync(
        DiscRecordEntry entry, IReadOnlyList<TocTrack> audio, Comparing? comparing, CancellationToken cancellationToken)
    {
        var disc = entry.Identity;
        var items = AudioItems(disc).ToDictionary(i => i.TrackNumber!.Value);
        // A checkpoint with no stage recorded is of a disc begun when each track was finished in turn.
        var trackByTrack = entry.Stage is null && audio.Any(t => _fs.FileExists(StatePath(disc, t.Number)));
        var jobs = new List<ReadJob>();

        foreach (var track in audio)
        {
            if (!items.TryGetValue(track.Number, out var item) || item.ReadingAgain is { Result: null }) continue;
            var pcm = PcmPath(disc, track.Number);
            var state = StatePath(disc, track.Number);
            var begun = item.State is ItemState.Reading;
            if (item.State == ItemState.Pending) DeleteIfExists(state);

            var unfinished = item.State is ItemState.Pending or ItemState.Reading
                || _fs.FileExists(state + Before)
                || (entry.Stage is not null && _fs.FileExists(state));
            if (!unfinished && !(trackByTrack && item.State is ItemState.Placed or ItemState.Read)) continue;

            var job = new ReadJob
            {
                Track = track,
                Pcm = pcm,
                State = state,
                Verify = entry.VerifyOn,
                Ahead = HeadPath(disc, track.Number),
                Resume = begun || !(item.State == ItemState.Pending),
            };

            if (!unfinished)
            {
                // Its audio is only wanted where something can still be done with it.
                if (comparing is null || !entry.RepairOn || !await RestoreAudioAsync(disc, track, item, pcm, cancellationToken))
                    continue;
                await SaveStateAsync(state, new TrackCheckpoint
                {
                    Pass = ReadPass.Second,
                    NextSector = track.LengthSectors,
                    SecondDone = true,
                    AnyRead = true,
                    Regions = item.FlaggedRegions.ToList(),
                }, cancellationToken);
            }

            jobs.Add(job);
        }

        return jobs;
    }

    /// <summary>A placed track's audio, decoded from its FLAC, which reproduces it exactly.</summary>
    // @spec RIP-206
    private async Task<bool> RestoreAudioAsync(
        DiscIdentity disc, TocTrack track, DiscItem item, string pcm, CancellationToken cancellationToken)
    {
        var length = (long)track.LengthSectors * SectorBytes;
        if (_fs.FileExists(pcm) && _fs.GetFileSize(pcm) == length) return true;
        var relative = item.LibraryFiles.FirstOrDefault(f => f.Tree == LibraryTree.Flac)?.RelativePath;
        var folder = _record.Get(disc)?.SaveFolder.Path;
        var flac = relative is null || folder is null ? null : folder.TrimEnd('\\') + "\\" + relative;
        if (flac is null || !_fs.FileExists(flac)) return false;

        try
        {
            lock (_folderGate) _fs.CreateFolder(_working.GetDiscFolder(disc));
            using (var input = _fs.OpenRead(flac))
            using (var output = _fs.OpenWrite(pcm, WriteMode.Create))
                await _flac.DecodeAsync(input, output, cancellationToken);
            if (_fs.GetFileSize(pcm) == length) return true;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Track {track.Number}: its FLAC could not be read back: {error.Message}");
        }

        DeleteIfExists(pcm);
        return false;
    }

    private async Task SaveStateAsync(string path, TrackCheckpoint checkpoint, CancellationToken cancellationToken)
    {
        var temporary = path + ".tmp";
        lock (_folderGate) _fs.CreateFolder(path[..path.LastIndexOf('\\')]);
        using (var stream = _fs.OpenWrite(temporary, WriteMode.Create))
        {
            var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(checkpoint);
            stream.Write(json, 0, json.Length);
            await _fs.FlushToDeviceAsync(stream, cancellationToken);
        }
        _fs.MoveFile(temporary, path, replace: true);
    }

    // @spec RIP-010, RIP-090, RIP-203
    private async Task ReadInStagesAsync(
        DiscReader reader, Comparing? comparing, DiscRecordEntry entry, IReadOnlyList<TocTrack> audio,
        CancellationToken cancellationToken)
    {
        var disc = entry.Identity;
        var jobs = await JobsAsync(entry, audio, comparing, cancellationToken);
        if (jobs.Count == 0)
        {
            await FinishReadingAsync(disc, jobs, cancellationToken);
            return;
        }

        var reading = new Reading();
        lock (_gate) _readings[disc] = reading;
        try
        {
            if (entry.Stage is null)
                await _record.UpdateAsync(disc, e => e with { Stage = ReadStage.FirstRead }, cancellationToken);
            var hooks = new DiscStages(this, reader, comparing, disc, audio, reading, cancellationToken);
            await reader.ReadStagesAsync(jobs, hooks);
            await FinishReadingAsync(disc, jobs, cancellationToken);
            // Nothing more is coming that a comparison could use.
            if (AudioItems(disc).Any(i => i.Verdict is null)) await CompareReadyAsync(comparing);
        }
        finally
        {
            lock (_gate) _readings.Remove(disc);
            reading.Ended.TrySetResult();
        }
    }

    /// <summary>Lets go of what was kept while the disc was being read.</summary>
    // @spec RIP-003, RIP-189
    private async Task FinishReadingAsync(DiscIdentity disc, IReadOnlyList<ReadJob> jobs, CancellationToken cancellationToken)
    {
        if (_record.Get(disc)?.Stage is null && jobs.Count == 0) return;
        await _record.UpdateAsync(disc, e => e with { Stage = null, Round = 0 }, cancellationToken);
        foreach (var item in AudioItems(disc).Where(i => i.StillChecking).ToList())
            await UpdateItemAsync(disc, item.TrackNumber!.Value, i => i with { StillChecking = false }, cancellationToken);

        foreach (var item in AudioItems(disc).ToList())
        {
            var track = item.TrackNumber!.Value;
            var state = StatePath(disc, track);
            if (item.State is ItemState.Reading or ItemState.Pending || item.ReadingAgain is not null) continue;
            if (item.State == ItemState.Unreadable) DeleteTrackFiles(disc, PcmPath(disc, track));
            DeleteIfExists(state);
            DeleteBefore(disc, track);
            if (item.FlaggedRegions.Count > 0 && jobs.Any(j => j.Track.Number == track)) _events.ItemFlagged(Ref(disc, track));
        }

        ReleaseAudio(disc);
        var folder = _working.GetDiscFolder(disc);
        DeleteFolderIfEmpty(folder);
    }

    /// <summary>The pipeline's side of reading a whole disc in stages.</summary>
    private sealed class DiscStages : IStageHooks
    {
        private readonly AudioRipPipeline _pipeline;
        private readonly DiscReader _reader;
        private readonly Comparing? _comparing;
        private readonly DiscIdentity _disc;
        private readonly IReadOnlyList<TocTrack> _audio;
        private readonly Reading _reading;
        private readonly CancellationToken _cancellation;
        private RepairStatus _repair = RepairStatus.NotNeeded;
        private RepairProgress? _trying;
        private StagePosition? _position;
        private bool _repairing;
        private bool _firstRead;

        public DiscStages(
            AudioRipPipeline pipeline, DiscReader reader, Comparing? comparing, DiscIdentity disc,
            IReadOnlyList<TocTrack> audio, Reading reading, CancellationToken cancellationToken)
        {
            _pipeline = pipeline;
            _reader = reader;
            _comparing = comparing;
            _disc = disc;
            _audio = audio;
            _reading = reading;
            if (comparing is not null) comparing.FirstRead = true;
            _cancellation = cancellationToken;
        }

        public bool EndRequested => _reading.EndRequested;

        private DiscRecordEntry Entry => _pipeline._record.Get(_disc)!;

        private DiscItem Item(ReadJob job) => _pipeline.AudioItems(_disc).First(i => i.TrackNumber == job.Track.Number);

        private bool RepairCanRun => Entry.RepairOn && _comparing is not null;

        // @spec RIP-186
        public bool Proven(ReadJob job)
            => job.Checkpoint is { Repaired: true }
                || Item(job).Verdict is { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve };

        public void Progress(StagePosition position)
        {
            _position = position;
            _pipeline._events.StageChanged(_disc, new StageProgress(
                position.Stage, position.Round, position.TracksRead, position.TracksTotal, position.TracksLeft,
                position.UnsettledSpots, _repair, position.ReadsDone, position.ReadsLeft, _repairing)
            {
                OnlyStallingSpots = position.OnlyStallingSpots,
                Trying = _repairing ? _trying : null,
                SecondReads = position.SecondReads,
            });
        }

        // @spec RIP-202
        public IReadOnlyList<int[]> SecondRanges(ReadJob job)
        {
            var length = job.Track.LengthSectors;
            var whole = new[] { new[] { 0, length } };
            if (!Proven(job)) return whole;
            if (!RepairCanRun) return Array.Empty<int[]>();

            var ranges = new List<int[]>();
            var total = _audio[^1].StartSector + _audio[^1].LengthSectors - _audio[0].StartSector;
            if (job.Track.Number == _audio[0].Number) ranges.Add(new[] { 0, Math.Min(10, length) });
            if (job.Track.Number == _audio[^1].Number)
            {
                var from = Math.Max(0, length - 10 - total % 10);
                if (ranges.Count > 0 && from <= ranges[^1][1]) ranges[^1][1] = length;
                else ranges.Add(new[] { from, length });
            }
            return ranges;
        }

        public async Task StartingAsync(ReadJob job)
        {
            // After cleaning, the save of the dirty read may still be under way. It would record the
            // track as saved in the middle of the new read, and the new audio would not be.
            // @spec RIP-252
            if (_pipeline._fs.FileExists(job.State + Before))
                await _pipeline.SettleJobsAsync(job.Pcm, _cancellation);
            if (Item(job) is not { State: ItemState.Reading, SecondRead: null })
                await _pipeline.UpdateItemAsync(
                    _disc, job.Track.Number, i => i with { State = ItemState.Reading, SecondRead = null }, _cancellation);
        }

        // @spec RIP-046, RIP-080, RIP-185, RIP-186, RIP-241
        public async Task FirstReadDoneAsync(ReadJob job)
        {
            var cp = job.Checkpoint!;
            _comparing?.SetNothingRead(job.Track.Number, !cp.AnyRead);
            var whole = !cp.Regions.Any(r => r.Kind == FlaggedRegionKind.Unreadable);
            if (_pipeline._fs.FileExists(job.State + Before))
            {
                // Which read of the track is kept depends on the verdict, and no comparison may be
                // looking at the audio when it is replaced.
                if (_comparing is not null) await _pipeline.FinishComparingAsync(_comparing, _cancellation);
                if (job.Verify && _comparing is not null && whole) await CompareAsync(job);
                await KeepBetterAsync(job);
                cp = job.Checkpoint!;
            }
            else if (_comparing is { Lookup: { IsCompletedSuccessfully: true, Result.Result.Outcome: RipLookupOutcome.Found } } && whole)
            {
                await _pipeline.KeepNextStartAsync(_reader, _comparing, job.Track);
                // A match can save the second read.
                if (job.Verify) _comparing.ToTell(job.Track.Number);
            }
            _firstRead = true;
            if (cp.AnyRead) await SaveTrackAsync(job);
            if (_comparing is not null) _pipeline.CompareBehind(_comparing);
        }

        /// <summary>After cleaning, keeps the earlier read of a track where the new one lost more of it.</summary>
        // @spec RIP-223
        private async Task KeepBetterAsync(ReadJob job)
        {
            var track = job.Track.Number;
            if (_pipeline.LoadCheckpoint(_disc, job.State + Before) is not { } before) return;
            if (!Proven(job) && LostSectors(job.Checkpoint!) > LostSectors(before))
            {
                _pipeline.CopyFile(job.Pcm + Before, job.Pcm);
                before.Changed = true;
                job.Checkpoint = before;
                await _reader.SaveAsync(job);
                _comparing?.SetNothingRead(track, !before.AnyRead);
                if (job.Verify && _comparing is not null) await CompareAsync(job);
            }
            else
            {
                // Its reads of the unsettled spots are of the dirty disc.
                foreach (var spot in before.Spots)
                    _pipeline.DeleteIfExists(_pipeline.TrackPath(_disc, track, $".spot{spot.Start}.reads"));
            }
            _pipeline.DeleteBefore(_disc, track);
        }

        private bool MayAsk => _pipeline.AsksToClean && Entry.Cleaning is not { Answered: true };

        // @spec RIP-219
        public async Task ChunkReadAsync(IReadOnlyList<ReadJob> jobs)
        {
            if (!MayAsk || Entry.Cleaning is not null) return;
            var checkpoints = jobs.Select(j => j.Checkpoint).OfType<TrackCheckpoint>().ToList();
            var lost = checkpoints.SelectMany(c => c.Regions).Where(Lost).ToList();
            var drops = checkpoints.Select(c => c.DropCounts.Values.Sum()).DefaultIfEmpty().Max();
            if (lost.Count < StrugglingPlaces && lost.Sum(r => r.LengthSectors) < StrugglingSectors && drops < StrugglingDrops)
                return;

            await _pipeline._record.UpdateAsync(
                _disc, e => e with { Cleaning = new CleaningAsk(false, Array.Empty<int>(), Array.Empty<int>()) }, _cancellation);
            _pipeline._events.CleaningOffered(_disc);
        }

        /// <summary>With every track saved, stops for a damaged disc to be cleaned.</summary>
        // @spec RIP-220, RIP-221
        private async Task AskToCleanAsync()
        {
            if (!_firstRead || !MayAsk) return;
            var (unreadable, differing) = _pipeline.Damage(_disc);
            if (unreadable.Count == 0 && differing.Count < 2) return;
            await _pipeline.SetAsideToCleanAsync(_disc, _cancellation);
            throw new ReadingStoppedException(PartReadEnd.SetAsideToClean);
        }

        private async Task CompareAsync(ReadJob job)
        {
            var verdict = await _pipeline.CompareNowAsync(_reader, _comparing!, job.Track, job.Pcm, readAgain: false);
            if (verdict is not { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve }) return;
            _pipeline._events.ActivityReported(_disc,
                new Activity(ActivityKind.MatchedOtherRips, job.Track.Number, Rips: verdict.Rips));
            await _pipeline.UpdateItemAsync(_disc, job.Track.Number, i => i with { Verdict = verdict }, _cancellation);
            _pipeline._events.RipCheckChanged(_disc);
        }

        /// <summary>Records a track as it now stands, and has its files made or made again.</summary>
        // @spec RIP-025, RIP-031, RIP-045, RIP-046, RIP-200, RIP-201
        private async Task SaveTrackAsync(ReadJob job)
        {
            var cp = job.Checkpoint!;
            var track = job.Track.Number;
            var item = Item(job);
            var proven = Proven(job);
            var more = cp.Spots.Count > 0
                || (!proven && !cp.SecondDone && (job.Verify || cp.Regions.Any(r => r.Kind == FlaggedRegionKind.Unreadable)));

            if (!cp.AnyRead)
            {
                if (more || !cp.SecondDone) return;
                await _pipeline.UpdateItemAsync(_disc, track,
                    i => i with
                    {
                        State = ItemState.Unreadable, Checked = false, FlaggedRegions = cp.Regions.ToArray(),
                        RegionsSoFar = null, StillChecking = false,
                    },
                    _cancellation);
                return;
            }

            var first = item.State is ItemState.Reading or ItemState.Pending or ItemState.Unreadable;
            var replace = !first && cp.Changed;
            var updated = item with
            {
                State = first ? ItemState.Read : item.State,
                Checked = proven || (job.Verify && cp.SecondDone && !more && cp.Regions.Count == 0),
                FlaggedRegions = cp.Regions.ToArray(),
                RegionsSoFar = null,
                StillChecking = more,
                SecondRead = DiscReader.SecondReadOf(job) ?? item.SecondRead,
            };
            if (updated.State != item.State || updated.Checked != item.Checked || updated.StillChecking != item.StillChecking
                || item.RegionsSoFar is not null || !updated.FlaggedRegions.SequenceEqual(item.FlaggedRegions)
                || !Same(updated.SecondRead, item.SecondRead))
            {
                // Its files may be placed meanwhile, so only a first save says what state it is in.
                await _pipeline.UpdateItemAsync(_disc, track,
                    i => i with
                    {
                        State = first ? updated.State : i.State, Checked = updated.Checked, FlaggedRegions = updated.FlaggedRegions,
                        RegionsSoFar = null, StillChecking = updated.StillChecking, SecondRead = updated.SecondRead,
                    },
                    _cancellation);
            }

            if (first)
            {
                _pipeline.Queue(new Job(_disc, track, job.Pcm) { Fresh = true }, replace: true);
            }
            else if (replace)
            {
                _pipeline.Replace(_disc, track, job.Pcm);
            }

            if (first || replace)
            {
                cp.Changed = false;
                await _reader.SaveAsync(job);
                await _pipeline.UpdateItemAsync(_disc, track, i => i with { RegionsSoFar = null }, _cancellation);
            }
        }

        private static bool Same(SecondReadSoFar? one, SecondReadSoFar? other)
            => one?.Sectors == other?.Sectors && (one?.Unsettled ?? []).SequenceEqual(other?.Unsettled ?? []);

        // @spec RIP-187, RIP-198, RIP-200, RIP-243, RIP-244
        public async Task StageEndedAsync(ReadStage stage, int round, IReadOnlyList<ReadJob> jobs)
        {
            if (Entry.Stage != stage || Entry.Round != round)
                await _pipeline._record.UpdateAsync(_disc, e => e with { Stage = stage, Round = round }, _cancellation);

            // Everything below is decided with the verdicts in.
            if (stage == ReadStage.FirstRead && _comparing is not null)
            {
                await _pipeline.FinishComparingAsync(_comparing, _cancellation);
                _comparing.EndFirstRead();
            }

            // A track whose audio has changed, or whose last spot has settled, is compared again.
            var again = false;
            foreach (var job in jobs)
            {
                var cp = job.Checkpoint!;
                if (!cp.Changed && !(cp.Settled && cp.Spots.Count == 0)) continue;
                cp.Settled = false;
                if (cp.Changed) _comparing?.AudioChanged(job.Track.Number);
                if (_comparing is null || Item(job).Verdict is null || Proven(job)) continue;
                _comparing.SetNothingRead(job.Track.Number, !cp.AnyRead);
                await _pipeline.UpdateItemAsync(_disc, job.Track.Number, i => i with { Verdict = null }, _cancellation);
                again = true;
            }
            if (again) await _pipeline.CompareReadyAsync(_comparing);

            if (stage == ReadStage.FirstRead) await AskToCleanAsync();

            // Before the second read only damage already known is worth a try.
            // @spec RIP-216
            if (stage != ReadStage.FirstRead || jobs.Any(j => !Proven(j)
                    && j.Checkpoint!.Regions.Any(r => r.Kind == FlaggedRegionKind.Unreadable || r.SkippedForDrops)))
                await TryRepairAsync(jobs);
            foreach (var job in jobs) await SaveTrackAsync(job);
        }

        private static bool ReadsAgreed(ReadJob job)
            => job is { Verify: true, Checkpoint: { SecondDone: true, Spots.Count: 0, Regions.Count: 0 } };

        // @spec RIP-198, RIP-199, RIP-217
        private async Task TryRepairAsync(IReadOnlyList<ReadJob> jobs)
        {
            if (!RepairCanRun || jobs.All(Proven)) return;
            if (jobs.All(j => Proven(j) || ReadsAgreed(j)))
            {
                // Nothing to mend, so what an earlier try said no longer stands.
                _repair = RepairStatus.NotNeeded;
                if (_position is { } settled) Progress(settled);
                return;
            }
            if (_comparing!.Lookup is not { IsCompletedSuccessfully: true, Result: { Result.Outcome: RipLookupOutcome.Found } lookup })
                return;

            _repairing = true;
            _trying = null;
            if (_position is { } at) Progress(at);
            try
            {
                // @spec RIP-253
                var onCard = _pipeline.RepairOnCard is { } allowed && await allowed(_cancellation);
                using var audio = new WorkingAudio(_pipeline, _comparing, -1, "", whole: true);
                var result = await _pipeline._discRepair.TryAsync(
                    lookup, audio, _pipeline._working.GetDiscFolder(_disc), Entry.RepairOn, onCard,
                    // @spec RIP-227
                    new Report(progress =>
                    {
                        _trying = progress;
                        if (_position is { } now) Progress(now);
                    }),
                    _cancellation);
                _repair = result.Outcome switch
                {
                    RepairOutcome.Repaired => RepairStatus.Rebuilt,
                    RepairOutcome.TooDamaged => RepairStatus.NotYetPossible,
                    RepairOutcome.AlreadyMatches => RepairStatus.NotNeeded,
                    _ => RepairStatus.NotAvailable,
                };
                if (result.Outcome is RepairOutcome.Repaired or RepairOutcome.TooDamaged)
                    await _pipeline.KeepAttemptsAsync(_disc, jobs.Select(j => (j.Track, j.Pcm)).ToList(), result, _cancellation);
                if (result.Outcome == RepairOutcome.Repaired) await ApplyAsync(jobs, result);
            }
            catch (IOException error)
            {
                // Some of the disc's audio is not to hand.
                _pipeline._diagnostics.Log(LogLevel.Warning, "RipPipeline", _disc, "Repair could not be tried: " + error.Message);
                _repair = RepairStatus.NotAvailable;
            }
            finally
            {
                _repairing = false;
                if (_position is { } after) Progress(after);
            }
        }

        /// <summary>Hands each report straight on, on the thread it was made on.</summary>
        private sealed class Report(Action<RepairProgress> to) : IProgress<RepairProgress>
        {
            void IProgress<RepairProgress>.Report(RepairProgress value) => to(value);
        }

        // @spec RIP-199, RIP-209
        private async Task ApplyAsync(IReadOnlyList<ReadJob> jobs, RepairResult result)
        {
            foreach (var job in jobs)
            {
                var cp = job.Checkpoint!;
                var rebuilt = await _pipeline.ApplyCorrectionsAsync(_disc, job.Track, job.Pcm, result, _cancellation);
                _reader.DropSpots(job);
                cp.Regions.Clear();
                cp.Repaired = true;
                cp.Settled = false;
                if (rebuilt is not null)
                {
                    cp.Changed = true;
                    cp.AnyRead = true;
                }
                await _reader.SaveAsync(job);

                var verdict = Item(job).Verdict is { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve } matched
                    ? matched
                    : new TrackVerdict(TrackVerdictKind.Matches, result.Rips);
                await _pipeline.UpdateItemAsync(_disc, job.Track.Number,
                    i => i with { Verdict = rebuilt is null ? verdict : new TrackVerdict(TrackVerdictKind.Matches, result.Rips), Rebuilt = rebuilt ?? i.Rebuilt, RegionsSoFar = null },
                    _cancellation);
            }
            _pipeline._events.RipCheckChanged(_disc);
        }
    }

    /// <summary>
    /// Writes a repair's words into one track's audio, keeping each changed place as it was read.
    /// Null when the repair changes nothing in the track.
    /// </summary>
    // @spec RIP-199
    private async Task<RebuiltInfo?> ApplyCorrectionsAsync(
        DiscIdentity disc, TocTrack track, string pcm, RepairResult result, CancellationToken cancellationToken)
    {
        var mine = result.Corrections
            .Where(c => c.Sector >= track.StartSector && c.Sector < track.StartSector + track.LengthSectors)
            .OrderBy(c => c.Sector).ThenBy(c => c.Byte)
            .ToList();
        if (mine.Count == 0) return null;

        var places = new List<RecoveredRegion>();
        foreach (var sector in mine.Select(c => c.Sector - track.StartSector).Distinct())
        {
            if (places.Count > 0 && places[^1].StartSector + places[^1].LengthSectors == sector)
                places[^1] = places[^1] with { LengthSectors = places[^1].LengthSectors + 1 };
            else places.Add(new RecoveredRegion(sector, 1));
        }

        lock (_folderGate) _fs.CreateFolder(AsReadClips.Folder(_system, disc));
        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using (var audio = _fs.OpenRead(pcm))
            {
                foreach (var place in places)
                {
                    var path = AsReadClips.PathFor(_system, disc, track.Number, place);
                    // A repair taken up again must not save its own work as what was read.
                    if (_fs.FileExists(path)) continue;
                    var from = Math.Max(0, place.StartSector - AsReadClips.ContextSectors);
                    var to = Math.Min(track.LengthSectors, place.StartSector + place.LengthSectors + AsReadClips.ContextSectors);
                    var clip = new byte[(to - from) * SectorBytes];
                    audio.Position = (long)from * SectorBytes;
                    audio.ReadExactly(clip);
                    AsReadClips.Write(_fs, path, clip);
                }
            }

            using var target = _fs.OpenWrite(pcm, WriteMode.OpenOrCreate);
            var word = new byte[2];
            foreach (var correction in mine)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(word, correction.Value);
                target.Position = (long)(correction.Sector - track.StartSector) * SectorBytes + correction.Byte;
                target.Write(word, 0, word.Length);
            }
            await _fs.FlushToDeviceAsync(target, cancellationToken);
        }
        finally
        {
            _audioGate.Release();
        }

        var share = 1 - mine.Count / ((double)track.LengthSectors * WordsPerSector);
        return new RebuiltInfo(result.Rips, mine.Count, places, share);
    }

    /// <summary>Has a track's files made again from audio that has changed since they were made.</summary>
    // @spec RIP-200
    private void Replace(DiscIdentity disc, int track, string pcm)
    {
        lock (_gate)
        {
            // Files already being made are followed by another set, never made beside it.
            if (_jobs.TryGetValue(pcm, out var standing) && !standing.Obsolete)
            {
                standing.Redo = true;
                return;
            }
        }
        lock (_gate) Progress(disc).Reported = false;
        Queue(new Job(disc, track, pcm) { Fresh = true, Update = true }, replace: true);
    }
}
