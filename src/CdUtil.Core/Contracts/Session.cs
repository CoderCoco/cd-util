namespace CdUtil.Core.Contracts;

/// <summary>
/// The settings remembered between runs: the optical drive (by drive key, with the letter last
/// known), the save folder, Verify and eject-when-read (both default on).
/// Serves SES-012, DRIVE-003, LIB-070.
/// </summary>
public sealed record AppSettings(DriveKey? Drive, char? DriveLetter, SaveFolder? SaveFolder, bool Verify, bool EjectWhenRead, OutputFormats OutputFormats = OutputFormats.Both, bool CompareWithOtherRips = true, bool LabelDamagedTracks = true, int? DriveReadRetries = null)
{
    public bool Repair { get; init; } = true;

    /// <summary>Whether repairs may use the graphics card. Serves SES-335.</summary>
    public bool RepairOnCard { get; init; } = true;

    /// <summary>How labelling of damaged tracks was set when tracks were last marked; null before that was noted.</summary>
    public bool? LabelledAtLastStart { get; init; }
}

/// <summary>
/// Where settings are kept. A null load means the app has never been set up (first run).
/// Serves SES-002, SES-012.
/// </summary>
public interface ISettingsStore
{
    Task<AppSettings?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}

/// <summary>The three sounds, each distinguishable from the other two. Serves SES-065, UI-072.</summary>
public enum SoundKind
{
    Done,
    NeedsName,
    Problem,
}

/// <summary>What a notification is about, which decides the view shown when it is clicked. Serves UI-070, UI-071, SES-123.</summary>
public enum NotificationKind
{
    DiscRead,
    NeedsName,
    Problem,
    UnfinishedAtClose,
}

/// <summary>One notification Session asks for. Serves SES-060..063, SES-074, SES-090, SES-123, UI-070, UI-071.</summary>
public sealed record NotificationRequest(NotificationKind Kind, string Text, DiscIdentity? Disc);

/// <summary>What the status line's one state or reason is, which gives its colour. Serves UI-020.</summary>
public enum StatusTone
{
    Working,
    WaitingOnPerson,
    Problem,
}

/// <summary>
/// The single current state or waiting reason, in words; <see cref="WaitingReason"/> is set
/// while reading is not progressing. Serves SES-110, SES-111, UI-020.
/// </summary>
public sealed record StatusLine(string Text, StatusTone Tone, WaitingReason? WaitingReason);

/// <summary>The two save-drive conditions that do not stop reading. Serves SES-112, SES-113, UI-030.</summary>
public enum SaveDriveCondition
{
    Disconnected,
    Full,
}

/// <summary>A save-drive message, shown as a banner beside the status line. Serves SES-112, SES-113, UI-030.</summary>
public sealed record SaveDriveMessage(SaveDriveCondition Condition, string Text);

/// <summary>The states a track or file is shown in. Serves UI-022, UI-025, UI-031.</summary>
public enum ItemDisplayState
{
    NotStarted,
    Reading,
    Checking,
    Read,
    Encoding,
    PlacedChecked,
    PlacedNotChecked,
    Flagged,
    Unreadable,
    Failed,

    /// <summary>Flagged, matching other rips and not yet listened to. Only the window shows this.</summary>
    Repaired,
}

