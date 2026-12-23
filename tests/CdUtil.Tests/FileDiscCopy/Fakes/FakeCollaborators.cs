using System.Collections.Concurrent;
using System.Security.Cryptography;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.FileDiscCopy.Fakes;

/// <summary>Presence guard whose waits end as the test scripts them (Returned when nothing is scripted).</summary>
public sealed class FakePresenceGuard : IPresenceGuard
{
    public Queue<PresenceOutcome> Outcomes { get; } = new();
    public int WaitCalls { get; private set; }
    public int ConfirmCalls { get; private set; }
    public bool ConfirmResult { get; set; } = true;

    /// <summary>Runs when a wait begins, before it is answered.</summary>
    public Action? OnWait { get; set; }

    public event EventHandler? Dropped;

    public Task<PresenceOutcome> WaitForReturnAsync(CancellationToken cancellationToken)
    {
        WaitCalls++;
        OnWait?.Invoke();
        return Task.FromResult(Outcomes.Count > 0 ? Outcomes.Dequeue() : PresenceOutcome.Returned);
    }

    public Task<bool> ConfirmDiscAsync(CancellationToken cancellationToken)
    {
        ConfirmCalls++;
        return Task.FromResult(ConfirmResult);
    }

    public void RaiseDropped() => Dropped?.Invoke(this, EventArgs.Empty);
}

/// <summary>In-memory disc record that derives the disc state from its items as the real one does.</summary>
public sealed class FakeRecordStore : IDiscRecordStore
{
    private readonly object _gate = new();
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();
    private readonly List<ProblemEntry> _problems = new();

    /// <summary>Called after every update with the stored entry.</summary>
    public Action<DiscRecordEntry>? OnUpdated { get; set; }

    public FakeRecordStore Snapshot()
    {
        var copy = new FakeRecordStore();
        lock (_gate)
        {
            foreach (var (identity, entry) in _entries)
            {
                copy._entries[identity] = entry;
            }
        }

        return copy;
    }

    public void Seed(DiscRecordEntry entry)
    {
        lock (_gate)
        {
            _entries[entry.Identity] = entry;
        }
    }

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(identity, out var entry) ? entry : null;
        }
    }

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
    {
        var parts = newDisc.Parts
            .Select(part => new DiscPart(
                part.Kind,
                part.Items
                    .Select(item => new DiscItem(
                        item.TrackNumber,
                        item.DiscPath,
                        ItemState.Pending,
                        false,
                        Array.Empty<FlaggedRegion>(),
                        Array.Empty<LibraryFile>(),
                        false))
                    .ToList(),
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
            null);
        Seed(entry);
        return Task.FromResult(entry);
    }

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        DiscRecordEntry stored;
        lock (_gate)
        {
            var changed = change(_entries[identity]);
            stored = changed with { State = Derive(changed) };
            _entries[identity] = stored;
        }

        OnUpdated?.Invoke(stored);
        return Task.FromResult(stored);
    }

    public IReadOnlyList<DiscRecordEntry> GetReading() => Where(e => e.State == DiscState.Reading);

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead()
        => Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read)));

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer()
        => Where(e => e.Parts.Any(p => p.Naming.Status is NamingStatus.NeedsName or NamingStatus.AwaitingAnswer));

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => Where(e => e.Problem != null);

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => _problems.ToList();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder) => null;

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation()
        => Where(e => e.Parts.Any(p => p.PendingOperation != null));

    public IReadOnlyList<DiscRecordEntry> GetFinished() => Where(e => e.State == DiscState.Finished);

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

    private static DiscState Derive(DiscRecordEntry entry)
    {
        var items = entry.Parts.SelectMany(p => p.Items).ToList();
        if (items.Any(i => i.State is ItemState.Pending or ItemState.Reading))
        {
            return DiscState.Reading;
        }

        return items.Any(i => i.State == ItemState.Read) ? DiscState.Read : DiscState.Finished;
    }

    private IReadOnlyList<DiscRecordEntry> Where(Func<DiscRecordEntry, bool> predicate)
    {
        lock (_gate)
        {
            return _entries.Values.Where(predicate).ToList();
        }
    }
}

