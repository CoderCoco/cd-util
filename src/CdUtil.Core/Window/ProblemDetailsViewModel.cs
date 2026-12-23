using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The details of one problem: reason, time, Open report, Copy report.</summary>
public sealed class ProblemDetailsViewModel
{
    private readonly ISession _session;
    private readonly IWindowShell _shell;
    private readonly ProblemView _problem;

    public ProblemDetailsViewModel(ISession session, IWindowShell shell, ProblemView problem)
    {
        _session = session;
        _shell = shell;
        _problem = problem;
    }

    // @spec UI-060
    public string Reason => _problem.Reason;
    public DateTimeOffset Time => _problem.Time;

    // @spec UI-494
    public string? Name => _problem.Name;

    // @spec UI-081
    public bool CanOpenReport => !string.IsNullOrEmpty(_problem.ReportPath);
    public bool CanCopyReport => !string.IsNullOrEmpty(_problem.ReportPath);

    // @spec UI-060
    public void OpenReport()
    {
        if (CanOpenReport)
        {
            _shell.OpenFile(_problem.ReportPath!);
        }
    }

    // @spec UI-061
    public async Task CopyReportAsync()
    {
        if (CanCopyReport)
        {
            _shell.SetClipboardText(await _session.GetReportTextAsync(_problem.ReportPath!, CancellationToken.None));
        }
    }

    internal ProblemView Problem => _problem;
}
