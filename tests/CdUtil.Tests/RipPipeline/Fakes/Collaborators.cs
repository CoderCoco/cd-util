using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>A disc record held in memory.</summary>
public sealed class FakeDiscRecordStore : IDiscRecordStore
{
    private readonly object _gate = new();
    private readonly Dictionary<DiscIdentity, DiscRecordEntry> _entries = new();
    private readonly Timeline _timeline;

    public FakeDiscRecordStore(Timeline timeline) => _timeline = timeline;

    public List<(int Seq, DiscRecordEntry Entry)> Updates { get; } = new();

    public void Put(DiscRecordEntry entry)
    {
        lock (_gate) _entries[entry.Identity] = entry;
    }

    public FakeDiscRecordStore Clone(Timeline timeline)
    {
        var copy = new FakeDiscRecordStore(timeline);
        lock (_gate)
            foreach (var entry in _entries.Values) copy.Put(entry);
        return copy;
    }

    private List<DiscRecordEntry> All(Func<DiscRecordEntry, bool> where)
    {
        lock (_gate) return _entries.Values.Where(where).ToList();
    }

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DiscRecordEntry? Get(DiscIdentity identity)
    {
        lock (_gate) return _entries.GetValueOrDefault(identity);
    }

    public bool IsFromNewerVersion(DiscIdentity identity) => false;

    public Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken)
        => throw new InvalidOperationException("The rip pipeline does not create disc entries.");

    /// <summary>Sees the entry and what it would become, before the change is made to it.</summary>
    public Action<DiscRecordEntry, DiscRecordEntry>? Changing { get; set; }

    public Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken)
    {
        if (Changing is { } seen && Get(identity) is { } current) seen(current, change(current));
        lock (_gate)
        {
            var entry = change(_entries[identity]);
            var items = entry.Parts.SelectMany(p => p.Items).ToList();
            var state = entry.Stage is not null ? DiscState.Reading
                : items.All(i => i.State is ItemState.Placed or ItemState.Unreadable or ItemState.Failed) ? DiscState.Finished
                : items.All(i => i.State is not (ItemState.Pending or ItemState.Reading)) ? DiscState.Read
                : DiscState.Reading;
            entry = entry with { State = state };
            _entries[identity] = entry;
            Updates.Add((_timeline.Next(), entry));
            return Task.FromResult(entry);
        }
    }

    public IReadOnlyList<DiscRecordEntry> GetReading() => All(e => e.State == DiscState.Reading);
    public IReadOnlyList<DiscRecordEntry> GetWithItemsRead() => All(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read)));
    public IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer() => All(_ => false);
    public IReadOnlyList<DiscRecordEntry> GetWithProblem() => All(e => e.Problem is not null);
    public IReadOnlyList<ProblemEntry> GetProblemEntries() => Array.Empty<ProblemEntry>();
    public DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder) => null;
    public IReadOnlyList<DiscRecordEntry> GetWithPendingOperation() => All(_ => false);
    public IReadOnlyList<DiscRecordEntry> GetFinished() => All(e => e.State == DiscState.Finished);
    public Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>A library that keeps the bytes it was given, and can fail or hold placements.</summary>
public sealed class FakeLibrary : ILibrary
{
    private readonly SemaphoreSlim _sequence = new(1, 1);
    private readonly InMemoryFileSystem _fs;
    private readonly Timeline _timeline;

    public FakeLibrary(InMemoryFileSystem fs, Timeline timeline)
    {
        _fs = fs;
        _timeline = timeline;
    }

    /// <summary>The naming result Library hands to the tag callback, as current at placement.</summary>
    public NamingResult? CurrentNaming { get; set; }
    public Func<PlaceRippedTrackRequest, LibraryErrorKind?>? Failure { get; set; }
    public Func<PlaceRippedTrackRequest, Task?>? Gate { get; set; }
    public bool Placing { get; private set; }

    public List<(int Seq, int Track, AudioFormat Format, LibraryErrorKind? Error)> Attempts { get; } = new();
    public Dictionary<(int Track, AudioFormat Format), byte[]> Files { get; } = new();

