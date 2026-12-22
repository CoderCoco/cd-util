namespace CdUtil.Core.Contracts;

/// <summary>How a listen ended. Serves SPEECH-006, SPEECH-008, SPEECH-012, SPEECH-013, SPEECH-014.</summary>
public enum ListenOutcome
{
    Text,
    NoMicrophone,
    NothingHeard,
    Failed,
    Cancelled,
}

/// <summary>The two things a listen does that take time. Serves UI-163.</summary>
public enum ListenStage
{
    /// <summary>The microphone is being recorded.</summary>
    Recording,

    /// <summary>Recording has ended and what was recorded is being turned into text.</summary>
    Transcribing,
}

/// <summary>
/// Result of a listen: cleaned text for <see cref="ListenOutcome.Text"/>, the reason for
/// <see cref="ListenOutcome.Failed"/>. Serves SPEECH-011..014, UI-049..051.
/// </summary>
public sealed record ListenResult(ListenOutcome Outcome, string? Text, string? FailureReason);

/// <summary>
/// Speech to text: turns one short spoken phrase into text and does nothing else with it.
/// Serves SPEECH-001..016, UI-046..051.
/// </summary>
public interface ISpeechToText
{
    /// <summary>Whether a recording device exists and nothing has made speech unusable. Serves SPEECH-013..015.</summary>
    bool IsAvailable { get; }

    /// <summary>The reason when not available. Serves SPEECH-013, SPEECH-014, UI-048.</summary>
    string? UnavailableReason { get; }

    /// <summary>Whether there is no recording device at all. Serves SPEECH-013, UI-163.</summary>
    bool IsMicrophoneMissing { get; }

    event EventHandler? AvailabilityChanged;

    /// <summary>
    /// Records and transcribes one phrase. Starting another listen cancels a running one,
    /// which returns Cancelled. <paramref name="stages"/> is told as recording starts and as
    /// transcribing starts. Serves SPEECH-002..012, UI-163.
    /// </summary>
    Task<ListenResult> ListenAsync(CancellationToken cancellationToken, IProgress<ListenStage>? stages = null);

    /// <summary>The person stops the running listen; what was recorded is transcribed. Serves SPEECH-004, UI-047.</summary>
    void StopListening();
}

/// <summary>
/// A recording in progress on the default input device: chunks of 16 kHz mono 16-bit samples
/// as they arrive, held in memory only. Disposing ends the recording.
/// Serves SPEECH-002, SPEECH-007.
/// </summary>
public interface IMicrophoneRecording : IAsyncDisposable
{
    IAsyncEnumerable<short[]> ReadChunksAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Outcome of starting a recording: the recording, or the reason Windows denied access.
/// Serves SPEECH-014.
/// </summary>
public sealed record MicrophoneStart(IMicrophoneRecording? Recording, string? DeniedReason);

/// <summary>
/// The system's recording devices. Serves SPEECH-002, SPEECH-013, SPEECH-014, SPEECH-015.
/// </summary>
public interface IMicrophone
{
    /// <summary>Whether any recording device exists. Serves SPEECH-013.</summary>
    bool DeviceExists { get; }

    /// <summary>Raised when recording devices are added or removed. Serves SPEECH-015.</summary>
    event EventHandler? DevicesChanged;

    /// <summary>Starts recording from the default input device at 16 kHz mono. Serves SPEECH-002, SPEECH-014.</summary>
    Task<MicrophoneStart> StartRecordingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The bundled speech model (multilingual Whisper "base"), run locally.
/// Serves SPEECH-001, SPEECH-009, SPEECH-010, SPEECH-014.
/// </summary>
public interface ISpeechModel
{
    /// <summary>Loads the model; returns null on success or the reason it failed to load. Serves SPEECH-010, SPEECH-014.</summary>
    Task<string?> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Raw transcript of 16 kHz mono samples, language detected automatically, before cleaning. Serves SPEECH-009.</summary>
    Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken);
}
