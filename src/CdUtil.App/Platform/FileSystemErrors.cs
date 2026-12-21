using System.IO;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>Sorts a failed file operation into "volume gone", "volume full" or anything else.</summary>
public static class FileSystemErrors
{
    private const int Win32Facility = unchecked((int)0x80070000);

    /// <summary>The Windows error code an I/O exception carries; its HResult when it carries none.</summary>
    public static int Win32Code(Exception error)
        => (error.HResult & unchecked((int)0xFFFF0000)) == Win32Facility ? error.HResult & 0xFFFF
            : error is UnauthorizedAccessException ? 5
            : error.HResult;

    /// <summary>
    /// The failure to throw for an operation on these paths. Removal shows up with many different
    /// codes, so a path whose drive is no longer there also counts as the volume being gone.
    /// </summary>
    // @spec LIB-074, LIB-075, RIP-095
    public static FileSystemException From(Exception error, params string[] paths)
    {
        var kind = Win32Code(error) switch
        {
            // Disk full, handle disk full, disk quota exceeded.
            112 or 39 or 1295 => FileFailureKind.VolumeFull,
            // Not ready, wrong disk, bad network path, device gone, network name deleted,
            // no such device, volume changed under an open file, device not connected.
            21 or 34 or 53 or 55 or 64 or 433 or 1006 or 1167 => FileFailureKind.VolumeGone,
            _ => paths.Any(RootIsMissing) ? FileFailureKind.VolumeGone : FileFailureKind.Other,
        };
        return new FileSystemException(kind, error.Message, error);
    }

    private static bool RootIsMissing(string path)
    {
        var plain = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        return plain.Length >= 2 && plain[1] == ':' && !Directory.Exists(plain[..2] + @"\");
    }
}
