using System.Collections.Immutable;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>The numbers Session gathers about the disc in the Now view and about this run.</summary>
public sealed partial class DiscSession
{
    private static readonly TimeSpan SpeedHistoryKept = TimeSpan.FromMinutes(5);

    private readonly Dictionary<DiscIdentity, DiscTally> _tallies = new();
    private readonly HashSet<DiscIdentity> _readThisRun = new();

    /// <summary>Sizes of placed files already asked for, so that every view does not ask the save drive again.</summary>
    private readonly Dictionary<string, long> _fileSizes = new(StringComparer.OrdinalIgnoreCase);

    private DateTimeOffset? _appStarted;

    /// <summary>What this run of the app knows about the reading of one disc.</summary>
    private sealed class DiscTally
    {
        /// <summary>Time spent reading up to <see cref="RunningSince"/>, since reading last started.</summary>
        public TimeSpan Spent { get; set; }

        public DateTimeOffset? RunningSince { get; set; }

        /// <summary>The progress there was when reading last started; null until the reading has shown it.</summary>
        public double? Baseline { get; set; }

        public int ExtraReads { get; set; }

        public TimeSpan ReReading { get; set; }

        /// <summary>The time spent when two passes were last reported to differ, until a report ends it.</summary>
        public TimeSpan? DifferedAt { get; set; }

        public ImmutableList<SpeedSample> Speeds { get; set; } = ImmutableList<SpeedSample>.Empty;

        public double? Maximum { get; set; }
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
        tally.Spent = TimeSpan.Zero;
        tally.RunningSince = null;
        tally.DifferedAt = null;
        tally.Baseline = null;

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
        tally.ExtraReads += activity.ExtraReads ?? 0;
        if (activity.Kind == ActivityKind.PassesDiffer)
        {
            tally.DifferedAt ??= TimeSpent(tally);
        }
        else if (activity.Kind is ActivityKind.SpotSettled or ActivityKind.DisagreementRecorded or ActivityKind.RegionSkipped
            && tally.DifferedAt is { } from)
        {
            tally.ReReading += TimeSpent(tally) - from;
            tally.DifferedAt = null;
        }
    }

    // @spec SES-171
    private void TallySpeed(DiscIdentity disc, ReadSpeed speed)
    {
        var tally = TallyOf(disc);
        tally.Speeds = Recent(tally.Speeds.Add(
            new SpeedSample(_clock.Now, speed.Current, speed.Reason == SlowReadReason.RereadingDamagedSpot)));
        tally.Maximum = speed.Maximum ?? tally.Maximum;
    }

    private ImmutableList<SpeedSample> Recent(ImmutableList<SpeedSample> samples)
    {
        var oldest = _clock.Now - SpeedHistoryKept;
        while (samples.Count > 0 && samples[0].Time < oldest)
        {
            samples = samples.RemoveAt(0);
        }

        return samples;
    }

    // @spec SES-171
    private SpeedHistory Speeds(DiscIdentity disc)
    {
        var tally = TallyOf(disc);
        tally.Speeds = Recent(tally.Speeds);
        return new SpeedHistory(tally.Speeds, tally.Maximum, _clock.Now);
    }

    // @spec SES-166, SES-167, SES-168, SES-169, SES-170, SES-172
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

        return new DiscFigures(
            spent,
            TimeLeft(entry, ring, tally, spent),
            items.Sum(i => i.RecoveredRegions.Count),
            items.Sum(i => i.FlaggedRegions.Count),
            tally.ExtraReads,
            tally.ReReading,
            entry.OutputFormats,
            files.Where(f => f.Tree == LibraryTree.Mp3).Sum(f => FileSize(folder, f)),
            files.Where(f => f.Tree == LibraryTree.Flac).Sum(f => FileSize(folder, f)),
            tracks.Count(t => t.Item.State == ItemState.Placed),
            tracks.Count(t => t.Item.State == ItemState.Read && _encoding.Contains(t.Ref)),
            tracks.Count(t => t.Item.State == ItemState.Read && !_encoding.Contains(t.Ref)),
            Position(entry));
    }

    // @spec SES-167
    private TimeSpan? TimeLeft(DiscRecordEntry entry, DiscRing? ring, DiscTally tally, TimeSpan spent)
    {
        if (_reading?.Identity != entry.Identity || ring is not { Percent: >= 5 and < 100 }
            || tally.Baseline is not { } baseline || spent <= TimeSpan.Zero)
        {
            return null;
        }

        var progress = Progress(ring.Segments);
        return progress > baseline ? spent * ((1 - progress) / (progress - baseline)) : null;
    }

    // @spec SES-172
    private int? Position(DiscRecordEntry entry)
    {
        if (_reading is not { Progress: { } progress } run || run.Identity != entry.Identity || Waiting() is not null
            || progress.Item.Part != PartKind.AudioTracks)
        {
            return null;
        }

        var item = entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items)
            .FirstOrDefault(i => i.TrackNumber == progress.Item.TrackNumber);
        var track = entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == progress.Item.TrackNumber);
        return item is not null && track is not null && LiveProgress(progress.Item, item) is { } live
            ? track.StartSector + (int)(track.LengthSectors * Math.Clamp(live.Percent / 100, 0, 1))
            : null;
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
