using System.Collections.ObjectModel;
using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A point of the speed chart: across and up, each as a share of the chart.</summary>
public sealed record ChartPoint(double X, double Y);

/// <summary>A stretch of the chart's width, as shares of it.</summary>
public sealed record ChartSpan(double From, double To);

/// <summary>The read speed chart, in shares of its width and height, height counted from the bottom.</summary>
public sealed record SpeedChart(IReadOnlyList<ChartPoint> Points, IReadOnlyList<ChartSpan> Shaded, double? LimitY, string? NowText)
{
    private const double Seconds = 300;
    private const double Headroom = 1.15;
    private const int MostPoints = 600;
    private const double NarrowestSpan = 0.005;

    public static SpeedChart Empty { get; } = new(Array.Empty<ChartPoint>(), Array.Empty<ChartSpan>(), null, null);

    // @spec UI-120
    public static SpeedChart From(SpeedHistory? history)
    {
        if (history is null)
        {
            return Empty;
        }

        var samples = history.Samples.ToArray();
        var top = Math.Max(1, Math.Max(history.Maximum ?? 0, samples.Length == 0 ? 0 : samples.Max(s => s.Speed))) * Headroom;
        return new SpeedChart(
            Line(samples, history.AsOf, top),
            Rereading(samples, history.AsOf),
            history.Maximum / top,
            samples.Length == 0 ? null : "now " + MainViewModel.SpeedText(samples[^1].Speed));
    }

    private static double Across(DateTimeOffset time, DateTimeOffset asOf) =>
        Math.Clamp(1 - (asOf - time).TotalSeconds / Seconds, 0, 1);

    private static ChartPoint[] Line(SpeedSample[] samples, DateTimeOffset asOf, double top)
    {
        if (samples.Length <= MostPoints)
        {
            return samples.Select(s => new ChartPoint(Across(s.Time, asOf), s.Speed / top)).ToArray();
        }

        // More reports than the chart has room for are drawn one to the second.
        return samples.GroupBy(s => (int)(asOf - s.Time).TotalSeconds)
            .Select(g => new ChartPoint(Across(g.Last().Time, asOf), g.Average(s => s.Speed) / top))
            .ToArray();
    }

    /// <summary>A report covers the reading since the one before it, so a stretch starts there.</summary>
    private static List<ChartSpan> Rereading(SpeedSample[] samples, DateTimeOffset asOf)
    {
        var spans = new List<ChartSpan>();
        for (var i = 0; i < samples.Length; i++)
        {
            if (!samples[i].Rereading)
            {
                continue;
            }

            var from = Across(samples[Math.Max(0, i - 1)].Time, asOf);
            while (i + 1 < samples.Length && samples[i + 1].Rereading)
            {
                i++;
            }

            var to = Across(samples[i].Time, asOf);
            spans.Add(new ChartSpan(Math.Min(from, to - NarrowestSpan), to));
        }

        return spans;
    }
}

/// <summary>One figure of the dashboard: what it is, its value and a line under it.</summary>
public sealed record DashboardTile(string Label, string Value, string? Detail);

/// <summary>One output format of the disc and the size of its saved files.</summary>
public sealed record SavedFormat(string Name, string Size);

/// <summary>When and how large the dashboard is.</summary>
public static class DashboardLayout
{
    public const double WideFrom = 1100;
    public const double ListShare = 0.4;
    public const double DiscMapSize = 180;

    // @spec UI-118
    public static bool Shows(double width, bool hasFigures) => hasFigures && width >= WideFrom;
}

/// <summary>What the dashboard shows of the disc in the Now view.</summary>
// @spec UI-118, UI-119
public sealed class DashboardViewModel : ViewModelBase
{
    private const double MetresPerSecondAtPlayback = 1.3;
    private const double InnerRadiusMm = 25;
    private const double SquareMmPerSector = 0.00883;

    private readonly ObservableCollection<SavedFormat> _saved = new();

    private bool _hasFigures;
    private SpeedChart _chart = SpeedChart.Empty;
    private DashboardTile? _timeTile;
    private DashboardTile? _troubleTile;
    private DashboardTile? _extraReadsTile;
    private DashboardTile? _spinTile;
    private string? _tracksLine;
    private string? _runLine;

    public bool HasFigures => _hasFigures;

    public SpeedChart Chart => _chart;

    public DashboardTile? TimeTile => _timeTile;

    public DashboardTile? TroubleTile => _troubleTile;

    public DashboardTile? ExtraReadsTile => _extraReadsTile;

    /// <summary>Null while there is nothing to work the spin out from.</summary>
    public DashboardTile? SpinTile => _spinTile;

    public IReadOnlyList<SavedFormat> Saved => _saved;

    public string? TracksLine => _tracksLine;

    public string? RunLine => _runLine;

    internal void Update(NowView? now, RunTotals? run)
    {
        var figures = now?.Figures;
        Set(ref _hasFigures, figures is not null, nameof(HasFigures));
        Set(ref _chart, SpeedChart.From(now?.Speeds), nameof(Chart));
        Set(ref _timeTile, figures is null ? null : Time(figures), nameof(TimeTile));
        Set(ref _troubleTile, figures is null ? null : Trouble(figures), nameof(TroubleTile));
        Set(ref _extraReadsTile, figures is null ? null : ExtraReads(figures), nameof(ExtraReadsTile));
        Set(ref _spinTile, Spin(now?.Speed, figures?.PositionSectors), nameof(SpinTile));
        Sync(_saved, figures is null ? Array.Empty<SavedFormat>() : Formats(figures));
        Set(ref _tracksLine, figures is null ? null : Tracks(figures), nameof(TracksLine));
        Set(ref _runLine, run is null ? null : Run(run), nameof(RunLine));
    }

    private static string Text(FormattableString text) => FormattableString.Invariant(text);

    // @spec UI-121
    private static DashboardTile Time(DiscFigures figures)
    {
        var spent = figures.TimeSpent;
        return new DashboardTile(
            "Time on disc",
            Text($"{(long)spent.TotalHours}:{spent.Minutes:00}:{spent.Seconds:00}"),
            figures.TimeLeft is { } left ? Text($"about {Math.Ceiling(left.TotalMinutes):0} min left") : null);
    }

    // @spec UI-122
    private static DashboardTile Trouble(DiscFigures figures) => new(
        "Trouble spots",
        Text($"{figures.Recovered + figures.Flagged}"),
        Text($"{figures.Recovered} recovered, {figures.Flagged} to check"));

    // @spec UI-123
    private static DashboardTile ExtraReads(DiscFigures figures) => new(
        "Extra reads",
        Text($"{figures.ExtraReads}"),
        figures.ReReading < TimeSpan.FromMinutes(1)
            ? "under a minute spent re-reading"
            : Text($"{Math.Round(figures.ReReading.TotalMinutes, MidpointRounding.AwayFromZero):0} min spent re-reading"));

    // @spec UI-124, UI-125
    private static DashboardTile? Spin(ReadSpeed? speed, int? position)
    {
        if (speed is null || position is not { } sectors)
        {
            return null;
        }

        var radiusMm = Math.Sqrt(InnerRadiusMm * InnerRadiusMm + sectors * SquareMmPerSector);
        var turnsPerSecond = speed.Current * MetresPerSecondAtPlayback / (2 * Math.PI * radiusMm / 1000);
        var rpm = Math.Round(turnsPerSecond * 60 / 10, MidpointRounding.AwayFromZero) * 10;
        return new DashboardTile("Disc spin (estimate)", Text($"~{rpm:0} rpm"), "worked out from the speed");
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

    private static string Size(long bytes)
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
