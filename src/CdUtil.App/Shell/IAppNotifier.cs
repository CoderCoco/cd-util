using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>Whether Windows will take a notification from the app.</summary>
public enum NotifierState
{
    Enabled,

    /// <summary>Switched off in Windows settings, which is the person's choice to keep.</summary>
    DisabledByUser,

    /// <summary>Not registered, or Windows does not offer notifications to the app.</summary>
    Unavailable,
}

/// <summary>
/// Windows app notifications as the app uses them. There is deliberately no way to remove one:
/// what has been raised stays in the notification centre.
/// </summary>
public interface IAppNotifier
{
    /// <summary>Registers the app with Windows; false when it cannot. Safe to repeat.</summary>
    bool TryRegister();

    NotifierState State { get; }

    /// <summary>Raises one notification carrying <see cref="NotificationArguments"/>; false when it fails.</summary>
    bool TrySend(NotificationRequest request, string title, string text);

    /// <summary>A notification was clicked; its arguments. Raised on any thread.</summary>
    event Action<IReadOnlyDictionary<string, string>>? Clicked;

    /// <summary>Something worth a log line.</summary>
    event Action<LogLevel, string>? Logged;

    /// <summary>Stops receiving clicks in this process; a later click starts the app.</summary>
    void Unregister();
}

/// <summary>The app's own pop-ups, used when Windows will not take a notification.</summary>
public interface INotificationPopups
{
    /// <summary>Shows the text; <paramref name="clicked"/> runs when the person clicks it.</summary>
    void Show(string text, NotificationKind kind, Action clicked);
}