/// <summary>One placement request as the library received it, with the bytes the local file held at that moment.</summary>
public sealed record PlaceCall(PlaceCopiedFileRequest Request, byte[]? LocalContent, int Attempt);

/// <summary>Library that records copied-file placements and answers them as the test scripts.</summary>
public sealed class FakeLibrary : ILibrary
{
    private readonly FakeFileSystem _fileSystem;
    private readonly Dictionary<string, int> _attempts = new(StringComparer.OrdinalIgnoreCase);

    public FakeLibrary(FakeFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public List<PlaceCall> Calls { get; } = new();

    /// <summary>(request, 1-based attempt for that disc path) → result; null means placed.</summary>
    public Func<PlaceCopiedFileRequest, int, PlacementResult?>? Respond { get; set; }

    /// <summary>Runs as a placement request arrives, before it is answered.</summary>
    public Action<PlaceCall>? OnPlace { get; set; }

    public List<string> OtherCalls { get; } = new();

    public event EventHandler<SaveFolder>? SaveFolderReachable;
    public event EventHandler<SaveFolder>? FreeSpaceIncreased;
#pragma warning disable CS0067
    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;
#pragma warning restore CS0067

    public static PlacementResult Error(LibraryErrorKind kind)
        => new(null, new LibraryError(kind, $"scripted {kind}"));

    public static LibraryFile DefaultPlacement(PlaceCopiedFileRequest request)
    {
        if (request.Names == null)
        {
            return new LibraryFile(LibraryTree.Discs, @"Discs\MIXDISC\" + request.DiscPath);
        }

        var extension = Path.GetExtension(request.DiscPath).ToLowerInvariant();
        var tree = extension switch
        {
            ".mp3" => LibraryTree.Mp3,
            ".flac" => LibraryTree.Flac,
            _ => LibraryTree.Other,
        };
        var root = tree switch
        {
            LibraryTree.Mp3 => "MP3",
            LibraryTree.Flac => "FLAC",
            _ => "Other",
        };
        return new LibraryFile(tree, $@"{root}\{request.Names.AlbumArtistFolder}\{request.Names.Album}\{request.Names.Title}{extension}");
    }

    public IReadOnlyList<PlaceCall> CallsFor(string discPath)
        => Calls.Where(c => string.Equals(c.Request.DiscPath, discPath, StringComparison.OrdinalIgnoreCase)).ToList();

    public void RaiseSaveFolderReachable(SaveFolder saveFolder) => SaveFolderReachable?.Invoke(this, saveFolder);

    public void RaiseFreeSpaceIncreased(SaveFolder saveFolder) => FreeSpaceIncreased?.Invoke(this, saveFolder);

    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken)
    {
        _attempts.TryGetValue(request.DiscPath, out var attempt);
        attempt++;
        _attempts[request.DiscPath] = attempt;

        var call = new PlaceCall(request, _fileSystem.Peek(request.LocalFilePath), attempt);
        Calls.Add(call);
        OnPlace?.Invoke(call);

        var result = Respond?.Invoke(request, attempt) ?? new PlacementResult(DefaultPlacement(request), null);
        return Task.FromResult(result);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(PlaceRippedTrackAsync));
        return Task.FromResult(Error(LibraryErrorKind.Other));
    }

    public Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(RewriteFileAsync));
        return Task.FromResult<LibraryError?>(null);
    }

    public Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(RenamePartAsync));
        return Task.FromResult<LibraryError?>(null);
    }

    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken)
        => Task.FromResult(new RoomCheck(true, 0, long.MaxValue));

    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes)
    {
    }

    public void ReleaseReservation(DiscIdentity disc)
    {
    }

    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken)
        => Task.FromResult(new SaveFolderSpace(true, "Save", 100L * 1024 * 1024 * 1024, 100));

    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken)
        => Task.FromResult(true);
}

/// <summary>One tag read: the path asked for, and the disc file whose exact bytes that path held (null if none).</summary>
public sealed record TagRead(string FilePath, string? DiscPath);

