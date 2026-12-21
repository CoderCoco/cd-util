using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Turns what the drive lists into the listing of a disc description.</summary>
internal static class FileListingBuilder
{
    private const int Cap = 5000;

    // @spec DISC-003, DISC-004, DISC-005, DISC-014, DISC-017, DISC-061
    public static FileListing Build(IReadOnlyList<DriveFileEntry> files)
    {
        var entries = files
            .Select(Entry)
            .OrderBy(e => e.RelativePath.ToLowerInvariant(), StringComparer.Ordinal)
            .ThenBy(e => e.RelativePath, StringComparer.Ordinal)
            .ToList();
        var omitted = Math.Max(0, entries.Count - Cap);
        if (omitted > 0)
        {
            entries.RemoveRange(Cap, omitted);
        }

        return new FileListing(entries, omitted);
    }

    private static FileListingEntry Entry(DriveFileEntry file)
    {
        var path = file.RelativePath.Replace('/', '\\');
        var extension = file.IsFolder ? string.Empty : Path.GetExtension(path).ToLowerInvariant();
        return new FileListingEntry(path, file.SizeBytes, extension, file.IsFolder, extension == ".cda");
    }
}
