using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics.Fakes;

/// <summary>A clock the test moves by hand; nothing ever really waits.</summary>
internal sealed class FakeClock : IClock
{
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Done)> _waiters = new();
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset start) => _now = start;

    public DateTimeOffset Now
    {
        get { lock (_gate) { return _now; } }
    }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _waiters.Add((_now + duration, done));
        }

        cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
        return done.Task;
    }

    public void Advance(TimeSpan by)
    {
        List<TaskCompletionSource> due;
        lock (_gate)
        {
            _now += by;
            due = _waiters.Where(w => w.Due <= _now).Select(w => w.Done).ToList();
            _waiters.RemoveAll(w => w.Due <= _now);
        }

        foreach (var d in due)
        {
            d.TrySetResult();
        }
    }
}
