using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRecord;

/// <summary>
/// The disc record: one JSON file per disc under <c>discs\</c> in the app's local data folder,
/// replaced in full on every change, with the whole set held in memory after loading.
/// </summary>
// @spec REC-001, REC-002, REC-010, REC-011, REC-012, REC-013, REC-014, REC-015, REC-019, REC-043, REC-044
public sealed class DiscRecordStore : IDiscRecordStore
{
    /// <summary>The schema version this version of the app writes and understands.</summary>
    public const int CurrentSchemaVersion = DataVersions.DataVersion.Current;

    /// <summary>
    /// Name of the top-level JSON property of a record file that holds its schema version (an
    /// integer).
    /// </summary>
    public const string SchemaVersionPropertyName = DataVersions.DataVersion.PropertyName;

    /// <summary>Name of the folder under the local data folder that holds the record files.</summary>
    public const string DiscsFolderName = "discs";

    /// <summary>Name of the file in the local data folder that holds the problem entries.</summary>
    public const string ProblemsFileName = "problems.json";

    private const string RecordExtension = ".json";
    private const string TemporarySuffix = ".tmp";
    private const string UnreadableSuffix = ".unreadable";
    private const string Component = "DiscRecord";

    private readonly IFileSystem _fileSystem;
    private readonly IWorkingFiles _workingFiles;
    private readonly IDiagnostics _diagnostics;
    private readonly string _localDataFolder;
    private readonly string _discsFolder;
    private readonly string _problemsPath;

    /// <summary>One write at a time, so that a change is always applied to the latest entry.</summary>
    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <summary>Guards the in-memory state, which queries read while a write is under way.</summary>
    private readonly object _sync = new();
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();
    private readonly HashSet<DiscIdentity> _newer = new();
    private readonly HashSet<DiscIdentity> _older = new();
    private List<ProblemEntry> _problems = new();
    private bool _problemsFileIsNewer;

    public DiscRecordStore(IFileSystem fileSystem, ISystemInfo systemInfo, IWorkingFiles workingFiles, IDiagnostics diagnostics)
    {
        _fileSystem = fileSystem;
        _workingFiles = workingFiles;
        _diagnostics = diagnostics;
        _localDataFolder = systemInfo.LocalDataFolder;
        _discsFolder = Path.Combine(_localDataFolder, DiscsFolderName);
        _problemsPath = Path.Combine(_localDataFolder, ProblemsFileName);
    }

