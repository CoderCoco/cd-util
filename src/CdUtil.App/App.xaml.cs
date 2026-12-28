using System.ComponentModel;
using System.Security.Principal;
using System.Windows;
using CdUtil.App.Composition;
using CdUtil.App.Platform;
using CdUtil.App.Shell;
using CdUtil.App.Views;
using CdUtil.Core.Assistant;

namespace CdUtil.App;

/// <summary>Composes the app, shows its window, and closes it down.</summary>
public partial class App : Application
{
    private CompositionRoot? _root;
    private WindowPlacementKeeper? _placement;
    private WindowShell? _shell;
    private bool _closing;
    private bool _exiting;

    /// <summary>Read by errors raised on any thread.</summary>
    private volatile bool _windowShown;

    // @spec SES-120, DIAG-012, DIAG-031, DIAG-032, DIAG-034
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Hooked first: a failure to compose or start is an unhandled error too.
        var errors = new UnhandledErrors(
            error => _root?.ReportUnhandledErrorAsync(error)
                ?? throw new InvalidOperationException("The app was not composed."),
            Environment.Exit,
            new SystemClock(),
            // Background errors arrive off the window's thread.
            request => Dispatcher.BeginInvoke(() => _shell?.ShowNotification(request)),
            () => _windowShown);
        errors.Hook(this);

        var window = new MainWindow();
        MainWindow = window;
        var options = CompositionOptions.FromEnvironment();
        var notifier = options.Notifier ?? new WindowsAppNotifier();
        _shell = new WindowShell(() => window, notifier);
        // @spec ASK-030, ASK-031
        using var account = WindowsIdentity.GetCurrent();
        options = options with
        {
            Notifier = notifier,
            AssistantPipeName = AssistantNames.Pipe(account.User!.Value, options.DataFolder),
        };
        // @spec UI-602, UI-603
        _placement = new WindowPlacementKeeper(options.DataFolder ?? new WindowsSystemInfo().LocalDataFolder);
        _placement.Attach(window);
        _root = new CompositionRoot(options, _shell, Dispatcher, errors.OnBackgroundError);
        _shell.KnownNotificationTexts = () => _root.ProblemReasons;
        window.Attach(_root.ViewModel);
        window.Closing += OnWindowClosing;

        var start = _root.StartAsync(CancellationToken.None);
        if (start.IsCompletedSuccessfully && !start.Result)
        {
            // Another instance is running and has been asked to come forward.
            await ExitAsync();
            return;
        }

        window.Show();
        _windowShown = true;
        if (!await start)
        {
            await ExitAsync();
            return;
        }

        // Only now is there something to show for a click, such as the one that started the app.
        // @spec UI-085
        if (!_closing)
        {
            _shell.NotificationClicked = _root.ViewModel.NotificationClicked;
        }
    }

    // @spec SES-202
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);

        // Windows is ending: there is no time for a full close, but the stop is still recorded.
        if (!e.Cancel)
        {
            if (MainWindow is { } window)
            {
                _placement?.Save(window);
            }

            _root?.CloseForSessionEnd();
        }
    }

    // @spec SES-122, SES-123
    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        foreach (var open in Windows.OfType<Window>().Where(w => w is not ToastWindow).ToList())
        {
            open.Hide();
        }

        await _root!.CloseAsync(CancellationToken.None);
        await _shell!.NotificationsDismissedAsync();
        await ExitAsync();
    }

    private async Task ExitAsync()
    {
        _closing = true;
        _shell!.NotificationClicked = null;
        await _root!.DisposeAsync();
        _exiting = true;

        // Posted: Shutdown may not be called while the window is still closing.
        _ = Dispatcher.BeginInvoke(() => Shutdown());
    }
}
