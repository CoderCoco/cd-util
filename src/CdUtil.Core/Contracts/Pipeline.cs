namespace CdUtil.Core.Contracts;

/// <summary>What the person asks of the track being read: 5 seconds further on, or no more of it.</summary>
public enum PassRequest
{
    Jump,
    Skip,
}

/// <summary>Which pass of a track is running. Serves RIP-020, RIP-060, RIP-110, UI-022.</summary>
public enum ReadPass
{

    First,
    Second,
}

/// <summary>
/// The speeds audio is read at, fastest first, each step down one further on.
/// Serves RIP-050, RIP-179..182.
/// </summary>
public enum ReadSpeedLevel
{
    DriveOwn,
    Eight,
    Four,
}

/// <summary>
/// The moments of reading a person watching would want to know about. The rip pipeline reports
/// those up to <see cref="SpeedChanged"/>; Session adds the rest. Serves RIP-152..158,
/// SES-155..159.
/// </summary>
public enum ActivityKind
{
    PassStarted,
    PassesDiffer,
    SpotSettled,
    DisagreementRecorded,
    UnreadableRetrying,
    RegionSkipped,

    /// <summary>The read speed level stepped down or back up. Serves RIP-158, RIP-182.</summary>
    SpeedChanged,
    TrackRead,
    TrackSaved,
    DriveStoppedResponding,
    DriveBack,

    /// <summary>A further read of a chunk whose passes differed is starting. Serves RIP-166.</summary>
    ReReadStarting,

    /// <summary>A chunk has been read after one or more attempts failed. Serves RIP-167.</summary>
    SpotRead,

    /// <summary>A first-pass chunk is being read one sector at a time. Serves RIP-168, SES-178.</summary>
    ReadingBySector,

    /// <summary>The second pass is trying sectors the first stored as silence. Serves RIP-169, SES-178.</summary>
    TryingSilenceAgain,

    /// <summary>A track matched other rips, so its second read is not needed. Serves RIP-186.</summary>
    MatchedOtherRips,
}

/// <summary>
/// One activity, as facts for the window to word. A position is in sectors from the start of
/// the track; each value is null where the kind has none. <see cref="Attempt"/> is the attempt or
/// re-read about to be made, or for <see cref="ActivityKind.SpotRead"/> the attempts made;
/// <see cref="FurtherRetry"/> marks a retrying activity for a chunk already reported as being
/// retried. <see cref="VotedReads"/> is for a recorded disagreement, and
/// <see cref="SpeedLevel"/> with <see cref="SteppedUp"/> for a change of speed.
/// Serves RIP-152..158, RIP-165..167, RIP-182, SES-155..159.
/// </summary>
public sealed record Activity(
    ActivityKind Kind,
    int? TrackNumber = null,
    int? PositionSectors = null,
    int? ExtraReads = null,
    ReadPass? Pass = null,
    OutputFormats? Formats = null,
    int? Attempt = null,
    int? AttemptLimit = null,
    bool FurtherRetry = false,
    int? VotedReads = null,
    ReadSpeedLevel? SpeedLevel = null,
    bool SteppedUp = false,
    int? Rips = null);

/// <summary>An activity and when it happened. Serves SES-155.</summary>
public sealed record TimedActivity(DateTimeOffset Time, Activity Activity);

/// <summary>
/// The reasons reading is not progressing, in the order Session shows them when several apply.
/// Serves SES-110, SES-111, SES-115, RIP-070, RIP-100, RIP-102.
/// </summary>
public enum WaitingReason
{
    NotEnoughSpaceOnSaveDrive,
    DriveDisconnected,
    DriveNotResponding,
    DiscRemoved,
    LocalDiskNearlyFull,
    WaitingForEncoding,
    WaitingForDisc,
}

/// <summary>Why audio is arriving slower than the reference speed. Serves RIP-143..145, RIP-160, UI-582.</summary>
public enum SlowReadReason
{
    RereadingDamagedSpot,
    SlowedAfterReadProblem,
    DriveChoosing,
    DriveLimitedForDisc,

    /// <summary>Nothing is arriving: the drive cannot get past a spot. Serves SES-174.</summary>
    StrugglingToReadSpot,
}

/// <summary>
/// Measured read speed as a multiple of playback speed; the maximum for the loaded disc and the
/// drive's best read speed likewise, each null when not known; and the reason when the measured
/// speed is under 90% of the reference speed.
/// Serves RIP-139..146, RIP-159, RIP-160, SES-140, UI-582.
/// </summary>
public sealed record ReadSpeed(double Current, double? Maximum, SlowReadReason? Reason, double? DriveBest = null)
{
    /// <summary>The bytes this reading has taken off the disc since its first read ended. Serves RIP-214.</summary>
    public long ReadAgainBytes { get; init; }
}

