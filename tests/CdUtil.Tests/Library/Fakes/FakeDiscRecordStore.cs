using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library.Fakes;

/// <summary>In-memory disc record. Every update is written to the shared journal.</summary>
public sealed class FakeDiscRecordStore : IDiscRecordStore
{
    public const string OpRecord = "record";

    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();
    private readonly List<ProblemEntry> _problems = new();
    private readonly List<JournalEntry> _journal;

    public FakeDiscRecordStore(List<JournalEntry> journal)
    {
        _journal = journal;
    }

    /// <summary>Puts an entry in place directly, without the journal.</summary>
    public void Seed(DiscRecordEntry entry) => _entries[entry.Identity] = entry;

    /// <summary>Changes an entry directly, without the journal (as another component would have).</summary>
    public void Change(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change) => _entries[identity] = change(_entries[identity]);

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity) => _entries.TryGetValue(identity, out var entry) ? entry : null;

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
    {
        var entry = new DiscRecordEntry(
            newDisc.Identity,
            newDisc.FirstInserted,
            newDisc.Description,
            DiscState.Reading,
            newDisc.VerifyOn,
            false,
            newDisc.Parts.Select(p => new DiscPart(
                p.Kind,
                p.Items.Select(i => new DiscItem(i.TrackNumber, i.DiscPath, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false)).ToList(),
                new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false),
                null)).ToList(),
            newDisc.SaveFolder,
            Array.Empty<string>(),
            null);
        _entries[entry.Identity] = entry;
        return Task.FromResult(entry);
    }

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        var updated = change(_entries[identity]);
        _entries[identity] = updated;
        // Path2 lists every library path the entry holds after this update, so a test can
        // find the update that first recorded a given path.
        var paths = updated.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).Select(f => f.RelativePath);
        _journal.Add(new JournalEntry(OpRecord, identity.Value, string.Join("|", paths)));
        return Task.FromResult(updated);
    }

    public IReadOnlyList<DiscRecordEntry> GetReading() => _entries.Values.Where(e => e.State == DiscState.Reading).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read))).ToList();

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => _entries.Values.Where(e => e.Problem is not null).ToList();

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => _problems.ToList();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder)
    {
        var wanted = leafFolder.Trim('\\');
        foreach (var entry in _entries.Values)
        {
            if (entry.SaveFolder == saveFolder && entry.OwnedLeafFolders.Any(f => string.Equals(f.Trim('\\'), wanted, StringComparison.OrdinalIgnoreCase)))
            {
                return entry.Identity;
            }
        }

        return null;
    }

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.PendingOperation is not null)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetFinished() =>
        _entries.Values.Where(e => e.State == DiscState.Finished).OrderByDescending(e => e.FirstInserted).ToList();

    public Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        _problems.Add(entry);
        return Task.CompletedTask;
    }

    public Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        _problems.Remove(entry);
        return Task.CompletedTask;
    }
}
