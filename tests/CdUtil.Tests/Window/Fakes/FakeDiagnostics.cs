using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

internal sealed class FakeDiagnostics : IDiagnostics
{
    public string ReportsFolder { get; set; } = @"C:\Data\CdUtil\reports";
    public string LogFolder { get; set; } = @"C:\Data\CdUtil\logs";
    public string ReportText { get; set; } = "";
    public List<string> ReportReads { get; } = new();

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
    {
    }

    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken) =>
        Task.FromResult("");

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
    {
        ReportReads.Add(reportPath);
        return Task.FromResult(ReportText);
    }

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
