using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

/// <summary>Naming over fakes, with builders for discs, releases and library files.</summary>
internal sealed class Harness
{
    public const string SaveRoot = @"E:\Music";
    public const string PlaceholderAlbum = "Unknown Album (2026-01-02 0304)";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    public static readonly DiscIdentity Disc = new("disc-one-AAAAAAAAAAAAAAAAAA-");
    public static readonly DiscIdentity OtherDisc = new("disc-two-BBBBBBBBBBBBBBBBBB-");

    public Harness()
    {
        Library = new FakeLibrary(Records, new SaveFolder(SaveRoot, 7));
        TagReader = new FakeTagReader(Library);
        Naming = new NamingService(MusicBrainz, CoverArt, Records, Library, TagReader, TagWriter, Scaler, Clock, Diagnostics);
        Naming.NamingChanged += (_, e) =>
        {
            lock (Events)
            {
                Events.Add(e);
            }
        };
    }

    public FakeClock Clock { get; } = new();
    public FakeMusicBrainz MusicBrainz { get; } = new();
    public FakeCoverArt CoverArt { get; } = new();
    public FakeRecords Records { get; } = new();
    public FakeLibrary Library { get; }
    public FakeTagReader TagReader { get; }
    public FakeTagWriter TagWriter { get; } = new();
    public FakeImageScaler Scaler { get; } = new();
    public FakeDiagnostics Diagnostics { get; } = new();
    public NamingService Naming { get; }
    public List<NamingChangedEvent> Events { get; } = new();

    /// <summary>Awaits a naming call and then everything it left running in the background.</summary>
    public async Task Run(Task call)
    {
        await call.WaitAsync(Guard);
        await Naming.WhenIdleAsync().WaitAsync(Guard);
    }

    public Task Begin(PartKind part = PartKind.AudioTracks, DiscIdentity? disc = null)
        => Run(Naming.BeginAsync(disc ?? Disc, part, CancellationToken.None));

