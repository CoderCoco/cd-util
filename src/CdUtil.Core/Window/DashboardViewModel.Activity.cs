using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>
/// One line of the activity graph below the read speed: its name, what it counts, its latest value,
/// the values its scale stands for at the top and half way up, and the line itself.
/// </summary>
public sealed record ActivityPanel(string Name, string Counts, string Now, string Top, string Middle, SpeedChart Chart);

public sealed partial class DashboardViewModel
{
    private const double Kilobytes = 1024;

    // Longer than the second between two samples.
    private static readonly TimeSpan ActivityLag = TimeSpan.FromSeconds(1.5);

    private ActivityPanel? _network;
    private ActivityPanel? _writes;
    private ActivityPanel? _processor;
    private ActivityPanel? _graphics;

    public ActivityPanel? Network => _network;

    public ActivityPanel? Writes => _writes;

    public ActivityPanel? Processor => _processor;

    /// <summary>Null where the graphics card's use cannot be measured.</summary>
    public ActivityPanel? Graphics => _graphics;

    /// <summary>The read speed chart's scale at its top and half way up, in bytes and as a multiple of playback.</summary>
    public string SpeedTopBytes => ByteText.Speed(_chart.Top);

    public string SpeedMiddleBytes => ByteText.Speed(_chart.Top / 2);

    public string SpeedTopMultiple => Text($"{_chart.Top:0}x");

    public string SpeedMiddleMultiple => Text($"{_chart.Top / 2:0}x");

    /// <summary>Names the dashed line.</summary>
    public string LimitName => _chart.Maximum is { } limit
        ? Text($"this disc's limit, {MainViewModel.SpeedText(limit)} ({ByteText.Speed(limit)})")
        : "this disc's limit (the drive has not said)";

    private void RaiseSpeedScale()
    {
        Raise(nameof(SpeedTopBytes));
        Raise(nameof(SpeedMiddleBytes));
        Raise(nameof(SpeedTopMultiple));
        Raise(nameof(SpeedMiddleMultiple));
        Raise(nameof(LimitName));
    }

    // @spec UI-562, UI-563, UI-564
    public void ShowActivity(ActivityHistory history)
    {
        Set(
            ref _network,
            Panel(history, "Network", "downloaded by this app", s => s.DownloadedPerSecond, 100 * Kilobytes, double.MaxValue, Rate),
            nameof(Network));
        Set(
            ref _writes,
            Panel(history, "Music folder writes", "files this app copies there", s => s.WrittenPerSecond, 1000 * Kilobytes, double.MaxValue, Rate),
            nameof(Writes));
        Set(
            ref _processor,
            Panel(history, "CPU", "this app, share of the whole processor", s => s.ProcessorPercent, 10, 100, Percent),
            nameof(Processor));
        var graphics = history.Samples.Count > 0 && history.Samples[^1].GraphicsPercent is not null;
        Set(
            ref _graphics,
            graphics ? Panel(history, "GPU", "this app, on the graphics card", s => s.GraphicsPercent ?? 0, 10, 100, Percent) : null,
            nameof(Graphics));
    }

    private static ActivityPanel Panel(
        ActivityHistory history, string name, string counts, Func<ActivitySample, double> value,
        double leastTop, double mostTop, Func<double, string> text)
    {
        var entries = history.Samples
            .Select(s => new SpeedEntry((history.AsOf - s.Time).TotalSeconds, value(s), false))
            .ToArray();
        var top = Math.Min(mostTop, RoundTop(Math.Max(leastTop, entries.Select(e => e.Speed).DefaultIfEmpty(0).Max())));
        var chart = new SpeedChart(entries, history.AsOf, top, null) { Lag = ActivityLag };
        return new ActivityPanel(name, counts, entries.Length > 0 ? text(entries[^1].Speed) : "—", text(top), text(top / 2), chart);
    }

    /// <summary>The next of 1, 2 or 5 times a power of ten, in the unit the value is shown in.</summary>
    private static double RoundTop(double value)
    {
        var unit = value >= Kilobytes * Kilobytes ? Kilobytes * Kilobytes : value >= Kilobytes ? Kilobytes : 1;
        var shown = value / unit;
        var power = Math.Pow(10, Math.Floor(Math.Log10(shown)));
        var step = shown <= power ? 1 : shown <= 2 * power ? 2 : shown <= 5 * power ? 5 : 10;
        return step * power * unit;
    }

    private static string Rate(double bytes) =>
        bytes >= Kilobytes * Kilobytes ? Text($"{Number(bytes / (Kilobytes * Kilobytes))} MB/s")
        : bytes > 0 ? Text($"{Number(bytes / Kilobytes)} KB/s")
        : "0";

    private static string Percent(double percent) => percent > 0 ? Text($"{Number(percent)}%") : "0";

    private static string Number(double value) =>
        value.ToString(value < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
}
