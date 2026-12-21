using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>A clock the test moves by hand; nothing here waits on real time.</summary>
internal sealed class FakeClock : IClock
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    private readonly object gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Source)> pending = new();
    private TaskCompletionSource registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset now = new(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1));

    public DateTimeOffset Now
    {
        get
        {
            lock (gate)
            {
                return now;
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

        var source = new TaskCompletionSource();
        lock (gate)
        {
            pending.Add((now + duration, source));
            registered.TrySetResult();
        }

        cancellationToken.Register(() =>
        {
            lock (gate)
            {
                pending.RemoveAll(p => ReferenceEquals(p.Source, source));
            }

            source.TrySetCanceled(cancellationToken);
        });
        return source.Task;
    }

    /// <summary>Moves the clock forward, completing every delay that falls due on the way, in order.</summary>
    public void Advance(TimeSpan by)
    {
        var target = Now + by;
        while (true)
        {
            TaskCompletionSource next;
            lock (gate)
            {
                var due = pending.Where(p => p.Due <= target).OrderBy(p => p.Due).FirstOrDefault();
                if (due.Source is null)
                {
                    now = target;
                    return;
                }

                pending.Remove(due);
                if (due.Due > now)
                {
                    now = due.Due;
                }

                next = due.Source;
            }

            next.TrySetResult();
        }
    }

    /// <summary>
    /// Runs the fake clock forward, delay by delay, until <paramref name="task"/> completes, and
    /// returns how much fake time that took. Fails if the task needs more than
    /// <paramref name="limit"/> of fake time, or stops making progress.
    /// </summary>
    public async Task<TimeSpan> RunUntilAsync(Task task, TimeSpan limit)
    {
        var start = Now;
        while (!task.IsCompleted)
        {
            Task signal;
            DateTimeOffset? nextDue;
            lock (gate)
            {
                if (pending.Count == 0)
                {
                    if (registered.Task.IsCompleted)
                    {
                        registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    }

                    signal = registered.Task;
                    nextDue = null;
                }
                else
                {
                    signal = Task.CompletedTask;
                    nextDue = pending.Min(p => p.Due);
                }
            }

            if (nextDue is null)
            {
                await Task.WhenAny(task, signal).WaitAsync(Guard);
                continue;
            }

            if (nextDue.Value - start > limit)
            {
                throw new TimeoutException($"Still not complete after {limit} on the fake clock.");
            }

            Advance(nextDue.Value - Now);
            await Task.Yield();
        }

        await task;
        return Now - start;
    }
}
