using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>A disc as the tests script it: what describing it gives, and the parts its record has.</summary>
internal sealed class TestDisc
{
    /// <summary>Length of every test track: three minutes.</summary>
    public const int TrackSectors = 180 * 75;

    private TestDisc(DiscIdentity? identity, DiscDescription description, IReadOnlyList<DiscPart> parts, IReadOnlyList<HandlerVerdict> verdicts, string? noClaimReason)
    {
        Identity = identity;
        Description = description;
        Parts = parts;
        Verdicts = verdicts;
        NoClaimReason = noClaimReason;
    }

    public DiscIdentity? Identity { get; }

    public DiscIdentity Id => Identity ?? throw new InvalidOperationException("Test script error: this disc has no identity.");

    public DiscDescription Description { get; }

    public IReadOnlyList<DiscPart> Parts { get; }

    public IReadOnlyList<HandlerVerdict> Verdicts { get; }

    public string? NoClaimReason { get; }

    public ArrivedDisc Arrived => new(Description, Identity, Verdicts, NoClaimReason);

    public static TestDisc AudioCd(string id, int tracks = 3) =>
        new(new DiscIdentity(id), Describe(tracks, 0, 0), new[] { TrackPart(tracks) }, Claims(true, false), null);

    public static TestDisc FileDisc(string id, int files = 3, int omitted = 0) =>
        new(new DiscIdentity(id), Describe(0, files, omitted), new[] { FilePart(files) }, Claims(false, true), null);

    public static TestDisc Both(string id, int tracks = 3, int files = 2) =>
        new(new DiscIdentity(id), Describe(tracks, files, 0), new[] { TrackPart(tracks), FilePart(files) }, Claims(true, true), null);

    /// <summary>A disc no handler claims; with a null id it also has no identity.</summary>
    public static TestDisc Unclaimed(string? id, string reason) =>
        new(id is null ? null : new DiscIdentity(id), Describe(0, 2, 0), Array.Empty<DiscPart>(), Claims(false, false), reason);

    /// <summary>The disc's entry as first created: every item pending, every part looking up.</summary>
    public DiscRecordEntry Record(DateTimeOffset? inserted = null, SaveFolder? saveFolder = null) =>
        new(
            Id,
            inserted ?? new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(1)),
            Description,
            DiscState.Reading,
            true,
            false,
            Parts,
            saveFolder ?? SessionHarness.Save,
            new[] { @"MP3\Blur\Parklife", @"FLAC\Blur\Parklife" },
            null);

    private static IReadOnlyList<HandlerVerdict> Claims(bool audioCd, bool fileDisc) => new[]
    {
        new HandlerVerdict("Audio CD", audioCd, audioCd ? "Has audio tracks" : "No audio tracks"),
        new HandlerVerdict("Audio-file disc", fileDisc, fileDisc ? "Has audio files" : "No audio files"),
    };

    private static DiscPart TrackPart(int tracks) =>
        new(
            PartKind.AudioTracks,
            Enumerable.Range(1, tracks).Select(n => new DiscItem(n, null, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false)).ToList(),
            Names.LookingUp,
            null);

    private static DiscPart FilePart(int files) =>
        new(
            PartKind.AudioFiles,
            Enumerable.Range(1, files).Select(n => new DiscItem(null, FilePath(n), ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false)).ToList(),
            Names.LookingUp,
            null);

    private static string FilePath(int n) => $@"Album\{n:00} Song.mp3";

    private static DiscDescription Describe(int tracks, int files, int omitted)
    {
        var drive = new DescriptionPart<DriveDetails>(
            GatherStatus.Gathered,
            new DriveDetails(SessionHarness.DriveK, SessionHarness.DriveLetter, "ACME", "CD-RW 52x", "1.0"),
            null);

        var tocTracks = Enumerable.Range(1, tracks)
            .Select(n => new TocTrack(n, 1, TrackType.Audio, (n - 1) * TrackSectors, TrackSectors))
            .ToList();
        if (files > 0)
        {
            tocTracks.Add(new TocTrack(tracks + 1, tracks > 0 ? 2 : 1, TrackType.Data, tracks * TrackSectors + 11400, 20000));
        }

        var toc = new DescriptionPart<TableOfContents>(
            GatherStatus.Gathered,
            new TableOfContents(
                new[] { new TocSession(1, 1, tocTracks.Count, tocTracks.Sum(t => t.LengthSectors) + 11400) },
                tocTracks,
                new byte[] { 0, 1, 2 }),
            null);

        var volume = files > 0
            ? new DescriptionPart<VolumeInfo>(GatherStatus.Gathered, new VolumeInfo("CDFS", "MY_DISC", 0x1234, 600_000_000), null)
            : new DescriptionPart<VolumeInfo>(GatherStatus.Absent, null, null);

        var listing = files > 0
            ? new DescriptionPart<FileListing>(
                GatherStatus.Gathered,
                new FileListing(
                    Enumerable.Range(1, files).Select(n => new FileListingEntry(FilePath(n), 5_000_000, ".mp3", false, false)).ToList(),
                    omitted),
                null)
            : new DescriptionPart<FileListing>(GatherStatus.Absent, null, null);

        return new DiscDescription(drive, volume, toc, new DescriptionPart<OnDiscText>(GatherStatus.Absent, null, null), listing);
    }
}