/// <summary>
/// Milestones the rip pipeline and file-disc copy report as they happen, for Session and the
/// Window. Serves RIP-070, RIP-088, RIP-100, RIP-102, RIP-103, RIP-110, COPY-022, COPY-043,
/// COPY-052, SES-100, SES-112..114, UI-022, UI-023.
/// </summary>
public interface IPipelineEvents
{
    /// <summary>Track or file, pass, and percent of that pass completed. Serves RIP-110.</summary>
    void ItemProgress(ItemRef item, ReadPass pass, double percent);

    /// <summary>How fast the disc's audio is arriving, sent with each progress report once measured. Serves RIP-139..146, SES-140.</summary>
    void ReadSpeedMeasured(DiscIdentity disc, ReadSpeed speed);

    /// <summary>Something happened while reading the disc. Serves RIP-152..158, SES-156.</summary>
    void ActivityReported(DiscIdentity disc, Activity activity);

    /// <summary>Reading of the disc is paused for this reason. Serves RIP-070, RIP-100, RIP-102, COPY-022.</summary>
    void ReadingPaused(DiscIdentity disc, WaitingReason reason);

    /// <summary>Reading of the disc continues. Serves RIP-072, RIP-103.</summary>
    void ReadingResumed(DiscIdentity disc);

    /// <summary>An item's encoding has begun on a background worker. Serves UI-022.</summary>
    void ItemEncoding(ItemRef item);

    /// <summary>The first read is struggling, and cleaning the disc may help. Serves RIP-219.</summary>
    void CleaningOffered(DiscIdentity disc);

    /// <summary>A track became flagged. Serves RIP-046.</summary>
    void ItemFlagged(ItemRef item);

    /// <summary>An item was marked failed, with the technical detail. Serves RIP-089, COPY-044.</summary>
    void ItemFailed(ItemRef item, string detail);

    /// <summary>
    /// Items of the disc are held because its save folder is not reachable
    /// (<see cref="LibraryErrorKind.SaveGone"/>) or full (<see cref="LibraryErrorKind.SaveFull"/>).
    /// Serves RIP-088, COPY-043, SES-112..114.
    /// </summary>
    void PlacementHeld(DiscIdentity disc, LibraryErrorKind reason);

    /// <summary>Held items of the disc are being placed again. Serves RIP-088, COPY-043.</summary>
    void PlacementResumed(DiscIdentity disc);

    /// <summary>The files part of the disc needs a name. Serves COPY-052.</summary>
    void FilesPartNeedsName(DiscIdentity disc);

    /// <summary>
    /// Nothing of a track being read again on its own could be read, so its earlier files and
    /// record are kept. Serves RIP-176, SES-183.
    /// </summary>
    void ReadAgainGotNothing(DiscIdentity disc, int trackNumber);

    /// <summary>
    /// Every item of a part is in a final state. Raised whether or not a read of the disc is
    /// running. Serves RIP-125, COPY-057.
    /// </summary>
    void PartComplete(DiscIdentity disc, PartKind part);

    /// <summary>The disc record's lookup outcome or a verdict of the disc changed. Serves SES-194.</summary>
    void RipCheckChanged(DiscIdentity disc);

    /// <summary>An item has been placed in the library. Serves SES-101.</summary>
    void ItemPlaced(DiscIdentity disc, ItemRef item);

    /// <summary>The stage the disc's reading is in, or what is left of it, changed.</summary>
    void StageChanged(DiscIdentity disc, StageProgress progress);
}

public enum ReadStage
{
    FirstRead,
    SecondRead,
    Rounds,
    Finish,
}

/// <summary>What the last repair try for a disc came to.</summary>
public enum RepairStatus
{
    NotNeeded,
    Rebuilt,
    NotYetPossible,
    NotAvailable,
}

public sealed record StageProgress(
    ReadStage Stage,
    int Round,
    int TracksRead,
    int TracksTotal,
    int TracksLeft,
    int UnsettledSpots,
    RepairStatus Repair,
    int ReadsDone,
    int ReadsLeft,
    bool Repairing)
{
    /// <summary>Every unsettled spot left is one whose reads stall the drive. Serves RIP-215.</summary>
    /// <summary>While a repair is being tried, how far it has got; else null. Serves RIP-227.</summary>
    public RepairProgress? Trying { get; init; }

    public bool OnlyStallingSpots { get; init; }

    /// <summary>Each track whose second read has begun, by number. Serves RIP-249.</summary>
    public IReadOnlyDictionary<int, SecondReadSoFar>? SecondReads { get; init; }
}

