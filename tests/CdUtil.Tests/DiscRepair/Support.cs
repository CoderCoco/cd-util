using System.Buffers.Binary;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRepair;
using CdUtil.Tests.Naming.Fakes;
using CdUtil.Tests.RipCheck;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.DiscRepair;

/// <summary>
/// The database's side of a repair, written out plainly and apart from the code under test:
/// column syndromes over GF(2^16), polynomial 0x1100B, roots from 2^0.
/// </summary>
internal static class Database
{
    public const int Stride = 11760;
    public const int Levels = 16;
    public const string Address = "http://p.cuetools.net/parity/1";

    public static ushort Times(ushort a, ushort b)
    {
        var product = 0;
        var x = (int)a;
        for (var bit = 0; bit < 16; bit++)
        {
            if ((b & (1 << bit)) != 0) product ^= x;
            x <<= 1;
            if ((x & 0x10000) != 0) x ^= 0x1100B;
        }
        return (ushort)product;
    }

    /// <summary>The words the rip behind the entry covered: its window, moved by the offset.</summary>
    public static (int From, int To) Window(int audioSectors, int offset)
    {
        var from = 10 * 588 + offset;
        var to = (audioSectors - 10 - audioSectors % 10) * 588 + offset;
        return (from * 2, to * 2);
    }

    /// <summary>Levels blocks of one syndrome per column, little-endian.</summary>
    public static byte[] Syndromes(byte[] audio, int offset)
    {
        var (from, to) = Window(audio.Length / 2352, offset);
        var syndromes = new ushort[Levels, Stride];
        var root = new ushort[Levels];
        root[0] = 1;
        for (var x = 1; x < Levels; x++) root[x] = Times(root[x - 1], 2);
        for (var w = from; w < to; w++)
        {
            var column = (w - from) % Stride;
            var data = BinaryPrimitives.ReadUInt16LittleEndian(audio.AsSpan(w * 2));
            for (var x = 0; x < Levels; x++)
                syndromes[x, column] = (ushort)(Times(syndromes[x, column], root[x]) ^ data);
        }

        var bytes = new byte[Levels * Stride * 2];
        for (var x = 0; x < Levels; x++)
            for (var c = 0; c < Stride; c++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan((x * Stride + c) * 2), syndromes[x, c]);
        return bytes;
    }

    public static uint WindowCrc(byte[] audio, int offset)
    {
        var (from, to) = Window(audio.Length / 2352, offset);
        return Brute.Crc(audio.AsSpan(from * 2, (to - from) * 2));
    }
}

/// <summary>
/// One disc of two tracks: the audio the other rips had, this rip's audio with whatever a test
/// spoils, and the entry and repair data made from the former.
/// </summary>
internal sealed class RepairRig : IDiscAudio
{
    public const int Sectors = 203;
    public static readonly string Folder = @"C:\data\work\disc";

    /// <param name="tuneful">Audio like music, a few tones and a little hiss, in place of noise.</param>
    public RepairRig(
        int offset = 0, int confidence = 5, int npar = 16, string? address = Database.Address, IRepairCards? cards = null, bool tuneful = false, Action<TimeSpan>? rest = null)
    {
        Offset = offset;
        Truth = new byte[Sectors * 2352];
        var random = new Random(7);
        if (tuneful)
        {
            for (var w = 0; w < Truth.Length / 2; w++)
            {
                double t = w / 2, ch = w & 1;
                var v = 6000 * Math.Sin(2 * Math.PI * 231.7 * t / 44100 + ch) + 3000 * Math.Sin(2 * Math.PI * 1377.3 * t / 44100)
                    + 1500 * Math.Sin(2 * Math.PI * 3121.9 * t / 44100 + 2 * ch) + random.Next(-12, 13);
                BinaryPrimitives.WriteInt16LittleEndian(Truth.AsSpan(w * 2), (short)Math.Round(v));
            }
        }
        else
        {
            random.NextBytes(Truth);
        }

        Audio = (byte[])Truth.Clone();
        Data = Database.Syndromes(Truth, offset);
        var first = new byte[npar * 2];
        for (var x = 0; x < npar; x++) Data.AsSpan(x * Database.Stride * 2, 2).CopyTo(first.AsSpan(x * 2));
        Tracks = new[] { new TocTrack(1, 1, TrackType.Audio, 0, 100), new TocTrack(2, 1, TrackType.Audio, 100, Sectors - 100) };
        Entry = new RipEntry(confidence, Database.WindowCrc(Truth, offset), 5880, new[] { TrackCrc(1), TrackCrc(2) })
        {
            Npar = npar,
            Syndrome = Convert.ToBase64String(first),
            ParityAddress = address,
        };
        Clock = new CdUtil.Tests.Naming.Fakes.FakeClock();
        Http = new FakeHttpTransport(Clock);
        Http.Bytes(_ => true, Data, 206);
        Files = new InMemoryFileSystem(new Timeline(), new CdUtil.Tests.RipPipeline.Fakes.FakeClock());
        Files.CreateFolder(Folder);
        Repair = new CueToolsDiscRepair(Http, Files, Clock, new Info(), Diagnostics, cards, rest);
    }

