using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>
/// The Windows shell for the window. Call on the UI thread. A failure to open, copy or play is
/// not allowed to take the app down.
/// </summary>
// @spec UI-028, UI-060, UI-061, UI-070, UI-071, UI-072
public sealed class WindowShell : IWindowShell, INotificationPopups
{
    private readonly Func<Window?> _window;
    private readonly List<ToastWindow> _toasts = new();
    private TaskCompletionSource? _toastsGone;
    private Task _sounds = Task.CompletedTask;
    private readonly Notifications _notifications;

    public WindowShell(Func<Window?> window, IAppNotifier notifier)
    {
        _window = window;
        var dispatcher = Dispatcher.CurrentDispatcher;
        _notifications = new Notifications(notifier, this, action => dispatcher.BeginInvoke(action));
    }

    /// <summary>Set to <c>WindowViewModel.NotificationClicked</c> once the app is ready for clicks.</summary>
    public Action<NotificationRequest>? NotificationClicked
    {
        get => _notifications.Clicked;
        set => _notifications.Clicked = value;
    }

    /// <summary>Texts a notification from an earlier run may have carried.</summary>
    public Func<IEnumerable<string>>? KnownNotificationTexts
    {
        set => _notifications.KnownTexts = value;
    }

    /// <summary>Completes when no pop-up is on screen; lets the app stay up to show one at close.</summary>
    public Task NotificationsDismissedAsync() =>
        _toasts.Count == 0 ? Task.CompletedTask : (_toastsGone ??= new TaskCompletionSource()).Task;

    // @spec UI-061
    public void SetClipboardText(string text)
    {
        // Another program may hold the clipboard for a moment.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return;
            }
            catch (ExternalException)
            {
                Thread.Sleep(50);
            }
        }

        MessageBox.Show("The clipboard is in use by another program. Try again.", "CD Ripper",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // @spec UI-028
    public void OpenFolder(string folderPath)
    {
        try
        {
            // The reports and log folders may not have been written to yet.
            Directory.CreateDirectory(folderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Debug.WriteLine(ex);
        }

        Open(folderPath);
    }

    // @spec UI-060
    public void OpenFile(string path) => Open(path);

    // @spec UI-346
    public void OpenAddress(Uri address) => Open(address.AbsoluteUri);

    public void BringWindowForward()
    {
        if (_window() is not { } window)
        {
            return;
        }

        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(window);
        }

        window.Activate();
        var topmost = window.Topmost;
        window.Topmost = true;
        window.Topmost = topmost;
        window.Focus();
    }

    // @spec UI-070
    public void ShowNotification(NotificationRequest request) => _notifications.Show(request);

    // @spec UI-083
    void INotificationPopups.Show(string text, NotificationKind kind, Action clicked)
    {
        var toast = new ToastWindow(text, clicked, kind);
        _toasts.Add(toast);
        toast.SizeChanged += (_, _) => Arrange();
        toast.Closed += (_, _) =>
        {
            _toasts.Remove(toast);
            Arrange();
            if (_toasts.Count == 0)
            {
                _toastsGone?.TrySetResult();
                _toastsGone = null;
            }
        };
        toast.Show();
        Arrange();
    }

    // @spec UI-072
    public void PlaySound(SoundKind sound)
    {
        var wav = Tones.Wav(sound);

        // One after another, so that a second sound does not cut the first off.
        _sounds = _sounds.ContinueWith(_ => Play(wav), TaskScheduler.Default);
    }

    private static void Play(byte[] wav)
    {
        try
        {
            using var player = new SoundPlayer(new MemoryStream(wav));
            player.PlaySync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or ExternalException)
        {
            Debug.WriteLine(ex);
        }
    }

    private static void Open(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            MessageBox.Show($"Couldn't open {path}. {ex.Message}", "CD Ripper",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Stacked upwards from the bottom right corner, newest at the top.
    private void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 12;
        foreach (var toast in _toasts)
        {
            toast.Left = area.Right - toast.Width - 12;
            toast.Top = Math.Max(area.Top, bottom - toast.ActualHeight);
            bottom = toast.Top - 8;
        }
    }
}
