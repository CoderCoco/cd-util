namespace CdUtil.Core.Contracts;

/// <summary>
/// What identifies and describes one optical drive; also the Drive part of a disc description.
/// Serves DRIVE-001, DISC-001, DIAG-021.
/// </summary>
public sealed record DriveDetails(DriveKey DriveKey, char Letter, string Vendor, string Product, string FirmwareRevision) : Kept;

/// <summary>One entry of the drive list. Serves DRIVE-001, UI-010.</summary>
public sealed record OpticalDriveInfo(DriveDetails Details, bool MediaPresent);

/// <summary>
/// Classification of a failed drive operation. <see cref="DriveGone"/>, <see cref="MediaGone"/>
/// and <see cref="Unresponsive"/> are the three forms of a drop; <see cref="Unreadable"/> is the
/// only one that says something about the disc surface. Serves DRIVE-040..044.
/// </summary>
public enum DriveFailureKind
{
    DriveGone,
    MediaGone,
    Unresponsive,
    Unreadable,
    Failed,
}

/// <summary>What the probe made immediately after a failure found. Serves DRIVE-045, DRIVE-046.</summary>
public enum DriveProbeResult
{
    DriveNotAttached,
    NoMedia,
    HealthCheckFailed,
    HealthCheckSucceeded,
}

/// <summary>
/// A reported drive failure: its classification, the original Windows error code and the probe
/// result. Serves DRIVE-040..046, DIAG-005.
/// </summary>
public sealed record DriveFailure(DriveFailureKind Kind, int WindowsErrorCode, DriveProbeResult ProbeResult);

/// <summary>
/// Outcome of a drive operation: <see cref="Failure"/> is null on success, and then
/// <see cref="Value"/> holds the result. Serves DRIVE-020..029, DRIVE-040..046.
/// </summary>
public sealed record DriveResult<T>(T? Value, DriveFailure? Failure);

/// <summary>Audio-or-data type of a track. Serves DRIVE-020, DISC-024.</summary>
public enum TrackType
{
    Audio,
    Data,
}

/// <summary>
/// One track of the table of contents. <see cref="StartSector"/> uses the same sector
/// addressing as <see cref="IOpticalDrive.ReadAudioAsync"/>. Serves DRIVE-020.
/// </summary>
public sealed record TocTrack(int Number, int Session, TrackType Type, int StartSector, int LengthSectors) : Kept;

/// <summary>
/// One session of the table of contents: its number, first track, last track and lead-out
/// position. Serves DRIVE-020.
/// </summary>
public sealed record TocSession(int Number, int FirstTrack, int LastTrack, int LeadOutSector) : Kept;

/// <summary>
/// Full table of contents, decoded, plus the raw bytes the drive returned.
/// Serves DRIVE-020, DISC-001, DISC-010, DIAG-021.
/// </summary>
public sealed record TableOfContents(
    IReadOnlyList<TocSession> Sessions,
    IReadOnlyList<TocTrack> Tracks,
    byte[] RawBytes) : Kept;

/// <summary>
/// On-disc text as the drive returns it: undecoded CD-Text packs, or the explicit "none"
/// (<see cref="Present"/> false, <see cref="RawPacks"/> empty). Serves DRIVE-021.
/// </summary>
public sealed record RawCdText(bool Present, byte[] RawPacks);

/// <summary>Volume information as Windows reports it. Serves DRIVE-026, DISC-001, DISC-015, LIB-007.</summary>
public sealed record VolumeInfo(string FileSystem, string Label, uint SerialNumber, long TotalSizeBytes) : Kept;

/// <summary>
/// Answer to a volume-information request: the volume, or the explicit "no volume"
/// (<see cref="Mounted"/> false, <see cref="Volume"/> null). Serves DRIVE-026.
/// </summary>
public sealed record VolumeRead(bool Mounted, VolumeInfo? Volume);

/// <summary>One file or folder on the mounted volume. Serves DRIVE-027.</summary>
public sealed record DriveFileEntry(string RelativePath, long SizeBytes, bool IsFolder);

/// <summary>Raised when an optical drive becomes attached. Serves DRIVE-010, DRIVE-015.</summary>
public sealed record DriveArrivedEvent(DriveKey DriveKey, char Letter);

/// <summary>Raised when an optical drive stops being attached, with the letter it last had. Serves DRIVE-011, DRIVE-014.</summary>
public sealed record DriveLostEvent(DriveKey DriveKey, char Letter);

