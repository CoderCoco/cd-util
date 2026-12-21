namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>
/// Runs an async test body on one thread with its own queue of continuations, so that "everything
/// that can run without time passing has run" is a checkable fact (<see cref="SettleAsync"/>).
/// Together with <see cref="FakeClock"/> this gives tests full control of time with no real
/// waiting. It relies on the component waiting only through <c>IClock</c>.
/// </summary>
internal sealed class TestLoop : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
    private readonly object _gate = new();

    private int Pending
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count;
            }
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_gate)
        {
            _queue.Enqueue((d, state));
            Monitor.Pulse(_gate);
        }
    }

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs the test body to completion on the calling thread.</summary>
    public static void Run(Func<Task> test)
    {
        var previous = Current;
        var loop = new TestLoop();
        SetSynchronizationContext(loop);
        try
        {
            var task = test();
            while (!task.IsCompleted)
            {
                if (!loop.TryRunOne(task))
                {
                    throw new InvalidOperationException(
                        "The test stalled: it awaits something that nothing queued and no fake-clock delay will ever complete.");
                }
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    /// <summary>Completes once every continuation already queued, and everything those queue, has run.</summary>
    public static async Task SettleAsync()
    {
        var loop = (TestLoop)Current!;
        do
        {
            await Task.Yield();
        }
        while (loop.Pending > 0);
    }

    private bool TryRunOne(Task test)
    {
        (SendOrPostCallback Callback, object? State) work;
        lock (_gate)
        {
            // An empty queue with the test unfinished only happens when work hopped to another
            // thread (or the test is stuck); give such work a bounded chance to come back.
            var patience = 500;
            while (_queue.Count == 0)
            {
                if (test.IsCompleted)
                {
                    return true;
                }

                if (patience-- == 0)
                {
                    return false;
                }

                Monitor.Wait(_gate, TimeSpan.FromMilliseconds(10));
            }

            work = _queue.Dequeue();
        }

        work.Callback(work.State);
        return true;
    }
}
