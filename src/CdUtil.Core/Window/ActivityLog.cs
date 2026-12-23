using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// What the app has used of the computer at one moment: the processor time it has had so far, the
/// share of the graphics card it is using, or null where that cannot be measured, and the running
/// totals of what it has downloaded and written.
/// </summary>
public sealed record ActivityReading(TimeSpan ProcessorTime, double? GraphicsPercent, long Downloaded, long LibraryWritten);

/// <summary>The app's use of the computer over the time since the reading before.</summary>
public sealed record ActivitySample(
    DateTimeOffset Time, double ProcessorPercent, double? GraphicsPercent, double DownloadedPerSecond, double WrittenPerSecond);

/// <summary>The samples of the last five minutes, oldest first.</summary>
public sealed record ActivityHistory(IReadOnlyList<ActivitySample> Samples, DateTimeOffset AsOf);

/// <summary>Turns readings of running totals into rates and keeps the last five minutes of them.</summary>
// @spec UI-562, UI-563
public sealed class ActivityLog
{
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(300);

    private readonly int _processors;
    private readonly List<ActivitySample> _samples = new();
    private (DateTimeOffset Time, ActivityReading Reading)? _last;

    public ActivityLog(int processors) => _processors = Math.Max(1, processors);

    /// <summary>Takes a reading and gives the history with it; the first gives no sample.</summary>
    public ActivityHistory Add(DateTimeOffset now, ActivityReading reading)
    {
        if (_last is { } last && (now - last.Time).TotalSeconds is > 0 and var seconds)
        {
            var processor = (reading.ProcessorTime - last.Reading.ProcessorTime).TotalSeconds / (seconds * _processors) * 100;
            _samples.Add(new ActivitySample(
                now,
                Math.Clamp(processor, 0, 100),
                reading.GraphicsPercent is { } graphics ? Math.Clamp(graphics, 0, 100) : null,
                Math.Max(0, reading.Downloaded - last.Reading.Downloaded) / seconds,
                Math.Max(0, reading.LibraryWritten - last.Reading.LibraryWritten) / seconds));
        }

        _last = (now, reading);
        _samples.RemoveAll(s => now - s.Time > Kept);
        return new ActivityHistory(_samples.ToArray(), now);
    }
}