/// <summary>What came of trying a repair again on a finished disc, or why it could not be tried. Serves RIP-260.</summary>
public enum RetryOutcome
{
    Repaired,
    AlreadyMatches,
    TooDamaged,
    NoRepairData,
    NoAnswer,
    NoFlac,
    FlacUnread,
    NoAudio,
    FilesStillSaving,
    Failed,
}

/// <summary>
/// The outcome of a try again, with the rips a repair matches and the track at fault where one is.
/// <see cref="AttemptTracks"/> are those with attempts to listen to after a try that proved nothing.
/// </summary>
public sealed record RetryResult(RetryOutcome Outcome, int Rips = 0, int? Track = null)
{
    public IReadOnlyList<int> AttemptTracks { get; init; } = Array.Empty<int>();

    /// <summary>How close disc repair came, as columns solved of all of them; both 0 where none were counted. Serves RIP-273.</summary>
    public int Mended { get; init; }

    public int Columns { get; init; }

    /// <summary>Whether the graphics card did the arithmetic. Serves RIP-273.</summary>
    public bool OnCard { get; init; }
}

/// <summary>The step a try again is at. Serves RIP-272.</summary>
public enum RetryStep
{
    ReadingBack,
    Checking,
    Searching,
}

/// <summary>How far a try again has got within its step, with the rips whose data is checked. Serves RIP-272.</summary>
public sealed record RetryProgress(RetryStep Step, double Share, int Rips = 0);

/// <summary>
/// The rip pipeline as the Audio CD handler and Session use it.
/// Serves RIP-001..124.
/// </summary>
public interface IRipPipeline
{
    /// <summary>
    /// Reads the audio tracks of the context's disc according to its mode, completing when the
    /// part is read or reading stopped; part complete is reported through the context.
    /// Serves RIP-010..079, RIP-090, RIP-091, RIP-095, RIP-120..124.
    /// </summary>
    Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken);

    /// <summary>Queues for encoding every track recorded as read, on app start. Serves RIP-087, SES-124.</summary>
    Task QueueUnplacedAsync(CancellationToken cancellationToken);

    /// <summary>Tries a disc's failed tracks again from the kept working audio. Serves RIP-094, SES-082.</summary>
    Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Tries again the save of one failed track. Serves RIP-250.</summary>
    Task TryFailedTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken);

    /// <summary>
    /// Readies a disc whose reading has stopped for being cleaned: its damaged tracks are read
    /// afresh when it is back. Records the request as answered and returns it. Serves RIP-222.
    /// </summary>
    Task<CleaningAsk> SetAsideToCleanAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>Ends the disc's reading after its first read, keeping what there is.</summary>
    Task EndReadingEarlyAsync(DiscIdentity disc);

    /// <summary>
    /// Jumps ahead in the track being read, or skips the rest of it. Completes once the reading has
    /// acted on it, or will not. Serves RIP-284..298.
    /// </summary>
    Task PassAsync(DiscIdentity disc, int track, PassRequest what);

    /// <summary>Flags whatever of an unfinished disc was never settled.</summary>
    Task FlagUnsettledAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>The kept audio, as read, of each place a repair changed in a track, in their order; empty where it is gone.</summary>
    IReadOnlyList<string> AsReadFiles(DiscIdentity disc, int track, RebuiltInfo rebuilt);

    /// <summary>The clip of a place an attempt changes, attempt 0 being as read; empty where it is not kept. Serves RIP-254.</summary>
    string AttemptClip(DiscIdentity disc, int track, int attempt, RecoveredRegion place);

    /// <summary>
    /// Tries repair on a finished disc from its saved files, the disc not being needed. The progress
    /// is the share of the try done. Serves RIP-259..264.
    /// </summary>
    Task<RetryResult> RepairAgainAsync(DiscIdentity disc, IProgress<RetryProgress>? progress, CancellationToken cancellationToken);

    /// <summary>Puts an attempt into a finished track, or with none takes the chosen one out. Serves RIP-256, RIP-257.</summary>
    Task UseAttemptAsync(DiscIdentity disc, int track, int? attempt, CancellationToken cancellationToken);

    /// <summary>
    /// Puts a guess of a kind into a part of a finished track: the number of samples it changed, 0 where
    /// nothing stood out, null where it was refused or failed. Serves RIP-274..276, RIP-278, RIP-280.
    /// </summary>
    Task<int?> UseGuessAsync(DiscIdentity disc, int track, TrackStretch part, bool marked, GuessKind kind, CancellationToken cancellationToken);

    /// <summary>Learns a finished disc's sound from its tracks that match other rips; false where it could not or was stopped. Serves RIP-281, RIP-282.</summary>
    Task<bool> LearnSoundAsync(DiscIdentity disc, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>How many tracks of a disc its sound can be learnt from. Serves RIP-283.</summary>
    int SongsToLearnFrom(DiscIdentity disc);

    /// <summary>Whether a disc's sound has been learnt. Serves RIP-283.</summary>
    bool HasLearnt(DiscIdentity disc);

    /// <summary>Takes a part's guess out, back to as read. Serves RIP-277.</summary>
    Task TakeOutGuessAsync(DiscIdentity disc, int track, TrackStretch part, CancellationToken cancellationToken);

    /// <summary>The kept clip of a guessed part as read; empty where it is not kept. Serves RIP-275.</summary>
    string GuessClip(DiscIdentity disc, int track, TrackStretch part);

    /// <summary>Deletes what the guesses of a track keep. Serves SES-352.</summary>
    void DropGuesses(DiscIdentity disc, int track);
}