/// <summary>
/// Tag reader that recognises a file by its bytes, so tests need not know how working files are
/// named. A file it has no information for reads as having no tags at all.
/// </summary>
public sealed class FakeTagReader : ITagReader
{
    private readonly FakeFileSystem _fileSystem;
    private readonly Dictionary<string, (string DiscPath, EmbeddedInfo Info)> _byHash = new();

    public FakeTagReader(FakeFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public static EmbeddedInfo NoTags { get; } = new(
        new TagFields(null, null, null, null, null, null, null, null, null, false),
        false,
        null);

    public List<TagRead> Reads { get; } = new();

    public void Register(string discPath, byte[] content, EmbeddedInfo info)
        => _byHash[Convert.ToHexString(SHA256.HashData(content))] = (discPath, info);

    public Task<EmbeddedInfo> ReadAsync(string filePath, CancellationToken cancellationToken)
    {
        var content = _fileSystem.Peek(filePath);
        if (content != null && _byHash.TryGetValue(Convert.ToHexString(SHA256.HashData(content)), out var known))
        {
            Reads.Add(new TagRead(filePath, known.DiscPath));
            return Task.FromResult(known.Info);
        }

        Reads.Add(new TagRead(filePath, null));
        return Task.FromResult(NoTags);
    }
}

/// <summary>Naming that records fill-in requests; everything else is inert.</summary>
public sealed class FakeNaming : INaming
{
    public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    public List<DiscIdentity> FillInCalls { get; } = new();

    /// <summary>What a fill-in request returns; a test can make it never complete.</summary>
    public Task FillInResult { get; set; } = Task.CompletedTask;

    public List<string> OtherCalls { get; } = new();

#pragma warning disable CS0067
    public event EventHandler<NamingChangedEvent>? NamingChanged;
#pragma warning restore CS0067

    public Task FillInAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        FillInCalls.Add(disc);
        return FillInResult;
    }

    public Task BeginAsync(DiscIdentity disc, PartKind part, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(BeginAsync));
        return Task.CompletedTask;
    }

    public Task RetryAsync(RetryTrigger trigger, DiscIdentity? disc, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(RetryAsync));
        return Task.CompletedTask;
    }

    public SuggestedText GetSuggestedText(DiscIdentity disc, PartKind part) => new(null, null);

    public Task<TextSearchResult> SearchAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
    {
        OtherCalls.Add(nameof(SearchAsync));
        return Task.FromResult(new TextSearchResult(false, Array.Empty<NamingCandidate>()));
    }

    public Task<bool> ChooseAsync(DiscIdentity disc, PartKind part, NamingCandidate choice, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ChooseAsync));
        return Task.FromResult(true);
    }

    /// <summary>Every copied file whose name was asked for.</summary>
    public List<(DiscIdentity Disc, string DiscPath)> NameRequests { get; } = new();

    /// <summary>
    /// Answers a name request; a real Naming also records the answer on the item before returning
    /// it, so a test that answers with a name does the same here.
    /// </summary>
    public Func<string, Task<GivenName?>> OnNameRequested { get; set; } = _ => Task.FromResult<GivenName?>(null);

    public Task<GivenName?> GiveNameToCopiedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        NameRequests.Add((disc, discPath));
        return OnNameRequested(discPath);
    }

    /// <summary>Every copied file handed over to have the name's fields written into it.</summary>
    public List<(string LocalFilePath, DiscIdentity Disc, string DiscPath)> CopiedTagCalls { get; } = new();

    /// <summary>Runs as a copied file is handed over.</summary>
    public Action<string, string>? OnTagCopied { get; set; }

    public Task WriteTagsToCopiedFileAsync(string localFilePath, DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        CopiedTagCalls.Add((localFilePath, disc, discPath));
        OnTagCopied?.Invoke(localFilePath, discPath);
        return Task.CompletedTask;
    }

    public Task UseThisNameAnywayAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        OtherCalls.Add(nameof(UseThisNameAnywayAsync));
        return Task.CompletedTask;
    }

    public Task WriteTagsToEncodedFileAsync(string localFilePath, DiscIdentity disc, int trackNumber, NamingResult? result, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(WriteTagsToEncodedFileAsync));
        return Task.CompletedTask;
    }

    public Task CompletePendingAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(CompletePendingAsync));
        return Task.CompletedTask;
    }

    /// <summary>Every library file handed over to have the name's fields written into it.</summary>
    public List<(DiscIdentity Disc, string DiscPath)> PlacedTagCalls { get; } = new();

    /// <summary>Runs as a library file is handed over.</summary>
    public Action<string>? OnTagPlaced { get; set; }

    public Task WriteTagsToPlacedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        PlacedTagCalls.Add((disc, discPath));
        OnTagPlaced?.Invoke(discPath);
        return Task.CompletedTask;
    }
}