/// <summary>
/// One track or file as shown: its state, its progress while being read or checked, and its
/// flagged regions. Serves SES-100, SES-105, UI-022..025.
/// </summary>
public sealed record ItemView(
    PartKind Part,
    int? TrackNumber,
    string Title,
    ItemDisplayState State,
    double? Percent,
    IReadOnlyList<FlaggedRegion> FlaggedRegions,
    bool CanReadAgain = false,
    IReadOnlyList<TrackSpot>? Spots = null,
    TrackAudio? Audio = null,
    TrackVerdict? Verdict = null,
    bool SoundsFine = false,
    IReadOnlyList<HeardSection>? Heard = null,
    bool CanReadDeeply = false)
{
    public IReadOnlyList<TrackSpot> Spots { get; init; } = Spots ?? Array.Empty<TrackSpot>();

    public bool StillChecking { get; init; }
    public RebuiltInfo? Rebuilt { get; init; }

    /// <summary>The person skipped the rest of this track. Serves SES-363.</summary>
    public bool Skipped { get; init; }

    /// <summary>The sections of the track split into pieces, and what its files are marked with. Serves SES-298.</summary>
    public IReadOnlyList<SectionSplit>? Splits { get; init; }
    public DamageMark? Mark { get; init; }

    /// <summary>The kept as-read clips, one for each rebuilt place; empty once they are gone.</summary>
    public IReadOnlyList<string> AsReadFiles { get; init; } = Array.Empty<string>();

    /// <summary>The attempts kept for the track, to be heard and chosen. Serves SES-336.</summary>
    public IReadOnlyList<AttemptView> Attempts { get; init; } = Array.Empty<AttemptView>();

    /// <summary>The attempt chosen by ear; null while the track is as read.</summary>
    public int? ChosenAttempt { get; init; }

    /// <summary>Stretches agreed on only after re-reading, to be confirmed by ear. Serves SES-343.</summary>
    public IReadOnlyList<TrackStretch> ToConfirm { get; init; } = Array.Empty<TrackStretch>();

    /// <summary>The parts the person marked to be heard. Serves SES-351.</summary>
    public IReadOnlyList<TrackStretch> MarkedParts { get; init; } = Array.Empty<TrackStretch>();

    /// <summary>The parts with a best guess in, each with its clip as read. Serves SES-351.</summary>
    public IReadOnlyList<GuessView> Guesses { get; init; } = Array.Empty<GuessView>();

    /// <summary>The parts whose guess is being put in or taken out. Serves SES-351.</summary>
    public IReadOnlyList<TrackStretch> Guessing { get; init; } = Array.Empty<TrackStretch>();

    /// <summary>How far learning its disc's sound has got, from 0 to 1, while this track waits on it; null otherwise. Serves SES-355.</summary>
    public double? Learning { get; init; }

    /// <summary>How many tracks of its disc an AI guess can learn from. Serves SES-357.</summary>
    public int SongsToLearnFrom { get; init; }

    /// <summary>How many of the spots are of each kind. Serves SES-189.</summary>
    public SpotCounts Counts => SpotCounts.Of(Spots);
}

/// <summary>An attempt kept for a track: its number, how many words it changes, and its places. Serves SES-336.</summary>
public sealed record AttemptView(int Number, int WordsChanged, IReadOnlyList<AttemptPlace> Places);

/// <summary>A part with a guess in, its clip as read (empty where it is not kept), and its kind. Serves SES-351, SES-357.</summary>
public sealed record GuessView(TrackStretch Part, string AsRead, GuessKind Kind = GuessKind.Best);

/// <summary>A place an attempt changes, from the track's start, with its clips; a clip is empty where it is not kept.</summary>

public sealed record AttemptPlace(RecoveredRegion Place, string AsRead, string Attempt);

/// <summary>
/// The saved audio of one audio track: the track's length in sectors, the library files that
/// hold the audio its spots belong to (none while that is not saved), and where the save folder
/// now is, null while its volume is not attached. Serves UI-177, UI-179, UI-181.
/// </summary>
public sealed record TrackAudio(int LengthSectors, IReadOnlyList<LibraryFile> Files, string? SaveFolderPath);

/// <summary>Actions Session may offer for the disc in the drive. Serves SES-033, SES-034, SES-043, SES-050.</summary>
public enum DiscAction
{
    RipAgain,
    TryThoseAgain,
    TryAgain,

    /// <summary>Read an unfinished disc again from the beginning. Serves SES-149..154.</summary>
    StartOver,
}

/// <summary>
/// The Now view: the disc in the drive, its items, the messages Session has for it (for
/// example "Already ripped on ...", "This disc will need a name when it finishes", the folder
/// actually used, how many items were not examined) and the actions offered.
/// Serves SES-032..034, SES-043, SES-073, SES-075, SES-076, SES-083, SES-100, UI-022.
/// </summary>
public sealed record NowView(
    DiscIdentity? Disc,
    string Name,
    IReadOnlyList<ItemView> Items,
    IReadOnlyList<string> Messages,
    IReadOnlyList<DiscAction> Actions,
    ReadSpeed? Speed = null,
    DiscRing? Ring = null,
    DiscFigures? Figures = null,
    SpeedHistory? Speeds = null,
    CurrentStep? Step = null,
    DiscMap? Map = null,
    RipLookupResult? RipLookup = null)
{
    public StageProgress? Stage { get; init; }

    /// <summary>The disc's cover; null where there is nothing to say of one. Serves SES-310.</summary>
    public DiscCover? Cover { get; init; }
    public bool CanStopHere { get; init; }

    /// <summary>A track is being read that can be jumped ahead in or skipped. Serves SES-360.</summary>
    public bool CanPass { get; init; }

    /// <summary>The jump or skip waiting to be acted on; null when none is. Serves SES-362.</summary>
    public PassRequest? PassWaiting { get; init; }

    /// <summary>The disc is struggling, and can be ejected to be cleaned. Serves SES-226.</summary>
    public bool CleaningOffered { get; init; }

    /// <summary>The close matches the disc being read can be named by at a press. Serves SES-240.</summary>
    public IReadOnlyList<NamingCandidate> NameChoices { get; init; } = Array.Empty<NamingCandidate>();
}