    public int Placements(int track, AudioFormat format)
    {
        lock (Attempts) return Attempts.Count(a => a.Track == track && a.Format == format && a.Error is null);
    }

    public static string PathFor(int track, AudioFormat format)
        => format == AudioFormat.Mp3 ? $@"MP3\Artist\Album\{track:00}.mp3" : $@"FLAC\Artist\Album\{track:00}.flac";

    public async Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken)
    {
        var hold = Gate?.Invoke(request);
        if (hold is not null) await hold.WaitAsync(cancellationToken);
        await _sequence.WaitAsync(cancellationToken);
        try
        {
            Placing = true;
            await request.TagBeforePlacing(CurrentNaming, cancellationToken);
            var error = Failure?.Invoke(request);
            lock (Attempts) Attempts.Add((_timeline.Next(), request.TrackNumber, request.Format, error));
            if (error is not null) return new PlacementResult(null, new LibraryError(error.Value, "Simulated: " + error));
            lock (Files) Files[(request.TrackNumber, request.Format)] = _fs.ReadAllBytes(request.LocalFilePath);
            var tree = request.Format == AudioFormat.Mp3 ? LibraryTree.Mp3 : LibraryTree.Flac;
            return new PlacementResult(new LibraryFile(tree, PathFor(request.TrackNumber, request.Format)), null);
        }
        finally
        {
            Placing = false;
            _sequence.Release();
        }
    }

    public void RaiseReachable(SaveFolder folder) => SaveFolderReachable?.Invoke(this, folder);
    public void RaiseFreeSpaceIncreased(SaveFolder folder) => FreeSpaceIncreased?.Invoke(this, folder);

    public event EventHandler<SaveFolder>? SaveFolderReachable;
    public event EventHandler<SaveFolder>? FreeSpaceIncreased;
    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed { add { } remove { } }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken) => Task.FromResult(new RoomCheck(true, 0, 1L << 40));
    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes) { }
    public void ReleaseReservation(DiscIdentity disc) { }
    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken) => Task.FromResult(new SaveFolderSpace(true, "Music", 1L << 40, 100));
    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken) => Task.FromResult(true);
}

public sealed class FakeNaming : INaming
{
    public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    private readonly FakeLibrary _library;

    public FakeNaming(FakeLibrary library) => _library = library;

    public List<(string Path, int Track, NamingResult? Result, bool DuringPlacement)> Tagged { get; } = new();

    public Task WriteTagsToEncodedFileAsync(string localFilePath, DiscIdentity disc, int trackNumber, NamingResult? result, CancellationToken cancellationToken)
    {
        lock (Tagged) Tagged.Add((localFilePath, trackNumber, result, _library.Placing));
        return Task.CompletedTask;
    }

    public Task BeginAsync(DiscIdentity disc, PartKind part, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task RetryAsync(RetryTrigger trigger, DiscIdentity? disc, CancellationToken cancellationToken) => Task.CompletedTask;
    public SuggestedText GetSuggestedText(DiscIdentity disc, PartKind part) => new(null, null);
    public Task<TextSearchResult> SearchAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null) => throw new InvalidOperationException();
    public Task<bool> ChooseAsync(DiscIdentity disc, PartKind part, NamingCandidate choice, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task<GivenName?> GiveNameToCopiedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task WriteTagsToCopiedFileAsync(string localFilePath, DiscIdentity disc, string discPath, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task UseThisNameAnywayAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, int? discNumber = null) => throw new InvalidOperationException();
    public Task WriteTagsToPlacedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken) => throw new InvalidOperationException();
    public Task FillInAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task CompletePendingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public event EventHandler<NamingChangedEvent>? NamingChanged { add { } remove { } }
}

/// <summary>"Encodes" by prefixing a marker to the audio, so results can be compared byte for byte.</summary>
public sealed class FakeFlacEncoder : IFlacEncoder
{
    private static readonly byte[] Marker = Encoding.ASCII.GetBytes("fLaC");
    private int _encodes;
    private int _decodes;

