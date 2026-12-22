using System.Text;
using CdUtil.Core.Contracts;
using CdUtil.Core.Library;
using CdUtil.Tests.Library.Fakes;

namespace CdUtil.Tests.Library;

/// <summary>
/// Shared setup for the Library tests: a local volume C:, a save volume E: holding the save
/// folder E:\Music, an empty disc record, and the library under test seen through ILibrary.
/// </summary>
public abstract class LibraryTestBase
{
    protected const long Mb = 1_000_000;
    protected const long Gb = 1_000_000_000;
    protected const uint SaveSerial = 0xAAAA0001;
    protected const int SectorBytes = 2352;
    protected const int SectorsPerMinute = 4500;

    protected static readonly SaveFolder Save = new(@"E:\Music", SaveSerial);

    /// <summary>4 March 2026, 09:07 local time, whichever way the offset is read.</summary>
    protected static readonly DateTimeOffset FirstInserted = new(new DateTime(2026, 3, 4, 9, 7, 0, DateTimeKind.Local));

    protected const string PlaceholderAlbum = "Unknown Album (2026-03-04 0907)";

    protected static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    protected readonly List<JournalEntry> Journal = new();
    protected readonly FakeFileSystem Fs;
    protected readonly FakeDiscRecordStore Store;
    protected readonly FakeClock Clock;
    protected readonly FakeDiagnostics Diag;
    protected readonly ILibrary Sut;

    protected LibraryTestBase()
    {
        Fs = new FakeFileSystem(Journal);
        Store = new FakeDiscRecordStore(Journal);
        Clock = new FakeClock(FirstInserted.AddHours(1));
        Diag = new FakeDiagnostics();
        Fs.AttachVolume('C', 0x0C0C0C0C, "Local", 500 * Gb);
        Fs.AttachVolume('E', SaveSerial, "MUSIC", 100 * Gb);
        Fs.SeedFolder(Save.Path);
        Sut = new MusicLibrary(Fs, Store, Clock, Diag);
    }

    // ----- descriptions -----

    protected static DescriptionPart<T> Got<T>(T value) => new(GatherStatus.Gathered, value, null);

    protected static DescriptionPart<T> Absent<T>() => new(GatherStatus.Absent, default, null);

    /// <summary>
    /// A disc description. <paramref name="label"/> null means no volume. A file path ending in a
    /// backslash is a folder entry; a <c>.cda</c> file is a stub.
    /// </summary>
    protected static DiscDescription Describe(
        IReadOnlyList<(TrackType Type, int Sectors)>? tracks = null,
        string? label = null,
        IReadOnlyList<(string Path, long Size)>? files = null)
    {
        DescriptionPart<TableOfContents> toc = Absent<TableOfContents>();
        if (tracks is not null)
        {
            var list = new List<TocTrack>();
            var start = 0;
            for (var i = 0; i < tracks.Count; i++)
            {
                list.Add(new TocTrack(i + 1, 1, tracks[i].Type, start, tracks[i].Sectors));
                start += tracks[i].Sectors;
            }

            toc = Got(new TableOfContents(new[] { new TocSession(1, 1, tracks.Count, start) }, list, Array.Empty<byte>()));
        }

        DescriptionPart<FileListing> listing = Absent<FileListing>();
        if (files is not null)
        {
            var entries = files
                .Select(f =>
                {
                    var isFolder = f.Path.EndsWith('\\');
                    var path = f.Path.TrimEnd('\\');
                    var extension = isFolder ? "" : Path.GetExtension(path).ToLowerInvariant();
                    return new FileListingEntry(path, f.Size, extension, isFolder, extension == ".cda");
                })
                .OrderBy(e => e.RelativePath, StringComparer.Ordinal)
                .ToList();
            listing = Got(new FileListing(entries, 0));
        }

        return new DiscDescription(
            Got(new DriveDetails(new DriveKey("DRIVE-1"), 'D', "Vendor", "Product", "1.00")),
            label is null ? Absent<VolumeInfo>() : Got(new VolumeInfo("CDFS", label, 0x00C0FFEE, 700 * Mb)),
            toc,
            Absent<OnDiscText>(),
            listing);
    }

    protected static DiscDescription AudioCd(int trackCount) =>
        Describe(tracks: Enumerable.Repeat((TrackType.Audio, SectorsPerMinute * 3), trackCount).ToList());

    // ----- disc record -----