/// <summary>What the app is doing with the disc this moment. Serves SES-176, UI-131.</summary>
public enum StepKind
{
    WaitingForDrive,
    WaitingForSaveDrive,
    WaitingForLocalDisk,
    Retrying,
    ReReading,
    FirstRead,
    Checking,
    WaitingForConversion,
    ReadingBySector,
    TryingSilenceAgain,

    /// <summary>A disc being started over waits for the read in progress to end. Serves SES-185, UI-148.</summary>
    StartingOver,

    /// <summary>A repair is being worked out, which the drive takes no part in. Serves SES-236, UI-260.</summary>
    Repairing,
}

/// <summary>
/// The current step: what is being done, to which track, for a retry or re-read at which position
/// (sectors from the start of the track) and on which attempt of how many; when the latest report
/// or the wait began; and when this was taken. Serves SES-176, UI-131..134.
/// </summary>
public sealed record CurrentStep(
    StepKind Kind,
    int? TrackNumber,
    int? PositionSectors,
    int? Attempt,
    int? AttemptLimit,
    DateTimeOffset Since,
    DateTimeOffset AsOf)
{
    /// <summary>Whether a spot the drive cannot get through is left to be tried again later. Serves SES-237.</summary>
    public bool LeftIfStuck { get; init; }
}

/// <summary>
/// How the disc in the Now view is going in numbers. Time, extra reads and re-reading time
/// describe this run of the app; the region counts come from the disc record. Bytes are the
/// sizes of the disc's files in the MP3 and FLAC trees; <see cref="PositionSectors"/> counts from
/// the start of the disc and is null while no audio track is being read. The audio bytes are those of
/// the disc's audio got off it so far, and of all of it; both are zero for a disc with no audio tracks.
/// Serves SES-166..170, SES-172, UI-121..126.
/// </summary>
public sealed record DiscFigures(
    TimeSpan TimeSpent,
    TimeSpan? TimeLeft,
    int Recovered,
    int Flagged,
    int ExtraReads,
    TimeSpan ReReading,
    OutputFormats Formats,
    long Mp3Bytes,
    long FlacBytes,
    int TracksPlaced,
    int TracksEncoding,
    int TracksWaiting,
    int? PositionSectors,
    int HardToRead = 0,
    SpotCounts? Spots = null,
    long AudioBytesRead = 0,
    long AudioBytesTotal = 0)
{
    public bool TimeLeftIsAtMost { get; init; }

    /// <summary>The audio taken off the disc again to check it; null outside the checking stages. Serves SES-223.</summary>
    public long? AudioBytesReadAgain { get; init; }
}

/// <summary>One whole second of the clock and the mean of the read speeds reported in it. Serves SES-171.</summary>
public sealed record SpeedSample(DateTimeOffset Time, double Speed, bool Rereading);

/// <summary>
/// The read speeds of the last five minutes, oldest first, the maximum for the loaded disc
/// where known, and the time the history was taken. Serves SES-171, UI-120.
/// </summary>
public sealed record SpeedHistory(IReadOnlyList<SpeedSample> Samples, double? Maximum, DateTimeOffset AsOf);

/// <summary>Totals for this run of the app. Serves SES-173, UI-127.</summary>
public sealed record RunTotals(int DiscsRead, TimeSpan Elapsed);

/// <summary>
/// How a spot that needed extra checking was settled. The order is the drawing order: a later kind
/// is drawn over an earlier one. Serves SES-188, UI-152.
/// </summary>
public enum RingMarkKind
{
    /// <summary>A hard-to-read spot the check has not yet passed over. Serves SES-191.</summary>
    HardToReadPending,
    MatchedOnReread,
    ThreeReads,
    Voted,
    NotChecked,
    Silence,
    Rebuilt,

    /// <summary>A stretch the person rated from 2 to 5, in place of how it was read. Serves SES-327.</summary>
    Rated2,
    Rated3,
    Rated4,
    Rated5,
}

/// <summary>One spot of a track: its kind, and its start and length in sectors within the track. Serves SES-188, SES-189.</summary>
public sealed record TrackSpot(RingMarkKind Kind, int StartSector, int LengthSectors)
{
    /// <summary>What the person rated it, from 1 to 5; null where they have not. Serves SES-329.</summary>
    public int? Rating { get; init; }
}