    public int Encodes => _encodes;
    public int Decodes => _decodes;
    public Func<Task?>? Gate { get; set; }

    /// <summary>Given the decode number (1-based), true makes that decode return different audio.</summary>
    public Func<int, bool>? CorruptDecode { get; set; }

    public static byte[] Payload(byte[] flac) => flac[Marker.Length..];

    public async Task EncodeAsync(Stream pcm, Stream flacOutput, CancellationToken cancellationToken)
    {
        var hold = Gate?.Invoke();
        if (hold is not null) await hold.WaitAsync(cancellationToken);
        Interlocked.Increment(ref _encodes);
        flacOutput.Write(Marker);
        await pcm.CopyToAsync(flacOutput, cancellationToken);
    }

    public Task DecodeAsync(Stream flac, Stream pcmOutput, CancellationToken cancellationToken)
    {
        var n = Interlocked.Increment(ref _decodes);
        var all = new MemoryStream();
        flac.CopyTo(all);
        var audio = Payload(all.ToArray());
        if (CorruptDecode?.Invoke(n) == true) audio[audio.Length / 2] ^= 0xFF;
        pcmOutput.Write(audio);
        return Task.CompletedTask;
    }
}

public sealed class FakeMp3Encoder : IMp3Encoder
{
    private int _encodes;

    public int Encodes => _encodes;
    public bool Fail { get; set; }

    public static byte[] Expected(int pcmLength) => Encoding.ASCII.GetBytes("MP3:" + pcmLength);

    public async Task EncodeAsync(Stream pcm, Stream mp3Output, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _encodes);
        if (Fail) throw new InvalidOperationException("Simulated MP3 encoder failure");
        var all = new MemoryStream();
        await pcm.CopyToAsync(all, cancellationToken);
        mp3Output.Write(Expected((int)all.Length));
    }
}

public sealed class RecordingEvents : IPipelineEvents
{
    public List<DiscIdentity> CleaningOffers { get; } = new();

    public void CleaningOffered(DiscIdentity disc) => CleaningOffers.Add(disc);

    public List<StageProgress> Stages { get; } = new();

    public void StageChanged(DiscIdentity disc, StageProgress progress)
    {
        lock (Stages)
        {
            Stages.Add(progress);
        }
    }

    private readonly Timeline _timeline;

    public RecordingEvents(Timeline timeline) => _timeline = timeline;

    private readonly List<(int Seq, string Kind, object? Data)> _all = new();

    private void Add(string kind, object? data)
    {
        lock (_all) _all.Add((_timeline.Next(), kind, data));
    }

    public IReadOnlyList<(int Seq, string Kind, object? Data)> Of(string kind)
    {
        lock (_all) return _all.Where(e => e.Kind == kind).ToList();
    }

    public IReadOnlyList<(int Track, ReadPass Pass, double Percent)> Progress
        => Of("Progress").Select(e => ((int, ReadPass, double))e.Data!).ToList();

    public IReadOnlyList<WaitingReason> PauseReasons => Of("Paused").Select(e => (WaitingReason)e.Data!).ToList();

    public IReadOnlyList<ReadSpeed> Speeds => Of("Speed").Select(e => (ReadSpeed)e.Data!).ToList();

    public void ItemProgress(ItemRef item, ReadPass pass, double percent) => Add("Progress", (item.TrackNumber!.Value, pass, percent));
    public void ReadSpeedMeasured(DiscIdentity disc, ReadSpeed speed) => Add("Speed", speed);
    public IReadOnlyList<Activity> Activities => Of("Activity").Select(e => (Activity)e.Data!).ToList();

