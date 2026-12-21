using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Speech.Fakes;

/// <summary>A clock that only moves when the test (or the fake microphone) advances it.</summary>
public sealed class FakeClock : IClock
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly object gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Source)> pending = new();
    private DateTimeOffset now = Start;

    public DateTimeOffset Now
    {
        get { lock (gate) { return now; } }
    }

    /// <summary>Time passed on this clock since the test began.</summary>
    public TimeSpan Elapsed => Now - Start;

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

        var source = new TaskCompletionSource();
        lock (gate)
        {
            pending.Add((now + duration, source));
        }

        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
        }

        return source.Task;
    }

    /// <summary>Moves time forward, completing every delay that falls due, in due order.</summary>
    public void Advance(TimeSpan duration)
    {
        DateTimeOffset target;
        lock (gate)
        {
            target = now + duration;
        }

        while (true)
        {
            TaskCompletionSource? next = null;
            lock (gate)
            {
                var index = -1;
                for (var i = 0; i < pending.Count; i++)
                {
                    if (pending[i].Due <= target && (index < 0 || pending[i].Due < pending[index].Due))
                    {
                        index = i;
                    }
                }

                if (index >= 0)
                {
                    if (pending[index].Due > now)
                    {
                        now = pending[index].Due;
                    }

                    next = pending[index].Source;
                    pending.RemoveAt(index);
                }
                else
                {
                    if (target > now)
                    {
                        now = target;
                    }
                }
            }

            if (next is null)
            {
                return;
            }

            next.TrySetResult();
        }
    }
}