/// <summary>The number of spots of each kind, and of all that needed extra checking. Serves SES-189.</summary>
public sealed record SpotCounts(int Matched, int ThreeReads, int Voted, int NotChecked, int Silence)
{
    public int Total => Matched + ThreeReads + Voted + NotChecked + Silence;

    // @spec SES-330
    public static SpotCounts Of(IEnumerable<TrackSpot> spots)
    {
        var by = spots.Where(s => s.Rating != 1).ToLookup(s => s.Kind);
        return new SpotCounts(
            by[RingMarkKind.MatchedOnReread].Count(),
            by[RingMarkKind.ThreeReads].Count(),
            by[RingMarkKind.Voted].Count(),
            by[RingMarkKind.NotChecked].Count(),
            by[RingMarkKind.Silence].Count());
    }
}

/// <summary>A marked spot: where it starts and how long it is, as shares of the item's length. Serves SES-163.</summary>
public sealed record RingMark(double Start, double Length, RingMarkKind Kind);

/// <summary>
/// One track or file in the disc ring: its weight in bytes, the share of its work done, its
/// marked spots and whether it is unreadable. Serves SES-161..163.
/// </summary>
public sealed record RingSegment(long Weight, double Filled, IReadOnlyList<RingMark> Marks, bool Unreadable)
{
    /// <summary>
    /// For a track read and now being read again to check it, how far that has got; else null.
    /// Serves SES-234.
    /// </summary>
    public double? Again { get; init; }
}

/// <summary>
/// The disc as a progress ring: one segment per item, the overall percentage, and how many of
/// the items are placed. Serves SES-161, SES-164, SES-165.
/// </summary>
public sealed record DiscRing(IReadOnlyList<RingSegment> Segments, int Percent, int Placed, int Total);

/// <summary>
/// What a stretch of a disc's audio is known to be. From <see cref="HardToReadPending"/> on these are
/// the spot kinds of <see cref="RingMarkKind"/>, in its order. Serves SES-190.
/// </summary>
public enum DiscMapStatus
{
    NotRead,

    /// <summary>Delivered by one read that no check has passed.</summary>
    ReadOnce,

    /// <summary>Read on a disc whose Verify mode is off. Serves SES-192.</summary>
    ReadNotVerified,

    /// <summary>Both reads agreed.</summary>
    Agreed,

    /// <summary>Read more than once, the reads not agreeing yet.</summary>
    Unsettled,
    HardToReadPending,
    MatchedOnReread,
    ThreeReads,
    Voted,
    NotChecked,
    Silence,

    Rebuilt,

    /// <summary>Rated 1 by the person: shown as verified. Serves SES-327.</summary>
    SoundsFine,
    Rated2,
    Rated3,
    Rated4,
    Rated5,
}

/// <summary>Where one audio track starts, in sectors from the start of the disc. Serves SES-190.</summary>
public sealed record DiscMapTrack(int Number, int StartSector);

/// <summary>A stretch of one status, from its start sector up to the next run's. Serves SES-190.</summary>
public sealed record DiscMapRun(int StartSector, DiscMapStatus Status);

/// <summary>
/// The disc's audio as a list of runs: the first starts at the first audio sector, the last ends
/// before <see cref="EndSector"/>, and no two adjacent runs have the same status. Serves SES-190.
/// </summary>
public sealed record DiscMap(IReadOnlyList<DiscMapTrack> Tracks, IReadOnlyList<DiscMapRun> Runs, int EndSector);

/// <summary>A disc read but not yet complete. Serves SES-101.</summary>
public sealed record FinishingEntry(DiscIdentity Disc, string Name, int ItemsRemaining, int ItemsTotal = 0, string? ArtFile = null);

/// <summary>A disc part waiting for the person. Serves SES-102.</summary>
public sealed record NeedsNameEntry(
    DiscIdentity Disc,
    PartKind Part,
    int ItemCount,
    TimeSpan TotalLength,
    DateTimeOffset Inserted,
    SuggestedText PartialOnDiscText);

/// <summary>A disc in state reading that is not in the drive and not set aside. Serves SES-103.</summary>
public sealed record UnfinishedEntry(DiscIdentity Disc, string Name, DateTimeOffset Inserted, string? ArtFile = null);

/// <summary>One problem as listed. Serves SES-081, SES-104, UI-060.</summary>
public sealed record ProblemView(
    DiscIdentity? Disc, DateTimeOffset Time, string Reason, string? ReportPath, bool CanTryAgain, string? ArtFile = null, string? Name = null)
{
    /// <summary>Null where there is nothing to say of a cover. Serves SES-332.</summary>
    public ListCover? Cover { get; init; }
}

