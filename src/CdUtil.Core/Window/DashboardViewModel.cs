using System.Collections.ObjectModel;
using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A point of the speed chart: across and up, each as a share of the chart.</summary>
public sealed record ChartPoint(double X, double Y);

/// <summary>A stretch of the chart's width, as shares of it.</summary>
public sealed record ChartSpan(double From, double To);

/// <summary>One entry of the speed chart: how long before the history was taken its second was.</summary>
public sealed record SpeedEntry(double SecondsAgo, double Speed, bool Rereading);

/// <summary>
/// What the speed chart shows at one moment, in shares of its width and height, height counted
/// from the bottom.
/// </summary>
public sealed record SpeedDrawing(IReadOnlyList<IReadOnlyList<ChartPoint>> Lines, IReadOnlyList<ChartSpan> Shaded)
{
    /// <summary>The points of every line, oldest first.</summary>
    public IReadOnlyList<ChartPoint> Points => Lines.SelectMany(l => l).ToArray();
}

/// <summary>
/// The read speed chart: the entries, oldest first, and the speed its top stands for. Its right
/// edge is <see cref="Lag"/> behind the present moment, so where an entry falls depends on when
/// it is drawn.
/// </summary>
public sealed record SpeedChart(IReadOnlyList<SpeedEntry> Entries, DateTimeOffset AsOf, double Top, double? Maximum)
{
    public const double Seconds = 300;
    private const double Headroom = 1.25;
    private const double ScaleStep = 4;
    private const double NarrowestSpan = 0.005;
    private const double LongestBridgedSeconds = 10;

    /// <summary>A chart of a disc at rest, drawn as at the time of its history.</summary>
    // @spec UI-377
    public bool Still { get; init; }

    /// <summary>
    /// How far behind the present the right edge stands. An entry that is known before the edge
    /// reaches its moment lets the line grow towards it instead of jumping to it when it arrives.
    /// </summary>
    // @spec UI-580
    public TimeSpan Lag { get; init; }

    public static SpeedChart Empty { get; } = new(Array.Empty<SpeedEntry>(), default, ScaleStep, null);

    /// <summary>Where the maximum for the loaded disc is drawn, when known.</summary>
    public double? LimitY => Maximum / Top;

    /// <param name="history">The history Session provides.</param>
    /// <param name="leastTop">The top already used for this disc, below which the scale does not go.</param>
    // @spec UI-120, UI-149, UI-150
    public static SpeedChart From(SpeedHistory? history, double leastTop = 0)
    {
        if (history is null)
        {
            return Empty;
        }

        var entries = history.Samples
            .Select(s => new SpeedEntry((history.AsOf - s.Time).TotalSeconds, s.Speed, s.Rereading))
            .ToArray();
        return new SpeedChart(
            entries,
            history.AsOf,
            Math.Max(leastTop, ScaleTop(history.Maximum, entries.Select(e => e.Speed))),
            history.Maximum);
    }

    /// <summary>
    /// The speed the top of the chart stands for: a quarter above the maximum for the loaded
    /// disc, or above the highest entry where that is not known, raised to a multiple of 4x that
    /// holds every entry.
    /// </summary>
    // @spec UI-150
    public static double ScaleTop(double? maximum, IEnumerable<double> speeds)
    {
        var highest = speeds.DefaultIfEmpty(0).Max();
        var wanted = Math.Max(Headroom * (maximum ?? highest), highest);
        // The small subtraction keeps a whole multiple from being raised to the next.
        return Math.Max(1, Math.Ceiling(wanted / ScaleStep - 1e-9)) * ScaleStep;
    }

    /// <summary>The chart as it is at the present moment, <paramref name="now"/>.</summary>
    // @spec UI-140, UI-149, UI-265
    public SpeedDrawing At(DateTimeOffset now)
    {
        var elapsedSeconds = Still ? 0 : (now - AsOf - Lag).TotalSeconds;
        double Across(SpeedEntry e) => 1 - (e.SecondsAgo + elapsedSeconds) / Seconds;

        var lines = new List<IReadOnlyList<ChartPoint>>();
        var line = new List<ChartPoint>();
        SpeedEntry? last = null;
        foreach (var entry in Entries)
        {
            // Places off either edge are kept until the lines are cut to the chart.
            var x = Across(entry);

            // A zero holds until something else is read; any other speed says nothing about a long gap.
            if (last is { Speed: 0 })
            {
                if (last.SecondsAgo - entry.SecondsAgo > LongestBridgedSeconds)
                {
                    line.Add(new ChartPoint(x, 0));
                }
            }
            else if (line.Count > 0 && last!.SecondsAgo - entry.SecondsAgo > LongestBridgedSeconds)
            {
                lines.Add(line);
                line = new List<ChartPoint>();
            }

            line.Add(new ChartPoint(x, entry.Speed / Top));
            last = entry;
        }

        // Nothing has arrived since a zero, so the line stands at zero now and does not wait for the next entry.
        if (Entries.Count > 0 && Entries[^1].Speed == 0 && line[^1].X < 1)
        {
            line.Add(new ChartPoint(1, 0));
        }

        if (line.Count > 0)
        {
            lines.Add(line);
        }

        return new SpeedDrawing(lines.Select(Cut).Where(l => l.Count > 0).ToArray(), Rereading(Across));
    }

