namespace CdUtil.Core.Contracts;

/// <summary>Disc state; a problem is not a state. Serves REC-013, REC-016, REC-017.</summary>
public enum DiscState
{
    Reading,
    Read,
    Finished,
}

/// <summary>
/// Item state. <see cref="Placed"/>, <see cref="Unreadable"/> and <see cref="Failed"/> are final.
/// Serves REC-014, RIP-013, COPY-014, COPY-016, RIP-089, COPY-044.
/// </summary>
public enum ItemState
{
    Pending,
    Reading,
    Read,
    Placed,
    Unreadable,
    Failed,
}

/// <summary>
/// Naming status of one part. A new part starts as <see cref="LookingUp"/>, which stands until
/// Naming reports another status. Serves REC-015, REC-036, SES-077.
/// </summary>
public enum NamingStatus
{
    LookingUp,
    Confident,
    ByPerson,
    AwaitingAnswer,
    NeedsName,
    NotApplicable,
}

/// <summary>Kind of a flagged region. Serves RIP-023, RIP-024, RIP-042, RIP-045, UI-024.</summary>
public enum FlaggedRegionKind
{
    Disagreement,
    Unchecked,
    Unreadable,
}

/// <summary>
/// One flagged region of a track: its kind, its start offset within the track and its length,
/// both in sectors (1/75 second), to be shown as a time, and whether it is audio skipped
/// because of repeated drops. For a disagreement region whose audio was built by vote,
/// VotedReads is the number of reads voted on; otherwise 0.
/// Serves RIP-045, RIP-075..077, RIP-164, REC-012, UI-024, UI-129.
/// </summary>
public sealed record FlaggedRegion(FlaggedRegionKind Kind, int StartSector, int LengthSectors, bool SkippedForDrops, int VotedReads = 0, bool Stalled = false) : Kept;

/// <summary>
/// A spot of a track where the two passes differed and re-reading produced two identical reads:
/// its start offset within the track and its length, both in sectors. Serves RIP-161, REC-046.
/// </summary>
public sealed record RecoveredRegion(int StartSector, int LengthSectors) : Kept;

/// <summary>
/// A chunk the drive first reported unreadable and then delivered in the first pass, by its start
/// offset within the track and its length, both in sectors. Serves RIP-170, REC-047.
/// </summary>
public sealed record HardToReadRegion(int StartSector, int LengthSectors) : Kept;

/// <summary>The four trees of the library. Serves LIB-002, LIB-003, LIB-007.</summary>
public enum LibraryTree
{
    Mp3,
    Flac,
    Other,
    Discs,
}

/// <summary>
/// One file of an item in the library: the tree it is in and its path relative to the save
/// folder. A ripped track has up to two (MP3 and FLAC); a copied file has one.
/// Serves REC-012, LIB-010, RIP-093, RIP-094, LIB-054.
/// </summary>
public sealed record LibraryFile(LibraryTree Tree, string RelativePath) : Kept;

/// <summary>
/// The track number and title a naming result gave an audio file, kept so that a file placed
/// later still goes where the name says. Serves REC-041, NAME-097, COPY-062.
/// </summary>
public sealed record GivenName(int? TrackNumber, string Title) : Kept;

/// <summary>
/// Says that one audio track is being read again while its earlier library files stand.
/// The regions are the item's as they were before the request, put back when the new read gets
/// nothing. <see cref="Started"/> says the working files of the new read are its own to continue.
/// <see cref="Result"/> is set once the track has been read and only placing is left.
/// Serves RIP-175..177, REC-048.
/// </summary>
public sealed record TrackReadAgain(
    IReadOnlyList<RecoveredRegion> RecoveredRegions,
    IReadOnlyList<HardToReadRegion> HardToReadRegions,
    bool Started = false,
    ReadAgainResult? Result = null,
    bool Deep = false) : Kept;

/// <summary>What the new read of a track read again found. Serves RIP-177.</summary>
public sealed record ReadAgainResult(IReadOnlyList<FlaggedRegion> FlaggedRegions, bool Checked, TrackVerdict? Verdict = null) : Kept;