    /// <summary>Seeds a disc entry with an audio-track part, an audio-file part, or both; items are in state read.</summary>
    protected DiscIdentity SeedDisc(
        string id,
        int trackCount = 0,
        string[]? discPaths = null,
        string? label = "MIXTAPE",
        NamingResult? tracksNaming = null,
        SaveFolder? save = null,
        DiscState state = DiscState.Reading,
        bool setAside = false,
        DiscDescription? description = null,
        bool noVolume = false)
    {
        var identity = new DiscIdentity(id);
        var parts = new List<DiscPart>();
        if (trackCount > 0)
        {
            var items = Enumerable.Range(1, trackCount)
                .Select(n => new DiscItem(n, null, ItemState.Read, true, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false))
                .ToList();
            var naming = new PartNaming(tracksNaming is null ? NamingStatus.NeedsName : NamingStatus.Confident, tracksNaming, Array.Empty<NamingCandidate>(), false);
            parts.Add(new DiscPart(PartKind.AudioTracks, items, naming, null));
        }

        if (discPaths is not null)
        {
            var items = discPaths
                .Select(p => new DiscItem(null, p, ItemState.Read, true, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false))
                .ToList();
            parts.Add(new DiscPart(PartKind.AudioFiles, items, new PartNaming(NamingStatus.NeedsName, null, Array.Empty<NamingCandidate>(), false), null));
        }

        description ??= Describe(
            tracks: trackCount > 0 ? Enumerable.Repeat((TrackType.Audio, SectorsPerMinute * 3), trackCount).ToList() : null,
            label: discPaths is null || noVolume ? null : label,
            files: discPaths?.Select(p => (p, 1000L)).ToList());

        Store.Seed(new DiscRecordEntry(identity, FirstInserted, description, state, true, setAside, parts, save ?? Save, Array.Empty<string>(), null));
        return identity;
    }

    protected DiscIdentity SeedAudioDisc(string id, int trackCount, NamingResult? naming = null, SaveFolder? save = null) =>
        SeedDisc(id, trackCount: trackCount, tracksNaming: naming, save: save);

    protected DiscIdentity SeedFileDisc(string id, string label, params string[] discPaths) =>
        SeedDisc(id, discPaths: discPaths, label: label);

    /// <summary>
    /// Another disc that already owns a leaf folder of the save folder, with files in it.
    /// </summary>
    protected DiscIdentity SeedOtherDiscOwning(string id, string leafFolder, params string[] fileNames)
    {
        var identity = SeedDisc(id, trackCount: 1, state: DiscState.Finished);
        Store.Change(identity, e => e with { OwnedLeafFolders = new[] { leafFolder } });
        SeedLibraryFolder(leafFolder, fileNames);
        return identity;
    }

    /// <summary>A folder in the save folder with files in it, recorded as owned by nobody.</summary>
    protected void SeedLibraryFolder(string relativeFolder, params string[] fileNames)
    {
        Fs.SeedFolder(Abs(relativeFolder));
        foreach (var name in fileNames)
        {
            Fs.SeedFile(Abs(relativeFolder + "\\" + name), Bytes("someone else's " + name));
        }
    }

    protected static NamingResult Named(string albumArtist, string album, IReadOnlyList<string> titles, int? discNumber = null, int? discCount = null) =>
        new(
            albumArtist,
            album,
            1994,
            discNumber,
            discCount,
            titles.Select((t, i) => new NamedTrack(i + 1, t, albumArtist)).ToList(),
            null,
            NamingSource.Online,
            "release-1");

    protected DiscRecordEntry Entry(DiscIdentity disc) => Store.Get(disc)!;

    protected DiscItem TrackItem(DiscIdentity disc, int track) =>
        Entry(disc).Parts.Single(p => p.Kind == PartKind.AudioTracks).Items.Single(i => i.TrackNumber == track);

    protected DiscItem FileItem(DiscIdentity disc, string discPath) =>
        Entry(disc).Parts.Single(p => p.Kind == PartKind.AudioFiles).Items.Single(i => i.DiscPath == discPath);