    /// <summary>The part of a line, its points left to right, that lies on the chart.</summary>
    // @spec UI-580
    private static IReadOnlyList<ChartPoint> Cut(IReadOnlyList<ChartPoint> line)
    {
        var kept = new List<ChartPoint>();
        for (var i = 0; i < line.Count; i++)
        {
            var point = line[i];
            if (point.X < 0)
            {
                continue;
            }

            if (i > 0 && line[i - 1].X < 0 && point.X > 0)
            {
                kept.Add(Between(line[i - 1], point, 0));
            }

            if (point.X <= 1)
            {
                kept.Add(point);
                continue;
            }

            if (i > 0 && line[i - 1].X < 1)
            {
                kept.Add(Between(line[i - 1], point, 1));
            }

            break;
        }

        return kept;
    }

    private static ChartPoint Between(ChartPoint from, ChartPoint to, double x) =>
        new(x, from.Y + (to.Y - from.Y) * (x - from.X) / (to.X - from.X));

    /// <summary>Whether anything on the chart is still moving left at <paramref name="now"/>.</summary>
    // @spec UI-149
    public bool MovesAt(DateTimeOffset now) =>
        !Still && Entries.Count > 0 && Entries[^1].SecondsAgo + (now - AsOf - Lag).TotalSeconds < Seconds;

    /// <summary>A report covers the reading since the one before it, so a stretch starts there.</summary>
    // @spec UI-120
    private List<ChartSpan> Rereading(Func<SpeedEntry, double> across)
    {
        var spans = new List<ChartSpan>();
        for (var i = 0; i < Entries.Count; i++)
        {
            if (!Entries[i].Rereading)
            {
                continue;
            }

            var from = across(Entries[Math.Max(0, i - 1)]);
            while (i + 1 < Entries.Count && Entries[i + 1].Rereading)
            {
                i++;
            }

            var to = Math.Min(1, across(Entries[i]));
            if (to > 0 && from < 1)
            {
                spans.Add(new ChartSpan(Math.Max(0, Math.Min(from, to - NarrowestSpan)), to));
            }
        }

        return spans;
    }
}

/// <summary>One figure of the dashboard: what it is, its value and a line under it.</summary>
public sealed record DashboardTile(string Label, string Value, string? Detail);

/// <summary>One output format of the disc and the size of its saved files.</summary>
public sealed record SavedFormat(string Name, string Size);

/// <summary>How many of the main view's areas stand side by side.</summary>
public enum WindowAreas
{
    /// <summary>One at a time: the disc or the open list.</summary>
    Narrow,

    /// <summary>The disc, and beside it the open list or the figures.</summary>
    Normal,

    /// <summary>The disc, the open list and the figures.</summary>
    Wide,
}

/// <summary>Which areas the main view has room for, and how wide the fixed ones are.</summary>
public static class DashboardLayout
{
    public const double NormalFrom = 1000;
    public const double WideFrom = 1900;
    public const double NormalDiscWidth = 420;
    public const double WideDiscWidth = 600;
    public const double FiguresWidth = 700;
    public const double DiscMapSize = 180;

    // @spec UI-118, UI-401, UI-402, UI-403
    public static WindowAreas For(double width) =>
        width >= WideFrom ? WindowAreas.Wide : width >= NormalFrom ? WindowAreas.Normal : WindowAreas.Narrow;
}

/// <summary>What the dashboard shows of the disc in the Now view.</summary>
// @spec UI-118, UI-119
public sealed partial class DashboardViewModel : ViewModelBase
{
    // Longer than the two seconds between the zeros of an idle drive and the second it takes one to be shown.
    private static readonly TimeSpan SpeedLag = TimeSpan.FromSeconds(3);

