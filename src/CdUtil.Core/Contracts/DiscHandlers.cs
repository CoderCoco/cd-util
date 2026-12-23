namespace CdUtil.Core.Contracts;

/// <summary>
/// A handler's answer to an inspection: whether it claims the disc, with a one-line reason in
/// both cases. Serves DISC-021.
/// </summary>
public sealed record HandlerInspection(bool Claimed, string Reason);

/// <summary>
/// One handler's inspection of one disc, kept for logs and the problem report.
/// Serves DISC-020, DISC-040, DIAG-004, DIAG-021.
/// </summary>
public sealed record HandlerVerdict(string HandlerName, bool Claimed, string Reason);

/// <summary>What a handler is asked to do with its part. Serves RIP-015, COPY-023, RIP-120..124, COPY-054..056, SES-051, SES-053.</summary>
public enum ReadMode
{
    /// <summary>First read of the disc, or continuing it from its record.</summary>
    Normal,

    /// <summary>Rip again: read every track or file afresh into candidates.</summary>
    RipAgain,

    /// <summary>Try those again: re-read only flagged tracks and unreadable items.</summary>
    TryThoseAgain,

    /// <summary>
    /// Start over: discard what was read of an unfinished disc and read it all again, as for a
    /// first read. Serves RIP-149..151, COPY-070.
    /// </summary>
    StartOver,

    /// <summary>
    /// Read one track again: each audio track whose record item says it is being read again,
    /// and nothing else. Serves RIP-174..177.
    /// </summary>
    TrackAgain,
}

/// <summary>How a handler's reading of its part ended. Serves DISC-032, DISC-033, DISC-034.</summary>
public enum PartReadEnd
{
    /// <summary>The disc is to be taken out and cleaned; reading carries on when it is back.</summary>
    SetAsideToClean,

    PartRead,

    /// <summary>An error the handler cannot continue past, before its part was read.</summary>
    StoppedByError,
    Superseded,
    Cancelled,
    GaveUp,
}

/// <summary>
/// Result of a handler's reading; <see cref="Error"/> is set for <see cref="PartReadEnd.StoppedByError"/>.
/// Serves DISC-032, DISC-033, DISC-034, RIP-090, RIP-095, COPY-050.
/// </summary>
public sealed record PartReadResult(PartReadEnd End, string? Error);

/// <summary>How a wait on the presence guard ended. Serves DISC-050, DISC-051, DISC-053, DISC-056.</summary>
public enum PresenceOutcome
{
    Returned,
    Superseded,
    Cancelled,
    GaveUp,
}

/// <summary>
/// Presence guard: the one way a handler deals with its disc going away.
/// Serves DISC-050..060, RIP-070, RIP-072, RIP-073, COPY-018, COPY-021.
/// </summary>
public interface IPresenceGuard
{
    /// <summary>
    /// Called after a read reports a drop, or after <see cref="Dropped"/>. Completes with
    /// Returned, Superseded, Cancelled or Gave up. Serves DISC-050..056.
    /// </summary>
    Task<PresenceOutcome> WaitForReturnAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Called by a handler resuming reading after any pause: true when the disc identity read
    /// from the selected drive equals this disc's; false (a different or unreadable identity)
    /// is to be treated as a drop. Serves DISC-060.
    /// </summary>
    Task<bool> ConfirmDiscAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Raised when the selected drive is lost or its media removed while the handler is
    /// processing, including while its reading is paused; the handler then waits on the guard
    /// without first attempting a read. Serves DISC-059.
    /// </summary>
    event EventHandler? Dropped;
}

/// <summary>
/// What a handler's Process is given: the drive, the disc record entry, the library and the
/// presence guard. Serves DISC-025 (Process context), DISC-031, DISC-059, DISC-060.
/// </summary>
public interface IDiscHandlerContext
{
    DiscIdentity DiscIdentity { get; }
    DiscDescription Description { get; }
    ReadMode Mode { get; }
    IOpticalDrive Drive { get; }

    /// <summary>The disc record, through which the handler reads and updates this disc's entry.</summary>
    IDiscRecordStore DiscRecord { get; }
    ILibrary Library { get; }
    IPresenceGuard PresenceGuard { get; }

    /// <summary>
    /// Called by the handler when its part is complete, which may be after its Process has
    /// returned and the disc has left the drive. Serves DISC-031, RIP-091, COPY-051.
    /// </summary>
    void ReportPartComplete();
}

