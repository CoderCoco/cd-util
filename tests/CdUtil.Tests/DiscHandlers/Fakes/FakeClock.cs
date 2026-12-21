using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>A clock that only moves when the test moves it.</summary>
internal sealed class FakeClock : IClock
{
    private readonly List<Waiter> _waiters = new();

    public DateTimeOffset Now { get; private set; } = new(2026, 3, 1, 10, 0, 0, TimeSpan.FromHours(1));

    public bool HasWaiters => _waiters.Count > 0;

    public DateTimeOffset? NextDue => _waiters.Count == 0 ? null : _waiters.Min(w => w.Due);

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

        var waiter = new Waiter(Now + duration);
        _waiters.Add(waiter);
        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() =>
            {
                _waiters.Remove(waiter);
                waiter.Completion.TrySetCanceled(cancellationToken);
            });
        }

        return waiter.Completion.Task;
    }

    /// <summary>Moves time forward by <paramref name="span"/>, completing each delay as it falls due and letting the work it wakes run.</summary>
    public async Task AdvanceAsync(TimeSpan span)
    {
        var target = Now + span;
        while (true)
        {
            await TestLoop.SettleAsync();
            var due = NextDue;
            if (due is null || due > target)
            {
                break;
            }

            StepToNext();
        }

        Now = target;
        await TestLoop.SettleAsync();
    }

    /// <summary>Jumps to the earliest pending delay and completes every delay due by then.</summary>
    public void StepToNext()
    {
        var due = NextDue ?? throw new InvalidOperationException("No delay is pending on the fake clock.");
        if (due > Now)
        {
            Now = due;
        }

        foreach (var waiter in _waiters.Where(w => w.Due <= Now).ToList())
        {
            _waiters.Remove(waiter);
            waiter.Completion.TrySetResult();
        }
    }

    private sealed class Waiter
    {
        public Waiter(DateTimeOffset due) => Due = due;

        public DateTimeOffset Due { get; }

        public TaskCompletionSource Completion { get; } = new();
    }
}
