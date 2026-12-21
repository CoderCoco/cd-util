using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library.Fakes;

/// <summary>A clock the test moves by hand; delays complete when time is advanced past them.</summary>
public sealed class FakeClock : IClock
{
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Done)> _waiting = new();
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset now)
    {
        _now = now;
    }

    public DateTimeOffset Now
    {
        get
        {
            lock (_gate)
            {
                return _now;
            }
        }
    }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (duration <= TimeSpan.Zero)
            {
                return Task.CompletedTask;
            }

            _waiting.Add((_now + duration, done));
        }

        cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
        return done.Task;
    }

    public void Advance(TimeSpan by)
    {
        List<TaskCompletionSource> due;
        lock (_gate)
        {
            _now += by;
            due = _waiting.Where(w => w.Due <= _now).Select(w => w.Done).ToList();
            _waiting.RemoveAll(w => w.Due <= _now);
        }

        foreach (var done in due)
        {
            done.TrySetResult();
        }
    }
}

/// <summary>Collects log lines; writes no reports.</summary>
public sealed class FakeDiagnostics : IDiagnostics
{
    public void LogAppStart(AppSettings settings)
    {
    }

    public void LogAppStop()
    {
    }

    public List<(LogLevel Level, string Component, DiscIdentity? Disc, string Message)> Lines { get; } = new();

    public string ReportsFolder => @"C:\data\reports";

    public string LogFolder => @"C:\data\logs";

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message)
    {
        lock (Lines)
        {
            Lines.Add((level, component, disc, message));
        }
    }

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(@"C:\data\reports\report.txt");

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken) => Task.FromResult("");

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken) => Task.CompletedTask;
}
