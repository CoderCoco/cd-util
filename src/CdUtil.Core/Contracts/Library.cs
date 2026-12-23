namespace CdUtil.Core.Contracts;

/// <summary>The two formats the app encodes a ripped track to. Serves RIP-083, LIB-002.</summary>
public enum AudioFormat
{
    Mp3,
    Flac,
}

/// <summary>
/// Which of the two formats are made from an audio CD's tracks: at least one. The setting, and
/// each started disc, holds one. Serves SES-142..147, REC-010, RIP-083, LIB-060, LIB-065.
/// </summary>
[Flags]
public enum OutputFormats
{
    Mp3 = 1,
    Flac = 2,
    Both = Mp3 | Flac,
}

public static class OutputFormatsExtensions
{
    public static bool Includes(this OutputFormats formats, AudioFormat format) =>
        (formats & (format == AudioFormat.Mp3 ? OutputFormats.Mp3 : OutputFormats.Flac)) != 0;
}

/// <summary>
/// Kinds of library error. <see cref="SaveGone"/> and <see cref="SaveFull"/> are not failures of
/// the work being done; <see cref="PathTooLong"/> is the refusal of a placement whose path
/// cannot be made to fit. Serves LIB-029, LIB-074, LIB-075, RIP-088, RIP-089, COPY-043, COPY-044.
/// </summary>
public enum LibraryErrorKind
{
    SaveGone,
    SaveFull,
    PathTooLong,
    /// <summary>The file to be changed is not in the save folder.</summary>
    Missing,
    Other,
}

/// <summary>A library error with its technical detail. Serves LIB-029, LIB-074, LIB-075, DIAG-009.</summary>
public sealed record LibraryError(LibraryErrorKind Kind, string Detail);

/// <summary>
/// Request to place one encoded file of a ripped track. Library reads the naming result current
/// for the disc inside its one-at-a-time sequence for that disc, hands it to
/// <see cref="TagBeforePlacing"/> (null while the name is unknown) so the local file is tagged
/// with it, and then places the file at the path that result gives.
/// Serves RIP-086, RIP-092, LIB-002, LIB-004..006, LIB-037, LIB-040, NAME-061.
/// </summary>
public sealed record PlaceRippedTrackRequest(
    DiscIdentity Disc,
    int TrackNumber,
    AudioFormat Format,
    string LocalFilePath,
    Func<NamingResult?, CancellationToken, Task> TagBeforePlacing);

/// <summary>
/// The names a copied audio file that has names is placed under, as chosen by the requester.
/// A null <see cref="DiscFolderNumber"/> means no <c>Disc N</c> folder.
/// Serves COPY-040, COPY-047, COPY-048, LIB-003, LIB-004, LIB-009.
/// </summary>
public sealed record CopiedFileNames(string AlbumArtistFolder, string Album, int? TrackNumber, string Title, int? DiscFolderNumber);

/// <summary>
/// Request to place one copied audio file. With <see cref="Names"/> it goes to the format tree
/// for its type; without, under <c>Discs\&lt;disc label&gt;\</c> keeping its path on the disc.
/// Serves COPY-040, COPY-041, LIB-003, LIB-007, LIB-008, LIB-038, LIB-044.
/// </summary>
public sealed record PlaceCopiedFileRequest(DiscIdentity Disc, string DiscPath, string LocalFilePath, CopiedFileNames? Names);

/// <summary>
/// What one file of the audio-file part, identified by its path on the disc, is renamed to.
/// Serves LIB-054, NAME-085.
/// </summary>
public sealed record RenamedFile(string DiscPath, int? TrackNumber, string Title);

/// <summary>
/// Result of a placement: the file's tree and path relative to the save folder, or the error.
/// Serves LIB-010, LIB-029, LIB-040, LIB-074, LIB-075.
/// </summary>
public sealed record PlacementResult(LibraryFile? Placed, LibraryError? Error);

