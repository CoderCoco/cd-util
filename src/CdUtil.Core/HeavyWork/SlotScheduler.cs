namespace CdUtil.Core.HeavyWork;

/// <summary>
/// A task scheduler with a fixed number of its own below-normal threads. Everything scheduled on it,
/// parallel loops included, computes on no more than that many threads at once.
/// </summary>
internal sealed class SlotScheduler : TaskScheduler, IDisposable
{
    [ThreadStatic] private static SlotScheduler? _current;

    private readonly LinkedList<Task> _queue = new();
    private readonly int _slots;
    private bool _stopping;

    public SlotScheduler(int slots)
    {
        _slots = slots;
        for (var i = 0; i < slots; i++)
            new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Heavy work" }.Start();
    }

    public override int MaximumConcurrencyLevel => _slots;

    protected override void QueueTask(Task task)
    {
        lock (_queue)
        {
            _queue.AddLast(task);
            Monitor.Pulse(_queue);
        }
    }

    // Inlined only on one of these threads, so a thread waiting for its own loop can run what is
    // still queued for it, and no other thread adds to those computing.
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
    {
        if (_current != this) return false;
        if (taskWasPreviouslyQueued && !TryDequeue(task)) return false;
        return TryExecuteTask(task);
    }

    protected override bool TryDequeue(Task task)
    {
        lock (_queue) return _queue.Remove(task);
    }

    protected override IEnumerable<Task> GetScheduledTasks()
    {
        lock (_queue) return _queue.ToArray();
    }

    private void Work()
    {
        _current = this;
        while (true)
        {
            Task task;
            lock (_queue)
            {
                while (_queue.Count == 0)
                {
                    if (_stopping) return;
                    Monitor.Wait(_queue);
                }

                task = _queue.First!.Value;
                _queue.RemoveFirst();
            }

            TryExecuteTask(task);
        }
    }

    public void Dispose()
    {
        lock (_queue)
        {
            _stopping = true;
            Monitor.PulseAll(_queue);
        }
    }
}