/// <summary>Raised when an attached drive begins reporting that it holds a disc. Serves DRIVE-012, DRIVE-015, DRIVE-047.</summary>
public sealed record MediaArrivedEvent(DriveKey DriveKey, char Letter);

/// <summary>Raised when an attached drive stops reporting a disc while remaining attached. Serves DRIVE-013, DRIVE-047.</summary>
public sealed record MediaRemovedEvent(DriveKey DriveKey, char Letter);

/// <summary>
/// Drive access as the rest of the app sees it: the drive list, selection by drive key, and
/// the four presence events (each raised at most once per actual transition).
/// Serves DRIVE-001..005, DRIVE-010..017, DRIVE-047.
/// </summary>
public interface IOpticalDrives
{
    /// <summary>Every optical drive Windows reports. Serves DRIVE-001.</summary>
    Task<IReadOnlyList<OpticalDriveInfo>> ListDrivesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The attached drive with this key, the last known letter breaking a tie between two
    /// drives sharing the key; null when it is not attached or cannot be told apart.
    /// Serves DRIVE-003, DRIVE-004, DRIVE-005.
    /// </summary>
    Task<OpticalDriveInfo?> FindAsync(DriveKey driveKey, char? lastKnownLetter, CancellationToken cancellationToken);

    /// <summary>
    /// Operations on the drive with this key. The device is opened afresh per operation as
    /// needed; an operation on a drive that is not attached fails as <see cref="DriveFailureKind.DriveGone"/>.
    /// Serves DRIVE-032, DRIVE-040.
    /// </summary>
    IOpticalDrive Open(DriveKey driveKey, char? lastKnownLetter);

    /// <summary>Gives every drive still held to a lower retry count its own back. Serves DRIVE-064.</summary>
    Task RestoreReadRetriesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    event EventHandler<DriveArrivedEvent>? DriveArrived;
    event EventHandler<DriveLostEvent>? DriveLost;
    event EventHandler<MediaArrivedEvent>? MediaArrived;
    event EventHandler<MediaRemovedEvent>? MediaRemoved;
}

/// <summary>
/// The operations of one optical drive. Every failure is classified by probing the drive
/// immediately afterwards. Reads time out after 30 seconds, other requests after 10.
/// Serves DRIVE-020..032, DRIVE-040..046.
/// </summary>
public interface IOpticalDrive
{
    DriveKey DriveKey { get; }

    /// <summary>Serves DRIVE-020.</summary>
    Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken);

    /// <summary>Serves DRIVE-021.</summary>
    Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Exactly 2352 bytes per requested sector, in disc order (16-bit little-endian stereo,
    /// 44.1 kHz). Requests over 26 sectors are split by the implementation.
    /// Serves DRIVE-022, DRIVE-023, DRIVE-030, DRIVE-043.
    /// </summary>
    Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken);

    /// <summary>The value says whether the drive accepted the speed. Serves DRIVE-024, RIP-050, RIP-051.</summary>
    Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken);

    /// <summary>The drive's fastest read speed for the loaded disc in kB/s; a null value with no failure means not known. Serves DRIVE-051, DRIVE-052, RIP-142.</summary>
    Task<DriveResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<int?>(null, null));

    /// <summary>The drive's best read speed in kB/s, whatever the disc or with none; a null value with no failure means not known. Serves DRIVE-053..055, RIP-142.</summary>
    Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Holds the drive's own retries of a sector it cannot read down to <paramref name="retries"/>.
    /// True when the drive now holds that count or fewer because of the app; false, with nothing
    /// else affected, when it will not or has no need to. Serves DRIVE-057..062.
    /// </summary>
    Task<bool> LimitReadRetriesAsync(int retries, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>Gives the drive back the retry count it had. Serves DRIVE-063.</summary>
    Task RestoreReadRetriesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// The disc's barcode (media catalog number) and the ISRC of one track. A request the drive
    /// refuses or does not answer is reported in the value, never as a failure. Serves DRIVE-070..074.
    /// </summary>
    Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken);

    /// <summary>Asks the drive to open its tray; null on success. Serves DRIVE-025, SES-074.</summary>
    Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken);

    /// <summary>Serves DRIVE-026.</summary>
    Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken);

    /// <summary>Every file and folder on the mounted volume. Serves DRIVE-027.</summary>
    Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken);

    /// <summary>Bytes of a file on the mounted volume. Serves DRIVE-028, DRIVE-030, DRIVE-043.</summary>
    Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken);

    /// <summary>Whether the drive currently answers a table-of-contents read. Serves DRIVE-029, DISC-050.</summary>
    Task<bool> CheckHealthAsync(CancellationToken cancellationToken);
}
