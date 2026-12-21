using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace CdUtil.App.Composition;

/// <summary>
/// The three ways an error nothing handled surfaces. The first one is reported, then the app
/// exits; later ones are ignored.
/// </summary>
// @spec DIAG-012
internal sealed class UnhandledErrors(Func<Exception, Task> report)
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(15);

    private int _reported;

    public void Hook(Application application)
    {
        application.DispatcherUnhandledException += OnDispatcher;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomain;
        TaskScheduler.UnobservedTaskException += OnUnobservedTask;
    }

    private void OnDispatcher(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (Report(e.Exception))
        {
            Environment.Exit(1);
        }
    }

    // The runtime ends the process when this returns.
    private void OnAppDomain(object sender, UnhandledExceptionEventArgs e) =>
        Report(e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString()));

    // Raised on the finalizer thread, which must not be the one that exits.
    private void OnUnobservedTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        new Thread(() =>
        {
            if (Report(e.Exception))
            {
                Environment.Exit(1);
            }
        }).Start();
    }

    private bool Report(Exception error)
    {
        if (Interlocked.Exchange(ref _reported, 1) != 0)
        {
            return false;
        }

        try
        {
            // Off this thread, so that blocking here cannot hold up the report itself.
            Task.Run(() => report(error)).Wait(ReportTimeout);
        }
        catch (Exception failure)
        {
            Debug.WriteLine(failure);
            MessageBox.Show($"CD Ripper has to close. {error.Message}", "CD Ripper",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        return true;
    }
}
