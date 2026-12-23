using System.Collections.Immutable;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>The numbers Session gathers about the disc in the Now view and about this run.</summary>
public sealed partial class DiscSession
{
    private static readonly TimeSpan SpeedHistoryKept = TimeSpan.FromMinutes(5);

    // What a time-left estimate needs before it is worth giving.
    private static readonly TimeSpan EstimateAfter = TimeSpan.FromSeconds(15);
    private const double LeastRise = 0.02;
    private static readonly TimeSpan LongestEstimate = TimeSpan.FromHours(3);

    private readonly Dictionary<DiscIdentity, DiscTally> _tallies = new();
    private readonly HashSet<DiscIdentity> _readThisRun = new();

    /// <summary>Sizes of placed files already asked for, so that every view does not ask the save drive again.</summary>
    private readonly Dictionary<string, long> _fileSizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How often the rip figures are saved while a disc is processed.</summary>
    private static readonly TimeSpan FiguresSavedEvery = TimeSpan.FromSeconds(30);

    private static readonly RipFigures NoFigures = new(TimeSpan.Zero, TimeSpan.Zero, 0, 0, 0, 0);

    private DateTimeOffset? _appStarted;

    /// <summary>
    /// One whole second of the clock in the speed history: what was reported in it, or, with
    /// <see cref="Reports"/> zero, the entry standing for a second in which nothing was arriving.
    /// </summary>
    private sealed record SpeedSecond(DateTimeOffset Time, double Total, int Reports, bool Rereading)
    {
        public static DateTimeOffset Of(DateTimeOffset time) => time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));

        public SpeedSample Sample => new(Time, Reports == 0 ? 0 : Total / Reports, Rereading);
    }

    /// <summary>What this run of the app knows about the reading of one disc.</summary>
    private sealed class DiscTally
    {
        /// <summary>Time spent reading up to <see cref="RunningSince"/>, since reading last started.</summary>
        public TimeSpan Spent { get; set; }

        public DateTimeOffset? RunningSince { get; set; }

        /// <summary>When reading last started.</summary>
        public DateTimeOffset StartedAt { get; set; }

        /// <summary>The progress there was when reading last started; null until the reading has shown it.</summary>
        public double? Baseline { get; set; }

        public int ExtraReads { get; set; }

        public TimeSpan ReReading { get; set; }

        /// <summary>The time spent when two passes were last reported to differ, until a report ends it.</summary>
        public TimeSpan? DifferedAt { get; set; }

        public ImmutableList<SpeedSecond> Speeds { get; set; } = ImmutableList<SpeedSecond>.Empty;

        public double? Maximum { get; set; }

        /// <summary>The history as it stood at the last report, which does not age.</summary>
        public ImmutableList<SpeedSecond> LastRead { get; set; } = ImmutableList<SpeedSecond>.Empty;

        /// <summary>The maximum the drive last stated for the disc.</summary>
        public double? Stated { get; set; }

        /// <summary>The highest speed measured on the disc that the drive could have reached.</summary>
        public double Reached { get; set; }

        public double? DriveBest { get; set; }

        /// <summary>What has been counted for the rip figures and not yet saved.</summary>
        public RipFigures Unsaved { get; set; } = NoFigures;

        /// <summary>How much of <see cref="Spent"/> and the time running is already counted.</summary>
        public TimeSpan SpentCounted { get; set; }

        /// <summary>The second speeds are being reported in, counted once it is over.</summary>
        public SpeedSecond? OpenSecond { get; set; }

        /// <summary>
        /// Counts something that happened, both for this run and for the rip figures, so that what is
        /// shown while reading and what is saved cannot differ.
        /// </summary>
        public void Count(int extraReads = 0, TimeSpan reReading = default, int dropOuts = 0)
        {
            ExtraReads += extraReads;
            ReReading += reReading;
            Unsaved = Unsaved.Plus(new RipFigures(TimeSpan.Zero, reReading, extraReads, dropOuts, 0, 0));
        }

        public void CountOpenSecond()
        {
            if (OpenSecond is { } second)
            {
                Unsaved = Unsaved.Plus(new RipFigures(TimeSpan.Zero, TimeSpan.Zero, 0, 0, second.Sample.Speed, 1));
                OpenSecond = null;
            }
        }
    }

    private DiscTally TallyOf(DiscIdentity disc)
    {
        if (!_tallies.TryGetValue(disc, out var tally))
        {
            _tallies[disc] = tally = new DiscTally();
        }

        return tally;
    }

    private TimeSpan TimeSpent(DiscTally tally) =>
        tally.Spent + (tally.RunningSince is { } since ? _clock.Now - since : TimeSpan.Zero);

    /// <summary>Starts or stops the reading clock according to whether reading is progressing.</summary>
    // @spec SES-166
    private void UpdateReadingClock()
    {
        var reading = _reading is { Pause: null, Abandoned: false } run && _driveAttached && _mediaPresent ? run.Identity : (DiscIdentity?)null;
        foreach (var (disc, tally) in _tallies)
        {
            if (disc != reading && tally.RunningSince is not null)
            {
                tally.Spent = TimeSpent(tally);
                tally.RunningSince = null;
            }
        }

        if (reading is { } now)
        {
            TallyOf(now).RunningSince ??= _clock.Now;
        }
    }

    /// <summary>The time and progress a reading starts from.</summary>
    // @spec SES-166, SES-167
    private void RestartTally(DiscIdentity disc, ReadMode mode)
    {
        var tally = TallyOf(disc);
        CountTime(tally);
        tally.Spent = TimeSpan.Zero;
        tally.SpentCounted = TimeSpan.Zero;
        tally.RunningSince = null;
        tally.DifferedAt = null;
        tally.Baseline = null;
        tally.StartedAt = _clock.Now;

        // A disc resumed or read again only shows how far it had got once the reading reports it.
        if (!ReadingAgain(mode) && _records.Get(disc) is { } entry
            && entry.Parts.SelectMany(p => p.Items).All(i => i.State != ItemState.Reading)
            && Ring(entry) is not null)
        {
            tally.Baseline = Progress(Segments(entry));
        }
    }

    // @spec SES-167
    private void NoteBaseline(DiscIdentity disc)
    {
        if (_tallies.GetValueOrDefault(disc) is { Baseline: null } tally && _records.Get(disc) is { } entry)
        {
            tally.Baseline = Progress(Segments(entry));
        }
    }

    // @spec SES-169
    private void TallyActivity(DiscIdentity disc, Activity activity)
    {
        var tally = TallyOf(disc);
        tally.Count(extraReads: activity.ExtraReads ?? 0);
        if (activity.Kind == ActivityKind.PassesDiffer)
        {
            tally.DifferedAt ??= TimeSpent(tally);
        }
        else if (activity.Kind is ActivityKind.SpotSettled or ActivityKind.DisagreementRecorded or ActivityKind.RegionSkipped
            && tally.DifferedAt is { } from)
        {
            tally.Count(reReading: TimeSpent(tally) - from);
            tally.DifferedAt = null;
        }
    }

    // @spec SES-171
    // @spec SES-286
    private void TallySpeed(DiscIdentity disc, ReadSpeed speed)
    {
        var tally = TallyOf(disc);
        var second = SpeedSecond.Of(_clock.Now);
        var rereading = speed.Reason == SlowReadReason.RereadingDamagedSpot;
        if (tally.OpenSecond is { } open && open.Time != second)
        {
            tally.CountOpenSecond();
        }

        tally.OpenSecond = tally.OpenSecond is { } same
            ? same with { Total = same.Total + speed.Current, Reports = same.Reports + 1 }
            : new SpeedSecond(second, speed.Current, 1, rereading);

        var speeds = tally.Speeds;
        if (speeds.Count > 0 && speeds[^1] is var last && last.Time == second)
        {
            // A report takes the place of a zero entry, and joins the reports already in its second.
            speeds = speeds.SetItem(speeds.Count - 1, last.Reports == 0
                ? new SpeedSecond(second, speed.Current, 1, rereading)
                : new SpeedSecond(second, last.Total + speed.Current, last.Reports + 1, last.Rereading || rereading));
        }
        else
        {
            speeds = speeds.Add(new SpeedSecond(second, speed.Current, 1, rereading));
        }

        tally.Speeds = Recent(speeds);
        tally.LastRead = tally.Speeds;
        tally.DriveBest = speed.DriveBest ?? tally.DriveBest;
        // What a drive states for a disc can be less than it then reads it at. Nothing above its
        // best is off the disc, so a measurement over that is not believed.
        tally.Stated = speed.Maximum ?? tally.Stated;
        tally.Reached = Math.Max(tally.Reached, Math.Min(speed.Current, tally.DriveBest ?? speed.Current));
        tally.Maximum = tally.Stated is { } stated ? Math.Max(stated, tally.Reached) : null;
    }

    private ImmutableList<SpeedSecond> Recent(ImmutableList<SpeedSecond> samples)
    {
        var oldest = _clock.Now - SpeedHistoryKept;
        while (samples.Count > 0 && samples[0].Time < oldest)
        {
            samples = samples.RemoveAt(0);
        }

        return samples;
    }

    // @spec SES-171, SES-175
    private SpeedHistory Speeds(DiscIdentity disc)
    {
        var tally = TallyOf(disc);
        tally.Speeds = Recent(tally.Speeds);
        var seconds = _reading is { } run && run.Identity == disc ? tally.Speeds.AddRange(ZerosDue(run)) : tally.Speeds;
        return new SpeedHistory(seconds.Select(s => s.Sample).ToArray(), tally.Maximum, _clock.Now);
    }

    // @spec SES-166, SES-167, SES-168, SES-169, SES-170, SES-172, SES-179
    private DiscFigures Figures(DiscRecordEntry entry, DiscRing? ring)
    {
        var tally = TallyOf(entry.Identity);
        var spent = TimeSpent(tally);
        var items = entry.Parts.SelectMany(p => p.Items).ToList();
        var tracks = entry.Parts.Where(p => p.Kind == PartKind.AudioTracks)
            .SelectMany(p => p.Items.Select(i => (Item: i, Ref: new ItemRef(entry.Identity, p.Kind, i.TrackNumber, i.DiscPath))))
            .ToList();
        var folder = CurrentPath(entry.SaveFolder);
        var files = items.SelectMany(i => i.LibraryFiles).ToList();

        var (audioRead, audioTotal) = AudioBytes(entry);

        var stage = _reading is { Stage: not null } run && run.Identity == entry.Identity ? run : null;

        return new DiscFigures(
            spent,
            stage is null ? TimeLeft(entry, ring, tally, spent) : StageTimeLeft(stage),
            items.Sum(i => i.RecoveredRegions.Count),
            items.Sum(i => RegionsShown(i).Count),
            tally.ExtraReads,
            tally.ReReading,
            entry.OutputFormats,
            SizeOf(folder, files, LibraryTree.Mp3),
            SizeOf(folder, files, LibraryTree.Flac),
            tracks.Count(t => t.Item.State == ItemState.Placed),
            tracks.Count(t => t.Item.State == ItemState.Read && _encoding.Contains(t.Ref)),
            tracks.Count(t => t.Item.State == ItemState.Read && !_encoding.Contains(t.Ref)),
            Position(entry),
            items.Sum(i => i.HardToReadRegions.Count),
            SpotCounts.Of(items.SelectMany(item => SpotsOf(entry, item))),
            audioRead,
            audioTotal)
        {
            TimeLeftIsAtMost = stage?.Stage!.Stage == ReadStage.Rounds,
            AudioBytesReadAgain = ReadAgain(entry.Identity),
        };
    }

    /// <summary>
    /// How much of the disc's audio has come off the disc, and how much there is. A track counts in
    /// proportion while its first pass runs and in full after it.
    /// </summary>
    // @spec SES-210, SES-211
    private (long Read, long Total) AudioBytes(DiscRecordEntry entry)
    {
        long read = 0, total = 0;
        var tracks = entry.Description.TableOfContents.Value?.Tracks;
        foreach (var part in entry.Parts.Where(p => p.Kind == PartKind.AudioTracks))
        {
            foreach (var item in part.Items)
            {
                var bytes = (tracks?.FirstOrDefault(t => t.Number == item.TrackNumber)?.LengthSectors ?? 0) * 2352L;
                var reference = new ItemRef(entry.Identity, part.Kind, item.TrackNumber, item.DiscPath);
                var share = LiveProgress(reference, item) is { } live
                    ? live.Pass == ReadPass.First ? Math.Clamp(live.Percent / 100, 0, 1) : 1
                    : item.State is ItemState.Read or ItemState.Placed or ItemState.Failed ? 1 : 0;
                read += (long)(bytes * share);
                total += bytes;
            }
        }

        return (read, total);
    }

    // @spec SES-223
    private long? ReadAgain(DiscIdentity disc) =>
        _reading is { Stage.Stage: not ReadStage.FirstRead } run && run.Identity == disc ? run.ReadAgainBytes : null;

    // @spec SES-167
    private TimeSpan? TimeLeft(DiscRecordEntry entry, DiscRing? ring, DiscTally tally, TimeSpan spent)
    {
        if (_reading?.Identity != entry.Identity || ring is not { Percent: < 100 }
            || tally.Baseline is not { } baseline || _clock.Now - tally.StartedAt < EstimateAfter)
        {
            return null;
        }

        var progress = Progress(ring.Segments);
        var risen = progress - baseline;
        // The small addition keeps a rise of exactly the least from falling short of it.
        if (risen + 1e-9 < LeastRise)
        {
            return null;
        }

        var left = spent * ((1 - progress) / risen);
        return left <= LongestEstimate ? left : null;
    }

    // @spec SES-172
    private int? Position(DiscRecordEntry entry)
    {
        if (_reading is not { } run || run.Identity != entry.Identity || Waiting() is not null)
        {
            return null;
        }

        var stage = run.Stage?.Stage;
        var tracks = entry.Description.TableOfContents.Value?.Tracks;
        // The rounds report no progress, so the drive is at the spot being read again.
        if (stage == ReadStage.Rounds)
        {
            return run.Spot is { PositionSectors: { } within } && tracks?.FirstOrDefault(t => t.Number == run.Track) is { } reread
                ? reread.StartSector + within
                : null;
        }

        if (run.Progress is not { } progress || progress.Item.Part != PartKind.AudioTracks)
        {
            return null;
        }

        var item = entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items)
            .FirstOrDefault(i => i.TrackNumber == progress.Item.TrackNumber);
        var track = tracks?.FirstOrDefault(t => t.Number == progress.Item.TrackNumber);
        if (item is null || track is null)
        {
            return null;
        }

        // A second read is of a track already read, which the item no longer says is being read.
        var percent = stage == ReadStage.SecondRead ? progress.Percent : LiveProgress(progress.Item, item)?.Percent;
        return percent is { } done ? track.StartSector + (int)(track.LengthSectors * Math.Clamp(done / 100, 0, 1)) : null;
    }

    private long SizeOf(string folder, IReadOnlyList<LibraryFile> files, LibraryTree tree) =>
        files.Where(f => f.Tree == tree).Sum(f => FileSize(folder, f));

    /// <summary>Forgets the sizes of a disc's files, which may have been replaced.</summary>
    private void ForgetSizes(DiscIdentity disc)
    {
        if (_records.Get(disc) is { } entry)
        {
            var folder = CurrentPath(entry.SaveFolder);
            foreach (var file in entry.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles))
            {
                _fileSizes.Remove(Path.Combine(folder, file.RelativePath));
            }
        }
    }

    /// <summary>Counts for the rip figures the time spent that has not been counted yet.</summary>
    private void CountTime(DiscTally tally)
    {
        var spent = TimeSpent(tally);
        tally.Unsaved = tally.Unsaved with { TimeSpent = tally.Unsaved.TimeSpent + spent - tally.SpentCounted };
        tally.SpentCounted = spent;
    }

    /// <summary>What there is to add to a disc's rip figures, which is then no longer held here.</summary>
    /// <param name="ended">Whether processing has ended, so that no more will come in the second under way.</param>
    private RipFigures TakeUnsaved(DiscIdentity disc, bool ended)
    {
        var tally = TallyOf(disc);
        CountTime(tally);
        if (ended || tally.OpenSecond?.Time < SpeedSecond.Of(_clock.Now))
        {
            tally.CountOpenSecond();
        }

        var unsaved = tally.Unsaved;
        tally.Unsaved = NoFigures;
        return unsaved;
    }

    // @spec SES-186
    private async Task SaveRipFiguresAsync(DiscIdentity disc, bool ended, CancellationToken cancellationToken)
    {
        var more = TakeUnsaved(disc, ended);
        if (more == NoFigures)
        {
            return;
        }

        try
        {
            await _records.UpdateAsync(disc, e => e with { RipFigures = (e.RipFigures ?? NoFigures).Plus(more) }, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Held for the next saving.
            var tally = TallyOf(disc);
            tally.Unsaved = tally.Unsaved.Plus(more);
            _diagnostics.Log(LogLevel.Error, Component, disc, $"The rip figures could not be saved: {error.Message}");
            return;
        }

        Changed();
    }

    // @spec SES-186
    private async Task SaveRipFiguresWhileAsync(ReadingRun run, CancellationToken cancellationToken)
    {
        while (true)
        {
            await _clock.DelayAsync(FiguresSavedEvery, cancellationToken);
            if (!ReferenceEquals(_reading, run) || run.Abandoned)
            {
                return;
            }

            await SaveRipFiguresAsync(run.Identity, ended: false, _closing.Token);
        }
    }

    /// <summary>The size of a placed file, or nothing while the save folder does not give it.</summary>
    private long FileSize(string folder, LibraryFile file)
    {
        var path = Path.Combine(folder, file.RelativePath);
        if (_fileSizes.TryGetValue(path, out var known))
        {
            return known;
        }

        try
        {
            return _files.FileExists(path) ? _fileSizes[path] = _files.GetFileSize(path) : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    // @spec SES-173
    private RunTotals? RunTotalsNow() =>
        _appStarted is { } started ? new RunTotals(_readThisRun.Count, _clock.Now - started) : null;
}
