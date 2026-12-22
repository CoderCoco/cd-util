using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using CdUtil.Core.Contracts;
using CdUtil.Core.RipCheck;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.RipCheck;

/// <summary>CRC-32 and the stretch of each track written out plainly, apart from the code under test.</summary>
internal static class Brute
{
    public const int Margin = 5879;
    public const int PerSector = 588;

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Crc(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    /// <summary>A track's checksum at a shift. <paramref name="disc"/> starts at the first audio track.</summary>
    public static uint Track(byte[] disc, int startSector, int lengthSectors, int shift)
    {
        long samples = disc.Length / 4;
        // The ends of the disc are left out as the shifted rip has them, so the cut moves with the shift.
        var from = (startSector == 0 ? 5880L : (long)startSector * PerSector) + shift;
        var end = (long)(startSector + lengthSectors) * PerSector;
        var to = (end == samples ? samples - 5880 - samples % 5880 : end) + shift;
        return Crc(to > from ? disc.AsSpan((int)from * 4, (int)(to - from) * 4) : default);
    }
}

/// <summary>A disc of audio tracks, with its samples, from a given first sector.</summary>
internal sealed class Disc : IDiscAudio
{
    public Disc(int firstSector, int seed, params int[] lengths)
    {
        FirstSector = firstSector;
        var tracks = new List<TocTrack>();
        var at = firstSector;
        for (var i = 0; i < lengths.Length; i++)
        {
            tracks.Add(new TocTrack(i + 1, 1, TrackType.Audio, at, lengths[i]));
            at += lengths[i];
        }
        Tracks = tracks;
        Data = new byte[(at - firstSector) * 2352];
        new Random(seed).NextBytes(Data);
    }

    public int FirstSector { get; }
    public List<TocTrack> Tracks { get; }
    public byte[] Data { get; }

    /// <summary>Sectors that are not available.</summary>
    public HashSet<int> Missing { get; } = new();

    public int Reads { get; private set; }

    public TableOfContents Toc => new(
        new[] { new TocSession(1, 1, Tracks.Count, Tracks[^1].StartSector + Tracks[^1].LengthSectors) },
        Tracks.ToArray(), Array.Empty<byte>());

    public bool Has(int sector) => sector >= FirstSector && sector < FirstSector + Data.Length / 2352 && !Missing.Contains(sector);

    public void Read(int startSector, int sectorCount, Span<byte> into)
    {
        Reads++;
        for (var i = 0; i < sectorCount; i++) Assert.True(Has(startSector + i), "read of a missing sector");
        Data.AsSpan((startSector - FirstSector) * 2352, sectorCount * 2352).CopyTo(into);
    }

    public uint Crc(int track, int shift)
    {
        var t = Tracks[track - 1];
        return Brute.Track(Data, t.StartSector - FirstSector, t.LengthSectors, shift);
    }

    /// <summary>An entry whose every track was ripped at this shift, apart from those given as wrong.</summary>
    public RipEntry Entry(int confidence, int shift, params int[] wrong) => new(
        confidence, 1, 5880,
        Tracks.Select(t => wrong.Contains(t.Number) ? Crc(t.Number, shift) ^ 0x5A5A5A5A : Crc(t.Number, shift)).ToArray());

    public RipLookup Lookup(params RipEntry[] entries)
        => new(new RipLookupResult(RipLookupOutcome.Found), Toc, entries);
}

internal static class Reply
{
    public static string Entry(int confidence, IEnumerable<uint> crcs, int stride = 5880, string extra = "")
        => string.Create(CultureInfo.InvariantCulture,
            $"<entry confidence=\"{confidence}\" crc32=\"0a1b2c3d\" stride=\"{stride}\" toc=\"0:1\" trackcrcs=\"{string.Join(' ', crcs.Select(c => c.ToString("x8", CultureInfo.InvariantCulture)))}\" {extra}/>");

    public static string Xml(params string[] entries)
        => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><ctdb xmlns=\"http://db.cuetools.net/ns/mmd-1.0#\">" + string.Concat(entries) + "</ctdb>";
}

internal sealed class Info : ISystemInfo
{
    public string AppName => "CdUtil";
    public string AppVersion => "1.0.0";
    public string WindowsVersion => "Windows 11";
    public int LogicalProcessorCount => 4;
    public string UserProfileFolder => @"C:\Users\test";
    public string LocalDataFolder => @"C:\data";
}

internal sealed class Rig
{
    public Rig()
    {
        Http = new FakeHttpTransport(Clock);
        Check = new CueToolsRipCheck(Http, Clock, new Info(), Diagnostics);
    }

    public FakeClock Clock { get; } = new();
    public FakeHttpTransport Http { get; }
    public FakeDiagnostics Diagnostics { get; } = new();
    public CueToolsRipCheck Check { get; }

    public async Task<RipLookup> LookUp(TableOfContents toc)
    {
        var task = Check.LookUpAsync(toc, CancellationToken.None);
        await Clock.RunUntilAsync(task, TimeSpan.FromMinutes(5));
        return await task;
    }

    public Task<TrackComparison> Compare(RipLookup lookup, int track, IDiscAudio audio)
        => Check.CompareAsync(lookup, track, audio, CancellationToken.None);
}
