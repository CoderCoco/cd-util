using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>
/// Puts every call to the wrapped <see cref="ISessionEvents"/> on the UI thread; the view
/// models do no marshalling of their own.
/// </summary>
public sealed class DispatcherSessionEvents : ISessionEvents
{
    private readonly ISessionEvents _inner;
    private readonly Dispatcher _dispatcher;

    public DispatcherSessionEvents(ISessionEvents inner, Dispatcher dispatcher)
    {
        _inner = inner;
        _dispatcher = dispatcher;
    }

    public void ViewChanged() => OnUi(_inner.ViewChanged);

    public void ShowNotification(NotificationRequest request) => OnUi(() => _inner.ShowNotification(request));

    public void PlaySound(SoundKind sound) => OnUi(() => _inner.PlaySound(sound));

    public void OpenNamingQuestion(NamingQuestion question) => OnUi(() => _inner.OpenNamingQuestion(question));

    public void CloseNamingQuestion() => OnUi(_inner.CloseNamingQuestion);

    public void BringToFront() => OnUi(_inner.BringToFront);

    private void OnUi(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(action);
        }
    }
}