/// <summary>
/// What processing a finished disc took, with the average read speed where a speed was measured.
/// Serves SES-189.
/// </summary>
public sealed record FinishedFigures(TimeSpan TimeSpent, TimeSpan ReReading, int ExtraReads, int DropOuts, double? AverageSpeed);

/// <summary>
/// A finished disc with at least one placed item: its items, its ring as the disc record gives it,
/// its rip figures where the record has them, and the sizes of its files of each format.
/// Serves SES-105, SES-189.
/// </summary>
public sealed record FinishedEntry(
    DiscIdentity Disc,
    string Name,
    DateTimeOffset Inserted,
    IReadOnlyList<ItemView> Items,
    DiscRing? Ring = null,
    FinishedFigures? Figures = null,
    OutputFormats Formats = OutputFormats.Both,
    long Mp3Bytes = 0,
    long FlacBytes = 0,
    DiscMap? Map = null,
    RipLookupResult? RipLookup = null)
{
    /// <summary>Null where there is nothing to say of a cover. Serves SES-332.</summary>
    public ListCover? Cover { get; init; }

    /// <summary>Null where a repair is neither offered nor has been tried. Serves SES-338, SES-339.</summary>
    public RepairAgainView? RepairAgain { get; init; }

    /// <summary>The disc's songs can be given their own titles, artists and genres. Serves SES-381.</summary>
    public bool CanEditSongs { get; init; }
}

/// <summary>
/// Trying a repair again on a finished disc: whether it is offered, whether one can be started now,
/// how far the one under way for this disc has got and what the last one came to.
/// </summary>
public sealed record RepairAgainView(bool Offered, bool CanStart, double? Share = null, RetryResult? Result = null)
{
    /// <summary>The step of the try under way and the rips whose data it checks. Serves SES-342.</summary>
    public RetryStep Step { get; init; }

    public int Rips { get; init; }

    /// <summary>Whether the settings let repairs use the graphics card. Serves SES-342.</summary>
    public bool OnCard { get; init; }
}

/// <summary>
/// The disc that left the drive last, shown until another goes in: it as a finished disc is
/// described, when its media was removed (null where not known), its figures, and the read
/// speeds as they stood at its last report. Serves SES-320..325, UI-370.
/// </summary>
public sealed record LastDiscView(FinishedEntry Entry, DateTimeOffset? CameOut, DiscFigures Figures, SpeedHistory Speeds);

/// <summary>What opened a naming question. Serves UI-040, UI-052, SES-067.</summary>
public enum NamingQuestionOrigin
{
    DiscJustCameOut,
    Other,
}

/// <summary>
/// The one naming question on screen: which disc and part it is for, the part's count and
/// length, whether it is in the could-not-look-up form, the candidates, and the text its boxes
/// start with (what the person typed before, else suggested text).
/// Serves SES-063, SES-067..070, SES-078, UI-040..043, UI-054.
/// </summary>
public sealed record NamingQuestion(
    DiscIdentity Disc,
    PartKind Part,
    bool DiscHasBothParts,
    NamingQuestionOrigin Origin,
    DateTimeOffset Inserted,
    int ItemCount,
    TimeSpan TotalLength,
    bool CouldNotLookUp,
    IReadOnlyList<NamingCandidate> Candidates,
    string AlbumText,
    string ArtistText,
    LookupFailure? Failure = null,
    string DiscNumberText = "");

/// <summary>
/// The setup view's content. An invalid choice carries its reason; Start is enabled only when
/// both are valid; Cancel is offered when setup was opened at the person's request.
/// Serves SES-005..008, SES-014, UI-010, UI-012, UI-013.
/// </summary>
public sealed record SetupView(
    IReadOnlyList<OpticalDriveInfo> Drives,
    DriveKey? SelectedDrive,
    string? SaveFolderPath,
    string? DriveInvalidReason,
    string? SaveFolderInvalidReason,
    SaveFolderSpace? SaveFolderSpace,
    bool CanStart,
    bool CanCancel);

