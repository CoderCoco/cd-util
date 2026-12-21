using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

/// <summary>The Window as Session sees it: records every sound, notification and question asked for, in order.</summary>
internal sealed class FakeSessionEvents : ISessionEvents
{
    public List<SoundKind> Sounds { get; } = new();

    public List<NotificationRequest> Notifications { get; } = new();

    public List<NamingQuestion> OpenedQuestions { get; } = new();

    public int ClosedQuestions { get; private set; }

    /// <summary>The question on screen: the last one opened, unless it was closed since.</summary>
    public NamingQuestion? QuestionOnScreen { get; private set; }

    public int BroughtToFront { get; private set; }

    public int ViewChanges { get; private set; }

    public void ViewChanged() => ViewChanges++;

    public void ShowNotification(NotificationRequest request) => Notifications.Add(request);

    public void PlaySound(SoundKind sound) => Sounds.Add(sound);

    public void OpenNamingQuestion(NamingQuestion question)
    {
        OpenedQuestions.Add(question);
        QuestionOnScreen = question;
    }

    public void CloseNamingQuestion()
    {
        ClosedQuestions++;
        QuestionOnScreen = null;
    }

    public void BringToFront() => BroughtToFront++;
}

internal sealed class FakeSleepBlocker : ISleepBlocker
{
    public List<bool> Calls { get; } = new();

    /// <summary>Whether Windows is currently being asked not to sleep.</summary>
    public bool KeepingAwake => Calls.Count > 0 && Calls[^1];

    public void SetKeepAwake(bool keepAwake) => Calls.Add(keepAwake);
}

internal sealed class FakeSingleInstance : ISingleInstance
{
    public bool IsOnlyInstance { get; set; } = true;

    public int ClaimCalls { get; private set; }

    public int Signals { get; private set; }

    public event EventHandler? SecondInstanceStarted;

    public bool TryClaim()
    {
        ClaimCalls++;
        return IsOnlyInstance;
    }

    public void SignalExistingInstance() => Signals++;

    public void RaiseSecondInstanceStarted() => SecondInstanceStarted?.Invoke(this, EventArgs.Empty);
}
