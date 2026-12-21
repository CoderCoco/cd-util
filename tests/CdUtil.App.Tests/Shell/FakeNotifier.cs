using CdUtil.App.Shell;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Shell;

/// <summary>Stands in for Windows notifications: nothing is registered or shown.</summary>
internal sealed class FakeNotifier : IAppNotifier
{
    public bool Registers { get; init; } = true;

    public bool Sends { get; set; } = true;

    public NotifierState State { get; set; } = NotifierState.Enabled;

    public List<(NotificationRequest Request, string Title, string Text)> Sent { get; } = new();

    public int Registrations { get; private set; }

    public int Unregistrations { get; private set; }

    public event Action<IReadOnlyDictionary<string, string>>? Clicked;

    public event Action<LogLevel, string>? Logged;

    public bool TryRegister()
    {
        Registrations++;
        Logged?.Invoke(LogLevel.Info, "fake registration");
        State = Registers ? State : NotifierState.Unavailable;
        return Registers;
    }

    public bool TrySend(NotificationRequest request, string title, string text)
    {
        if (Sends)
        {
            Sent.Add((request, title, text));
        }

        return Sends;
    }

    public void Unregister() => Unregistrations++;

    /// <summary>A click, carrying what the notification for the request would carry.</summary>
    public void Click(NotificationRequest request) => Clicked?.Invoke(NotificationArguments.Encode(request));
}
