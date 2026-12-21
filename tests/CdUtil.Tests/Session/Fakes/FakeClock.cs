using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

/// <summary>A clock the test advances; delays complete only when the test moves time past them.</summary>
internal sealed class FakeClock : IClock
{
    private readonly List<(DateTimeOffset Due, TaskCompletionSource<bool> Tcs)> _delays = new();

    public DateTimeOffset Now { get; set; } = new(2026, 3, 14, 10, 0, 0, TimeSpan.FromHours(1));

    public List<TimeSpan> RequestedDelays { get; } = new();

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        RequestedDelays.Add(duration);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>();
        var entry = (Now + duration, tcs);
        _delays.Add(entry);
        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() =>
            {
                _delays.Remove(entry);
                tcs.TrySetCanceled(cancellationToken);
            });
        }

        return tcs.Task;
    }

    /// <summary>
    /// Moves time to the earliest delay due at or before <paramref name="target"/> and completes
    /// it; false when there is none (time is then left where it was).
    /// </summary>
    public bool CompleteNextDue(DateTimeOffset target)
    {
        if (_delays.Count == 0)
        {
            return false;
        }

        var next = _delays.OrderBy(d => d.Due).First();
        if (next.Due > target)
        {
            return false;
        }

        _delays.Remove(next);
        if (next.Due > Now)
        {
            Now = next.Due;
        }

        next.Tcs.TrySetResult(true);
        return true;
    }
}
