using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The window's view models over fakes of everything they consume. No screen.</summary>
internal sealed class WindowHarness
{
    public FakeSession Session { get; } = new();
    public FakeSpeech Speech { get; } = new();
    public FakeDiagnostics Diagnostics { get; } = new();
    public FakeShell Shell { get; } = new();
    public FakeAudioPlayer Player { get; } = new();
    public WindowViewModel Window { get; }

    public WindowHarness(IClock? clock = null)
    {
        Window = new WindowViewModel(Session, Speech, Diagnostics, Shell, Player, clock: clock);
        Session.Events = Window;
    }

    /// <summary>Session's view becomes <paramref name="view"/> and Session says so.</summary>
    public void Show(SessionView view)
    {
        Session.View = view;
        Window.ViewChanged();
    }

    /// <summary>Session opens a naming question.</summary>
    public NamingQuestionViewModel Ask(NamingQuestion question)
    {
        Session.View = Session.View with { OpenQuestion = question };
        Window.OpenNamingQuestion(question);
        return Window.NamingQuestion!;
    }
}