/// <summary>
/// Everything the Window shows, as Session gives it. Serves UI-001, UI-020..032, SES-100..105.
/// </summary>
public sealed record SessionView(
    SetupView? Setup,
    StatusLine Status,
    SaveDriveMessage? SaveDriveMessage,
    OpticalDriveInfo? SelectedDrive,
    SaveFolder? SaveFolder,
    SaveFolderSpace? SaveFolderSpace,
    NowView? Now,
    IReadOnlyList<FinishingEntry> Finishing,
    IReadOnlyList<NeedsNameEntry> NeedsName,
    IReadOnlyList<UnfinishedEntry> Unfinished,
    IReadOnlyList<ProblemView> Problems,
    IReadOnlyList<FinishedEntry> Finished,
    NamingQuestion? OpenQuestion,
    bool Verify,
    bool EjectWhenRead,
    bool DiscBeingRead,
    OutputFormats OutputFormats = OutputFormats.Both,
    IReadOnlyList<TimedActivity>? Activities = null,
    RunTotals? Run = null,
    bool CompareWithOtherRips = true)
{
    /// <summary>Genres being looked up for discs ripped earlier. Serves UI-598.</summary>
    public GenreProgress? Genres { get; init; }

    public bool RepairOnCard { get; init; } = true;

    public bool Repair { get; init; } = true;

    /// <summary>Whether files of damaged tracks are labelled. Serves ASK-027.</summary>
    public bool LabelDamagedTracks { get; init; } = true;

    /// <summary>The drive retry limit in effect; null leaves the drive's own. Serves ASK-027.</summary>
    public int? DriveReadRetries { get; init; }

    /// <summary>The disc that is waiting to be cleaned and put back. Serves SES-228.</summary>
    public CleanRequest? ToClean { get; init; }

    /// <summary>The last disc, while no disc is in the drive or being read. Serves SES-320.</summary>
    public LastDiscView? LastDisc { get; init; }
}

/// <summary>A disc set aside to be cleaned. Serves SES-228.</summary>
public sealed record CleanRequest(string Name, int Saved, int Total, IReadOnlyList<int> Unreadable, IReadOnlyList<int> Differing);

/// <summary>
/// What Session asks of the Window. The Window raises a notification or plays a sound only
/// when asked here, once per request.
/// Serves UI-001, UI-070..072, SES-060..070, SES-090, SES-120, SES-123.
/// </summary>
public interface ISessionEvents
{
    /// <summary>Something in <see cref="ISession.View"/> changed.</summary>
    void ViewChanged();

    /// <summary>Serves UI-070.</summary>
    void ShowNotification(NotificationRequest request);

    /// <summary>Serves UI-072, SES-065.</summary>
    void PlaySound(SoundKind sound);

    /// <summary>
    /// Opens the naming question, replacing any that is open; in front of other windows when
    /// its origin is a disc that just came out. Serves SES-067..069, UI-052.
    /// </summary>
    void OpenNamingQuestion(NamingQuestion question);

    /// <summary>Closes the open naming question (Later, replaced, or withdrawn). Serves SES-069, SES-070, SES-072.</summary>
    void CloseNamingQuestion();

    /// <summary>Brings the window forward, for a second start of the app. Serves SES-120.</summary>
    void BringToFront();
}

/// <summary>
/// Session as the Window sees it: one view to show and the requests the person can make.
/// Serves SES-001..125, UI-001.
/// </summary>
public interface ISession
{
    SessionView View { get; }

    /// <summary>
    /// App start: checks settings, shows setup if needed, completes work left from earlier, and
    /// treats a disc already in the drive as arriving. False when another instance is already
    /// running and this one must exit. Serves SES-001..003, SES-040, SES-120, SES-124, SES-125.
    /// </summary>
    Task<bool> StartAsync(ISessionEvents events, CancellationToken cancellationToken);

    /// <summary>Serves SES-004, SES-014.</summary>
    void RequestSetup();

    /// <summary>The person changed a choice in setup; the view carries the validation. Serves SES-005..008.</summary>
    Task ChooseSetupAsync(DriveKey? drive, string? saveFolderPath, CancellationToken cancellationToken);

    /// <summary>Start pressed in setup. Serves SES-001, SES-005, SES-006, SES-015.</summary>
    Task ConfirmSetupAsync(CancellationToken cancellationToken);

    /// <summary>Cancel pressed in setup. Serves SES-014, SES-015.</summary>
    Task CancelSetupAsync(CancellationToken cancellationToken);

    /// <summary>Serves SES-016.</summary>
    Task SetVerifyAsync(bool verify, CancellationToken cancellationToken);

    /// <summary>A change that would choose neither format is refused. Serves SES-142, SES-143, SES-145.</summary>
    Task SetOutputFormatsAsync(OutputFormats formats, CancellationToken cancellationToken);

    /// <summary>Serves SES-193.</summary>
    Task SetCompareWithOtherRipsAsync(bool compare, CancellationToken cancellationToken);

