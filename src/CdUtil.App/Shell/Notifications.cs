using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>
/// Decides how a notification Session asks for reaches the person, and hands clicks on to the
/// window. Use on the UI thread; clicks from the notifier are moved there.
/// </summary>
// @spec UI-070, UI-071
public sealed class Notifications
{
    private const string Title = "CD Ripper";

    private readonly IAppNotifier _notifier;
    private readonly INotificationPopups _popups;
    private readonly List<string> _sentTexts = new();
    private readonly List<NotificationRequest> _waiting = new();
    private Action<NotificationRequest>? _clicked;

    public Notifications(IAppNotifier notifier, INotificationPopups popups, Action<Action> onUi)
    {
        _notifier = notifier;
        _popups = popups;
        notifier.Clicked += arguments => onUi(() => OnWindowsClick(arguments));
    }

    /// <summary>Texts a notification from an earlier run may have carried.</summary>
    public Func<IEnumerable<string>>? KnownTexts { get; set; }

    /// <summary>
    /// What a click does. Clicks that arrive before this is set, as when a click started the
    /// app, are held and delivered when it is.
    /// </summary>
    // @spec UI-085
    public Action<NotificationRequest>? Clicked
    {
        get => _clicked;
        set
        {
            _clicked = value;
            if (value is null)
            {
                return;
            }

            var held = _waiting.ToList();
            _waiting.Clear();
            held.ForEach(value);
        }
    }

    // @spec UI-082, UI-083, UI-084
    public void Show(NotificationRequest request)
    {
        var state = _notifier.State;
        if (state == NotifierState.DisabledByUser)
        {
            return;
        }

        _sentTexts.Add(request.Text);
        if (state != NotifierState.Enabled || !_notifier.TrySend(request, Title, request.Text))
        {
            _popups.Show(request.Text, request.Kind, () => Deliver(request));
        }
    }

    private void OnWindowsClick(IReadOnlyDictionary<string, string> arguments)
    {
        var known = _sentTexts.Concat(KnownTexts?.Invoke() ?? Enumerable.Empty<string>());
        if (NotificationArguments.Decode(arguments, known) is { } request)
        {
            Deliver(request);
        }
    }

    private void Deliver(NotificationRequest request)
    {
        if (_clicked is { } clicked)
        {
            clicked(request);
        }
        else
        {
            _waiting.Add(request);
        }
    }
}
