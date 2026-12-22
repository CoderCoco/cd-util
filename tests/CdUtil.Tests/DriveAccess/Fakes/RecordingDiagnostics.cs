using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>Keeps the lines Drive access logs.</summary>
public sealed class RecordingDiagnostics : IDiagnostics
{
    private readonly List<string> _lines = new();

    public IReadOnlyList<string> Lines
    {
        get { lock (_lines) { return _lines.ToArray(); } }
    }

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
    {
        lock (_lines) { _lines.Add($"{component}: {message}"); }
    }

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? disc, CancellationToken cancellationToken) => Task.CompletedTask;
    public string ReportsFolder => "";
    public string LogFolder => "";
    public void LogAppStart(AppSettings settings) { }
    public void LogAppStop() { }
    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken) => Task.FromResult("");
    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken) => Task.FromResult("");
}