    private const double MetresPerSecondAtPlayback = 1.3;
    private const double InnerRadiusMm = 25;
    private const double SquareMmPerSector = 0.00883;

    private readonly ObservableCollection<SavedFormat> _saved = new();

    private bool _hasFigures;
    private SpeedChart _chart = SpeedChart.Empty;

    // The disc the chart's scale belongs to, and the highest top used for it.
    private DiscIdentity? _scaleDisc;
    private double _scaleTop;
    private DashboardTile? _timeTile;
    private DashboardTile? _troubleTile;
    private DashboardTile? _extraReadsTile;
    private DashboardTile _spinTile = Spin(null, null);
    private string? _tracksLine;
    private string? _runLine;
    private double _dialSpeed;
    private double? _dialLimit;
    private string _dialValue = "—";
    private string _dialDetail = "not reading";
    private bool _dialNeedsAttention;
    private string? _audioRead;
    private string _audioReadLabel = "Read from this disc";

    public bool HasFigures => _hasFigures;

    // @spec UI-561
    public SpeedChart Chart => _chart;

    public DashboardTile? TimeTile => _timeTile;

    public DashboardTile? TroubleTile => _troubleTile;

    public DashboardTile? ExtraReadsTile => _extraReadsTile;

    /// <summary>Always there; its value is a dash while there is nothing to work it out from.</summary>
    public DashboardTile SpinTile => _spinTile;

    public IReadOnlyList<SavedFormat> Saved => _saved;

    public string? TracksLine => _tracksLine;

    public string? RunLine => _runLine;

    /// <summary>Where the speedometer's needle stands, as a multiple of playback.</summary>
    public double DialSpeed => _dialSpeed;

    /// <summary>The speedometer's scale, which is the chart's.</summary>
    public double DialTop => _chart.Top;

    public double? DialLimit => _dialLimit;

    public string DialValue => _dialValue;

    public string DialDetail => _dialDetail;

    public bool DialNeedsAttention => _dialNeedsAttention;

    public string? AudioRead => _audioRead;

    public string AudioReadLabel => _audioReadLabel;

    /// <summary>Set for the dashboard of a disc at rest, whose chart does not move.</summary>
    internal bool AtRest { get; init; }

    internal void Update(NowView? now, RunTotals? run)
    {
        var figures = now?.Figures;
        Set(ref _hasFigures, figures is not null, nameof(HasFigures));
        if (Set(ref _chart, ScaledChart(now), nameof(Chart)))
        {
            Raise(nameof(DialTop));
            RaiseSpeedScale();
        }

        UpdateDial(now);
        Set(ref _timeTile, figures is null ? null : Time(figures), nameof(TimeTile));
        Set(ref _troubleTile, figures is null ? null : Trouble(figures), nameof(TroubleTile));
        Set(ref _extraReadsTile, figures is null ? null : ExtraReads(figures), nameof(ExtraReadsTile));
        Set(ref _spinTile, Spin(now?.Speed, figures?.PositionSectors), nameof(SpinTile));
        Sync(_saved, figures is null ? Array.Empty<SavedFormat>() : Formats(figures));
        Set(ref _tracksLine, figures is null ? null : Tracks(figures), nameof(TracksLine));
        Set(ref _runLine, run is null ? null : Run(run), nameof(RunLine));
    }

    /// <summary>The chart of the disc shown, on a scale that only rises while that disc stays.</summary>
    // @spec UI-150
    private SpeedChart ScaledChart(NowView? now)
    {
        if (now?.Disc != _scaleDisc)
        {
            _scaleDisc = now?.Disc;
            _scaleTop = 0;
        }

        var chart = SpeedChart.From(now?.Speeds, _scaleTop) with { Still = AtRest, Lag = AtRest ? default : SpeedLag };
        if (now?.Speeds is not null)
        {
            _scaleTop = chart.Top;
        }

        return chart;
    }

    // @spec UI-212, UI-213, UI-214, UI-215, UI-217, UI-248
    private void UpdateDial(NowView? now)
    {
        var speed = now?.Speed;
        var (value, detail) = speed switch
        {
            null => ("—", "not reading"),
            { Current: 0 } => (ByteText.Speed(0), "stalled on a spot"),
            _ => (ByteText.Speed(speed.Current), MainViewModel.SpeedText(speed.Current)),
        };

        Set(ref _dialSpeed, speed?.Current ?? 0, nameof(DialSpeed));
        Set(ref _dialLimit, speed?.Maximum ?? _chart.Maximum, nameof(DialLimit));
        Set(ref _dialValue, value, nameof(DialValue));
        Set(ref _dialDetail, detail, nameof(DialDetail));
        Set(ref _dialNeedsAttention, speed is { Current: 0 }, nameof(DialNeedsAttention));
        var readAgain = now?.Figures?.AudioBytesReadAgain;
        Set(ref _audioReadLabel, readAgain is null ? "Read from this disc" : "Read again to check", nameof(AudioReadLabel));
        Set(
            ref _audioRead,
            readAgain is { } again ? ByteText.AmountRead(again)
            : now?.Figures is { AudioBytesTotal: > 0 } figures ? ByteText.Progress(figures.AudioBytesRead, figures.AudioBytesTotal)
            : null,
            nameof(AudioRead));
    }

