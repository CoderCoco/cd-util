using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;
using CdUtil.Tests.DiscRecord.Fakes;

namespace CdUtil.Tests.DiscRecord;

/// <summary>
/// One computer as the disc record sees it: a local data folder on C:, a save folder on E:, and
/// the fakes for everything the store consumes. A "start of the app" is a new store over the
/// same file system.
/// </summary>
internal sealed class World
{
    public const string LocalData = @"C:\Users\test\AppData\Local\CdUtil";
    public const string DiscsFolder = LocalData + @"\" + DiscRecordStore.DiscsFolderName;
    public const string SaveFolderPath = @"E:\Music";

    public static readonly SaveFolder Save = new(SaveFolderPath, 0x5A7E0001);

    public World()
    {
        Fs = new InMemoryFileSystem(LocalData, SaveFolderPath);
        SystemInfo = new FakeSystemInfo(LocalData);
        Working = new FakeWorkingFiles(LocalData);
        Diagnostics = new FakeDiagnostics();
    }

    public InMemoryFileSystem Fs { get; }
    public FakeSystemInfo SystemInfo { get; }
    public FakeWorkingFiles Working { get; }
    public FakeDiagnostics Diagnostics { get; }

    /// <summary>The app starts: a new store that has loaded what is on disk.</summary>
    public async Task<DiscRecordStore> StartAppAsync()
    {
        var store = new DiscRecordStore(Fs, SystemInfo, Working, Diagnostics);
        await store.LoadAsync(CancellationToken.None);
        return store;
    }

    /// <summary>The one file in <c>discs\</c> named by this identity.</summary>
    public string RecordFileOf(DiscIdentity identity)
        => Assert.Single(Fs.AllFiles, p => IsRecordFileOf(p, identity));

    public static bool IsRecordFileOf(string path, DiscIdentity identity)
        => string.Equals(Path.GetDirectoryName(path), DiscsFolder, StringComparison.OrdinalIgnoreCase)
           && string.Equals(Path.GetFileNameWithoutExtension(path), identity.Value, StringComparison.Ordinal);

    /// <summary>Rewrites a record file on disk with a different schema version, leaving the rest as written.</summary>
    public byte[] SetSchemaVersionOnDisk(DiscIdentity identity, int version)
    {
        var path = RecordFileOf(identity);
        var root = JsonNode.Parse(Fs.ReadAllBytes(path))!.AsObject();
        Assert.True(root.ContainsKey(DiscRecordStore.SchemaVersionPropertyName), "The record file has no schema version.");
        root[DiscRecordStore.SchemaVersionPropertyName] = version;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(root);
        Fs.WriteAllBytes(path, bytes);
        return bytes;
    }
}

/// <summary>Concrete values and small helpers shared by the disc record tests.</summary>
internal static class Sample
{
    public static readonly DiscIdentity DiscA = new("lwHl8fGzJyLXQR33ug60E8jhf4k-");
    public static readonly DiscIdentity DiscB = new("49HHV7Eb8UKF3aQiNmu1GR8vKTY-");
    public static readonly DiscIdentity DiscC = new("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08");
    public static readonly DiscIdentity DiscD = new("Wn8eRBtfLDfM0qjYPdxrz_Zjs_U-");

    public static readonly DateTimeOffset Inserted = new(2026, 3, 14, 9, 26, 53, 589, TimeSpan.FromHours(-5));

    /// <summary>A description with every kind of part outcome: gathered, absent and failed.</summary>
    public static DiscDescription Description(int tracks = 3)
    {
        var tocTracks = Enumerable.Range(1, tracks)
            .Select(n => new TocTrack(n, 1, TrackType.Audio, 150 + ((n - 1) * 15000), 15000))
            .ToList();
        var toc = new TableOfContents(
            new[] { new TocSession(1, 1, tracks, 150 + (tracks * 15000)) },
            tocTracks,
            new byte[] { 0x00, 0x12, 0x01, 0x03, 0xFF, 0x7F });
        var text = new OnDiscText(
            new byte[] { 0x80, 0x00, 0x00, 0x00, 0x41, 0x42 },
            new DecodedCdText("Álbum \"Uno\"", null, new[] { new DecodedCdTextTrack(1, "Première", "Björk") }));
        return new DiscDescription(
            new DescriptionPart<DriveDetails>(GatherStatus.Gathered, new DriveDetails(new DriveKey("SN-12345"), 'D', "ASUS", "DRW-24B1ST", "1.11"), null),
            new DescriptionPart<VolumeInfo>(GatherStatus.Absent, null, null),
            new DescriptionPart<TableOfContents>(GatherStatus.Gathered, toc, null),
            new DescriptionPart<OnDiscText>(GatherStatus.Gathered, text, null),
            new DescriptionPart<FileListing>(GatherStatus.Failed, null, "The drive did not answer (error 21)"));
    }

