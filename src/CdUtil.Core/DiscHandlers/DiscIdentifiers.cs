using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>
/// The identifiers other services give an audio disc, worked out from its table of contents. They
/// are for the person to see; no request is made with them.
/// </summary>
public static class DiscIdentifiers
{
    private const int SectorsPerSecond = 75;

    // @spec DISC-070
    public static string FreeDbId(TableOfContents toc)
    {
        var tracks = toc.Tracks.OrderBy(t => t.Number).ToList();
        var sum = tracks.Sum(t => DigitSum(t.StartSector / SectorsPerSecond + 2));
        var seconds = LeadOut(toc) / SectorsPerSecond - tracks[0].StartSector / SectorsPerSecond;
        return Hex(unchecked((uint)(((sum % 255) << 24) + (seconds << 8) + tracks.Count)));
    }

    // @spec DISC-071
    public static string AccurateRipId(TableOfContents toc)
    {
        uint first = 0, second = 0;
        var audio = Audio(toc);
        var place = 0u;
        foreach (var track in audio)
        {
            unchecked
            {
                first += (uint)track.StartSector;
                second += (uint)Math.Max(track.StartSector, 1) * ++place;
            }
        }

        unchecked
        {
            first += (uint)LeadOut(toc);
            second += (uint)Math.Max(LeadOut(toc), 1) * ++place;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{audio.Count:000}-{Hex(first)}-{Hex(second)}-{FreeDbId(toc)}");
    }

    // @spec DISC-072
    public static string CueToolsTocId(TableOfContents toc)
    {
        var audio = Audio(toc);
        var from = audio[0].StartSector;
        var text = new StringBuilder();
        foreach (var track in audio.Skip(1))
        {
            text.Append((track.StartSector - from).ToString("X8", CultureInfo.InvariantCulture));
        }

        text.Append((audio[^1].StartSector + audio[^1].LengthSectors - from).ToString("X8", CultureInfo.InvariantCulture));
        text.Append('0', Math.Max(0, (100 - audio.Count) * 8));
        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(text.ToString()));
        return Convert.ToBase64String(hash).Replace('+', '.').Replace('/', '_').Replace('=', '-');
    }

    private static List<TocTrack> Audio(TableOfContents toc)
        => toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();

    private static int LeadOut(TableOfContents toc) => toc.Sessions.Max(s => s.LeadOutSector);

    private static int DigitSum(int number)
    {
        var sum = 0;
        for (; number > 0; number /= 10)
        {
            sum += number % 10;
        }

        return sum;
    }

    private static string Hex(uint value) => value.ToString("x8", CultureInfo.InvariantCulture);
}