    // @spec REC-007, REC-034, REC-037
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _entries.Clear();
            _newer.Clear();
            _older.Clear();
            _problems = new List<ProblemEntry>();
            _problemsFileIsNewer = false;
        }

        if (_fileSystem.DirectoryExists(_discsFolder))
        {
            foreach (var path in _fileSystem.ListFiles(_discsFolder, recursive: false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (path.EndsWith(TemporarySuffix, StringComparison.OrdinalIgnoreCase))
                {
                    DeleteLeftover(path);
                }
                else if (path.EndsWith(RecordExtension, StringComparison.OrdinalIgnoreCase))
                {
                    await LoadEntryAsync(path, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        LoadProblems();
    }

    // @spec REC-020
    public DiscRecordEntry? Get(DiscIdentity identity)
    {
        lock (_sync)
        {
            return _entries.GetValueOrDefault(identity);
        }
    }

    // @spec DATA-016
    public bool IsNotUpgraded(DiscIdentity identity)
    {
        lock (_sync)
        {
            return _older.Contains(identity);
        }
    }

    // @spec REC-033
    public bool IsFromNewerVersion(DiscIdentity identity)
    {
        lock (_sync)
        {
            return _newer.Contains(identity);
        }
    }

    // @spec REC-028, REC-035, REC-036, REC-038
    public async Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // A record from a newer version is a record too, and must not be written over.
            if (Get(newDisc.Identity) is not null || IsFromNewerVersion(newDisc.Identity) || IsNotUpgraded(newDisc.Identity))
            {
                throw new InvalidOperationException($"The disc {newDisc.Identity.Value} already has a record.");
            }

            var parts = newDisc.Parts
                .Select(part => new DiscPart(
                    part.Kind,
                    part.Items
                        .Select(item => new DiscItem(
                            item.TrackNumber,
                            item.DiscPath,
                            ItemState.Pending,
                            Checked: false,
                            Array.Empty<FlaggedRegion>(),
                            Array.Empty<LibraryFile>(),
                            TagsNotWritable: false))
                        .ToList(),
                    new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), RetryDue: false),
                    PendingOperation: null))
                .ToList();

            var entry = new DiscRecordEntry(
                newDisc.Identity,
                newDisc.FirstInserted,
                newDisc.Description,
                DiscState.Reading,
                newDisc.VerifyOn,
                SetAside: false,
                parts,
                newDisc.SaveFolder,
                Array.Empty<string>(),
                Problem: null,
                OutputFormats: newDisc.OutputFormats,
                CompareOn: newDisc.CompareOn)
            {
                RepairOn = newDisc.RepairOn,
            };

            return await StoreAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    // @spec REC-016, REC-017, REC-039, REC-054, REC-055
    public async Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = Get(identity)
                ?? throw new InvalidOperationException($"The disc {identity.Value} has no record.");
            var changed = change(current);
            if (changed.Identity != identity)
            {
                throw new InvalidOperationException("A change cannot alter the identity of a disc's entry.");
            }

            return await StoreAsync(WithPendingMarks(current, changed with { State = StateOf(changed) }), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <summary>
    /// The entry with the marking of each track recorded as pending where this change alters what the
    /// track's files should be marked with.
    /// </summary>
    // @spec DATA-040
    private static DiscRecordEntry WithPendingMarks(DiscRecordEntry before, DiscRecordEntry after)
    {
        if (after.State != DiscState.Finished)
        {
            return after;
        }

        static bool Same(DamageMark target, DamageMark? mark) =>
            target.Sectors == (mark?.Sectors ?? 0)
            && target.Slight == (mark?.Slight ?? false)
            && Damage.SuffixOf(target) == Damage.SuffixOf(mark);

        var earlier = before.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items).ToList();
        var any = false;
        DiscItem Marked(DiscItem item)
        {
            if (item.TrackNumber is null || item.LibraryFiles.Count == 0 || item.Mark?.Pending == true)
            {
                return item;
            }

            var target = Damage.Of(item);
            if (Same(target, item.Mark))
            {
                return item;
            }

            // Already so before this change: whoever marks the files has dealt with it.
            var was = earlier.FirstOrDefault(i => i.TrackNumber == item.TrackNumber);
            if (before.State == DiscState.Finished && was is { LibraryFiles.Count: > 0 } && Same(Damage.Of(was), target))
            {
                return item;
            }

            any = true;
            return item with { Mark = (item.Mark ?? new DamageMark(0, false, "")) with { Pending = true } };
        }

        var parts = after.Parts
            .Select(p => p.Kind == PartKind.AudioTracks ? p with { Items = p.Items.Select(Marked).ToList() } : p)
            .ToList();
        return any ? after with { Parts = parts } : after;
    }

    // @spec REC-021
    public IReadOnlyList<DiscRecordEntry> GetReading() => Where(e => e.State == DiscState.Reading);

    // @spec REC-022
    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead()
        => Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read)));

    // @spec REC-023
    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer()
        => Where(e => e.Parts.Any(p => p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer));

    // @spec REC-024
    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => Where(e => e.Problem is not null);

    // @spec REC-024
    public IReadOnlyList<ProblemEntry> GetProblemEntries()
    {
        lock (_sync)
        {
            return _problems.ToList();
        }
    }

    // @spec REC-025
    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder)
    {
        lock (_sync)
        {
            return _entries.Values
                .FirstOrDefault(e => e.SaveFolder.VolumeSerialNumber == saveFolder.VolumeSerialNumber
                    && e.OwnedLeafFolders.Contains(leafFolder, StringComparer.OrdinalIgnoreCase))
                ?.Identity;
        }
    }

    // @spec REC-026
    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation()
        => Where(e => e.Parts.Any(p => p.PendingOperation is not null));

    // @spec REC-027
    public IReadOnlyList<DiscRecordEntry> GetFinished()
        => Where(e => e.State == DiscState.Finished).OrderByDescending(e => e.FirstInserted).ToList();

    // @spec REC-029
    public async Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StoreProblemsAsync(GetProblemEntries().Append(entry).ToList(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    // @spec REC-029
    public async Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var problems = GetProblemEntries().ToList();
            if (problems.Remove(entry))
            {
                await StoreProblemsAsync(problems, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <summary>The disc state the items and the stage give; a problem plays no part in it.</summary>
    // @spec REC-016, REC-017, REC-056
    private static DiscState StateOf(DiscRecordEntry entry)
    {
        // Tracks have files from the first read on, while later stages still have reading to do.
        if (entry.Stage is not null) return DiscState.Reading;

        var states = entry.Parts.SelectMany(p => p.Items).Select(i => i.State).ToList();
        if (states.All(s => s is ItemState.Placed or ItemState.Unreadable or ItemState.Failed))
        {
            return DiscState.Finished;
        }

        return states.Any(s => s is ItemState.Pending or ItemState.Reading) ? DiscState.Reading : DiscState.Read;
    }

    private IReadOnlyList<DiscRecordEntry> Where(Func<DiscRecordEntry, bool> predicate)
    {
        lock (_sync)
        {
            return _entries.Values.Where(predicate).ToList();
        }
    }

    // @spec REC-005
    private async Task<DiscRecordEntry> StoreAsync(DiscRecordEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Parts.Select(p => p.Kind).Distinct().Count() != entry.Parts.Count)
        {
            throw new InvalidOperationException("A disc's entry has at most one part of each kind.");
        }

        var content = RecordJson.Serialize(new RecordFile(CurrentSchemaVersion, entry));

        // What memory holds is what a later start will read, and shares no list with the caller.
        var stored = RecordJson.DeserializeEntry(content);

        _fileSystem.CreateFolder(_discsFolder);
        await ReplaceFileAsync(Path.Combine(_discsFolder, entry.Identity.Value + RecordExtension), content, cancellationToken)
            .ConfigureAwait(false);
        lock (_sync)
        {
            _entries[stored.Identity] = stored;
        }

        return stored;
    }

    private async Task StoreProblemsAsync(List<ProblemEntry> problems, CancellationToken cancellationToken)
    {
        // A list written by a newer version is left as it is; this run keeps its own in memory.
        if (!_problemsFileIsNewer)
        {
            var content = RecordJson.Serialize(new ProblemsFile(CurrentSchemaVersion, problems));
            _fileSystem.CreateFolder(_localDataFolder);
            await ReplaceFileAsync(_problemsPath, content, cancellationToken).ConfigureAwait(false);
        }

        lock (_sync)
        {
            _problems = problems;
        }
    }

    // @spec REC-003, REC-004
    private async Task ReplaceFileAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        var temporary = path + TemporarySuffix;
        using (var stream = _fileSystem.OpenWrite(temporary, WriteMode.Create))
        {
            stream.Write(content, 0, content.Length);
            await _fileSystem.FlushToDeviceAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        _fileSystem.MoveFile(temporary, path, replace: true);
    }

    // @spec REC-030, REC-031, REC-032
    private async Task LoadEntryAsync(string path, CancellationToken cancellationToken)
    {
        var identity = new DiscIdentity(Path.GetFileNameWithoutExtension(path));
        var content = ReadAll(path);
        try
        {
            if (RecordJson.ReadSchemaVersion(content) > CurrentSchemaVersion)
            {
                _diagnostics.Log(LogLevel.Warning, Component, identity, $"The record {path} is from a newer version of the app and is left alone.");
                lock (_sync)
                {
                    _newer.Add(identity);
                }

                return;
            }

            var version = RecordJson.ReadSchemaVersion(content);
            if (version < CurrentSchemaVersion && version >= 1)
            {
                // Its upgrade failed: it is not this build's to set aside, or to write over.
                _diagnostics.Log(LogLevel.Warning, Component, identity, $"The record {path} has not been upgraded and is left alone.");
                lock (_sync)
                {
                    _older.Add(identity);
                }

                return;
            }

            RequireCurrentSchema(content);
            var entry = RecordJson.DeserializeEntry(content);
            if (!string.Equals(entry.Identity.Value, identity.Value, StringComparison.OrdinalIgnoreCase))
            {
                throw new JsonException("The record is not that of the disc the file is named for.");
            }

            lock (_sync)
            {
                _entries[entry.Identity] = entry;
            }
        }
        catch (JsonException error)
        {
            _diagnostics.Log(LogLevel.Error, Component, identity, $"The record {path} cannot be parsed and is set aside: {error.Message}");
            try
            {
                // Working files go first: stopped in between, the next start does both again.
                await _workingFiles.DeleteDiscAsync(identity, cancellationToken).ConfigureAwait(false);
                _fileSystem.MoveFile(path, path + UnreadableSuffix, replace: true);
            }
            catch (IOException failure)
            {
                _diagnostics.Log(LogLevel.Error, Component, identity, $"The record {path} could not be set aside: {failure.Message}");
            }
        }
    }

    private void LoadProblems()
    {
        var temporary = _problemsPath + TemporarySuffix;
        if (_fileSystem.FileExists(temporary))
        {
            DeleteLeftover(temporary);
        }

        if (!_fileSystem.FileExists(_problemsPath))
        {
            return;
        }

        var content = ReadAll(_problemsPath);
        try
        {
            if (RecordJson.ReadSchemaVersion(content) > CurrentSchemaVersion)
            {
                _problemsFileIsNewer = true;
                _diagnostics.Log(LogLevel.Warning, Component, null, $"{_problemsPath} is from a newer version of the app and is left alone.");
                return;
            }

            if (RecordJson.ReadSchemaVersion(content) is >= 1 and < CurrentSchemaVersion)
            {
                _problemsFileIsNewer = true;
                _diagnostics.Log(LogLevel.Warning, Component, null, $"{_problemsPath} has not been upgraded and is left alone.");
                return;
            }

            RequireCurrentSchema(content);
            var problems = RecordJson.DeserializeProblems(content).ToList();
            lock (_sync)
            {
                _problems = problems;
            }
        }
        catch (JsonException error)
        {
            _diagnostics.Log(LogLevel.Error, Component, null, $"{_problemsPath} cannot be parsed and is set aside: {error.Message}");
            _fileSystem.MoveFile(_problemsPath, _problemsPath + UnreadableSuffix, replace: true);
        }
    }

    /// <summary>There is one schema version; no file of an older one can be upgraded.</summary>
    private static void RequireCurrentSchema(byte[] content)
    {
        if (RecordJson.ReadSchemaVersion(content) != CurrentSchemaVersion)
        {
            throw new JsonException("The file has an unknown schema version.");
        }
    }

    private byte[] ReadAll(string path)
    {
        using var stream = _fileSystem.OpenRead(path);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private void DeleteLeftover(string path)
    {
        try
        {
            _fileSystem.DeleteFile(path);
        }
        catch (IOException failure)
        {
            _diagnostics.Log(LogLevel.Warning, Component, null, $"The temporary file {path} could not be deleted: {failure.Message}");
        }
    }
}
