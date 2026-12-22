using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// Measures how fast audio sectors arrive over the last 5 seconds of reading. Time between
/// <see cref="Pause"/> and <see cref="Resume"/> does not exist for the measurement.
/// </summary>
internal sealed class ReadSpeedMeter
{
    private const double SectorsPerSecondAtPlayback = 75;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);

    private readonly IClock _clock;
    private readonly Queue<(DateTimeOffset From, DateTimeOffset To, int Sectors)> _delivered = new();
    private DateTimeOffset? _start;
    private DateTimeOffset _pausedAt;
    private TimeSpan _paused;
    private int _pauses;

    public ReadSpeedMeter(IClock clock) => _clock = clock;

    /// <summary>The time now, counting only time spent reading. A read is measured from here.</summary>
    public DateTimeOffset Asked()
    {
        var now = ReadingTime();
        _start ??= now;
        return now;
    }

    public void Delivered(DateTimeOffset asked, int sectors)
    {
        var now = ReadingTime();
        _delivered.Enqueue((asked, now, sectors));
        Forget(now - Window);
    }

    /// <summary>Pauses may nest; reading time runs again when each has been resumed.</summary>
    public void Pause()
    {
        if (_pauses++ == 0) _pausedAt = _clock.Now;
    }

    public void Resume()
    {
        if (--_pauses == 0) _paused += _clock.Now - _pausedAt;
    }

    /// <summary>The speed as a multiple of playback speed, or null until one second has been measured.</summary>
    public double? Speed()
    {
        if (_start is not { } start) return null;
        var now = ReadingTime();
        var measured = now - start;
        if (measured < Shortest) return null;
        if (measured > Window) measured = Window;

        var from = now - measured;
        Forget(from);
        var sectors = 0.0;
        foreach (var read in _delivered)
        {
            // Only the share of a read that falls inside the window counts.
            sectors += read.From >= from ? read.Sectors : read.Sectors * ((read.To - from) / (read.To - read.From));
        }
        return sectors / measured.TotalSeconds / SectorsPerSecondAtPlayback;
    }

    private DateTimeOffset ReadingTime() => (_pauses > 0 ? _pausedAt : _clock.Now) - _paused;

    private void Forget(DateTimeOffset before)
    {
        while (_delivered.TryPeek(out var oldest) && oldest.To <= before) _delivered.Dequeue();
    }
}
