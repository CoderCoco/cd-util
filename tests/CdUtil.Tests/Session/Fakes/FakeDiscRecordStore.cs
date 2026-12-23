using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

/// <summary>An in-memory disc record that sets a disc's state from its items as the real one does.</summary>
internal sealed class FakeDiscRecordStore : IDiscRecordStore
{
    private readonly List<string> _log;
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();

    public FakeDiscRecordStore(List<string> log) => _log = log;

    /// <summary>Discs whose record file was written by a newer version of the app.</summary>
    public HashSet<DiscIdentity> FromNewerVersion { get; } = new();

    public List<ProblemEntry> ProblemEntries { get; } = new();

    public List<NewDiscRecord> Created { get; } = new();

    /// <summary>
    /// The parts a disc's entry is created with, standing in for what the claiming handlers
    /// know, whatever parts the creation request carries.
    /// </summary>
    public Dictionary<DiscIdentity, IReadOnlyList<DiscPart>> PartsWhenCreated { get; } = new();

    public int LoadCalls { get; private set; }

    public static DiscRecordEntry WithStateFromItems(DiscRecordEntry entry)
    {
        var items = entry.Parts.SelectMany(p => p.Items).ToList();
        DiscState state;
        if (entry.Stage is not null)
        {
            state = DiscState.Reading;
        }
        else if (items.All(i => i.State is ItemState.Placed or ItemState.Unreadable or ItemState.Failed))
        {
            state = DiscState.Finished;
        }
        else if (!items.Any(i => i.State is ItemState.Pending or ItemState.Reading) && items.Any(i => i.State == ItemState.Read))
        {
            state = DiscState.Read;
        }
        else
        {
            state = DiscState.Reading;
        }

        return entry with { State = state };
    }

    /// <summary>Test seam: stores an entry as if it had been written in an earlier run.</summary>
    public void Put(DiscRecordEntry entry) => _entries[entry.Identity] = WithStateFromItems(entry);

    /// <summary>Test seam: changes an entry as another component would.</summary>
    public DiscRecordEntry Mutate(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change)
    {
        var updated = WithStateFromItems(change(_entries[identity]));
        _entries[identity] = updated;
        return updated;
    }

    public bool Has(DiscIdentity identity) => _entries.ContainsKey(identity);

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        LoadCalls++;
        return Task.CompletedTask;
    }

    public DiscRecordEntry? Get(DiscIdentity identity) => _entries.GetValueOrDefault(identity);

    public HashSet<DiscIdentity> NotUpgraded { get; } = new();

    public bool IsNotUpgraded(DiscIdentity identity) => NotUpgraded.Contains(identity);

    public bool IsFromNewerVersion(DiscIdentity identity) => FromNewerVersion.Contains(identity);

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
    {
        _log.Add($"Records.Create:{newDisc.Identity.Value}");
        Created.Add(newDisc);
        var parts = PartsWhenCreated.TryGetValue(newDisc.Identity, out var known)
            ? known
            : newDisc.Parts
                .Select(p => new DiscPart(
                    p.Kind,
                    p.Items.Select(i => new DiscItem(i.TrackNumber, i.DiscPath, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false)).ToList(),
                    new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false),
                    null))
                .ToList();
        var entry = new DiscRecordEntry(
            newDisc.Identity,
            newDisc.FirstInserted,
            newDisc.Description,
            DiscState.Reading,
            newDisc.VerifyOn,
            false,
            parts,
            newDisc.SaveFolder,
            Array.Empty<string>(),
            null,
            OutputFormats: newDisc.OutputFormats,
            CompareOn: newDisc.CompareOn)
        {
            RepairOn = newDisc.RepairOn,
        };
        _entries[entry.Identity] = entry;
        return Task.FromResult(entry);
    }

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken) =>
        Task.FromResult(Mutate(identity, change));

    public IReadOnlyList<DiscRecordEntry> GetReading() => _entries.Values.Where(e => e.State == DiscState.Reading).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read))).ToList();

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => _entries.Values.Where(e => e.Problem is not null).ToList();

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => ProblemEntries.ToList();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder)
    {
        var owner = _entries.Values.FirstOrDefault(e => e.SaveFolder == saveFolder && e.OwnedLeafFolders.Contains(leafFolder));
        return owner?.Identity;
    }

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.PendingOperation is not null)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetFinished() =>
        _entries.Values.Where(e => e.State == DiscState.Finished).OrderByDescending(e => e.FirstInserted).ToList();

    public Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        ProblemEntries.Add(entry);
        return Task.CompletedTask;
    }

    public Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        ProblemEntries.Remove(entry);
        return Task.CompletedTask;
    }
}
