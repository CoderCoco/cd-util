using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

internal sealed class FakeDiagnostics : IDiagnostics
{
    public List<(LogLevel Level, string Component, DiscIdentity? Disc, string Message)> Lines { get; } = new();

    public string ReportsFolder => @"C:\data\reports";
    public string LogFolder => @"C:\data\logs";

    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
    {
        lock (Lines)
        {
            Lines.Add((level, component, disc, message));
        }
    }

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
        => Task.FromResult(@"C:\data\reports\report.txt");

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
        => Task.FromResult(string.Empty);

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken)
        => Task.CompletedTask;
}
