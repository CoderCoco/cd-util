namespace CdUtil.Core.Contracts;

/// <summary>Level of a log line. Serves DIAG-001.</summary>
public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>
/// What a problem report is asked for. <see cref="Description"/> and <see cref="Verdicts"/> are
/// given for a disc just gathered (needed when it has no record); for a disc with a record the
/// disc sections come from the record. <see cref="ErrorDetail"/> is the full technical detail
/// when an error triggered the report.
/// Serves DIAG-020..024, DIAG-029, DISC-040, SES-090.
/// </summary>
public sealed record ProblemReportRequest(
    string Reason,
    DiscIdentity? Identity,
    DiscDescription? Description,
    IReadOnlyList<HandlerVerdict>? Verdicts,
    string? ErrorDetail);

/// <summary>
/// Diagnostics: the running log and problem reports. Never given audio data, cover image data,
/// microphone audio or speech transcripts. Serves DIAG-001..030.
/// </summary>
public interface IDiagnostics
{
    /// <summary>
    /// Writes one log line: timestamp, level, component, disc identity when there is one, and
    /// message. Serves DIAG-001..011.
    /// </summary>
    void Log(LogLevel level, string component, DiscIdentity? disc, string message);

    /// <summary>Logs app start with the app version and the settings in effect. Serves DIAG-002.</summary>
    void LogAppStart(AppSettings settings);

    /// <summary>Logs app stop with the app version. Serves DIAG-002.</summary>
    void LogAppStop();

    /// <summary>
    /// Writes one problem report and returns its path. Serves DIAG-020..025, DIAG-027..030.
    /// </summary>
    Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken);

    /// <summary>The full text of a report already written, for Copy report. Serves UI-061.</summary>
    Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken);

    /// <summary>
    /// An error no component handled: logs it with full detail and writes a problem report for
    /// the disc in the drive, if any. Completes once both are done, so that a caller about to
    /// exit can wait for them. Serves DIAG-012, DIAG-033.
    /// </summary>
    Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken);

    /// <summary>The folders the Window can open. Serves UI-028.</summary>
    string ReportsFolder { get; }
    string LogFolder { get; }
}

/// <summary>
/// Loader that reads a problem report back into a disc description identical to the one the
/// report was written from. Serves DIAG-025, DIAG-026.
/// </summary>
public interface IProblemReportLoader
{
    DiscDescription Load(string reportText);
}