/// <summary>Records every milestone reported.</summary>
public sealed class FakePipelineEvents : IPipelineEvents
{
    public void CleaningOffered(DiscIdentity disc) { }

    public void StageChanged(DiscIdentity disc, StageProgress progress)
    {
    }

    public List<(ItemRef Item, ReadPass Pass, double Percent)> Progress { get; } = new();
    public List<(DiscIdentity Disc, WaitingReason Reason)> Paused { get; } = new();
    public List<DiscIdentity> Resumed { get; } = new();
    public List<(DiscIdentity Disc, ReadSpeed Speed)> Speeds { get; } = new();
    public void ReadSpeedMeasured(DiscIdentity disc, ReadSpeed speed) => Speeds.Add((disc, speed));
    public List<ItemRef> Encoding { get; } = new();
    public List<ItemRef> Flagged { get; } = new();
    public List<(ItemRef Item, string Detail)> Failed { get; } = new();
    public List<(DiscIdentity Disc, LibraryErrorKind Reason)> Held { get; } = new();
    public List<DiscIdentity> PlacementResumedFor { get; } = new();
    public List<DiscIdentity> NeedsName { get; } = new();

    public void ItemProgress(ItemRef item, ReadPass pass, double percent) => Progress.Add((item, pass, percent));
    public List<(DiscIdentity Disc, Activity Activity)> Activities { get; } = new();
    public void ActivityReported(DiscIdentity disc, Activity activity) => Activities.Add((disc, activity));
    public void ReadingPaused(DiscIdentity disc, WaitingReason reason) => Paused.Add((disc, reason));
    public void ReadingResumed(DiscIdentity disc) => Resumed.Add(disc);
    public void ItemEncoding(ItemRef item) => Encoding.Add(item);
    public void ItemFlagged(ItemRef item) => Flagged.Add(item);
    public void ItemFailed(ItemRef item, string detail) => Failed.Add((item, detail));
    public void PlacementHeld(DiscIdentity disc, LibraryErrorKind reason) => Held.Add((disc, reason));
    public void PlacementResumed(DiscIdentity disc) => PlacementResumedFor.Add(disc);
    public void FilesPartNeedsName(DiscIdentity disc) => NeedsName.Add(disc);
    public void ReadAgainGotNothing(DiscIdentity disc, int trackNumber) { }
    public List<(DiscIdentity Disc, PartKind Part)> Completed { get; } = new();
    public List<(DiscIdentity Disc, ItemRef Item)> Placed { get; } = new();
    public void PartComplete(DiscIdentity disc, PartKind part) => Completed.Add((disc, part));
    public void ItemPlaced(DiscIdentity disc, ItemRef item) => Placed.Add((disc, item));
    public void RipCheckChanged(DiscIdentity disc)
    {
    }
}

/// <summary>Diagnostics that keeps log lines and writes nothing.</summary>
public sealed class FakeDiagnostics : IDiagnostics
{
    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public List<(LogLevel Level, string Component, DiscIdentity? Disc, string Message)> Lines { get; } = new();

