using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>One ordering shared by the fakes, so tests can say what happened before what.</summary>
public sealed class Timeline
{
    private int _n;
    public int Next() => Interlocked.Increment(ref _n);
    public int Current => Volatile.Read(ref _n);
}

/// <summary>A clock the test moves; nothing ever waits for real.</summary>
public sealed class FakeClock : IClock
{
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Tcs)> _waits = new();
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset? start = null)
    {
        _now = start ?? new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    }

    public DateTimeOffset Now
    {
        get { lock (_gate) return _now; }
    }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        if (duration <= TimeSpan.Zero) return Task.CompletedTask;
        var tcs = new TaskCompletionSource();
        lock (_gate) _waits.Add((_now + duration, tcs));
        if (cancellationToken.CanBeCanceled)
            cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        return tcs.Task;
    }

    public void Advance(TimeSpan by)
    {
        if (by <= TimeSpan.Zero) return;
        DateTimeOffset target;
        lock (_gate) target = _now + by;
        while (true)
        {
            TaskCompletionSource? next = null;
            lock (_gate)
            {
                var best = -1;
                for (var i = 0; i < _waits.Count; i++)
                    if (_waits[i].Due <= target && (best < 0 || _waits[i].Due < _waits[best].Due)) best = i;
                if (best >= 0)
                {
                    if (_waits[best].Due > _now) _now = _waits[best].Due;
                    next = _waits[best].Tcs;
                    _waits.RemoveAt(best);
                }
            }
            if (next is null) break;
            next.TrySetResult();
        }
        lock (_gate)
            if (target > _now) _now = target;
    }
}