/// <summary>
/// The damaged audio a track's files are marked as having, in sectors, and the label their names end
/// with: empty for none, null in a mark recorded without one. <see cref="Pending"/> says the files may
/// not all carry it yet. <see cref="Slight"/> says the person rated the track as having slight defects only.
/// Serves REC-057, NAME-135.
/// </summary>
public sealed record DamageMark(int Sectors, bool Pending, string? Label = null, bool Slight = false) : Kept;

/// <summary>
/// One track or copied file of a part. Exactly one of <see cref="TrackNumber"/> and
/// <see cref="DiscPath"/> is set. <see cref="TagsNotWritable"/> says its tags could not be
/// written because of its format. <see cref="Given"/> is what a naming result gave an audio-file
/// item, null when none has. <see cref="LackedNames"/> says whether an audio file lacked names when
/// it was read, null when that has not been noted.
/// <see cref="LibraryFilesOutdated"/> says the library files are from a read that was started over,
/// so every file of the item is still to be made from the new read and replace them.
/// <see cref="RecoveredRegions"/> is empty for an item stored without them.
/// <see cref="HardToReadRegions"/> likewise.
/// <see cref="ReadingAgain"/> is null unless the track is being read again on its own.
/// <see cref="SoundsFine"/> says the person has listened to a repaired or damaged track and said it sounds fine.
/// <see cref="RegionsSoFar"/> holds what a read not yet taken into <see cref="FlaggedRegions"/> has
/// recorded; null where there is no such read.
/// Serves REC-053, REC-052, REC-046, REC-047, REC-048, REC-012, REC-014, REC-041, REC-042, RIP-025, RIP-031, COPY-045, COPY-065, NAME-059.
/// </summary>
public sealed record DiscItem(
    int? TrackNumber,
    string? DiscPath,
    ItemState State,
    bool Checked,
    IReadOnlyList<FlaggedRegion> FlaggedRegions,
    IReadOnlyList<LibraryFile> LibraryFiles,
    bool TagsNotWritable,
    GivenName? Given = null,
    bool? LackedNames = null,
    bool LibraryFilesOutdated = false,
    IReadOnlyList<RecoveredRegion>? RecoveredRegions = null,
    IReadOnlyList<HardToReadRegion>? HardToReadRegions = null,
    TrackReadAgain? ReadingAgain = null,
    TrackVerdict? Verdict = null,
    bool SoundsFine = false,
    IReadOnlyList<FlaggedRegion>? RegionsSoFar = null,
    IReadOnlyList<HeardSection>? Heard = null) : Kept
{
    public bool StillChecking { get; init; }

    /// <summary>The person skipped the rest of this track when it was last read. Serves RIP-294.</summary>
    public bool Skipped { get; init; }

    /// <summary>
    /// Some part was given up after stalling the drive, and there is audio to start a reading of it
    /// from: a saved FLAC, or a working copy still to be saved.
    /// </summary>
    // @spec SES-341
    public bool CanReadDeeply() =>
        State is ItemState.Read or ItemState.Placed && !SoundsFine && FlaggedRegions.Any(r => r.Stalled)
        && (State == ItemState.Read || LibraryFiles.Any(f => f.Tree == LibraryTree.Flac));

    /// <summary>How far the track's second read has got; null where it has had none. Serves RIP-249.</summary>
    public SecondReadSoFar? SecondRead { get; init; }

    /// <summary>What the library files are marked with as damaged; null where they carry no mark.</summary>
    public DamageMark? Mark { get; init; }

    /// <summary>The sections of the track split into pieces rated separately. Serves REC-063.</summary>
    public IReadOnlyList<SectionSplit>? Splits { get; init; }
    public RebuiltInfo? Rebuilt { get; init; }

    /// <summary>The attempts a repair too damaged to prove kept for the track. Serves RIP-254.</summary>
    public IReadOnlyList<TrackAttempt>? Attempts { get; init; }

    /// <summary>The attempt the person chose by ear for the track; null while it is as read. Serves RIP-256.</summary>
    public int? ChosenAttempt { get; init; }

    /// <summary>The parts with a best guess in. Serves RIP-275.</summary>
    public IReadOnlyList<PartGuess>? Guesses { get; init; }

    /// <summary>The parts the person marked to be heard. Serves SES-346.</summary>
    public IReadOnlyList<MarkedPart>? MarkedParts { get; init; }
    public IReadOnlyList<RecoveredRegion> RecoveredRegions { get; init; } = RecoveredRegions ?? Array.Empty<RecoveredRegion>();
    public IReadOnlyList<HardToReadRegion> HardToReadRegions { get; init; } = HardToReadRegions ?? Array.Empty<HardToReadRegion>();
}

