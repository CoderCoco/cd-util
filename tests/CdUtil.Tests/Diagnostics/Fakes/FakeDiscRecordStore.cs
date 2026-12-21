using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics.Fakes;

/// <summary>A read-only disc record holding the entries a test puts in it.</summary>
internal sealed class FakeDiscRecordStore : IDiscRecordStore
{
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();

    public List<ProblemEntry> ProblemEntries { get; } = new();

    public void Put(DiscRecordEntry entry) => _entries[entry.Identity] = entry;

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity) => _entries.TryGetValue(identity, out var e) ? e : null;

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public IReadOnlyList<DiscRecordEntry> GetReading() =>
        _entries.Values.Where(e => e.State == DiscState.Reading).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read))).ToList();

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer() =>
        _entries.Values.Where(e => e.Parts.Any(p =>
            p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() =>
        _entries.Values.Where(e => e.Problem is not null).ToList();

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => ProblemEntries.ToList();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder) => null;

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation() =>
        _entries.Values.Where(e => e.Parts.Any(p => p.PendingOperation is not null)).ToList();

    public IReadOnlyList<DiscRecordEntry> GetFinished() =>
        _entries.Values.Where(e => e.State == DiscState.Finished).OrderByDescending(e => e.FirstInserted).ToList();

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscRecordStore: Diagnostics is not expected to create records.");

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscRecordStore: Diagnostics is not expected to change records.");

    public Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscRecordStore: Diagnostics is not expected to add problem entries.");

    public Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscRecordStore: Diagnostics is not expected to remove problem entries.");
}
