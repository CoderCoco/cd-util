using CdUtil.Core.Contracts;

namespace CdUtil.Core.DriveAccess;

/// <summary>
/// Outcome of one request to the Windows device layer: the Windows error code (0 on success)
/// and, on success, the value. The device layer never interprets a failure.
/// </summary>
public readonly record struct DeviceResult<T>(int ErrorCode, T? Value)
{
    public bool Succeeded => ErrorCode == 0;
}

/// <summary>
/// The drive's answer to the capabilities question: its best read speed in kB/s, or null with
/// <see cref="WhyUnknown"/> saying what the answer lacked.
/// </summary>
public sealed record BestReadSpeedAnswer(int? KbPerSec, string? WhyUnknown);

/// <summary>Which of a mode page's values a MODE SENSE asks for.</summary>
public enum ModePageValues
{
    Current,
    Changeable,
    Default,
}

/// <summary>
/// The drive's read error recovery page (MMC mode page 01h), from its page code byte on, or null
/// with <see cref="WhyUnknown"/> saying what the answer lacked.
/// </summary>
public sealed record ModePageAnswer(byte[]? Page, string? WhyUnknown);

/// <summary>
/// One optical drive as Windows currently reports it. Strings come from the storage device
/// descriptor, trimmed; <see cref="SerialNumber"/> is null when the device reports none.
/// <see cref="MediaPresent"/> is whether the drive reports that it holds a disc.
/// <see cref="DevicePath"/> names this attachment of the device to the device layer.
/// </summary>
public sealed record AttachedOpticalDevice(
    string DevicePath,
    char Letter,
    string Vendor,
    string Product,
    string FirmwareRevision,
    string? SerialNumber,
    bool MediaPresent);

/// <summary>One entry of one directory of the mounted volume: its name (no path), size and kind.</summary>
public sealed record DeviceDirectoryEntry(string Name, long SizeBytes, bool IsFolder);

/// <summary>
/// The raw Windows device layer beneath Drive access: enumeration, device-change
/// notifications and opening a device. It returns Windows error codes and classifies nothing,
/// so that classification, timeouts, probing, drive keys and presence events are decided above
/// it and can be tested against a fake.
/// </summary>
public interface IOpticalDeviceLayer
{
    /// <summary>Every optical drive Windows reports right now, each with its current media state.</summary>
    Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateAsync(CancellationToken cancellationToken);

    /// <summary>Opens the device for requests.</summary>
    Task<DeviceResult<IOpticalDeviceHandle>> OpenAsync(string devicePath, CancellationToken cancellationToken);

    /// <summary>
    /// Raised for every Windows device-change message that may concern an optical drive (volume
    /// arrival or removal, CD-ROM device interface arrival or removal). It carries no detail:
    /// the listener enumerates to find out what changed. One transition may raise it more than once.
    /// </summary>
    event EventHandler? DeviceChangeNotified;
}

/// <summary>
/// An open optical device. Every request completes with a Windows error code; a request whose
/// cancellation token is cancelled is cancelled at the device and completes with an error code.
/// Sector numbers are logical block addresses (sector 0 is at 00:02:00).
/// </summary>
public interface IOpticalDeviceHandle : IDisposable
{
    /// <summary>False once the handle can no longer be used (the device it was opened on went away).</summary>
    bool IsValid { get; }

    /// <summary>The drive's full table of contents response (READ TOC format 2: header, then 11-byte descriptors), as returned.</summary>
    Task<DeviceResult<byte[]>> ReadFullTocAsync(CancellationToken cancellationToken);

    /// <summary>The CD-Text packs the drive returned (18 bytes each, response header removed); empty when it returned none.</summary>
    Task<DeviceResult<byte[]>> ReadCdTextPacksAsync(CancellationToken cancellationToken);

    /// <summary>One raw read of <paramref name="sectorCount"/> audio sectors, 2352 bytes each.</summary>
    Task<DeviceResult<byte[]>> ReadRawAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken);

    /// <summary>Requests a read speed; the value says whether the drive accepted it.</summary>
    Task<DeviceResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken);

    /// <summary>The drive's stated fastest read speed for the loaded disc in kB/s; a null value with no error means the drive did not say.</summary>
    Task<DeviceResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DeviceResult<int?>(0, null));

    /// <summary>The maximum read speed in the drive's capabilities record (MMC mode page 2Ah). An error code means Windows did not carry the question.</summary>
    Task<DeviceResult<BestReadSpeedAnswer>> GetBestReadSpeedAsync(CancellationToken cancellationToken);

    /// <summary>The read error recovery page. An error code means Windows did not carry the question.</summary>
    Task<DeviceResult<ModePageAnswer>> ReadErrorRecoveryPageAsync(ModePageValues values, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceResult<ModePageAnswer>(0, new ModePageAnswer(null, "not supported")));

    /// <summary>
    /// Sets the read error recovery page, without saving it in the drive. The value is null when the
    /// drive took it, and otherwise says why not.
    /// </summary>
    Task<DeviceResult<string?>> WriteErrorRecoveryPageAsync(byte[] page, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceResult<string?>(0, "not supported"));

    /// <summary>The media catalog number (READ SUB-CHANNEL format 02h); a null value with no error means the disc carries none.</summary>
    Task<DeviceResult<string?>> ReadMediaCatalogNumberAsync(CancellationToken cancellationToken);

    /// <summary>A track's ISRC (READ SUB-CHANNEL format 03h); a null value with no error means the track carries none.</summary>
    Task<DeviceResult<string?>> ReadTrackIsrcAsync(int trackNumber, CancellationToken cancellationToken);

    /// <summary>Asks the drive to open its tray. Returns the Windows error code, 0 on success.</summary>
    Task<int> EjectAsync(CancellationToken cancellationToken);

    /// <summary>Volume information as Windows reports it; success with a null value when Windows mounts no volume.</summary>
    Task<DeviceResult<VolumeInfo?>> ReadVolumeInfoAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The entries directly inside one directory of the mounted volume.
    /// <paramref name="relativeDirectory"/> is relative to the volume root, written with
    /// backslashes, and empty for the root itself.
    /// </summary>
    Task<DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>> ListDirectoryAsync(string relativeDirectory, CancellationToken cancellationToken);

    /// <summary>Bytes of a file on the mounted volume, by path relative to the volume root.</summary>
    Task<DeviceResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken);
}
