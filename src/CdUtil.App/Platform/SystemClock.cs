using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>Real time.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
        => Task.Delay(
            duration < TimeSpan.Zero && duration != Timeout.InfiniteTimeSpan ? TimeSpan.Zero : duration,
            cancellationToken);
}
