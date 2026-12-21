using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>The disc identity: MusicBrainz disc ID for a disc with audio tracks, otherwise a hash of the file disc.</summary>
internal static class DiscIdentityCalculator
{
    /// <summary>MusicBrainz counts sector positions from the start of the two-second lead-in.</summary>
    private const int LeadInSectors = 150;

    // @spec DISC-010, DISC-011, DISC-012, DISC-013
    public static DiscIdentity? FromDescription(DiscDescription description)
    {
        if (description.TableOfContents is not { Status: GatherStatus.Gathered, Value: { } toc })
        {
            return null;
        }

        if (HasAudio(toc))
        {
            return FromToc(toc);
        }

        return description.Volume is { Status: GatherStatus.Gathered, Value: { } volume }
               && description.FileListing is { Status: GatherStatus.Gathered, Value: { } listing }
            ? FromFiles(volume, listing)
            : null;
    }

    /// <summary>The identity read from the drive now; null when it cannot be read.</summary>
    public static async Task<DiscIdentity?> ReadAsync(IOpticalDrive drive, CancellationToken cancellationToken)
    {
        var toc = await drive.ReadTocAsync(cancellationToken);
        if (toc.Failure is not null || toc.Value is null)
        {
            return null;
        }

        if (HasAudio(toc.Value))
        {
            return FromToc(toc.Value);
        }

        var volume = await drive.ReadVolumeInfoAsync(cancellationToken);
        if (volume.Failure is not null || volume.Value is not { Mounted: true, Volume: { } info })
        {
            return null;
        }

        var files = await drive.ListFilesAsync(cancellationToken);
        return files.Failure is not null || files.Value is null
            ? null
            : FromFiles(info, FileListingBuilder.Build(files.Value));
    }

    private static bool HasAudio(TableOfContents toc) => toc.Tracks.Any(t => t.Type == TrackType.Audio);

    /// <summary>
    /// SHA-1 over first track, last track (two hex digits each), then the lead-out and 99 track offsets
    /// (eight hex digits each), in base64 with <c>.</c>, <c>_</c> and <c>-</c>. A trailing data session is
    /// not part of the disc ID.
    /// </summary>
    private static DiscIdentity FromToc(TableOfContents toc)
    {
        var audioSession = toc.Tracks.Where(t => t.Type == TrackType.Audio).Max(t => t.Session);
        var tracks = toc.Tracks.Where(t => t.Session <= audioSession).ToList();
        var first = tracks.Min(t => t.Number);
        var last = tracks.Max(t => t.Number);
        var leadOut = toc.Sessions.FirstOrDefault(s => s.Number == audioSession)?.LeadOutSector
                      ?? tracks.Max(t => t.StartSector + t.LengthSectors);

        var offsets = new int[100];
        offsets[0] = leadOut + LeadInSectors;
        foreach (var track in tracks.Where(t => t.Number is >= 1 and <= 99))
        {
            offsets[track.Number] = track.StartSector + LeadInSectors;
        }

        var text = new StringBuilder();
        text.Append(first.ToString("X2", CultureInfo.InvariantCulture));
        text.Append(last.ToString("X2", CultureInfo.InvariantCulture));
        foreach (var offset in offsets)
        {
            text.Append(offset.ToString("X8", CultureInfo.InvariantCulture));
        }

        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(text.ToString()));
        return new DiscIdentity(Convert.ToBase64String(hash).Replace('+', '.').Replace('/', '_').Replace('=', '-'));
    }

    // @spec DISC-015, DISC-062
    private static DiscIdentity FromFiles(VolumeInfo volume, FileListing listing)
    {
        var files = listing.Entries
            .Where(AudioExtensions.IsAudioFile)
            .Select(e => (Path: e.RelativePath.Replace('\\', '/').ToLowerInvariant(), e.SizeBytes))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ThenBy(f => f.SizeBytes);

        var text = new StringBuilder();
        text.Append(volume.SerialNumber.ToString("X8", CultureInfo.InvariantCulture)).Append('\n');
        text.Append(volume.Label).Append('\n');
        foreach (var (path, size) in files)
        {
            text.Append(path).Append('\t').Append(size.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return new DiscIdentity(Convert.ToHexString(hash).ToLowerInvariant());
    }
}
