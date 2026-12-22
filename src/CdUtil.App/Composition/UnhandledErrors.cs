using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Composition;

/// <summary>
/// The three ways an error nothing handled surfaces. Each is reported; the app keeps running
/// unless the runtime treats the error as fatal or there is no main window yet.
/// </summary>
// @spec DIAG-012
public sealed class UnhandledErrors(
    Func<Exception, Task> report,
    Action<int> exit,
    IClock clock,
    Action<NotificationRequest> notify,
    Func<bool>? mainWindowShown = null,
    Action<string>? showMessage = null)
{
    private const string StillRunningText = "Something went wrong. The app is still running; details are in the log.";
    private static readonly TimeSpan NotificationInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(15);

    private readonly Func<bool> _mainWindowShown = mainWindowShown ?? (() => true);
    private readonly Action<string> _showMessage = showMessage
        ?? (text => MessageBox.Show(text, "CD Ripper", MessageBoxButton.OK, MessageBoxImage.Error));
    private readonly object _notifying = new();
    private DateTimeOffset? _lastNotified;
    private int _closing;

    public void Hook(Application application)
    {
        application.DispatcherUnhandledException += OnDispatcher;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomain;
        TaskScheduler.UnobservedTaskException += OnUnobservedTask;
    }

    private void OnDispatcher(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        OnDispatcherError(e.Exception);
    }

    private void OnAppDomain(object sender, UnhandledExceptionEventArgs e) =>
        OnFatalError(e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString()));

    // Raised on the finalizer thread, which must not be held up by the report.
    private void OnUnobservedTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        new Thread(() => OnBackgroundError(e.Exception)).Start();
    }

    /// <summary>An error while the window was handling an action or event.</summary>
    // @spec DIAG-031
    public void OnDispatcherError(Exception error) => OnSurvivableError(error);

    /// <summary>An error in background work nothing was waiting for.</summary>
    // @spec DIAG-031
    public void OnBackgroundError(Exception error) => OnSurvivableError(error);

    /// <summary>An error the runtime treats as fatal: it ends the process when this returns.</summary>
    // @spec DIAG-033, DIAG-034
    public void OnFatalError(Exception error)
    {
        Report(error);
        if (!_mainWindowShown())
        {
            SayItHasToClose(error);
        }
    }

    // @spec DIAG-032, DIAG-034, DIAG-035
    private void OnSurvivableError(Exception error)
    {
        Report(error);
        if (_mainWindowShown())
        {
            NotifyStillRunning();
        }
        else if (SayItHasToClose(error))
        {
            exit(1);
        }
    }

    /// <summary>A report that cannot be written changes nothing about what happens next.</summary>
    private void Report(Exception error)
    {
        try
        {
            // Off this thread, so that blocking here cannot hold up the report itself.
            Task.Run(() => report(error)).Wait(ReportTimeout);
        }
        catch (Exception failure)
        {
            Debug.WriteLine(failure);
        }
    }

    /// <summary>False when it has been said already: errors can follow while the message is up.</summary>
    private bool SayItHasToClose(Exception error)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return false;
        }

        _showMessage($"CD Ripper has to close. {error.Message}");
        return true;
    }

    private void NotifyStillRunning()
    {
        lock (_notifying)
        {
            var now = clock.Now;
            if (now - _lastNotified < NotificationInterval)
            {
                return;
            }

            _lastNotified = now;
        }

        try
        {
            notify(new NotificationRequest(NotificationKind.Problem, StillRunningText, null));
        }
        catch (Exception failure)
        {
            // An error thrown from here would come straight back as another unhandled one.
            Debug.WriteLine(failure);
        }
    }
}