    Task SetRepairAsync(bool repair, CancellationToken cancellationToken);

    Task SetRepairOnCardAsync(bool onCard, CancellationToken cancellationToken);

    /// <summary>Stop here and keep what I have.</summary>
    Task StopHereAsync(CancellationToken cancellationToken);

    /// <summary>Jumps 5 seconds ahead in the track being read. Serves SES-361.</summary>
    Task JumpAheadAsync(CancellationToken cancellationToken);

    /// <summary>Skips the rest of the track being read. Serves SES-361.</summary>
    Task SkipTrackAsync(CancellationToken cancellationToken);

    /// <summary>Takes up the offer to clean the disc being read: it stops and ejects. Serves SES-227.</summary>
    Task EjectToCleanAsync(CancellationToken cancellationToken);

    /// <summary>Turns the offer down; the disc is not asked about again. Serves SES-229.</summary>
    Task CarryOnWithoutCleaningAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Names the audio tracks of a disc from one of <see cref="NowView.NameChoices"/>. False
    /// when the pick did not succeed and the choice can be made again. Serves SES-242.
    /// </summary>
    Task<bool> ChooseNameAsync(DiscIdentity disc, NamingCandidate choice, CancellationToken cancellationToken);

    /// <summary>Serves SES-012.</summary>
    Task SetEjectWhenReadAsync(bool ejectWhenRead, CancellationToken cancellationToken);

    /// <summary>Serves SES-050..052, SES-055..057.</summary>
    Task RipAgainAsync(CancellationToken cancellationToken);

    /// <summary>Serves SES-050, SES-053, SES-055..057.</summary>
    Task TryThoseAgainAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads one audio track of the disc in the Now view again. Does nothing unless that track's
    /// <see cref="ItemView.CanReadAgain"/> is set. Serves SES-180..182.
    /// </summary>
    Task ReadTrackAgainAsync(int trackNumber, CancellationToken cancellationToken);

    /// <summary>
    /// Reads again only the parts of a track of the disc in the drive that were given up after
    /// stalling it, past the limits on stalls. Does nothing for a track with no such part, or that
    /// cannot be read again. Serves SES-341.
    /// </summary>
    Task DeepReadTrackAsync(int trackNumber, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a repaired track as sounding fine, whether or not its disc is in the drive. Does
    /// nothing for a track that is not repaired. Serves SES-213.
    /// </summary>
    Task SoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken);