/// <summary>Naming of a part, as the tests need it.</summary>
internal static class Names
{
    public static PartNaming LookingUp { get; } = new(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false);

    public static PartNaming Awaiting { get; } = new(NamingStatus.AwaitingAnswer, null, Array.Empty<NamingCandidate>(), true);

    public static PartNaming NotApplicable { get; } = new(NamingStatus.NotApplicable, null, Array.Empty<NamingCandidate>(), false);

    public static PartNaming NeedsName(params NamingCandidate[] candidates) => new(NamingStatus.NeedsName, null, candidates, false);

    public static PartNaming Confident(string artist = "Blur", string album = "Parklife", NamingSource source = NamingSource.Online) =>
        new(NamingStatus.Confident, Result(artist, album, source), Array.Empty<NamingCandidate>(), false);

    public static PartNaming ByPerson(string artist, string album) =>
        new(NamingStatus.ByPerson, Result(artist, album, NamingSource.ByPerson), Array.Empty<NamingCandidate>(), false);

    private static NamingResult Result(string artist, string album, NamingSource source) =>
        new(artist, album, 1994, null, null, Array.Empty<NamedTrack>(), null, source, source == NamingSource.Online ? "release-1" : null);
}

/// <summary>Changes to a disc's entry, written the way the tests read.</summary>
internal static class RecordChanges
{
    private static readonly FlaggedRegion Region = new(FlaggedRegionKind.Disagreement, 750, 75, false);

    /// <summary>Puts every item of every part in one state.</summary>
    public static DiscRecordEntry AllItems(this DiscRecordEntry entry, ItemState state) =>
        entry with { Parts = entry.Parts.Select(p => p with { Items = p.Items.Select(i => InState(i, state)).ToList() }).ToList() };

    /// <summary>Sets the states of one part's items, in order.</summary>
    public static DiscRecordEntry Items(this DiscRecordEntry entry, PartKind part, params ItemState[] states) =>
        entry.ChangePart(part, p =>
        {
            if (states.Length != p.Items.Count)
            {
                throw new InvalidOperationException("Test script error: one state per item is needed.");
            }

            return p with { Items = p.Items.Select((i, n) => InState(i, states[n])).ToList() };
        });

    /// <summary>Moves every item that is in one state to another.</summary>
    public static DiscRecordEntry Move(this DiscRecordEntry entry, ItemState from, ItemState to) =>
        entry with { Parts = entry.Parts.Select(p => p with { Items = p.Items.Select(i => i.State == from ? InState(i, to) : i).ToList() }).ToList() };

    /// <summary>Marks the item at an index of a part as flagged.</summary>
    public static DiscRecordEntry Flagged(this DiscRecordEntry entry, PartKind part, int index) =>
        entry.ChangePart(part, p => p with { Items = p.Items.Select((i, n) => n == index ? i with { FlaggedRegions = new[] { Region } } : i).ToList() });

    /// <summary>Marks the item at an index of a part as not checked.</summary>
    public static DiscRecordEntry NotChecked(this DiscRecordEntry entry, PartKind part, int index) =>
        entry.ChangePart(part, p => p with { Items = p.Items.Select((i, n) => n == index ? i with { Checked = false } : i).ToList() });

    public static DiscRecordEntry Naming(this DiscRecordEntry entry, PartKind part, PartNaming naming) =>
        entry.ChangePart(part, p => p with { Naming = naming });

    public static DiscRecordEntry NamingOfAllParts(this DiscRecordEntry entry, PartNaming naming) =>
        entry with { Parts = entry.Parts.Select(p => p with { Naming = naming }).ToList() };

    public static IReadOnlyList<ItemState> States(this DiscRecordEntry entry) =>
        entry.Parts.SelectMany(p => p.Items).Select(i => i.State).ToList();

    public static PartNaming NamingOf(this DiscRecordEntry entry, PartKind part) => entry.Parts.Single(p => p.Kind == part).Naming;

    private static DiscRecordEntry ChangePart(this DiscRecordEntry entry, PartKind part, Func<DiscPart, DiscPart> change)
    {
        if (entry.Parts.All(p => p.Kind != part))
        {
            throw new InvalidOperationException($"Test script error: the disc has no {part} part.");
        }

        return entry with { Parts = entry.Parts.Select(p => p.Kind == part ? change(p) : p).ToList() };
    }

    private static DiscItem InState(DiscItem item, ItemState state)
    {
        if (state != ItemState.Placed)
        {
            return item with { State = state };
        }

        var name = item.TrackNumber is { } n ? $"{n:00} - Track {n}" : Path.GetFileNameWithoutExtension(item.DiscPath!);
        IReadOnlyList<LibraryFile> files = item.LibraryFiles.Count > 0
            ? item.LibraryFiles
            : new[]
            {
                new LibraryFile(LibraryTree.Mp3, $@"MP3\Blur\Parklife\{name}.mp3"),
                new LibraryFile(LibraryTree.Flac, $@"FLAC\Blur\Parklife\{name}.flac"),
            };
        return item with { State = ItemState.Placed, Checked = true, LibraryFiles = files };
    }
}
