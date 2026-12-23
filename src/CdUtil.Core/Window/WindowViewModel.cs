using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The root view model of the window: what Session asks of the Window arrives here, and the
/// setup, main, naming-question and problem-details view models hang off it. It holds no
/// decisions; it shows <see cref="ISession.View"/> and turns the person's actions into
/// requests to Session. A screen-less object: the WPF shell binds to it.
/// </summary>
// @spec UI-001, UI-002
public sealed class WindowViewModel : ViewModelBase, ISessionEvents
{
    private readonly ISession _session;
    private readonly ISpeechToText _speech;
    private readonly IClock? _clock;
    private readonly IWindowShell _shell;
    private readonly ClipPlayback _playback;

    private SetupViewModel? _setup;
    private NamingQuestionViewModel? _namingQuestion;
    private ProblemDetailsViewModel? _problemDetails;
    private readonly Dictionary<DiscIdentity, DiscMapViewModel> _discMaps = new();

    public WindowViewModel(
        ISession session, ISpeechToText speech, IDiagnostics diagnostics, IWindowShell shell, IAudioPlayer player,
        ICoverReader? covers = null, IPictureChooser? pictures = null, IClock? clock = null)
    {
        _session = session;
        _clock = clock;
        _speech = speech;
        _shell = shell;
        _playback = new ClipPlayback(player);
        _playback.Sections.Session = session;
        Main = new MainViewModel(session, diagnostics, shell, _playback, covers, pictures);
        Main.DiscMapAsked += OpenDiscMap;
    }

    /// <summary>The setup view, while Session shows setup; otherwise null.</summary>
    public SetupViewModel? Setup => _setup;

    public MainViewModel Main { get; }

    /// <summary>The one naming question on screen, or null.</summary>
    public NamingQuestionViewModel? NamingQuestion => _namingQuestion;

    /// <summary>The problem whose details are open, or null.</summary>
    public ProblemDetailsViewModel? ProblemDetails => _problemDetails;

    /// <summary>Opens the details of one problem from the Problems list.</summary>
    public void OpenProblemDetails(ProblemView problem) =>
        ShowProblemDetails(new ProblemDetailsViewModel(_session, _shell, problem));

    public void CloseProblemDetails() => ShowProblemDetails(null);

    /// <summary>
    /// Raised to put a disc map on screen; the one already open for the disc is raised again, to
    /// be brought forward.
    /// </summary>
    public event Action<DiscMapViewModel>? DiscMapRequested;

    /// <summary>The window of a disc map has closed.</summary>
    public void CloseDiscMap(DiscMapViewModel map)
    {
        if (_discMaps.GetValueOrDefault(map.Disc) == map)
        {
            _discMaps.Remove(map.Disc);
        }
    }

    // @spec UI-165
    private void OpenDiscMap(DiscIdentity disc)
    {
        if (!_discMaps.TryGetValue(disc, out var map))
        {
            map = new DiscMapViewModel(disc, _playback) { Covers = Main.Covers };
            map.Update(_session.View);
            if (map.Map is null)
            {
                return;
            }

            _discMaps[disc] = map;
        }

        DiscMapRequested?.Invoke(map);
    }

    /// <summary>The person clicked a notification the shell showed for <paramref name="request"/>.</summary>
    // @spec UI-071, UI-073, UI-074, UI-075
    public void NotificationClicked(NotificationRequest request)
    {
        _shell.BringWindowForward();

        // A disc offering its close matches is answered in the main view, which is now forward.
        if (request.Kind == NotificationKind.NeedsName
            && !(_session.View.Now is { NameChoices.Count: > 0 } now && now.Disc == request.Disc))
        {
            // The audio-track part is asked about first.
            var entry = _session.View.NeedsName
                .Where(e => e.Disc == request.Disc)
                .OrderBy(e => e.Part)
                .FirstOrDefault();
            if (entry is not null)
            {
                _session.OpenNamingQuestion(entry.Disc, entry.Part);
                return;
            }
        }
        else if (request.Kind == NotificationKind.Problem)
        {
            var problem = _session.View.Problems
                .Where(p => p.Disc == request.Disc)
                .OrderByDescending(p => p.Reason == request.Text)
                .ThenByDescending(p => p.Time)
                .FirstOrDefault();
            if (problem is not null)
            {
                OpenProblemDetails(problem);
                return;
            }
        }

        CloseProblemDetails();
    }

    public void ViewChanged()
    {
        var view = _session.View;
        Main.Update(view);

        foreach (var map in _discMaps.Values)
        {
            map.Update(view);
        }

        if (view.Setup is null)
        {
            Set(ref _setup, null, nameof(Setup));
        }
        else
        {
            var setup = _setup ?? new SetupViewModel(_session);
            setup.Update(view.Setup);
            Set(ref _setup, setup, nameof(Setup));
        }

        if (view.OpenQuestion is not null)
        {
            _namingQuestion?.Update(view.OpenQuestion);
        }

        FollowProblem(view.Problems);
    }

    // @spec UI-070
    public void ShowNotification(NotificationRequest request) => _shell.ShowNotification(request);

    // @spec UI-072
    public void PlaySound(SoundKind sound) => _shell.PlaySound(sound);

    public void OpenNamingQuestion(NamingQuestion question) =>
        ShowQuestion(new NamingQuestionViewModel(_session, _speech, question, _clock));

    public void CloseNamingQuestion() => ShowQuestion(null);

    public void BringToFront() => _shell.BringWindowForward();

    private void ShowQuestion(NamingQuestionViewModel? question)
    {
        _namingQuestion?.Close();
        Set(ref _namingQuestion, question, nameof(NamingQuestion));
    }

    private void ShowProblemDetails(ProblemDetailsViewModel? details) =>
        Set(ref _problemDetails, details, nameof(ProblemDetails));

    /// <summary>The open details follow Session's entry, and close when Session no longer lists it.</summary>
    private void FollowProblem(IReadOnlyList<ProblemView> problems)
    {
        if (_problemDetails?.Problem is not { } shown || problems.Contains(shown))
        {
            return;
        }

        var current = problems.FirstOrDefault(p => p.Disc == shown.Disc && p.Time == shown.Time);
        ShowProblemDetails(current is null ? null : new ProblemDetailsViewModel(_session, _shell, current));
    }
}
