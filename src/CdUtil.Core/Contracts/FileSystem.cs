namespace CdUtil.Core.Contracts;

/// <summary>
/// Why a file operation failed, as far as the caller must tell apart: the volume is not
/// there, the volume is full, or anything else. Serves LIB-074, LIB-075, RIP-095, RIP-102.
/// </summary>
public enum FileFailureKind
{
    VolumeGone,
    VolumeFull,
    Other,
}

/// <summary>
/// Thrown by <see cref="IFileSystem"/> operations (and by streams it opened) when they fail, so
/// a fake can simulate a save drive or local disk that is gone or full.
/// Serves LIB-074, LIB-075, RIP-095.
/// </summary>
public sealed class FileSystemException : IOException
{
    public FileSystemException(FileFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public FileFailureKind Kind { get; }
}

/// <summary>
/// An attached volume: its drive letter, serial number, label and free space.
/// Serves LIB-070..073, LIB-063, LIB-065, RIP-102, SES-006.
/// </summary>
public sealed record AttachedVolume(char Letter, uint SerialNumber, string Label, long FreeBytes, long TotalBytes);

/// <summary>How a file is opened for writing. Serves RIP-064, RIP-065, LIB-040.</summary>
public enum WriteMode
{
    /// <summary>Create the file, replacing any existing one.</summary>
    Create,

    /// <summary>Open an existing file (or create it) keeping its content, for appending, overwriting in place or truncating.</summary>
    OpenOrCreate,
}

/// <summary>
/// The file system as the app uses it, for the local data folder and for the save folder
/// alike. All paths are absolute. Failures are thrown as <see cref="FileSystemException"/>.
/// Serves REC-003, REC-004, RIP-062..064, LIB-040..043, LIB-070..077, COPY-012, DIAG-011,
/// SES-006.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    long GetFileSize(string path);

    /// <summary>Files directly in a folder, or in it and every folder beneath when <paramref name="recursive"/>.</summary>
    IReadOnlyList<string> ListFiles(string folder, bool recursive);

    /// <summary>Folders directly in a folder.</summary>
    IReadOnlyList<string> ListFolders(string folder);

    void CreateFolder(string path);

    /// <summary>Deletes a folder; with <paramref name="recursive"/> false it must be empty.</summary>
    void DeleteFolder(string path, bool recursive);
    void DeleteFile(string path);

    Stream OpenRead(string path);

    /// <summary>A seekable stream that can also be truncated with <see cref="Stream.SetLength"/>.</summary>
    Stream OpenWrite(string path, WriteMode mode);

    /// <summary>
    /// Flushes a stream opened by <see cref="OpenWrite"/> through to the device.
    /// Serves REC-003, RIP-062, LIB-040.
    /// </summary>
    Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken);

    /// <summary>
    /// Renames a file within one volume in a single step, replacing <paramref name="destinationPath"/>
    /// when <paramref name="replace"/>. Serves REC-003, RIP-063, LIB-040, LIB-042.
    /// </summary>
    void MoveFile(string sourcePath, string destinationPath, bool replace);

    /// <summary>Renames or moves a folder within one volume. Serves LIB-050.</summary>
    void MoveFolder(string sourcePath, string destinationPath);

    /// <summary>Every volume currently attached. Serves LIB-071..073.</summary>
    IReadOnlyList<AttachedVolume> ListVolumes();

    /// <summary>The volume a path is on, or null when no volume is attached there. Serves LIB-063, RIP-102, SES-006.</summary>
    AttachedVolume? GetVolume(string path);

    /// <summary>Raised when a volume is attached or removed. Serves LIB-076.</summary>
    event EventHandler? VolumesChanged;
}