    private static string Text(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>A time taken, as hours, minutes and seconds.</summary>
    internal static string Clock(TimeSpan spent) => Text($"{(long)spent.TotalHours}:{spent.Minutes:00}:{spent.Seconds:00}");

    // @spec UI-121, UI-236
    private static DashboardTile Time(DiscFigures figures)
    {
        return new DashboardTile(
            "Time on disc",
            Clock(figures.TimeSpent),
            figures.TimeLeft is { } left ? Left(left, figures.TimeLeftIsAtMost) : null);
    }

    // @spec UI-236
    internal static string Left(TimeSpan left, bool atMost)
    {
        var minutes = (long)Math.Ceiling(left.TotalMinutes);
        var length = minutes < 60 ? Text($"{minutes} min") : Text($"{minutes / 60} h {minutes % 60} min");
        return $"{(atMost ? "at most" : "about")} {length} left";
    }

    // @spec UI-122, SES-188
    private static DashboardTile Trouble(DiscFigures figures)
    {
        var spots = figures.Spots ?? SpotCounts.Of(Array.Empty<TrackSpot>());
        return new DashboardTile("Trouble spots", Text($"{spots.Total}"), SpotText.Parts(spots));
    }

    // @spec UI-123
    private static DashboardTile ExtraReads(DiscFigures figures) => new(
        "Extra reads",
        Text($"{figures.ExtraReads}"),
        figures.ReReading < TimeSpan.FromMinutes(1)
            ? "under a minute spent re-reading"
            : Text($"{Math.Round(figures.ReReading.TotalMinutes, MidpointRounding.AwayFromZero):0} min spent re-reading"));

    // @spec UI-124, UI-125
    private static DashboardTile Spin(ReadSpeed? speed, int? position)
    {
        const string Label = "Disc spin (estimate)";
        if (speed is { Current: 0 })
        {
            return new DashboardTile(Label, "—", "stalled on a spot");
        }

        if (speed is null || position is not { } sectors)
        {
            return new DashboardTile(Label, "—", "not reading");
        }

        var radiusMm = Math.Sqrt(InnerRadiusMm * InnerRadiusMm + sectors * SquareMmPerSector);
        var turnsPerSecond = speed.Current * MetresPerSecondAtPlayback / (2 * Math.PI * radiusMm / 1000);
        var rpm = Math.Round(turnsPerSecond * 60 / 10, MidpointRounding.AwayFromZero) * 10;
        return new DashboardTile(Label, Text($"~{rpm:0} rpm"), "worked out from the speed");
    }

    // @spec UI-126
    private static SavedFormat[] Formats(DiscFigures figures) => new[]
        {
            (Format: AudioFormat.Mp3, Name: "MP3", Bytes: figures.Mp3Bytes),
            (Format: AudioFormat.Flac, Name: "FLAC", Bytes: figures.FlacBytes),
        }
        .Where(f => figures.Formats.Includes(f.Format))
        .Select(f => new SavedFormat(f.Name, Size(f.Bytes)))
        .ToArray();

    internal static string Size(long bytes)
    {
        const double Gigabyte = 1024d * 1024 * 1024;
        return bytes >= Gigabyte
            ? Text($"{(bytes / Gigabyte).ToString(bytes >= 10 * Gigabyte ? "0" : "0.0", CultureInfo.InvariantCulture)} GB")
            : Text($"{bytes / (1024d * 1024):0} MB");
    }

    // @spec UI-126
    private static string Tracks(DiscFigures figures) =>
        Text($"{figures.TracksPlaced} saved · {figures.TracksEncoding} converting · {figures.TracksWaiting} waiting");

    // @spec UI-127
    private static string Run(RunTotals run) => Text(
        $"This run: {run.DiscsRead} {(run.DiscsRead == 1 ? "disc" : "discs")}, {(long)run.Elapsed.TotalHours} h {run.Elapsed.Minutes} min");
}
