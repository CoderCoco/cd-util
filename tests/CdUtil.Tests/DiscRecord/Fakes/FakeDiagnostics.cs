using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord.Fakes;

internal sealed record LoggedLine(LogLevel Level, string Component, DiscIdentity? Disc, string Message);

/// <summary>Keeps every log line so a test can see what was logged.</summary>
internal sealed class FakeDiagnostics : IDiagnostics
{
    public List<LoggedLine> Lines { get; } = new();

    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
        => Lines.Add(new LoggedLine(level, component, disc, message));

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken)
        => Task.FromResult(@"C:\Users\test\AppData\Local\CdUtil\reports\fake.txt");

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken)
        => Task.FromResult(string.Empty);

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public string ReportsFolder => @"C:\Users\test\AppData\Local\CdUtil\reports";
    public string LogFolder => @"C:\Users\test\AppData\Local\CdUtil\logs";
}