/// <summary>Space a disc is estimated to need, with what is free after reservations. Serves LIB-060..063, LIB-067, LIB-068, SES-041.</summary>
public sealed record RoomCheck(bool HasRoom, long NeededBytes, long FreeBytes);

/// <summary>
/// What is shown about a save folder: whether it is reachable, its volume label, free space and
/// the estimate of discs remaining. Serves LIB-065, LIB-066, LIB-071, SES-008, UI-013, UI-021.
/// </summary>
public sealed record SaveFolderSpace(bool Reachable, string? VolumeLabel, long FreeBytes, int EstimatedDiscsRemaining);

/// <summary>Raised when a numeric suffix was added to a disc's album folder. Serves LIB-034, SES-076.</summary>
public sealed record AlbumFolderSuffixedEvent(DiscIdentity Disc, string FolderUsed);

/// <summary>
/// Library: the only component that writes to the save folder. Operations for one disc run one
/// at a time. It does not queue writes; callers hold work and retry on its events.
/// Serves LIB-001..077.
/// </summary>
public interface ILibrary : ISaveRoom
{
    /// <summary>
    /// Called at app start: removes stale <c>.part</c> files and recomputes reservations.
    /// Serves LIB-043, LIB-064, SES-124.
    /// </summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>Serves LIB-002, LIB-004..006, LIB-020..041, RIP-092.</summary>
    Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken);

    /// <summary>Serves LIB-003, LIB-004, LIB-007..009, LIB-020..041, LIB-044.</summary>
    Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Rewrites a library file for a tag change: copies it to a <c>.part</c> file beside it,
    /// gives that copy's path to <paramref name="changeCopy"/>, and renames the copy over the
    /// original. Null on success. Serves LIB-042, NAME-064.
    /// </summary>
    Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a part's files to the paths a naming result gives. For the audio-file part,
    /// <paramref name="files"/> gives each file's number and title; it is null for the
    /// audio-track part. Null on success. Serves LIB-050..054, NAME-060, NAME-065.
    /// </summary>
    Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken);

    /// <summary>
    /// Renames a ripped track's files to carry the damage marker or not. Null on success.
    /// Serves LIB-082.
    /// </summary>
    Task<LibraryError?> MarkTrackAsync(
        DiscIdentity disc, int trackNumber, string suffix, string title, CancellationToken cancellationToken) =>
        Task.FromResult<LibraryError?>(null);

    /// <summary>
    /// Whether there is room on a save folder's volume for a disc claimed for the given parts,
    /// counting current reservations; ripping again is estimated the same way, in full.
    /// Serves LIB-060, LIB-061, LIB-063, LIB-067, LIB-068, SES-030, SES-041, SES-051, SES-147.
    /// </summary>
    Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="CheckRoomAsync"/> for a started disc about to be started over: its own
    /// reservation, which the new one replaces, is not counted against it. Serves SES-150.
    /// </summary>
    Task<RoomCheck> CheckRoomToStartOverAsync(DiscIdentity disc, SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken) =>
        CheckRoomAsync(saveFolder, description, claimedParts, formats, cancellationToken);

    /// <summary>Holds a started disc's estimate as a reservation. Serves LIB-062.</summary>
    void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes);

    /// <summary>Releases a disc's reservation when it completes or is set aside. Serves LIB-062, SES-106.</summary>
    void ReleaseReservation(DiscIdentity disc);

    /// <summary>Discs remaining is estimated for the given formats. Serves LIB-065, LIB-066, LIB-071..073, LIB-080.</summary>
    Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken);

    /// <summary>Serves LIB-071..073, SES-009, SES-112.</summary>
    Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken);

    /// <summary>Raised when a save folder becomes reachable again, after its stale <c>.part</c> files are gone. Serves LIB-043, LIB-076.</summary>
    event EventHandler<SaveFolder>? SaveFolderReachable;

    /// <summary>Raised when free space on a save folder's volume increases. Serves LIB-077, SES-042.</summary>
    event EventHandler<SaveFolder>? FreeSpaceIncreased;

    /// <summary>Serves LIB-034.</summary>
    event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;
}