/// <summary>
/// File-disc copy as the Audio-file disc handler and Session use it.
/// Serves COPY-001..056.
/// </summary>
public interface IFileDiscCopy
{
    /// <summary>
    /// Copies the audio files of the context's disc according to its mode, completing when the
    /// part is read or reading stopped; part complete is reported through the context.
    /// Serves COPY-001..023, COPY-030..031, COPY-050..056.
    /// </summary>
    Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken);

    /// <summary>Queues for placement every copied file recorded as read, on app start. Serves COPY-046, SES-124.</summary>
    Task QueueUnplacedAsync(CancellationToken cancellationToken);

    /// <summary>Tries a disc's failed files again from the kept working files. Serves COPY-044, SES-082.</summary>
    Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);
}

/// <summary>
/// The working files on local disk, owned by the rip pipeline and shared with file-disc copy,
/// and the limits on how much may queue up.
/// Serves RIP-001..004, RIP-100..103, COPY-010, COPY-022, REC-031, SES-106.
/// </summary>
public interface IWorkingFiles
{
    /// <summary>The disc's working folder, <c>work\&lt;disc identity&gt;\</c> under the local data folder. Serves RIP-001, COPY-010.</summary>
    string GetDiscFolder(DiscIdentity disc);

    /// <summary>
    /// Deletes everything stored under a disc's identity and cancels its queued background
    /// work. Serves REC-031, SES-106.
    /// </summary>
    Task DeleteDiscAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>
    /// Completes when reading may proceed: the backlog able to proceed is within 4 GB and local
    /// free space is at least 2 GB. Reports the pause and its end through
    /// <see cref="IPipelineEvents"/>. Serves RIP-100, RIP-102, RIP-103, COPY-022.
    /// </summary>
    Task WaitUntilReadingMayProceedAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>
    /// Says whether an item's working file is held for an unreachable or full save folder, so
    /// that it is left out of the backlog total. Serves RIP-101, COPY-022.
    /// </summary>
    void SetHeld(ItemRef item, bool held);

    /// <summary>
    /// Runs a job on the pool of background workers shared by encoding and placement.
    /// Serves RIP-080..082, COPY-045 (placement runs on the same workers).
    /// </summary>
    void QueueBackgroundWork(DiscIdentity disc, Func<CancellationToken, Task> job);
}

/// <summary>
/// MP3 encoder seam: headerless 16-bit little-endian stereo 44.1 kHz in, MP3 at 320 kbps
/// constant bitrate out. Serves RIP-083.
/// </summary>
public interface IMp3Encoder
{
    Task EncodeAsync(Stream pcm, Stream mp3Output, CancellationToken cancellationToken);
}

/// <summary>
/// FLAC encoder seam, with the decode used to confirm the FLAC reproduces the working audio
/// exactly. Serves RIP-083, RIP-084, RIP-085.
/// </summary>
public interface IFlacEncoder
{
    Task EncodeAsync(Stream pcm, Stream flacOutput, CancellationToken cancellationToken);

    /// <summary>Decodes to headerless 16-bit little-endian stereo 44.1 kHz for comparison.</summary>
    Task DecodeAsync(Stream flac, Stream pcmOutput, CancellationToken cancellationToken);
}
