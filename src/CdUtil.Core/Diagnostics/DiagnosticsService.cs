using System.Globalization;
using System.Text;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Diagnostics;

/// <summary>
/// The running log and problem reports. It is given text and disc descriptions only, so audio,
/// cover images, microphone audio and transcripts have no way into the log.
/// </summary>
// The events of DIAG-003 to DIAG-009 are logged by the components they happen in, through Log.
// @spec DIAG-003, DIAG-004, DIAG-005, DIAG-006, DIAG-007, DIAG-008, DIAG-009, DIAG-010
public sealed class DiagnosticsService : IDiagnostics
{
    private const string Component = "Diagnostics";
    private const int ReportLogLines = 300;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IFileSystem _fileSystem;
    private readonly IClock _clock;
    private readonly ISystemInfo _systemInfo;
    private readonly IDiscRecordStore _discRecord;
    private readonly IDiscHandlers _discHandlers;
    private readonly LogFile _log;

    public DiagnosticsService(
        IFileSystem fileSystem,
        IClock clock,
        ISystemInfo systemInfo,
        IDiscRecordStore discRecord,
        IDiscHandlers discHandlers)
    {
        _fileSystem = fileSystem;
        _clock = clock;
        _systemInfo = systemInfo;
        _discRecord = discRecord;
        _discHandlers = discHandlers;
        _log = new LogFile(fileSystem, clock, Path.Join(systemInfo.LocalDataFolder, "logs"));
        ReportsFolder = Path.Join(systemInfo.LocalDataFolder, "reports");
    }

    public string ReportsFolder { get; }

    public string LogFolder => _log.Folder;

    /// <summary>The newest log lines asked for. Serves ASK-028.</summary>
    // @spec ASK-028
    public IReadOnlyList<string> RecentLines(LogQuery query) => _log.Tail(query);

    // @spec DIAG-001
    public void Log(LogLevel level, string component, DiscIdentity? disc, string message) =>
        _log.Write(level, component, disc, message);

    // @spec DIAG-002
    public void LogAppStart(AppSettings settings) =>
        Log(LogLevel.Info, Component, null, $"App start: version {_systemInfo.AppVersion}; settings in effect: {settings}");

    // @spec DIAG-002
    public void LogAppStop() =>
        Log(LogLevel.Info, Component, null, $"App stop: version {_systemInfo.AppVersion}");

    // @spec DIAG-020, DIAG-021, DIAG-023, DIAG-024, DIAG-027, DIAG-029
    public async Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = RedactProfile(Compose(request));

        _fileSystem.CreateFolder(ReportsFolder);
        var path = NewReportPath(request.Identity);
        var partial = path + ".part";
        using (var stream = _fileSystem.OpenWrite(partial, WriteMode.Create))
        {
            var bytes = Utf8.GetBytes(text);
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _fileSystem.FlushToDeviceAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        _fileSystem.MoveFile(partial, path, replace: false);
        Log(LogLevel.Info, Component, request.Identity, "Problem report written: " + path);
        return path;
    }

    public async Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(_fileSystem.OpenRead(reportPath), Utf8);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    // @spec DIAG-009, DIAG-012
    public async Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken)
    {
        var detail = error.ToString();
        Log(LogLevel.Error, Component, discInDrive, "Unhandled error: " + detail);
        if (discInDrive is null)
        {
            return;
        }

        try
        {
            var request = new ProblemReportRequest("Unhandled error: " + error.Message, discInDrive, null, null, detail);
            await WriteProblemReportAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            // The app is about to exit on the first error; a second one must not replace it.
            Log(LogLevel.Error, Component, discInDrive, "The problem report could not be written: " + failure);
        }
    }

    private string Compose(ProblemReportRequest request)
    {
        // A disc with a record is reported from the record, whether or not it is in the drive.
        var entry = request.Identity is { } identity ? _discRecord.Get(identity) : null;
        var description = entry?.Description ?? request.Description;
        var verdicts = entry is null ? request.Verdicts : null;
        verdicts ??= description is null ? Array.Empty<HandlerVerdict>() : _discHandlers.Inspect(description);

        var report = new ReportWriter();
        report.Summary(request.Reason, _systemInfo, _clock.Now, request.Identity);
        report.Disc(description);
        report.Handlers(verdicts);
        if (entry is not null)
        {
            report.Record(entry);
        }

        if (request.ErrorDetail is not null)
        {
            report.Error(request.ErrorDetail);
        }

        report.RecentLog(RecentLog(request.Identity));
        return report.ToString();
    }

    private IReadOnlyList<string> RecentLog(DiscIdentity? disc)
    {
        try
        {
            return _log.Recent(disc, ReportLogLines);
        }
        catch (IOException failure)
        {
            return new[] { "The log could not be read: " + failure.Message };
        }
    }

    private string RedactProfile(string text)
    {
        var profile = _systemInfo.UserProfileFolder.TrimEnd('\\', '/');
        if (profile.Length == 0)
        {
            return text;
        }

        // As it is, as report values are escaped, and with the other ways of writing separators.
        var forms = new[] { profile, ReportFormat.Escape(profile), profile.Replace('\\', '/'), profile.Replace(@"\", @"\\") };
        foreach (var form in forms.Distinct())
        {
            text = text.Replace(form, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    /// <summary>A path not yet in use, so that no report replaces another.</summary>
    private string NewReportPath(DiscIdentity? identity)
    {
        var disc = identity is { } d
            ? string.Concat(d.Value.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c))
            : "unknown";
        var stem = string.Create(CultureInfo.InvariantCulture, $"{_clock.Now:yyyyMMdd-HHmmss} {disc}");
        var path = Path.Join(ReportsFolder, stem + ".txt");
        for (var n = 2; _fileSystem.FileExists(path); n++)
        {
            path = Path.Join(ReportsFolder, string.Create(CultureInfo.InvariantCulture, $"{stem} ({n}).txt"));
        }

        return path;
    }
}
