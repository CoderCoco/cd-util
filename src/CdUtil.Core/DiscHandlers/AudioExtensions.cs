using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>The extensions that make a file an audio file.</summary>
internal static class AudioExtensions
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".aiff", ".aif", ".ape", ".wv",
    };

    // @spec DISC-026, DISC-027
    public static bool IsAudioFile(FileListingEntry entry)
        => !entry.IsFolder && !entry.IsStub && Extensions.Contains(entry.Extension);
}
