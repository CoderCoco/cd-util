using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// The real file system, for local and save folders. Long paths work. Optical drives are left
/// out of the volume list: only Drive access talks to them.
/// </summary>
public sealed class WindowsFileSystem : IFileSystem, IDisposable
{
    private const uint MoveReplaceExisting = 0x1;
    private const uint MoveWriteThrough = 0x8;

    private readonly object _gate = new();
    private readonly DeviceNotifications? _given;
    private DeviceNotifications? _subscribedTo;
    private EventHandler? _volumesChanged;

    public WindowsFileSystem(DeviceNotifications? notifications = null) => _given = notifications;

    // @spec LIB-076
    public event EventHandler? VolumesChanged
    {
        add
        {
            lock (_gate)
            {
                _volumesChanged += value;
                if (_subscribedTo is null)
                {
                    _subscribedTo = _given ?? DeviceNotifications.Shared;
                    _subscribedTo.Changed += OnDeviceChange;
                }
            }
        }

        remove
        {
            lock (_gate)
            {
                _volumesChanged -= value;
            }
        }
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public long GetFileSize(string path) => Guard(() => new FileInfo(path).Length, path);

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
        => Guard(() => Sorted(Directory.EnumerateFiles(folder, "*", Listing(recursive))), folder);

    public IReadOnlyList<string> ListFolders(string folder)
        => Guard(() => Sorted(Directory.EnumerateDirectories(folder, "*", Listing(false))), folder);

    public void CreateFolder(string path) => Guard(() => { Directory.CreateDirectory(path); }, path);

    public void DeleteFolder(string path, bool recursive) => Guard(() => Directory.Delete(path, recursive), path);

    public void DeleteFile(string path) => Guard(() => File.Delete(path), path);

    public Stream OpenRead(string path)
        => Guard<Stream>(
            () => new GuardedStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), path),
            path);

    // Unbuffered, so that written bytes are with Windows and a full disk fails the write itself.
    public Stream OpenWrite(string path, WriteMode mode)
        => Guard<Stream>(
            () => new GuardedStream(
                new FileStream(
                    path,
                    mode == WriteMode.Create ? FileMode.Create : FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.Read,
                    bufferSize: 0),
                path),
            path);

    // @spec REC-003, RIP-062, LIB-040
    public async Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream is not GuardedStream opened)
        {
            throw new ArgumentException("The stream was not opened by this file system.", nameof(stream));
        }

        var file = opened.Inner;
        try
        {
            await Task.Run(() => file.Flush(flushToDisk: true), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw FileSystemErrors.From(error, file.Name);
        }
    }

    // @spec REC-003, RIP-063, LIB-040, LIB-042
    public void MoveFile(string sourcePath, string destinationPath, bool replace)
        => Move(sourcePath, destinationPath, MoveWriteThrough | (replace ? MoveReplaceExisting : 0));

    // Without MOVEFILE_COPY_ALLOWED a move is a rename within one volume or nothing.
    public void MoveFolder(string sourcePath, string destinationPath)
        => Move(sourcePath, destinationPath, MoveWriteThrough);

    // @spec LIB-071, LIB-072, LIB-073
    public IReadOnlyList<AttachedVolume> ListVolumes()
    {
        var mask = NativeMethods.GetLogicalDrives();
        return Enumerable.Range(0, 26)
            .Where(i => (mask & (1u << i)) != 0)
            .Select(i => VolumeAt((char)('A' + i)))
            .OfType<AttachedVolume>()
            .ToArray();
    }

    // @spec LIB-063, RIP-102, SES-006
    public AttachedVolume? GetVolume(string path)
    {
        var plain = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        return plain.Length >= 2 && plain[1] == ':' && char.IsAsciiLetter(plain[0])
            ? VolumeAt(char.ToUpperInvariant(plain[0]))
            : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_subscribedTo is not null)
            {
                _subscribedTo.Changed -= OnDeviceChange;
                _subscribedTo = null;
            }
        }
    }

    private void OnDeviceChange(DeviceChange change)
    {
        if (change.IsVolume)
        {
            _volumesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static AttachedVolume? VolumeAt(char letter)
    {
        var root = letter + @":\";
        if (NativeMethods.GetDriveTypeW(root) is NativeMethods.DriveNoRootDir or NativeMethods.DriveCdRom)
        {
            return null;
        }

        NativeMethods.SuppressErrorDialogs();
        var label = new char[261];
        var fileSystem = new char[261];
        return NativeMethods.GetVolumeInformationW(root, label, label.Length, out var serial, out _, out _, fileSystem, fileSystem.Length)
            && NativeMethods.GetDiskFreeSpaceExW(root, out var free, out var total, out _)
                ? new AttachedVolume(letter, serial, NativeMethods.Text(label), (long)free, (long)total)
                : null;
    }

    private static EnumerationOptions Listing(bool recursive)
        => new()
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            MatchType = MatchType.Win32,
            RecurseSubdirectories = recursive,
        };

    private static IReadOnlyList<string> Sorted(IEnumerable<string> paths)
        => paths.Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private static void Move(string source, string destination, uint flags)
    {
        if (NativeMethods.MoveFileExW(Extended(source), Extended(destination), flags))
        {
            return;
        }

        var code = Marshal.GetLastWin32Error();
        var error = new IOException(
            $"{new Win32Exception(code).Message} : '{source}' -> '{destination}'", unchecked((int)0x80070000) | code);
        throw FileSystemErrors.From(error, source, destination);
    }

    /// <summary>MoveFileExW is called directly, so long paths need the prefix that System.IO adds itself.</summary>
    private static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
            : @"\\?\" + full;
    }

    private static void Guard(Action action, params string[] paths)
        => Guard(
            () =>
            {
                action();
                return 0;
            },
            paths);

    private static T Guard<T>(Func<T> action, params string[] paths)
    {
        try
        {
            return action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw FileSystemErrors.From(error, paths);
        }
    }
}