/// <summary>A stretch of a track whose reads have not agreed yet, counted from the track's start.</summary>
public sealed record UnsettledRange(int StartSector, int LengthSectors) : Kept;

/// <summary>
/// The sectors from the track's start that the second read has been over, and the stretches among
/// them whose reads have not agreed. Serves RIP-249.
/// </summary>
public sealed record SecondReadSoFar(int Sectors, IReadOnlyList<UnsettledRange> Unsettled) : Kept;

/// <summary>
/// Naming of one part: its status, the applied naming result, the candidates found, and
/// whether a lookup retry is due. Serves REC-011, NAME-004, NAME-016, NAME-040.
/// </summary>
public sealed record PartNaming(
    NamingStatus Status,
    NamingResult? AppliedResult,
    IReadOnlyList<NamingCandidate> Candidates,
    bool RetryDue,
    LookupFailure? Failure = null) : Kept
{
    /// <summary>What the last disc-ID lookup answered; null where none has been recorded. Serves REC-070.</summary>
    public DiscIdAnswer? DiscIdAnswer { get; init; }
}

/// <summary>Whether a pending operation moves files or only rewrites tags. Serves REC-019, NAME-062.</summary>
public enum PendingOperationKind
{
    Rename,
    Retag,
}

/// <summary>
/// A rename or retag in progress on one part: its kind, the naming result being applied, and
/// the library paths (relative to the save folder) still to be dealt with, so that it can be
/// completed without the disc and without any other source.
/// Serves REC-019, NAME-062, NAME-063, SES-124.
/// </summary>
public sealed record PendingOperation(
    PendingOperationKind Kind,
    NamingResult Result,
    IReadOnlyList<string> RemainingLibraryPaths) : Kept;

/// <summary>
/// One part of a disc's entry: its kind, its items, its naming, and any pending operation. An
/// entry has at most one part of each kind. Serves REC-011, REC-028, REC-035.
/// </summary>
public sealed record DiscPart(PartKind Kind, IReadOnlyList<DiscItem> Items, PartNaming Naming, PendingOperation? PendingOperation) : Kept;

/// <summary>
/// A save folder as it is remembered: its path together with the serial number of the volume
/// it is on. Serves LIB-070, REC-010, SES-011, SES-012.
/// </summary>
public sealed record SaveFolder(string Path, uint VolumeSerialNumber) : Kept;

/// <summary>
/// A problem carried by a disc that has a record: its reason, time and report path.
/// Serves REC-010, REC-013, SES-090, SES-104.
/// </summary>
public sealed record DiscProblem(string Reason, DateTimeOffset Time, string? ReportPath) : Kept;

/// <summary>
/// What processing a disc took, added up over every run of the app: the time spent, the part of it
/// spent re-reading damaged spots, the extra reads, the times the drive dropped out, and the sum and
/// count of the per-second read speeds. Serves REC-049, SES-186, SES-189.
/// </summary>
public sealed record RipFigures(
    TimeSpan TimeSpent,
    TimeSpan ReReading,
    int ExtraReads,
    int DropOuts,
    double SpeedSum,
    int SpeedSeconds) : Kept
{
    /// <summary>These figures with more added to them.</summary>
    public RipFigures Plus(RipFigures more) => new(
        TimeSpent + more.TimeSpent,
        ReReading + more.ReReading,
        ExtraReads + more.ExtraReads,
        DropOuts + more.DropOuts,
        SpeedSum + more.SpeedSum,
        SpeedSeconds + more.SpeedSeconds);
}

