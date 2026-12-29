using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

internal sealed class FakeRipPipeline : IRipPipeline
{
    public IReadOnlyList<string> AsReadFiles(DiscIdentity disc, int track, RebuiltInfo rebuilt) => Array.Empty<string>();
    public string AttemptClip(DiscIdentity disc, int track, int attempt, RecoveredRegion place) => "";
    public Task UseAttemptAsync(DiscIdentity disc, int track, int? attempt, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<int?> UseGuessAsync(DiscIdentity disc, int track, TrackStretch part, bool marked, GuessKind kind, CancellationToken cancellationToken) => Task.FromResult<int?>(null);
    public Task<bool> LearnSoundAsync(DiscIdentity disc, IProgress<double> progress, CancellationToken cancellationToken) => Task.FromResult(false);
    public int SongsToLearnFrom(DiscIdentity disc) => 0;
    public bool HasLearnt(DiscIdentity disc) => false;
    public Task TakeOutGuessAsync(DiscIdentity disc, int track, TrackStretch part, CancellationToken cancellationToken) => Task.CompletedTask;
    public string GuessClip(DiscIdentity disc, int track, TrackStretch part) => "";
    public void DropGuesses(DiscIdentity disc, int track) { }

    public Task<RetryResult> RepairAgainAsync(DiscIdentity disc, IProgress<RetryProgress>? progress, CancellationToken cancellationToken)
        => Task.FromResult(new RetryResult(RetryOutcome.Failed));

    public Task EndReadingEarlyAsync(DiscIdentity disc) => Task.CompletedTask;

    public Task PassAsync(DiscIdentity disc, int track, PassRequest what) => Task.CompletedTask;

    public Task<CleaningAsk> SetAsideToCleanAsync(DiscIdentity disc, CancellationToken cancellationToken)
        => Task.FromResult(new CleaningAsk(true, Array.Empty<int>(), Array.Empty<int>()));

    public Task FlagUnsettledAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    private readonly List<string>? _log;

    public FakeRipPipeline(List<string>? log = null) => _log = log;

    public List<IDiscHandlerContext> Contexts { get; } = new();

    public PartReadResult Result { get; set; } = new(PartReadEnd.PartRead, null);

    public Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        Contexts.Add(context);
        _log?.Add("rip");
        return Task.FromResult(Result);
    }

    public Task QueueUnplacedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task TryFailedTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class FakeFileDiscCopy : IFileDiscCopy
{
    private readonly List<string>? _log;

    public FakeFileDiscCopy(List<string>? log = null) => _log = log;

    public List<IDiscHandlerContext> Contexts { get; } = new();

    public PartReadResult Result { get; set; } = new(PartReadEnd.PartRead, null);

    public Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        Contexts.Add(context);
        _log?.Add("copy");
        return Task.FromResult(Result);
    }

    public Task QueueUnplacedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class FakeDiagnostics : IDiagnostics
{
    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public List<string> Lines { get; } = new();

    public List<ProblemReportRequest> Reports { get; } = new();

    public string ReportsFolder => @"C:\fake\reports";

    public string LogFolder => @"C:\fake\logs";

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
        => Lines.Add($"{level} {component} {disc?.Value} {message}");

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
    {
        Reports.Add(request);
        return Task.FromResult($@"C:\fake\reports\report-{Reports.Count}.txt");
    }

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
        => Task.FromResult(string.Empty);

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

/// <summary>An in-memory disc record that counts what is created in it.</summary>
internal sealed class FakeDiscRecordStore : IDiscRecordStore
{
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();

    public List<NewDiscRecord> Created { get; } = new();

    public List<ProblemEntry> ProblemEntries { get; } = new();

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity) => _entries.GetValueOrDefault(identity);

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
    {
        Created.Add(newDisc);
        var parts = newDisc.Parts
            .Select(p => new DiscPart(
                p.Kind,
                p.Items.Select(i => new DiscItem(i.TrackNumber, i.DiscPath, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false)).ToList(),
                new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false),
                null))
            .ToList();
        var entry = new DiscRecordEntry(
            newDisc.Identity, newDisc.FirstInserted, newDisc.Description, DiscState.Reading, newDisc.VerifyOn,
            false, parts, newDisc.SaveFolder, Array.Empty<string>(), null);
        _entries[newDisc.Identity] = entry;
        return Task.FromResult(entry);
    }

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        var entry = change(_entries[identity]);
        _entries[identity] = entry;
        return Task.FromResult(entry);
    }

    public IReadOnlyList<DiscRecordEntry> GetReading() => _entries.Values.Where(e => e.State == DiscState.Reading).ToList();

    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead() => Array.Empty<DiscRecordEntry>();

    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer() => Array.Empty<DiscRecordEntry>();

    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => _entries.Values.Where(e => e.Problem is not null).ToList();

    public IReadOnlyList<ProblemEntry> GetProblemEntries() => ProblemEntries.ToList();

    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder) => null;

    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation() => Array.Empty<DiscRecordEntry>();

    public IReadOnlyList<DiscRecordEntry> GetFinished() => _entries.Values.Where(e => e.State == DiscState.Finished).ToList();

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

/// <summary>A library that is only ever passed along to handlers.</summary>
internal sealed class FakeLibrary : ILibrary
{
#pragma warning disable CS0067 // events are part of the contract; this fake never raises them
    public event EventHandler<SaveFolder>? SaveFolderReachable;
    public event EventHandler<SaveFolder>? FreeSpaceIncreased;
    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;
#pragma warning restore CS0067

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("Disc handlers places nothing in the library.");

    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("Disc handlers places nothing in the library.");

    public Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken)
        => throw new NotSupportedException("Disc handlers rewrites nothing in the library.");

    public Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken)
        => throw new NotSupportedException("Disc handlers renames nothing in the library.");

    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken)
        => Task.FromResult(new RoomCheck(true, 0, long.MaxValue));

    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes)
    {
    }

    public void ReleaseReservation(DiscIdentity disc)
    {
    }

    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken)
        => Task.FromResult(new SaveFolderSpace(true, "SAVE", long.MaxValue, 999));

    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken) => Task.FromResult(true);
}