/// <summary>
/// A disc handler: one self-contained kind of disc. Adding a kind means registering one new
/// implementation. Serves DISC-020..028.
/// </summary>
public interface IDiscHandler
{
    /// <summary>Shown in logs and reports.</summary>
    string Name { get; }

    /// <summary>The part of a disc this handler works on. See the open point on <see cref="PartKind"/>.</summary>
    PartKind Part { get; }

    /// <summary>
    /// Decides from the description alone; must not touch the drive. Serves DISC-021, DISC-022,
    /// DISC-024, DISC-026, DISC-027.
    /// </summary>
    HandlerInspection Inspect(DiscDescription description);

    /// <summary>
    /// Does the work, completing when the handler's reading has ended (its part read, or
    /// stopped). Part complete is reported later through the context.
    /// Serves DISC-023, DISC-025, DISC-032..034.
    /// </summary>
    Task<PartReadResult> ProcessAsync(IDiscHandlerContext context, CancellationToken cancellationToken);
}

/// <summary>
/// A newly arrived disc as Disc handlers presents it: its description, its identity (null when
/// it has none), every handler's verdict in registry order, and, when it is a problem disc (no
/// handler claims it, or it has no identity), the one-line reason for the person. Serves
/// DISC-001, DISC-010..014, DISC-020, DISC-040..044, DISC-063, SES-030, SES-039.
/// </summary>
public sealed record ArrivedDisc(
    DiscDescription Description,
    DiscIdentity? Identity,
    IReadOnlyList<HandlerVerdict> Verdicts,
    string? ProblemReason);

/// <summary>How the reading of a whole disc ended. Serves DISC-030, DISC-033, DISC-034.</summary>
public enum DiscReadEnd
{
    ReadingComplete,

    /// <summary>A handler stopped with an error; reported once the other handlers finished reading or stopped.</summary>
    Problem,
    Superseded,
    Cancelled,
    GaveUp,

    /// <summary>The disc is to be taken out and cleaned; reading carries on when it is back.</summary>
    SetAsideToClean,
}

/// <summary>
/// Result of running a disc's claiming handlers to the end of reading; <see cref="ProblemReason"/>
/// is set for <see cref="DiscReadEnd.Problem"/>, and for another end when a handler had stopped
/// with an error before it. Serves DISC-030, DISC-033, DISC-034, DISC-065, SES-091, SES-092.
/// </summary>
public sealed record DiscReadResult(DiscReadEnd End, string? ProblemReason);

/// <summary>
/// Disc handlers as Session sees it: describing arriving media, inspecting, and running the
/// claiming handlers in registry order. Serves DISC-001..060.
/// </summary>
public interface IDiscHandlers
{
    /// <summary>
    /// Media arrived in the selected drive at <paramref name="arrivedAt"/>. Offers it to a
    /// waiting presence guard first; returns null when the guard took it, otherwise the
    /// described disc. Also used for a disc already in the drive at start or when setup
    /// closes, and to describe a problem disc again.
    /// Serves DISC-001..015, DISC-020..022, DISC-040..044, DISC-057, SES-037, SES-040.
    /// </summary>
    Task<ArrivedDisc?> MediaArrivedAsync(DriveKey drive, DateTimeOffset arrivedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Every registered handler's verdict on a description, in registry order, without the
    /// drive (for example on a description stored in a record). Serves DISC-020..022, DIAG-021.
    /// </summary>
    IReadOnlyList<HandlerVerdict> Inspect(DiscDescription description);

    /// <summary>
    /// Runs the handlers that claim the disc one after another, completing when reading has
    /// ended for the disc as a whole. Serves DISC-023, DISC-030, DISC-032..034.
    /// </summary>
    Task<DiscReadResult> ProcessAsync(DiscIdentity disc, DiscDescription description, DriveKey drive, ReadMode mode, CancellationToken cancellationToken);

    /// <summary>Raised when every claiming handler has reported its part complete. Serves DISC-031.</summary>
    event EventHandler<DiscIdentity>? DiscComplete;

    /// <summary>
    /// Raised when media in the drive is to be treated as a newly arrived disc after the
    /// presence guard completed with Superseded or Gave up. Serves DISC-052, DISC-058.
    /// </summary>
    event EventHandler<ArrivedDisc>? NewDiscArrived;
}