/// <summary>
/// A disc's entry in the disc record. <see cref="SuffixedAlbumFolder"/> is the album folder
/// actually used when a numeric suffix was added to the disc's album folder, else null.
/// Serves REC-010..017, REC-028, REC-043, REC-049, REC-050, RIP-014, LIB-030, SES-106, SES-134.
/// </summary>
public sealed record DiscRecordEntry(
    DiscIdentity Identity,
    DateTimeOffset FirstInserted,
    DiscDescription Description,
    DiscState State,
    bool VerifyOn,
    bool SetAside,
    IReadOnlyList<DiscPart> Parts,
    SaveFolder SaveFolder,
    IReadOnlyList<string> OwnedLeafFolders,
    DiscProblem? Problem,
    string? SuffixedAlbumFolder = null,
    OutputFormats OutputFormats = OutputFormats.Both,
    RipFigures? RipFigures = null,
    bool CompareOn = true,
    RipLookupResult? RipLookup = null) : Kept
{
    public bool RepairOn { get; init; } = true;

    /// <summary>The barcode and ISRC read from the disc; null where they have not been asked for. Serves REC-071.</summary>
    public DiscCodes? Codes { get; init; }

    /// <summary>How many rips the database's usable entries stood for at the last lookup that found the disc. Serves REC-072.</summary>
    public int? RipLookupRips { get; init; }
    public ReadStage? Stage { get; init; }
    public int Round { get; init; }

    /// <summary>The one request to clean the disc; null while none has been made.</summary>
    public CleaningAsk? Cleaning { get; init; }
}

/// <summary>
/// The request to clean a disc. <see cref="Answered"/> once the disc has been set aside for it or
/// the person has chosen to carry on; the tracks are those that would not read, and those that
/// differ from other rips while other tracks match. Serves RIP-218..225, SES-225..229.
/// </summary>
public sealed record CleaningAsk(bool Answered, IReadOnlyList<int> Unreadable, IReadOnlyList<int> Differing) : Kept;

/// <summary>An attempt kept for a track: its number, the places it changes, counted from the track's start, and how many words.</summary>
public sealed record TrackAttempt(int Number, IReadOnlyList<RecoveredRegion> Places, int WordsChanged) : Kept;

/// <summary>Which way a guess was worked out. Serves RIP-280.</summary>
public enum GuessKind
{
    Best,
    Ai,
}

/// <summary>A part of a track with a guess in, from the track's start, how many samples it changed, and its kind. Serves RIP-275, RIP-280.</summary>
public sealed record PartGuess(int StartSector, int LengthSectors, int SamplesChanged, GuessKind Kind = GuessKind.Best) : Kept
{
    public TrackStretch Stretch => new(StartSector, LengthSectors);
}

/// <summary>A part of a track the person marked to be heard, from the track's start. Serves SES-346.</summary>
public sealed record MarkedPart(int StartSector, int LengthSectors) : Kept
{
    public TrackStretch Stretch => new(StartSector, LengthSectors);
}

/// <summary>What repair changed in a track.</summary>
public sealed record RebuiltInfo(int Rips, long SamplesChanged, IReadOnlyList<RecoveredRegion> Places, double ShareAsRead) : Kept;

/// <summary>
/// A problem entry for a disc that has no record of its own (no identity, no claiming handler,
/// or a record from a newer version of the app). Serves REC-029, REC-024, SES-104.
/// </summary>
public sealed record ProblemEntry(DateTimeOffset Time, string Reason, string? ReportPath, DiscIdentity? Identity) : Kept;

/// <summary>One item of a part being created; exactly one member is set. Serves REC-028.</summary>
public sealed record NewDiscItem(int? TrackNumber, string? DiscPath);

/// <summary>
/// One part of a disc being started; the store gives it the naming status looking-up.
/// Serves REC-028, REC-035, REC-036.
/// </summary>
public sealed record NewDiscPart(PartKind Kind, IReadOnlyList<NewDiscItem> Items);

