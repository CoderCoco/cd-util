using System.IO;
using CdUtil.Core.Contracts;
using TagLib;

namespace CdUtil.App.Media;

/// <summary>Opening audio files with TagLib, shared by the tag reader and writer.</summary>
internal static class AudioFileTags
{
    private const string PartSuffix = ".part";

    /// <summary>The format's extension without the dot; a <c>.part</c> copy keeps the one before it.</summary>
    public static string Extension(string filePath)
    {
        if (filePath.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase))
            filePath = filePath[..^PartSuffix.Length];
        return Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
    }

    public static TagLib.File Open(string filePath) =>
        TagLib.File.Create(filePath, "taglib/" + Extension(filePath), ReadStyle.Average);

    /// <summary>A failed file operation as the kind the callers tell apart.</summary>
    public static FileSystemException Failure(string filePath, Exception error)
    {
        var code = error.HResult & 0xFFFF;
        var root = Path.GetPathRoot(filePath);
        var kind = code is 39 or 112 ? FileFailureKind.VolumeFull
            // Not ready, invalid drive, device gone, media changed or removed, I/O device error.
            : code is 15 or 21 or 55 or 433 or 1006 or 1110 or 1112 or 1117 or 1167
              || (!string.IsNullOrEmpty(root) && !Directory.Exists(root)) ? FileFailureKind.VolumeGone
            : FileFailureKind.Other;
        return new FileSystemException(kind, error.Message, error);
    }
}
