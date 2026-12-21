using CdUtil.Core.Contracts;

namespace CdUtil.Tests.FileDiscCopy.Fakes;

/// <summary>A clock that moves only when the test advances it; delays complete as their time is reached.</summary>
public sealed class FakeClock : IClock
{
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource<bool> Source)> _delays = new();
    private DateTimeOffset _now = new(2026, 3, 14, 9, 0, 0, TimeSpan.FromHours(1));

    public DateTimeOffset Now
    {
        get
        {
            lock (_gate)
            {
                return _now;
            }
        }
    }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var source = new TaskCompletionSource<bool>();
        lock (_gate)
        {
            _delays.Add((_now + duration, source));
        }

        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
        }

        return source.Task;
    }

    /// <summary>Moves time forward, completing every delay that falls due, in order.</summary>
    public void Advance(TimeSpan by)
    {
        DateTimeOffset target;
        lock (_gate)
        {
            target = _now + by;
        }

        while (true)
        {
            TaskCompletionSource<bool>? next = null;
            lock (_gate)
            {
                var due = _delays.Where(d => d.Due <= target).OrderBy(d => d.Due).ToList();
                if (due.Count == 0)
                {
                    _now = target;
                    return;
                }

                _now = due[0].Due > _now ? due[0].Due : _now;
                next = due[0].Source;
                _delays.Remove(due[0]);
            }

            next.TrySetResult(true);
        }
    }
}