    public string ReportsFolder => @"C:\LocalData\reports";
    public string LogFolder => @"C:\LocalData\logs";

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
        => Lines.Add((level, component, disc, message));

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
        => Task.FromResult(@"C:\LocalData\reports\report.txt");

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
        => Task.FromResult(string.Empty);

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

/// <summary>
/// Working files: the disc folder, a gate the test can close to pause reading, the held markers,
/// and a background queue that runs only when the test pumps it.
/// </summary>
public sealed class FakeWorkingFiles : IWorkingFiles
{
    private readonly FakeFileSystem _fileSystem;
    private readonly ConcurrentQueue<Func<CancellationToken, Task>> _queued = new();
    private readonly List<Task> _started = new();
    private TaskCompletionSource<bool>? _gate;

    public FakeWorkingFiles(FakeFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public int WaitCalls { get; private set; }
    public List<(ItemRef Item, bool Held)> HeldChanges { get; } = new();
    public int JobsQueued { get; private set; }
    public bool ReadingPaused => _gate != null;

    public string GetDiscFolder(DiscIdentity disc) => $@"C:\LocalData\work\{disc.Value}";

    public Task DeleteDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        _fileSystem.DeleteFolder(GetDiscFolder(disc), recursive: true);
        return Task.CompletedTask;
    }

    /// <summary>From now on, waits for reading to proceed do not complete until <see cref="ResumeReading"/>.</summary>
    public void PauseReading() => _gate ??= new TaskCompletionSource<bool>();

    public void ResumeReading()
    {
        var gate = _gate;
        _gate = null;
        gate?.TrySetResult(true);
    }

    public Task WaitUntilReadingMayProceedAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        WaitCalls++;
        return _gate?.Task ?? Task.CompletedTask;
    }

    public void SetHeld(ItemRef item, bool held) => HeldChanges.Add((item, held));

    public void QueueBackgroundWork(DiscIdentity disc, Func<CancellationToken, Task> job)
    {
        JobsQueued++;
        _queued.Enqueue(job);
    }

    /// <summary>Queued jobs are discarded unrun, as when a disc's working files are deleted.</summary>
    public void DropQueued() => _queued.Clear();

    /// <summary>Starts every queued job without waiting for any of them.</summary>
    public void StartQueued()
    {
        while (_queued.TryDequeue(out var job))
        {
            Task task;
            try
            {
                task = job(CancellationToken.None);
            }
            catch (Exception error)
            {
                task = Task.FromException(error);
            }

            lock (_started)
            {
                _started.Add(task);
            }
        }
    }

    /// <summary>
    /// Runs background work until nothing more happens. A job that is itself waiting (for example
    /// for the save folder to come back) is left waiting. Rethrows the error of a job that failed.
    /// </summary>
    public async Task SettleAsync()
    {
        for (var round = 0; round < 25; round++)
        {
            StartQueued();
            await Task.Yield();

            bool idle;
            lock (_started)
            {
                idle = _queued.IsEmpty && _started.All(t => t.IsCompleted);
            }

            if (idle)
            {
                break;
            }
        }

        Task? failed;
        lock (_started)
        {
            failed = _started.FirstOrDefault(t => t.IsFaulted);
        }

        if (failed != null)
        {
            await failed;
        }
    }
}

/// <summary>The context a handler's Process is given.</summary>
public sealed class FakeContext : IDiscHandlerContext
{
    public FakeContext(
        DiscIdentity discIdentity,
        DiscDescription description,
        ReadMode mode,
        IOpticalDrive drive,
        IDiscRecordStore discRecord,
        ILibrary library,
        IPresenceGuard presenceGuard)
    {
        DiscIdentity = discIdentity;
        Description = description;
        Mode = mode;
        Drive = drive;
        DiscRecord = discRecord;
        Library = library;
        PresenceGuard = presenceGuard;
    }

    public DiscIdentity DiscIdentity { get; }
    public DiscDescription Description { get; }
    public ReadMode Mode { get; }
    public IOpticalDrive Drive { get; }
    public IDiscRecordStore DiscRecord { get; }
    public ILibrary Library { get; }
    public IPresenceGuard PresenceGuard { get; }

    public int PartCompleteReports { get; private set; }

    public void ReportPartComplete() => PartCompleteReports++;
}