    public int Offset { get; }
    public byte[] Truth { get; }
    public byte[] Audio { get; }
    public byte[] Data { get; }
    public IReadOnlyList<TocTrack> Tracks { get; }
    public RipEntry Entry { get; }
    public CdUtil.Tests.Naming.Fakes.FakeClock Clock { get; }
    public FakeHttpTransport Http { get; }
    public FakeDiagnostics Diagnostics { get; } = new();
    public InMemoryFileSystem Files { get; }
    public CueToolsDiscRepair Repair { get; }

    private uint TrackCrc(int track)
        => Brute.Track(Truth, track == 1 ? 0 : 100, track == 1 ? 100 : Sectors - 100, Offset);

    public RipLookup Lookup(bool offsetKnown = true, params RipEntry[] entries)
    {
        var toc = new TableOfContents(new[] { new TocSession(1, 1, 2, Sectors) }, Tracks.ToArray(), Array.Empty<byte>());
        var lookup = new RipLookup(new RipLookupResult(RipLookupOutcome.Found), toc, entries.Length > 0 ? entries : new[] { Entry });
        if (offsetKnown) lookup.SetOffset(0, Offset);
        return lookup;
    }

    /// <summary>Changes every byte of whole sectors, as a bad read would.</summary>
    public RepairRig Spoil(int sector, int count = 1)
    {
        for (var i = sector * 2352; i < (sector + count) * 2352; i++) Audio[i] ^= 0x5A;
        return this;
    }

    /// <summary>The word at a row and column of the covered audio, counted in words.</summary>
    public int WordAt(int row, int column) => Database.Window(Sectors, Offset).From + row * Database.Stride + column;

    /// <summary>Puts in each word what a drive fills in for one it could not read: halfway between those either side in its channel.</summary>
    public RepairRig Smooth(IEnumerable<int> words)
    {
        foreach (var w in words)
        {
            var halfway = (BinaryPrimitives.ReadInt16LittleEndian(Truth.AsSpan((w - 2) * 2)) + BinaryPrimitives.ReadInt16LittleEndian(Truth.AsSpan((w + 2) * 2))) / 2;
            BinaryPrimitives.WriteInt16LittleEndian(Audio.AsSpan(w * 2), (short)halfway);
        }

        return this;
    }

    public async Task<RepairResult> Try(
        bool offsetKnown = true, bool enabled = true, bool useCard = false, IProgress<RepairProgress>? progress = null)
    {
        var task = Repair.TryAsync(Lookup(offsetKnown), this, Folder, enabled, useCard, progress, CancellationToken.None);
        await Clock.RunUntilAsync(task, TimeSpan.FromMinutes(5));
        return await task;
    }

    /// <summary>This rip's audio with the corrections made.</summary>
    public byte[] Corrected(RepairResult result)
    {
        var all = (byte[])Audio.Clone();
        foreach (var c in result.Corrections)
            BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(c.Sector * 2352 + c.Byte), c.Value);
        return all;
    }

    public bool Has(int sector) => sector >= 0 && sector < Sectors;

    public void Read(int startSector, int sectorCount, Span<byte> into)
        => Audio.AsSpan(startSector * 2352, sectorCount * 2352).CopyTo(into);
}
