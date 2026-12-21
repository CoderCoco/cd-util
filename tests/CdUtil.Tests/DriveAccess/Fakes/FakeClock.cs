using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>A clock the test moves by hand; nothing waits in real time.</summary>
public sealed class FakeClock : IClock
{
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource<bool> Completion)> _pending = new();
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public DateTimeOffset Now
    {
        get { lock (_gate) { return _now; } }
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

        var completion = new TaskCompletionSource<bool>();
        lock (_gate)
        {
            _pending.Add((_now + duration, completion));
        }

        cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        return completion.Task;
    }

    /// <summary>Moves time forward, completing every delay that falls due, in due order.</summary>
    public void Advance(TimeSpan duration)
    {
        DateTimeOffset target;
        lock (_gate) { target = _now + duration; }

        while (true)
        {
            TaskCompletionSource<bool>? next = null;
            lock (_gate)
            {
                _pending.RemoveAll(p => p.Completion.Task.IsCompleted);
                var index = -1;
                for (var i = 0; i < _pending.Count; i++)
                {
                    if (_pending[i].Due <= target && (index < 0 || _pending[i].Due < _pending[index].Due))
                    {
                        index = i;
                    }
                }

                if (index < 0)
                {
                    _now = target;
                    return;
                }

                if (_pending[index].Due > _now)
                {
                    _now = _pending[index].Due;
                }

                next = _pending[index].Completion;
                _pending.RemoveAt(index);
            }

            // With no synchronization context, the component's continuations run inside this call,
            // so its next delay is registered before time moves on.
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                next.TrySetResult(true);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
            }
        }
    }

    /// <summary>Moves time forward one second at a time, letting the component run after each step.</summary>
    public async Task AdvanceAsync(TimeSpan duration)
    {
        var remaining = duration;
        var step = TimeSpan.FromSeconds(1);
        await TestWait.SettleAsync();
        while (remaining > TimeSpan.Zero)
        {
            var slice = remaining < step ? remaining : step;
            Advance(slice);
            remaining -= slice;
            await TestWait.SettleAsync();
        }
    }
}
