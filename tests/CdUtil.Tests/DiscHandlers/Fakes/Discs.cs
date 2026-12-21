using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>Discs to put in a <see cref="FakeDrive"/>. Sector positions are those used for reading audio (track 1 of a plain CD starts at 0).</summary>
internal static class Discs
{
    /// <summary>
    /// The disc ID of <see cref="ExampleAudioCd"/>: the worked example of the MusicBrainz disc ID
    /// calculation (first track 1, last track 6, lead-out 95462, offsets 150, 15363, 32314,
    /// 46592, 63414, 80489, each being the sector position plus 150).
    /// </summary>
    public const string ExampleDiscId = "49HHV7Eb8UKF3aQiNmu1GR8vKTY-";

    public static TableOfContents Toc(int leadOutSector, params (TrackType Type, int StartSector)[] tracks)
    {
        var list = new List<TocTrack>();
        for (var i = 0; i < tracks.Length; i++)
        {
            var end = i + 1 < tracks.Length ? tracks[i + 1].StartSector : leadOutSector;
            list.Add(new TocTrack(i + 1, 1, tracks[i].Type, tracks[i].StartSector, end - tracks[i].StartSector));
        }

        var raw = Enumerable.Range(0, 4 + (tracks.Length + 1) * 8).Select(i => (byte)(i * 7 + leadOutSector)).ToArray();
        return new TableOfContents(new[] { new TocSession(1, 1, tracks.Length, leadOutSector) }, list, raw);
    }

    /// <summary>A plain six-track audio CD, as Windows shows it: a CDFS volume of 44-byte <c>.cda</c> stubs.</summary>
    public static FakeDisc ExampleAudioCd() => AudioCd(
        Toc(95312, (TrackType.Audio, 0), (TrackType.Audio, 15213), (TrackType.Audio, 32164), (TrackType.Audio, 46442), (TrackType.Audio, 63264), (TrackType.Audio, 80339)));

    /// <summary>A different plain audio CD.</summary>
    public static FakeDisc OtherAudioCd() => AudioCd(
        Toc(180000, (TrackType.Audio, 0), (TrackType.Audio, 20000), (TrackType.Audio, 60000)));

    /// <summary>A third plain audio CD.</summary>
    public static FakeDisc ThirdAudioCd() => AudioCd(
        Toc(250000, (TrackType.Audio, 0), (TrackType.Audio, 33333), (TrackType.Audio, 77777), (TrackType.Audio, 150000)));

    public static FakeDisc AudioCd(TableOfContents toc) => new()
    {
        Toc = toc,
        Volume = new VolumeInfo("CDFS", "Audio CD", 0x00B1C2D3, 0),
        Files = toc.Tracks.Select(t => new DriveFileEntry($"Track{t.Number:00}.cda", 44, false)).ToList(),
    };

    /// <summary>A data disc: one data track and a mounted volume holding the given files and folders.</summary>
    public static FakeDisc DataDisc(string label, uint serial, params DriveFileEntry[] entries) => new()
    {
        Toc = Toc(200000, (TrackType.Data, 0)),
        Volume = new VolumeInfo("CDFS", label, serial, 409600000),
        Files = entries.ToList(),
    };

    /// <summary>Two audio tracks, then a data track in a second session with a volume; carries CD-Text.</summary>
    public static FakeDisc MixedDisc() => new()
    {
        Toc = new TableOfContents(
            new[] { new TocSession(1, 1, 2, 40000), new TocSession(2, 3, 3, 90000) },
            new[]
            {
                new TocTrack(1, 1, TrackType.Audio, 0, 18000),
                new TocTrack(2, 1, TrackType.Audio, 18000, 22000),
                new TocTrack(3, 2, TrackType.Data, 51400, 38600),
            },
            new byte[] { 0x00, 0x2A, 0x01, 0x02, 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0xFF }),
        CdText = new RawCdText(true, CdTextPacks.SingleByte(CdTextPacks.Ascii, "Blue Train", "John Coltrane", ("Blue Train", "John Coltrane"), ("Moment's Notice", "John Coltrane"))),
        Volume = new VolumeInfo("CDFS", "EXTRAS", 0x1234ABCD, 79052800),
        Files = new List<DriveFileEntry>
        {
            File(@"bonus\live.mp3", 4200000),
            Folder("bonus"),
            File("readme.txt", 512),
        },
    };

    /// <summary>A disc the drive holds but cannot read at all.</summary>
    public static FakeDisc Unreadable() => new()
    {
        TocFailure = new DriveFailure(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckFailed),
        VolumeFailure = new DriveFailure(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckFailed),
    };

    public static DriveFileEntry File(string relativePath, long size) => new(relativePath, size, false);

    public static DriveFileEntry Folder(string relativePath) => new(relativePath, 0, true);

    /// <summary>
    /// SHA-256, as lower-case hexadecimal, of the bytes a file disc's identity is defined over: the serial
    /// as eight uppercase hex digits, the label, then the given lines (already in their final
    /// order and form: path, tab, size), each ended by a line feed, in UTF-8.
    /// </summary>
    public static string FileDiscHash(uint serial, string label, params string[] fileLines)
    {
        var text = new StringBuilder();
        text.Append(serial.ToString("X8")).Append('\n');
        text.Append(label).Append('\n');
        foreach (var line in fileLines)
        {
            text.Append(line).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
