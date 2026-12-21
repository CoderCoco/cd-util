using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>The disc record held in memory, remembering every change Naming makes to it.</summary>
internal sealed class FakeRecords : IDiscRecordStore
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    private readonly object gate = new();
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> entries = new();
    private readonly List<(DiscIdentity Disc, Func<DiscRecordEntry, bool> Until, TaskCompletionSource Source)> waiters = new();

    /// <summary>Every entry stored through <see cref="UpdateAsync"/>, in order.</summary>
    public List<DiscRecordEntry> Updates { get; } = new();

    /// <summary>Test set-up: puts an entry in place without it counting as a change.</summary>
    public void Put(DiscRecordEntry entry)
    {
        lock (gate)
        {
            entries[entry.Identity] = entry;
        }
    }

    /// <summary>Test set-up, or another component's change: alters an entry without it counting as Naming's.</summary>
    public void Poke(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change)
    {
        lock (gate)
        {
            entries[identity] = change(entries[identity]);
        }
    }

    public DiscRecordEntry Entry(DiscIdentity identity)
    {
        lock (gate)
        {
            return entries[identity];
        }
    }

    public DiscPart Part(DiscIdentity identity, PartKind kind) => Entry(identity).Parts.Single(p => p.Kind == kind);

    /// <summary>Every naming status Naming stored for a part, in order.</summary>
    public IReadOnlyList<NamingStatus> StatusHistory(DiscIdentity identity, PartKind kind)
    {
        lock (gate)
        {
            return Updates.Where(e => e.Identity == identity)
                .Select(e => e.Parts.Single(p => p.Kind == kind).Naming.Status)
                .ToList();
        }
    }

    /// <summary>Completes once the entry satisfies the condition; fails rather than hang.</summary>
    public Task WaitForAsync(DiscIdentity identity, Func<DiscRecordEntry, bool> until)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (until(entries[identity]))
            {
                return Task.CompletedTask;
            }

            waiters.Add((identity, until, source));
        }

        return source.Task.WaitAsync(Guard);
    }

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity)
    {
        lock (gate)
        {
            return entries.TryGetValue(identity, out var entry) ? entry : null;
        }
    }

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
        => throw new NotSupportedException("Naming does not create disc records.");

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        DiscRecordEntry stored;
        var done = new List<TaskCompletionSource>();
        lock (gate)
        {
            stored = change(entries[identity]);
            entries[identity] = stored;
            Updates.Add(stored);
            for (var i = waiters.Count - 1; i >= 0; i--)
            {
                if (waiters[i].Disc == identity && waiters[i].Until(stored))
                {
                    done.Add(waiters[i].Source);
                    waiters.RemoveAt(i);
                }
            }
        }

        foreach (var source in done)
        {
            source.TrySetResult();
        }

        return Task.FromResult(stored);
    }

    public IReadOnlyList<DiscRecordEntry> GetReading() => Where(e => e.State == DiscState.Reading);

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead()
        => Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read)));

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer()
        => Where(e => e.Parts.Any(p => p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer));

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => Where(e => e.Problem is not null);

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => Array.Empty<ProblemEntry>();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder) => null;

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation()
        => Where(e => e.Parts.Any(p => p.PendingOperation is not null));

    public IReadOnlyList<DiscRecordEntry> GetFinished()
        => Where(e => e.State == DiscState.Finished).OrderByDescending(e => e.FirstInserted).ToList();

    public Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) => Task.CompletedTask;

    private IReadOnlyList<DiscRecordEntry> Where(Func<DiscRecordEntry, bool> test)
    {
        lock (gate)
        {
            return entries.Values.Where(test).ToList();
        }
    }
}