/// <summary>What is known when a disc is started. Serves REC-028, DISC-008, RIP-014.</summary>
public sealed record NewDiscRecord(
    DiscIdentity Identity,
    DateTimeOffset FirstInserted,
    DiscDescription Description,
    bool VerifyOn,
    SaveFolder SaveFolder,
    IReadOnlyList<NewDiscPart> Parts,
    OutputFormats OutputFormats = OutputFormats.Both,
    bool CompareOn = true)
{
    public bool RepairOn { get; init; } = true;
}

/// <summary>
/// The disc record: a durable store with no behaviour beyond keeping itself consistent.
/// Serves REC-001..034.
/// </summary>
public interface IDiscRecordStore
{
    /// <summary>
    /// Loads every disc's entry into memory, setting aside unparseable files and leaving files
    /// of a newer schema alone. Serves REC-006, REC-007, REC-030..034.
    /// </summary>
    Task LoadAsync(CancellationToken cancellationToken);

    /// <summary>Serves REC-020.</summary>
    DiscRecordEntry? Get(DiscIdentity identity);

    /// <summary>
    /// True when this disc's record file has a schema version newer than the app understands,
    /// so the disc must not be processed. Serves REC-032, REC-033, SES-038.
    /// </summary>
    bool IsFromNewerVersion(DiscIdentity identity);

    /// <summary>Whether the disc's record is still at an older data version, and so is not loaded. Serves DATA-016.</summary>
    bool IsNotUpgraded(DiscIdentity identity) => false;

    /// <summary>
    /// Creates the entry in state reading with every item pending; throws
    /// <see cref="InvalidOperationException"/> if the identity already has one. Serves REC-028,
    /// REC-038, DISC-008.
    /// </summary>
    Task<DiscRecordEntry> CreateAsync(NewDiscRecord newDisc, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a change to a disc's entry and replaces its file in full; the disc state is
    /// then set from the items. Returns the stored entry. Throws
    /// <see cref="InvalidOperationException"/> if the identity has no entry.
    /// Serves REC-003, REC-004, REC-016, REC-017, REC-039.
    /// </summary>
    Task<DiscRecordEntry> UpdateAsync(DiscIdentity identity, Func<DiscRecordEntry, DiscRecordEntry> change, CancellationToken cancellationToken);

    /// <summary>All discs in state reading; each entry says whether it is set aside. Serves REC-021.</summary>
    IReadOnlyList<DiscRecordEntry> GetReading();

    /// <summary>All discs having at least one item in state read. Serves REC-022.</summary>
    IReadOnlyList<DiscRecordEntry> GetWithItemsRead();

    /// <summary>All discs having a part whose naming status is needs-name or awaiting-answer. Serves REC-023.</summary>
    IReadOnlyList<DiscRecordEntry> GetNeedingNameOrAwaitingAnswer();

    /// <summary>All discs that carry a problem reason. Serves REC-024.</summary>
    IReadOnlyList<DiscRecordEntry> GetWithProblem();

    /// <summary>All problem entries for discs that have no record. Serves REC-024, REC-029.</summary>
    IReadOnlyList<ProblemEntry> GetProblemEntries();

    /// <summary>
    /// Which disc, if any, owns a leaf folder (path relative to its save folder), matched on the
    /// volume serial number and the path, case-insensitively. Serves REC-025, LIB-031, LIB-032.
    /// </summary>
    DiscIdentity? GetOwnerOfLeafFolder(SaveFolder saveFolder, string leafFolder);

    /// <summary>All discs having a part with a pending operation. Serves REC-026.</summary>
    IReadOnlyList<DiscRecordEntry> GetWithPendingOperation();

    /// <summary>All discs in state finished, ordered by time first inserted, most recent first. Serves REC-027.</summary>
    IReadOnlyList<DiscRecordEntry> GetFinished();

    /// <summary>Adds a problem entry for a disc with no record. Serves REC-029, SES-039.</summary>
    Task AddProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken);

    /// <summary>Removes a problem entry. Serves REC-029, SES-037, SES-093.</summary>
    Task RemoveProblemEntryAsync(ProblemEntry entry, CancellationToken cancellationToken);
}
