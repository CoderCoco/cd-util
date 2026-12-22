using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed class FakeLibrary : ILibrary, ISaveRoom
{
    private readonly List<string> _log;

    public FakeLibrary(List<string> log) => _log = log;

    /// <summary>The answer to the next room checks.</summary>
    public RoomCheck Room { get; set; } = new(true, 700_000_000, 50_000_000_000);

    public List<(SaveFolder SaveFolder, DiscDescription Description)> RoomChecks { get; } = new();

    /// <summary>The output formats given with each room check, and with each space estimate.</summary>
    public List<OutputFormats> RoomFormats { get; } = new();

    public List<OutputFormats> SpaceFormats { get; } = new();

    public SaveFolderSpace Space { get; set; } = new(true, "MUSIC", 50_000_000_000, 111);

    public HashSet<SaveFolder> Unreachable { get; } = new();

    /// <summary>The folders asked about for reachability, in order.</summary>
    public List<SaveFolder> ReachableChecks { get; } = new();

    /// <summary>Folders whose volume has no room for any file at all.</summary>
    public HashSet<SaveFolder> Full { get; } = new();

    /// <summary>Set by the harness: how many of a disc's files are waiting to be placed.</summary>
    public Func<DiscIdentity, int> WaitingFiles { get; set; } = _ => 0;

    public Task<bool> HasRoomForWaitingFilesAsync(DiscIdentity disc, SaveFolder saveFolder, CancellationToken cancellationToken) =>
        Task.FromResult(!Full.Contains(saveFolder) || WaitingFiles(disc) == 0);

    public List<DiscIdentity> Reserved { get; } = new();

    public List<DiscIdentity> Released { get; } = new();

    public int StartCalls { get; private set; }

    public event EventHandler<SaveFolder>? SaveFolderReachable;
    public event EventHandler<SaveFolder>? FreeSpaceIncreased;
    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _log.Add("Library.Start");
        StartCalls++;
        return Task.CompletedTask;
    }

    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken)
    {
        RoomFormats.Add(formats);
        _log.Add("Library.CheckRoom");
        RoomChecks.Add((saveFolder, description));
        return Task.FromResult(Room);
    }

    /// <summary>The discs whose room was checked for starting over.</summary>
    public List<DiscIdentity> StartOverChecks { get; } = new();

    /// <summary>When set, the next room check for starting over waits for it.</summary>
    public TaskCompletionSource<RoomCheck>? HeldStartOverCheck { get; set; }

    public Task<RoomCheck> CheckRoomToStartOverAsync(DiscIdentity disc, SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken)
    {
        StartOverChecks.Add(disc);
        var room = CheckRoomAsync(saveFolder, description, claimedParts, formats, cancellationToken);
        return HeldStartOverCheck?.Task ?? room;
    }

    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes) => Reserved.Add(disc);

    public void ReleaseReservation(DiscIdentity disc) => Released.Add(disc);

    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken)
    {
        SpaceFormats.Add(formats);
        return Task.FromResult(Unreachable.Contains(saveFolder) ? new SaveFolderSpace(false, null, 0, 0) : Space);
    }

    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken)
    {
        ReachableChecks.Add(saveFolder);
        return Task.FromResult(!Unreachable.Contains(saveFolder));
    }

    public Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken) => throw NotSessionsJob();

    public void RaiseSaveFolderReachable(SaveFolder saveFolder) => SaveFolderReachable?.Invoke(this, saveFolder);

    public void RaiseFreeSpaceIncreased(SaveFolder saveFolder) => FreeSpaceIncreased?.Invoke(this, saveFolder);

    public void RaiseAlbumFolderSuffixed(DiscIdentity disc, string folderUsed) => AlbumFolderSuffixed?.Invoke(this, new AlbumFolderSuffixedEvent(disc, folderUsed));

    private static Exception NotSessionsJob() => new NotSupportedException("Session places, rewrites and renames nothing itself.");
}
