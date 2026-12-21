using System.IO;
using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Platform;

/// <summary>
/// The mounted volume of a drive through the ordinary file system, reporting Windows error codes.
/// The root is a drive root such as <c>F:\</c> (or any folder, which the listing and reading
/// calls treat as the root).
/// </summary>
public static class VolumeFiles
{
    private const uint AttributeDirectory = 0x10;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindData
    {
        public uint Attributes;
        public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Reserved0;
        public uint Reserved1;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string FileName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string AlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint FindFirstFileW(string pattern, out FindData data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextFileW(nint find, out FindData data);

    [DllImport("kernel32.dll")]
    private static extern bool FindClose(nint find);

    public static DeviceResult<VolumeInfo?> VolumeInfo(string root)
    {
        NativeMethods.SuppressErrorDialogs();
        var label = new char[261];
        var fileSystem = new char[261];
        if (!NativeMethods.GetVolumeInformationW(root, label, label.Length, out var serial, out _, out _, fileSystem, fileSystem.Length))
        {
            var error = Marshal.GetLastWin32Error();
            return new DeviceResult<VolumeInfo?>(error == NativeMethods.ErrorUnrecognizedVolume ? 0 : error, null);
        }

        if (!NativeMethods.GetDiskFreeSpaceExW(root, out _, out var total, out _))
        {
            return new DeviceResult<VolumeInfo?>(Marshal.GetLastWin32Error(), null);
        }

        return new DeviceResult<VolumeInfo?>(
            0, new VolumeInfo(NativeMethods.Text(fileSystem), NativeMethods.Text(label), serial, (long)total));
    }

    public static DeviceResult<IReadOnlyList<DeviceDirectoryEntry>> ListDirectory(string root, string relativeDirectory, CancellationToken cancellationToken)
    {
        var folder = relativeDirectory.Length == 0 ? root : Join(root, relativeDirectory);
        var find = FindFirstFileW(Extended(Join(folder, "*")), out var data);
        if (find == -1)
        {
            var error = Marshal.GetLastWin32Error();
            // An empty root has no "." entry, so the search finds nothing at all.
            return error == NativeMethods.ErrorFileNotFound && relativeDirectory.Length == 0
                ? new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(0, [])
                : new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(error, null);
        }

        try
        {
            var entries = new List<DeviceDirectoryEntry>();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (data.FileName is "." or "..")
                {
                    continue;
                }

                var isFolder = (data.Attributes & AttributeDirectory) != 0;
                var size = isFolder ? 0 : ((long)data.SizeHigh << 32) | data.SizeLow;
                entries.Add(new DeviceDirectoryEntry(data.FileName, size, isFolder));
            }
            while (FindNextFileW(find, out data));

            var end = Marshal.GetLastWin32Error();
            return end == NativeMethods.ErrorNoMoreFiles
                ? new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(0, entries)
                : new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(end, null);
        }
        finally
        {
            FindClose(find);
        }
    }

    public static DeviceResult<byte[]> ReadFile(string root, string relativePath, long offset, int count, CancellationToken cancellationToken)
    {
        using var file = NativeMethods.CreateFileW(
            Extended(Join(root, relativePath)),
            NativeMethods.GenericRead,
            NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete,
            0, NativeMethods.OpenExisting, 0, 0);
        if (file.IsInvalid)
        {
            return new DeviceResult<byte[]>(Marshal.GetLastWin32Error(), null);
        }

        try
        {
            var buffer = new byte[count];
            var done = 0;
            while (done < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = RandomAccess.Read(file, buffer.AsSpan(done), offset + done);
                if (read == 0)
                {
                    break;
                }

                done += read;
            }

            return new DeviceResult<byte[]>(0, done == count ? buffer : buffer[..done]);
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            return new DeviceResult<byte[]>(FileSystemErrors.Win32Code(error), null);
        }
    }

    private static string Join(string folder, string name) => folder.TrimEnd('\\') + "\\" + name;

    private static string Extended(string path)
        => path.Length > 2 && path[1] == ':' ? @"\\?\" + path : path;
}