    public static DiscDescription FileDiscDescription()
        => new(
            new DescriptionPart<DriveDetails>(GatherStatus.Gathered, new DriveDetails(new DriveKey("SN-12345"), 'D', "ASUS", "DRW-24B1ST", "1.11"), null),
            new DescriptionPart<VolumeInfo>(GatherStatus.Gathered, new VolumeInfo("CDFS", "MIX_2009", 0xDEADBEEF, 650_000_000), null),
            new DescriptionPart<TableOfContents>(GatherStatus.Failed, null, "Unreadable"),
            new DescriptionPart<OnDiscText>(GatherStatus.Absent, null, null),
            new DescriptionPart<FileListing>(
                GatherStatus.Gathered,
                new FileListing(
                    new[]
                    {
                        new FileListingEntry(@"Rock", 0, "", true, false),
                        new FileListingEntry(@"Rock\01 Song.mp3", 4_000_000, ".mp3", false, false),
                        new FileListingEntry(@"Track01.cda", 44, ".cda", false, true),
                    },
                    7),
                null));

    /// <summary>A disc being started with <paramref name="tracks"/> audio tracks and <paramref name="files"/> audio files.</summary>
    public static NewDiscRecord NewDisc(DiscIdentity identity, int tracks = 3, int files = 0, DateTimeOffset? firstInserted = null, bool verifyOn = true)
    {
        var parts = new List<NewDiscPart>();
        if (tracks > 0)
        {
            parts.Add(new NewDiscPart(PartKind.AudioTracks, Enumerable.Range(1, tracks).Select(n => new NewDiscItem(n, null)).ToList()));
        }

        if (files > 0)
        {
            parts.Add(new NewDiscPart(PartKind.AudioFiles, Enumerable.Range(1, files).Select(n => new NewDiscItem(null, $@"Rock\{n:00} Song.mp3")).ToList()));
        }

        return new NewDiscRecord(identity, firstInserted ?? Inserted, Description(Math.Max(tracks, 1)), verifyOn, World.Save, parts);
    }

    public static NamingResult Naming(string album = "Homogenic")
        => new(
            "Björk",
            album,
            1997,
            1,
            2,
            new[] { new NamedTrack(1, "Hunter", null), new NamedTrack(2, "Jóga", "Björk"), new NamedTrack(3, "Unravel: \"live\"", null) },
            new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 },
            NamingSource.Online,
            "b1e3d0c8-5a7f-4f0e-9d0a-3c2b1a0f9e8d");

    public static DiscPart Part(this DiscRecordEntry entry, PartKind kind) => Assert.Single(entry.Parts, p => p.Kind == kind);

    /// <summary>A copy of the entry with one part changed.</summary>
    public static DiscRecordEntry WithPart(this DiscRecordEntry entry, PartKind kind, Func<DiscPart, DiscPart> change)
        => entry with { Parts = entry.Parts.Select(p => p.Kind == kind ? change(p) : p).ToList() };

    /// <summary>A copy of the entry with the items of one part given these states, in order.</summary>
    public static DiscRecordEntry WithItemStates(this DiscRecordEntry entry, PartKind kind, params ItemState[] states)
        => entry.WithPart(kind, p =>
        {
            Assert.Equal(p.Items.Count, states.Length);
            return p with { Items = p.Items.Select((item, i) => item with { State = states[i] }).ToList() };
        });

    public static Task<DiscRecordEntry> SetItemStatesAsync(this IDiscRecordStore store, DiscIdentity identity, PartKind kind, params ItemState[] states)
        => store.UpdateAsync(identity, e => e.WithItemStates(kind, states), CancellationToken.None);

    public static Task<DiscRecordEntry> SetNamingStatusAsync(this IDiscRecordStore store, DiscIdentity identity, PartKind kind, NamingStatus status)
        => store.UpdateAsync(identity, e => e.WithPart(kind, p => p with { Naming = p.Naming with { Status = status } }), CancellationToken.None);

    public static IEnumerable<string> Identities(this IEnumerable<DiscRecordEntry> entries) => entries.Select(e => e.Identity.Value);

    /// <summary>
    /// A value's whole content as text, so two entries can be compared field by field, lists and
    /// bytes included (records compare their lists by reference).
    /// </summary>
    public static string Content(object? value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });

    public static void AssertSameContent(object? expected, object? actual) => Assert.Equal(Content(expected), Content(actual));
}
