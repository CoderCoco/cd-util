using System.IO;
using CdUtil.Core.Contracts;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace CdUtil.App.Shell;

/// <summary>
/// Windows app notifications through the Windows App SDK. No failure of the SDK is allowed to
/// take the app down: the app has its own pop-up to fall back on.
/// </summary>
// @spec UI-082, UI-086
public sealed class WindowsAppNotifier : IAppNotifier
{
    private bool _registered;

    public event Action<IReadOnlyDictionary<string, string>>? Clicked;

    public event Action<LogLevel, string>? Logged;

    // @spec UI-084
    public NotifierState State
    {
        get
        {
            if (!_registered)
            {
                return NotifierState.Unavailable;
            }

            try
            {
                return AppNotificationManager.Default.Setting switch
                {
                    AppNotificationSetting.Enabled => NotifierState.Enabled,
                    AppNotificationSetting.DisabledForApplication
                        or AppNotificationSetting.DisabledForUser
                        or AppNotificationSetting.DisabledByGroupPolicy => NotifierState.DisabledByUser,
                    _ => NotifierState.Unavailable,
                };
            }
            catch (Exception ex)
            {
                Logged?.Invoke(LogLevel.Warning, $"The notification setting could not be read: {ex.Message}");
                return NotifierState.Unavailable;
            }
        }
    }

    // @spec UI-085
    public bool TryRegister()
    {
        if (_registered)
        {
            return true;
        }

        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                Logged?.Invoke(LogLevel.Warning, "Windows notifications are not supported here.");
                return false;
            }

            var manager = AppNotificationManager.Default;

            // Before Register, or a click would start another process.
            manager.NotificationInvoked += OnInvoked;

            // Named explicitly: without this Windows takes the name from the exe's file name.
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "notification-icon.png");
            if (File.Exists(icon))
            {
                manager.Register("CD Ripper", new Uri(icon));
            }
            else
            {
                manager.Register();
            }

            _registered = true;
            Logged?.Invoke(LogLevel.Info, $"Registered for Windows notifications; setting: {manager.Setting}.");
        }
        catch (Exception ex)
        {
            Logged?.Invoke(LogLevel.Warning, $"Could not register for Windows notifications: {ex}");
            return false;
        }

        try
        {
            // The click that started the app, if one did. Asked only after Register.
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == ExtendedActivationKind.AppNotification
                && activation.Data is AppNotificationActivatedEventArgs click)
            {
                Raise(click);
            }
        }
        catch (Exception ex)
        {
            Logged?.Invoke(LogLevel.Warning, $"Could not tell what started the app: {ex.Message}");
        }

        return true;
    }

    public bool TrySend(NotificationRequest request, string title, string text)
    {
        if (!_registered)
        {
            return false;
        }

        try
        {
            var builder = new AppNotificationBuilder();
            foreach (var (key, value) in NotificationArguments.Encode(request))
            {
                builder.AddArgument(key, value);
            }

            // Muted: the app plays its own sounds, and only when Session asks.
            var notification = builder.AddText(title).AddText(text).MuteAudio().BuildNotification();
            AppNotificationManager.Default.Show(notification);
            if (notification.Id == 0)
            {
                Logged?.Invoke(LogLevel.Warning, "Windows did not accept a notification.");
                return false;
            }

            Logged?.Invoke(LogLevel.Info, $"Windows notification sent ({request.Kind}).");
            return true;
        }
        catch (Exception ex)
        {
            Logged?.Invoke(LogLevel.Warning, $"A Windows notification could not be sent: {ex.Message}");
            return false;
        }
    }

    public void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        _registered = false;
        try
        {
            // Unregister, not UnregisterAll or RemoveAll: what was raised stays.
            AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception ex)
        {
            Logged?.Invoke(LogLevel.Warning, $"Could not unregister from Windows notifications: {ex.Message}");
        }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) => Raise(args);

    private void Raise(AppNotificationActivatedEventArgs args)
    {
        Logged?.Invoke(LogLevel.Info, "A notification was clicked.");
        Clicked?.Invoke(new Dictionary<string, string>(args.Arguments));
    }
}
