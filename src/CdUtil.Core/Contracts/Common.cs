namespace CdUtil.Core.Contracts;

/// <summary>
/// Drive key: the device serial number when the device reports one, otherwise vendor and
/// product combined. It, not the drive letter, is what settings remember.
/// Serves DRIVE-002, DRIVE-003, DRIVE-004, SES-012.
/// </summary>
public readonly record struct DriveKey(string Value);

/// <summary>
/// Disc identity: the stable key derived from a disc description (MusicBrainz disc ID for a
/// disc with audio tracks, SHA-256 hex for a file disc). Key of the disc record and of the
/// working folder. Serves DISC-010, DISC-011, DISC-015, REC-001, RIP-001.
/// </summary>
public readonly record struct DiscIdentity(string Value);

/// <summary>
/// Which part of a disc: the audio-track part (Audio CD handler) or the audio-file part
/// (Audio-file disc handler). Each part is read, completed and named on its own.
/// A disc's entry has at most one part of each kind, each kind belonging to the one handler
/// that claims it. Serves DISC-030..034, NAME-004, REC-011, REC-035, SES-078, LIB-050, LIB-054.
/// </summary>
public enum PartKind
{
    AudioTracks,
    AudioFiles,
}

/// <summary>
/// Names one item (a track or a copied file) of one part of one disc. Exactly one of
/// <see cref="TrackNumber"/> and <see cref="DiscPath"/> is set: the track number for an item
/// of the audio-track part, the file's relative path on the disc for the audio-file part.
/// Serves REC-012, RIP-110, RIP-094, COPY-045.
/// </summary>
public sealed record ItemRef(DiscIdentity Disc, PartKind Part, int? TrackNumber, string? DiscPath);

/// <summary>
/// The time source and the only way components wait, so tests control the 2 s poll, the 5 s
/// checkpoint and retry intervals, the 10 s lookup wait, the 60 s description window and the
/// 3 min presence-guard limit.
/// Serves DRIVE-016, DRIVE-030, DRIVE-031, DISC-006, DISC-009, DISC-051, DISC-055, DISC-056,
/// RIP-060, COPY-011, NAME-040, NAME-080, SES-066, SES-074, SPEECH-003, SPEECH-005, SPEECH-006.
/// </summary>
public interface IClock
{
    /// <summary>Current time, with the local offset (placeholder names use local time: LIB-006, LIB-008).</summary>
    DateTimeOffset Now { get; }

    /// <summary>Completes when <paramref name="duration"/> has passed on this clock.</summary>
    Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken);
}

/// <summary>
/// Facts about the machine and the app that components must not read from the environment
/// directly. Serves RIP-081 (logical processor count), DIAG-002, DIAG-021 (versions),
/// DIAG-027 (user profile path), NAME-081 (app name and version), REC-001, RIP-001, DIAG-001,
/// DIAG-020 (local data folder).
/// </summary>
public interface ISystemInfo
{
    string AppName { get; }
    string AppVersion { get; }
    string WindowsVersion { get; }
    int LogicalProcessorCount { get; }

    /// <summary>The user's profile folder, replaced by <c>%USERPROFILE%</c> in reports.</summary>
    string UserProfileFolder { get; }

    /// <summary>The app's local data folder on the computer: holds <c>discs\</c>, <c>work\</c>, <c>logs\</c>, <c>reports\</c>.</summary>
    string LocalDataFolder { get; }
}

/// <summary>
/// An object of a saved record. What this build does not recognise in it is held here and written
/// back with it.
/// </summary>
// @spec DATA-003
public abstract record Kept
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }
}
