using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

/// <summary>Discs, records and verdicts with values that are easy to find in a report.</summary>
internal static class Samples
{
    // Raw bytes use only the hex digits A-F, so no decimal number in a report can be mistaken for them.
    public static readonly byte[] TocRaw =
    {
        0xAB, 0xCD, 0xEF, 0xFA, 0xCE, 0xDE, 0xAD, 0xBE, 0xEF, 0xBA, 0xDD, 0xAD,
        0xFE, 0xED, 0xFA, 0xDE, 0xCA, 0xFE, 0xBA, 0xBE, 0xDE, 0xCA, 0xFB, 0xAD,
    };

    public static readonly byte[] TextPacksRaw =
    {
        0xFE, 0xED, 0xFA, 0xCE, 0xCA, 0xFE, 0xBE, 0xEF, 0xDE, 0xAD, 0xFA, 0xDE, 0xAB, 0xBA, 0xCD, 0xDC, 0xEE, 0xFF,
        0xBB, 0xAA, 0xDD, 0xCC, 0xFF, 0xEE, 0xAC, 0xDC, 0xBF, 0xFB, 0xEA, 0xAE, 0xDB, 0xBD, 0xCF, 0xFC, 0xAF, 0xFA,
    };

    public static readonly byte[] CoverBytes =
    {
        0xFF, 0xDB, 0xFF, 0xEA, 0xBC, 0xDE, 0xFA, 0xBB, 0xCC, 0xDD, 0xEE, 0xAF, 0xBF, 0xCF, 0xDF, 0xEF,
        0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0xFA, 0xEB, 0xDC, 0xCD, 0xBE, 0xAF, 0xFD, 0xEC, 0xDB, 0xCA,
    };

    public static IReadOnlyList<HandlerVerdict> Verdicts() => new[]
    {
        new HandlerVerdict("HandlerAlpha", true, "ReasonAlpha: has two audio tracks"),
        new HandlerVerdict("HandlerBeta", false, "ReasonBeta: no audio files found"),
    };

    public static DiscDescription FullDescription(string vendor = "VENDORX", string volumeLabel = "VOLLABELX") => new(
        Drive: Gathered(new DriveDetails(new DriveKey("SERIAL-0042"), 'F', vendor, "PRODUCTX-DVD", "FW1.07")),
        Volume: Gathered(new VolumeInfo("CDFSX", volumeLabel, 0xCAFEF00D, 734_003_200)),
        TableOfContents: Gathered(new TableOfContents(
            new[]
            {
                new TocSession(1, 1, 2, 150_000),
                new TocSession(2, 3, 3, 200_000),
            },
            new[]
            {
                new TocTrack(1, 1, TrackType.Audio, 0, 60_000),
                new TocTrack(2, 1, TrackType.Audio, 60_000, 90_000),
                new TocTrack(3, 2, TrackType.Data, 161_400, 38_600),
            },
            TocRaw.ToArray())),
        OnDiscText: Gathered(new OnDiscText(
            TextPacksRaw.ToArray(),
            new DecodedCdText(
                "ALBUMTITLEX",
                "ALBUMARTISTX",
                new[]
                {
                    new DecodedCdTextTrack(1, "Track One Title", "Artist A"),
                    new DecodedCdTextTrack(2, "Zweiter Titel é", null),
                }))),
        FileListing: Gathered(new FileListing(
            new[]
            {
                new FileListingEntry("FOLDERX", 0, "", true, false),
                new FileListingEntry(@"FOLDERX\song01.mp3", 4_123_456, ".mp3", false, false),
                new FileListingEntry(@"FOLDERX\a = b; c, d (1).flac", 31_000_001, ".flac", false, false),
                new FileListingEntry("Track01.cda", 44, ".cda", false, true),
            },
            OmittedCount: 7)));

    /// <summary>A disc where every kind of "not gathered" appears.</summary>
    public static DiscDescription PartlyGatheredDescription() => new(
        Drive: Gathered(new DriveDetails(new DriveKey("VENDORY|PRODUCTY"), 'G', "VENDORY", "PRODUCTY", "2.0b")),
        Volume: new DescriptionPart<VolumeInfo>(GatherStatus.Absent, null, null),
        TableOfContents: new DescriptionPart<TableOfContents>(GatherStatus.Failed, null, "TOCERRORX: Windows error 21, the device is not ready"),
        OnDiscText: new DescriptionPart<OnDiscText>(GatherStatus.Absent, null, null),
        FileListing: new DescriptionPart<FileListing>(GatherStatus.Failed, null, "LISTERRORX: timed out after 60 seconds"));

    public static DiscRecordEntry RecordEntry(DiscIdentity identity, DiscDescription description) => new(
        Identity: identity,
        FirstInserted: new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(1)),
        Description: description,
        State: DiscState.Reading,
        VerifyOn: true,
        SetAside: false,
        Parts: new[]
        {
            new DiscPart(
                PartKind.AudioTracks,
                new[]
                {
                    new DiscItem(1, null, ItemState.Placed, true, Array.Empty<FlaggedRegion>(),
                        new[] { new LibraryFile(LibraryTree.Mp3, @"MP3\AppliedArtistX\AppliedAlbumX\01 - Placed.mp3") }, false),
                    new DiscItem(2, null, ItemState.Unreadable, false,
                        new[] { new FlaggedRegion(FlaggedRegionKind.Unreadable, 1200, 26, false) },
                        Array.Empty<LibraryFile>(), false),
                },
                new PartNaming(
                    NamingStatus.Confident,
                    new NamingResult(
                        "AppliedArtistX",
                        "AppliedAlbumX",
                        1998,
                        null,
                        null,
                        new[] { new NamedTrack(1, "Applied Track One", null), new NamedTrack(2, "Applied Track Two", null) },
                        CoverBytes.ToArray(),
                        NamingSource.Online,
                        "release-0009"),
                    new[]
                    {
                        new NamingCandidate("release-0001", "CandArtistAlpha", "CandAlbumAlpha", 1999, 12),
                        new NamingCandidate("release-0002", "CandArtistBeta", "CandAlbumBeta", 2001, 12),
                    },
                    RetryDue: false),
                PendingOperation: null),
        },
        SaveFolder: new SaveFolder(@"C:\Users\tester\Music\Rips", 0x1234ABCD),
        OwnedLeafFolders: new[] { @"MP3\AppliedArtistX\AppliedAlbumX" },
        Problem: new DiscProblem("Track 2 could not be read", new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.FromHours(1)), null));

    private static DescriptionPart<T> Gathered<T>(T value) => new(GatherStatus.Gathered, value, null);
}