    /// <summary>Has an attempt put into a finished track, or with none the track put back as read. Serves SES-337.</summary>
    Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken);

    /// <summary>Tries a repair again on a finished disc from its saved files. Serves SES-339.</summary>
    Task RepairAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Marks a part of a finished track to be heard. Serves SES-346.</summary>
    Task MarkPartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken);

    /// <summary>Removes a marked part, its guess first. Serves SES-348.</summary>
    Task RemovePartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken);

    /// <summary>
    /// Has a guess of a kind put into a part: how many samples it changed, 0 where nothing stood out,
    /// null where it was refused, stopped or failed. Serves SES-349, SES-353, SES-354, SES-358.
    /// </summary>
    Task<int?> GuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, GuessKind kind, CancellationToken cancellationToken);

    /// <summary>Stops learning a disc's sound. Serves SES-355.</summary>
    Task StopLearningAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Has a part's guess taken out, back to as read. Serves SES-350.</summary>
    Task TakeOutGuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken);

    /// <summary>
    /// Discards what was read but not yet placed of the unfinished disc in the drive and reads it
    /// all again. Serves SES-149..154.
    /// </summary>
    Task StartOverAsync(CancellationToken cancellationToken);

    /// <summary>Try again for a disc with failed items. Serves SES-082, SES-084.</summary>
    Task TryAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Saves one track whose save failed, from the audio kept. Serves SES-266.</summary>
    Task SaveTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken);

    /// <summary>Takes back that a track was said to sound fine. Serves SES-269.</summary>
    Task UndoSoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The person listened to a stretch of a saved track and said how it sounds; null takes that back.
    /// Serves SES-283, SES-284.
    /// </summary>
    Task HearSectionAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, bool? fine, CancellationToken cancellationToken);

    /// <summary>
    /// Records how the person rated a section of a finished disc's track, or a piece of one, from 1 to
    /// 5; null takes the rating back. Serves SES-290..292, SES-296, SES-297.
    /// </summary>
    Task RateSectionAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, int? rating, CancellationToken cancellationToken);

    /// <summary>
    /// Records where a section of a finished disc's track is divided into pieces rated separately,
    /// as sectors within the track; none joins it into one. Serves SES-294..296.
    /// </summary>
    Task SplitSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, IReadOnlyList<int> dividers, CancellationToken cancellationToken);

    /// <summary>Forget this disc. Serves SES-106.</summary>
    Task ForgetDiscAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the naming question for a part, from the Needs a name list or Wrong album?.
    /// Serves SES-068, SES-069, SES-107.
    /// </summary>
    void OpenNamingQuestion(DiscIdentity disc, PartKind part);

    /// <summary>
    /// Tells Session what the open question's boxes hold, so it is kept if the question is
    /// replaced or closed. Serves SES-069, UI-054.
    /// </summary>
    void SetQuestionText(string album, string artist, string discNumber = "");

    /// <summary>Search from the open question. Serves NAME-030, NAME-055, UI-044.</summary>
    Task<TextSearchResult> SearchAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null);

    /// <summary>
    /// A candidate or search result was chosen and confirmed in the open question. False when
    /// the pick did not succeed and the question it was made from is still open, in which case
    /// that question stays open as it was. A pick whose question has since been closed reports
    /// nothing to the window and returns true.
    /// Serves NAME-032, UI-043, SES-129, SES-131, UI-087.
    /// </summary>
    Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken);

    /// <summary>Use this name anyway, from the open question. Serves NAME-033..035, UI-045.</summary>
    Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken, int? discNumber = null);

    /// <summary>Later, on the open question. Serves SES-070, UI-053.</summary>
    void Later();

    /// <summary>The person's own titles, artists and genres for a disc's songs; needs no disc. Serves SES-380.</summary>
    Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken);

    /// <summary>Make report for a disc that has a record; returns the report path. Serves SES-105, DIAG-029.</summary>
    Task<string> MakeReportAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>The disc's record as it stands, for the disc details; null when there is none. Serves SES-300.</summary>
    Task<DiscRecordEntry?> GetDiscRecordAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>"Look again" in the disc details. Serves SES-301.</summary>
    Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Full text of a problem report, for Copy report. Serves SES-104, UI-061.</summary>
    Task<string> GetReportTextAsync(string reportPath, CancellationToken cancellationToken);

    /// <summary>The app is closing; needs no confirmation and is safe at any moment. Serves SES-122, SES-123, DISC-053.</summary>
    Task CloseAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The Windows shell as the Window uses it: notifications, sounds, the clipboard, opening a
/// folder or file, and bringing the app's window forward. Serves UI-028, UI-060, UI-061,
/// UI-070..072.
/// </summary>
public interface IWindowShell
{
    /// <summary>Places text on the clipboard. Serves UI-061.</summary>
    void SetClipboardText(string text);

    /// <summary>Opens a folder for the person (reports folder, log folder). Serves UI-028.</summary>
    void OpenFolder(string folderPath);

    /// <summary>Brings the app's window in front of other windows. Serves UI-071, SES-120.</summary>
    void BringWindowForward();

    /// <summary>Raises one Windows notification. Serves UI-070.</summary>
    void ShowNotification(NotificationRequest request);

    /// <summary>Plays one sound. Serves UI-072.</summary>
    void PlaySound(SoundKind sound);

    /// <summary>Opens a file for the person (a problem report, the log). Serves UI-060, UI-583.</summary>
    void OpenFile(string path);

    /// <summary>Opens a web page in the person's browser. Serves UI-346.</summary>
    void OpenAddress(Uri address);
}

/// <summary>
/// What Session asks of Library about a disc's files waiting to be placed: whether the save
/// folder's volume has room for them. A disc with none waiting has room.
/// Serves SES-113, SES-132.
/// </summary>
public interface ISaveRoom
{
    Task<bool> HasRoomForWaitingFilesAsync(DiscIdentity disc, SaveFolder saveFolder, CancellationToken cancellationToken)
        => Task.FromResult(true);
}

/// <summary>Asks Windows not to put the computer to sleep, or lets it again. Serves SES-121.</summary>
public interface ISleepBlocker
{
    void SetKeepAwake(bool keepAwake);
}

/// <summary>
/// Ensures only one instance of the app runs. Serves SES-120.
/// </summary>
public interface ISingleInstance
{
    /// <summary>True when this is the only instance; false when another already runs.</summary>
    bool TryClaim();

    /// <summary>Asks the instance already running to bring its window forward.</summary>
    void SignalExistingInstance();

    /// <summary>Raised in the running instance when another start signalled it.</summary>
    event EventHandler? SecondInstanceStarted;
}