    public void ActivityReported(DiscIdentity disc, Activity activity) => Add("Activity", activity);
    public void ReadingPaused(DiscIdentity disc, WaitingReason reason) => Add("Paused", reason);
    public void ReadingResumed(DiscIdentity disc) => Add("Resumed", disc);
    public void ItemEncoding(ItemRef item) => Add("Encoding", item);
    public void ItemFlagged(ItemRef item) => Add("Flagged", item);
    public void ItemFailed(ItemRef item, string detail) => Add("Failed", item);
    public void PlacementHeld(DiscIdentity disc, LibraryErrorKind reason) => Add("Held", reason);
    public void PlacementResumed(DiscIdentity disc) => Add("PlacementResumed", disc);
    public void PartComplete(DiscIdentity disc, PartKind part) => Add("PartComplete", (disc, part));
    public void ItemPlaced(DiscIdentity disc, ItemRef item) => Add("Placed", item);
    public void RipCheckChanged(DiscIdentity disc) => Add("RipCheckChanged", disc);
    public void FilesPartNeedsName(DiscIdentity disc) => Add("NeedsName", disc);
    public void ReadAgainGotNothing(DiscIdentity disc, int trackNumber) => Add("GotNothing", trackNumber);
}

public sealed class SilentDiagnostics : IDiagnostics
{
    public List<string> Messages { get; } = new();
    public void Log(LogLevel level, string component, DiscIdentity? disc, string message) => Messages.Add(message);
    public void LogAppStart(AppSettings settings) { }
    public void LogAppStop() { }
    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken) => Task.FromResult(@"C:\report.txt");
    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken) => Task.FromResult("");
    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken) => Task.CompletedTask;
    public string ReportsFolder => @"C:\reports";
    public string LogFolder => @"C:\logs";
}

public sealed class FakeSystemInfo : ISystemInfo
{
    public const string Data = @"C:\Users\test\AppData\Local\CdUtil";

    public string AppName => "CdUtil";
    public string AppVersion => "1.0.0";
    public string WindowsVersion => "Windows 11";
    public int LogicalProcessorCount { get; set; } = 4;
    public string UserProfileFolder => @"C:\Users\test";
    public string LocalDataFolder => Data;
}

/// <summary>A presence guard that answers from a queue, and Returned once the queue is empty.</summary>
public sealed class FakePresenceGuard : IPresenceGuard
{
    private readonly Timeline _timeline;

    public FakePresenceGuard(Timeline timeline) => _timeline = timeline;

    public List<int> Waits { get; } = new();
    public Queue<PresenceOutcome> Outcomes { get; } = new();
    public Action? OnWait { get; set; }

    public Task<PresenceOutcome> WaitForReturnAsync(CancellationToken cancellationToken)
    {
        Waits.Add(_timeline.Next());
        OnWait?.Invoke();
        // A runaway pipeline is stopped rather than left looping.
        if (Waits.Count > 100) return Task.FromResult(PresenceOutcome.GaveUp);
        return Task.FromResult(Outcomes.Count > 0 ? Outcomes.Dequeue() : PresenceOutcome.Returned);
    }

    public Task<bool> ConfirmDiscAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    public event EventHandler? Dropped { add { } remove { } }
}

public sealed class FakeContext : IDiscHandlerContext
{
    private readonly ScriptedDrive _drive;
    private int _completed;

    public FakeContext(DiscIdentity identity, ReadMode mode, ScriptedDrive drive, IDiscRecordStore record, ILibrary library, IPresenceGuard guard)
    {
        DiscIdentity = identity;
        Mode = mode;
        _drive = drive;
        DiscRecord = record;
        Library = library;
        PresenceGuard = guard;
    }

    public DiscIdentity DiscIdentity { get; }
    public DiscDescription Description => Describe(_drive);
    public ReadMode Mode { get; }
    public IOpticalDrive Drive => _drive;
    public IDiscRecordStore DiscRecord { get; }
    public ILibrary Library { get; }
    public IPresenceGuard PresenceGuard { get; }
    public int PartCompleteReports => _completed;

    public void ReportPartComplete() => Interlocked.Increment(ref _completed);

    public static DiscDescription Describe(ScriptedDrive drive) => new(
        new(GatherStatus.Gathered, new DriveDetails(drive.DriveKey, 'D', "ACME", "CD", "1.0"), null),
        new(GatherStatus.Absent, null, null),
        new(GatherStatus.Gathered, drive.Toc(), null),
        new(GatherStatus.Absent, null, null),
        new(GatherStatus.Absent, null, null));
}