    /// <summary>
    /// Puts a file of the disc in the library as if it had been placed earlier: the file, the
    /// owned folder and the item's record. <paramref name="item"/> is a track number or a disc path.
    /// </summary>
    protected string SeedPlaced(DiscIdentity disc, LibraryTree tree, string relativePath, object item, byte[]? content = null)
    {
        Fs.SeedFile(Abs(relativePath), content ?? Bytes(disc.Value + " " + relativePath));
        var owned = tree == LibraryTree.Discs
            ? string.Join('\\', relativePath.Split('\\').Take(2))
            : FolderOf(relativePath);
        var file = new LibraryFile(tree, relativePath);
        Store.Change(disc, e => e with
        {
            OwnedLeafFolders = e.OwnedLeafFolders.Append(owned).Distinct().ToList(),
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i =>
                    (item is int n && i.TrackNumber == n) || (item is string s && i.DiscPath == s)
                        ? i with { State = ItemState.Placed, LibraryFiles = i.LibraryFiles.Append(file).ToList() }
                        : i).ToList(),
            }).ToList(),
        });
        return Abs(relativePath);
    }

    /// <summary>Records the applied naming result of a part, as Naming does before asking for a rename.</summary>
    protected void ApplyNaming(DiscIdentity disc, PartKind part, NamingResult naming) =>
        Store.Change(disc, e => e with
        {
            Parts = e.Parts.Select(p => p.Kind == part
                ? p with { Naming = p.Naming with { AppliedResult = naming, Status = NamingStatus.ByPerson } }
                : p).ToList(),
        });

    // ----- placing -----

    protected static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    protected static string Abs(string relativePath, SaveFolder? save = null) => (save ?? Save).Path + "\\" + relativePath;

    protected static string FolderOf(string path) => path[..path.LastIndexOf('\\')];

    protected static Task NoTagging(NamingResult? result, CancellationToken cancellationToken) => Task.CompletedTask;

    protected Task<PlacementResult> PlaceTrack(
        DiscIdentity disc,
        int track,
        AudioFormat format,
        byte[]? content = null,
        Func<NamingResult?, CancellationToken, Task>? tag = null)
    {
        var extension = format == AudioFormat.Mp3 ? "mp3" : "flac";
        var local = $@"C:\work\{disc.Value}\track{track:00}.{extension}";
        Fs.SeedFile(local, content ?? Bytes($"{disc.Value} track {track} {format}"));
        return Sut.PlaceRippedTrackAsync(new PlaceRippedTrackRequest(disc, track, format, local, tag ?? NoTagging), CancellationToken.None);
    }

    protected Task<PlacementResult> PlaceCopied(DiscIdentity disc, string discPath, CopiedFileNames? names, byte[]? content = null)
    {
        var local = $@"C:\work\{disc.Value}\files\{discPath}";
        Fs.SeedFile(local, content ?? Bytes($"{disc.Value} file {discPath}"));
        return Sut.PlaceCopiedFileAsync(new PlaceCopiedFileRequest(disc, discPath, local, names), CancellationToken.None);
    }

    /// <summary>Places one named copied file from a file disc seeded for the purpose and returns the result.</summary>
    protected Task<PlacementResult> PlaceNamedFile(string artistFolder, string album, int? track, string title, string extension = "mp3", SaveFolder? save = null, string discId = "names")
    {
        var discPath = "file." + extension;
        var disc = SeedDisc(discId, discPaths: new[] { discPath }, save: save);
        return PlaceCopied(disc, discPath, new CopiedFileNames(artistFolder, album, track, title, null));
    }

    protected void AssertPlacedAt(PlacementResult result, LibraryTree tree, string relativePath, SaveFolder? save = null)
    {
        Assert.Null(result.Error);
        Assert.Equal(new LibraryFile(tree, relativePath), result.Placed);
        Assert.True(Fs.HasFile(Abs(relativePath, save)), "Expected a file at " + Abs(relativePath, save));
    }

    /// <summary>Everything the file system was asked to change at or beneath a folder.</summary>
    protected IReadOnlyList<JournalEntry> ChangesUnder(string absoluteFolder) =>
        Journal
            .Where(e => e.Op != FakeDiscRecordStore.OpRecord)
            .Where(e => FakeFileSystem.IsUnder(e.Path, absoluteFolder) || (e.Path2 is not null && FakeFileSystem.IsUnder(e.Path2, absoluteFolder)))
            .ToList();

    protected async Task<long> FreeAfterReservations(SaveFolder? save = null)
    {
        var check = await Sut.CheckRoomAsync(save ?? Save, AudioCd(1), new[] { PartKind.AudioTracks }, OutputFormats.Both, CancellationToken.None);
        return check.FreeBytes;
    }
}
