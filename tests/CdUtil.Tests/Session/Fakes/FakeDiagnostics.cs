using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed class FakeDiagnostics : IDiagnostics
{
    public List<ProblemReportRequest> Reports { get; } = new();

    public List<AppSettings> AppStarts { get; } = new();

    public int AppStops { get; private set; }

    public void LogAppStart(AppSettings settings) => AppStarts.Add(settings);

    public void LogAppStop() => AppStops++;

    public List<string> ReportPaths { get; } = new();

    public List<(LogLevel Level, string Component, DiscIdentity? Disc, string Message)> LogLines { get; } = new();

    public string ReportsFolder => @"C:\LocalData\reports";

    public string LogFolder => @"C:\LocalData\logs";

    public static string TextOf(string reportPath) => "FULL REPORT TEXT OF " + reportPath;

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message) => LogLines.Add((level, component, disc, message));

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
    {
        Reports.Add(request);
        var path = $@"{ReportsFolder}\problem-{Reports.Count}.txt";
        ReportPaths.Add(path);
        return Task.FromResult(path);
    }

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken) => Task.FromResult(TextOf(reportPath));

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken) => Task.CompletedTask;
}
