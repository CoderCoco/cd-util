using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

/// <summary>Builders for what Session gives the Window.</summary>
internal static class Views
{
    public static readonly DiscIdentity Disc = new("disc-one");

    public static OpticalDriveInfo Drive(char letter, string vendor, string product, bool mediaPresent, string key) =>
        new(new DriveDetails(new DriveKey(key), letter, vendor, product, "1.00"), mediaPresent);

    public static SessionView MainView() => new(
        Setup: null,
        Status: new StatusLine("Waiting for a disc", StatusTone.Working, WaitingReason.WaitingForDisc),
        SaveDriveMessage: null,
        SelectedDrive: null,
        SaveFolder: null,
        SaveFolderSpace: null,
        Now: null,
        Finishing: Array.Empty<FinishingEntry>(),
        NeedsName: Array.Empty<NeedsNameEntry>(),
        Unfinished: Array.Empty<UnfinishedEntry>(),
        Problems: Array.Empty<ProblemView>(),
        Finished: Array.Empty<FinishedEntry>(),
        OpenQuestion: null,
        Verify: true,
        EjectWhenRead: true,
        DiscBeingRead: false);

    public static SetupView Setup() => new(
        Drives: Array.Empty<OpticalDriveInfo>(),
        SelectedDrive: null,
        SaveFolderPath: null,
        DriveInvalidReason: null,
        SaveFolderInvalidReason: null,
        SaveFolderSpace: null,
        CanStart: false,
        CanCancel: false);

    public static NowView Now(string name, params ItemView[] items) =>
        new(Disc, name, items, Array.Empty<string>(), Array.Empty<DiscAction>());

    public static ItemView Track(int number, string title, ItemDisplayState state, double? percent = null, params FlaggedRegion[] regions) =>
        new(PartKind.AudioTracks, number, title, state, percent, regions);

    public static ItemView File(string title, ItemDisplayState state) =>
        new(PartKind.AudioFiles, null, title, state, null, Array.Empty<FlaggedRegion>());

    public static NamingQuestion Question() => new(
        Disc: Disc,
        Part: PartKind.AudioTracks,
        DiscHasBothParts: false,
        Origin: NamingQuestionOrigin.DiscJustCameOut,
        Inserted: new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero),
        ItemCount: 15,
        TotalLength: new TimeSpan(0, 58, 12),
        CouldNotLookUp: false,
        Candidates: Array.Empty<NamingCandidate>(),
        AlbumText: "",
        ArtistText: "");
}
