namespace CdUtil.Tests.Session.Fakes;

/// <summary>
/// A synchronization context the test pumps by hand, so that everything Session does after an
/// await runs on the test's thread, in order, with no real waiting.
/// </summary>
internal sealed class PumpingContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_queue)
        {
            _queue.Enqueue((d, state));
        }
    }

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs posted work until none is left. An exception from posted work (for example from an async void handler) is thrown here.</summary>
    public void Drain()
    {
        while (true)
        {
            (SendOrPostCallback Callback, object? State) next;
            lock (_queue)
            {
                if (_queue.Count == 0)
                {
                    return;
                }

                next = _queue.Dequeue();
            }

            next.Callback(next.State);
        }
    }
}