    /// <summary>Waits for work the clock has set going behind the test.</summary>
    public async Task Settle(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }
    }

    public Task Retry(RetryTrigger trigger, DiscIdentity? disc = null)
        => Run(Naming.RetryAsync(trigger, disc, CancellationToken.None));

    public async Task<TextSearchResult> Search(string album, string? artist, PartKind part = PartKind.AudioTracks)
        => await Naming.SearchAsync(Disc, part, album, artist, CancellationToken.None).WaitAsync(Guard);

    public Task Choose(NamingCandidate choice, PartKind part = PartKind.AudioTracks)
        => Run(Naming.ChooseAsync(Disc, part, choice, CancellationToken.None));

    public Task UseAnyway(string album, string? artist, PartKind part = PartKind.AudioTracks)
        => Run(Naming.UseThisNameAnywayAsync(Disc, part, album, artist, CancellationToken.None));

    public Task FillIn() => Run(Naming.FillInAsync(Disc, CancellationToken.None));

    public Task CompletePending() => Run(Naming.CompletePendingAsync(CancellationToken.None));

    public PartNaming NamingOf(PartKind part = PartKind.AudioTracks, DiscIdentity? disc = null)
        => Records.Part(disc ?? Disc, part).Naming;

    public NamingResult Applied(PartKind part = PartKind.AudioTracks, DiscIdentity? disc = null)
        => Assert.IsType<NamingResult>(NamingOf(part, disc).AppliedResult);

    // ---- discs -------------------------------------------------------------------------

    /// <summary>The disc's audio tracks, in seconds, when a test does not say otherwise.</summary>
    public static readonly double[] DefaultLengths = { 200, 180, 240 };

    public static DecodedCdText Text(string? album, string? artist, params string?[] titles)
        => new(album, artist, titles.Select((t, i) => new DecodedCdTextTrack(i + 1, t, null)).ToList());

    public static DecodedCdText CompleteText() => Text("Disc Album", "Disc Artist", "Text One", "Text Two", "Text Three");

    public static DiscDescription Description(double[]? lengths = null, DecodedCdText? text = null, bool dataTrack = false)
    {
        var tracks = new List<TocTrack>();
        var start = 0;
        foreach (var seconds in lengths ?? DefaultLengths)
        {
            var sectors = (int)Math.Round(seconds * 75);
            tracks.Add(new TocTrack(tracks.Count + 1, 1, TrackType.Audio, start, sectors));
            start += sectors;
        }

        if (dataTrack)
        {
            tracks.Add(new TocTrack(tracks.Count + 1, 2, TrackType.Data, start + 11400, 7500));
        }

        var last = tracks[^1];
        var toc = new TableOfContents(
            new[] { new TocSession(1, 1, tracks.Count, last.StartSector + last.LengthSectors) },
            tracks,
            new byte[] { 1, 2, 3 });

        return new DiscDescription(
            new DescriptionPart<DriveDetails>(GatherStatus.Absent, null, null),
            new DescriptionPart<VolumeInfo>(GatherStatus.Absent, null, null),
            new DescriptionPart<TableOfContents>(GatherStatus.Gathered, toc, null),
            text is null
                ? new DescriptionPart<OnDiscText>(GatherStatus.Absent, null, null)
                : new DescriptionPart<OnDiscText>(GatherStatus.Gathered, new OnDiscText(new byte[] { 0xFF, 0x00, 0x13 }, text), null),
            new DescriptionPart<FileListing>(GatherStatus.Absent, null, null));
    }

    public static PartNaming Status(NamingStatus status, bool retryDue = false, NamingResult? applied = null)
        => new(status, applied, Array.Empty<NamingCandidate>(), retryDue);

    public static DiscPart AudioPart(int tracks = 3, PartNaming? naming = null)
        => new(
            PartKind.AudioTracks,
            Enumerable.Range(1, tracks)
                .Select(n => new DiscItem(n, null, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false))
                .ToList(),
            naming ?? Status(NamingStatus.LookingUp),
            null);

    public DiscRecordEntry PutDisc(
        DiscDescription? description = null,
        DiscIdentity? disc = null,
        DiscState state = DiscState.Reading,
        params DiscPart[] parts)
    {
        var entry = new DiscRecordEntry(
            disc ?? Disc,
            Clock.Now,
            description ?? Description(),
            state,
            true,
            false,
            parts.Length == 0 ? new[] { AudioPart() } : parts,
            new SaveFolder(SaveRoot, 7),
            Array.Empty<string>(),
            null);
        Records.Put(entry);
        return entry;
    }

    /// <summary>An audio part whose tracks are already in the library as MP3 and FLAC under placeholder names.</summary>
    public DiscPart PlacedAudioPart(PartNaming? naming = null, PendingOperation? pending = null)
    {
        var items = new List<DiscItem>();
        for (var n = 1; n <= 3; n++)
        {
            var files = new[]
            {
                new LibraryFile(LibraryTree.Mp3, $@"MP3\Unknown Artist\{PlaceholderAlbum}\0{n} - Track 0{n}.mp3"),
                new LibraryFile(LibraryTree.Flac, $@"FLAC\Unknown Artist\{PlaceholderAlbum}\0{n} - Track 0{n}.flac"),
            };
            foreach (var file in files)
            {
                Library.AddFile(file.RelativePath);
            }

            items.Add(new DiscItem(n, null, ItemState.Placed, true, Array.Empty<FlaggedRegion>(), files, false));
        }

        return new DiscPart(PartKind.AudioTracks, items, naming ?? Status(NamingStatus.LookingUp), pending);
    }

    /// <summary>A copied file already in the library, with what the tag reader finds inside it.</summary>
    public DiscItem Copied(
        string discPath,
        string? title = null,
        string? album = null,
        string? albumArtist = null,
        string? artist = null,
        int? year = null,
        bool cover = false,
        double seconds = 100)
    {
        var extension = Path.GetExtension(discPath).ToLowerInvariant();
        var named = title is not null && album is not null;
        var tree = extension == ".mp3" ? LibraryTree.Mp3 : extension == ".flac" ? LibraryTree.Flac : LibraryTree.Other;
        var path = named
            ? $@"{(tree == LibraryTree.Mp3 ? "MP3" : tree == LibraryTree.Flac ? "FLAC" : "Other")}\{albumArtist ?? artist ?? "Unknown Artist"}\{album}\{Path.GetFileName(discPath)}"
            : $@"Discs\MYDISC\{discPath}";
        Library.AddFile(path);
        TagReader.Info[path] = new EmbeddedInfo(
            new TagFields(title, artist, albumArtist, album, null, null, null, null, year, false),
            cover,
            TimeSpan.FromSeconds(seconds));
        return new DiscItem(
            null,
            discPath,
            ItemState.Placed,
            true,
            Array.Empty<FlaggedRegion>(),
            new[] { new LibraryFile(named ? tree : LibraryTree.Discs, path) },
            false,
            LackedNames: !named);
    }

    public static DiscPart FilesPart(NamingStatus status, params DiscItem[] items)
        => new(PartKind.AudioFiles, items, Status(status), null);

    public DiscRecordEntry PutFileDisc(NamingStatus status, params DiscItem[] items)
        => PutDisc(state: DiscState.Finished, parts: FilesPart(status, items));

    /// <summary>The tag writes made to the copy of the file a copied item came from.</summary>
    public IReadOnlyList<TagWriteRequest> WritesTo(DiscItem item)
    {
        var original = item.LibraryFiles.Single().RelativePath;
        return TagWriter.Calls.Where(c => Library.OriginalOfCopy(c.Path) == original).Select(c => c.Request).ToList();
    }

    // ---- MusicBrainz -------------------------------------------------------------------

    public static MbMedium Medium(int position, params double[] lengths)
        => new(position, lengths
            .Select((s, i) => new MbTrack(i + 1, $"Medium {position} Track {i + 1}", null, TimeSpan.FromSeconds(s)))
            .ToList());

    public static MbRelease Release(
        string id,
        string title = "Online Album",
        string artist = "Online Artist",
        string? date = "1994-03-01",
        bool hasCover = false,
        bool variousArtists = false,
        params MbMedium[] media)
        => new(
            id,
            "group-of-" + id,
            title,
            artist,
            variousArtists,
            date,
            hasCover,
            media.Length > 0
                ? media
                : new[]
                {
                    new MbMedium(1, DefaultLengths
                        .Select((s, i) => new MbTrack(i + 1, $"{id} track {i + 1}", $"{id} artist {i + 1}", TimeSpan.FromSeconds(s)))
                        .ToList()),
                });

    public static OnlineReply<MbDiscLookup> Exact(params MbRelease[] releases)
        => new(true, new MbDiscLookup(MbDiscMatch.Exact, releases), null);

    public static OnlineReply<MbDiscLookup> Approximate(params MbRelease[] releases)
        => new(true, new MbDiscLookup(MbDiscMatch.Approximate, releases), null);

    public static OnlineReply<MbDiscLookup> NoMatch()
        => new(true, new MbDiscLookup(MbDiscMatch.None, Array.Empty<MbRelease>()), null);

    public static OnlineReply<MbDiscLookup> NoAnswer() => new(false, null, "timed out");

    public static OnlineReply<IReadOnlyList<MbRelease>> Found(params MbRelease[] releases) => new(true, releases, null);

    public static NamingCandidate Candidate(MbRelease release, int tracks = 3)
        => new(release.Id, release.Artist, release.Title, release.Date is null ? null : int.Parse(release.Date[..4]), tracks);
}
