using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class NotificationsAndSoundsTests
{
    private static readonly DateTimeOffset Inserted = new(2026, 12, 21, 15, 42, 0, TimeSpan.Zero);

    // @spec UI-070
    [Fact]
    public void Raises_one_notification_each_time_session_asks()
    {
        var h = new WindowHarness();
        var read = new NotificationRequest(NotificationKind.DiscRead, "Artist A – Album One", Views.Disc);
        var needsName = new NotificationRequest(NotificationKind.NeedsName, "Needs a name — check the label", Views.Disc);

        h.Window.ShowNotification(read);
        Assert.Equal(new[] { read }, h.Shell.Notifications);

        h.Window.ShowNotification(needsName);
        h.Window.ShowNotification(needsName);
        Assert.Equal(new[] { read, needsName, needsName }, h.Shell.Notifications);
    }

    // @spec UI-070, UI-072
    [Fact]
    public void Raises_no_notification_and_plays_no_sound_of_its_own_accord()
    {
        var h = new WindowHarness();

        // Everything that could tempt a window to signal: a disc read, a disc needing a name,
        // a problem, a question opening and closing — none of them asked for by Session.
        h.Show(Views.MainView() with { DiscBeingRead = true, Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 50)) });
        h.Show(Views.MainView() with
        {
            Status = new StatusLine("Needs a name — check the label", StatusTone.WaitingOnPerson, null),
            NeedsName = new[]
            {
                new NeedsNameEntry(Views.Disc, PartKind.AudioTracks, 15, TimeSpan.FromMinutes(58), Inserted, new SuggestedText(null, null)),
            },
            Problems = new[] { new ProblemView(new DiscIdentity("other"), Inserted, "No handler recognised this disc", null, false) },
            Finished = new[] { new FinishedEntry(new DiscIdentity("done"), "Album", Inserted, Array.Empty<ItemView>()) },
        });
        h.Window.OpenNamingQuestion(Views.Question());
        h.Window.CloseNamingQuestion();

        Assert.Empty(h.Shell.Notifications);
        Assert.Empty(h.Shell.Sounds);
    }

    // @spec UI-071
    [Fact]
    public void Clicking_a_notification_brings_the_window_forward()
    {
        var h = new WindowHarness();
        var request = new NotificationRequest(NotificationKind.Problem, "No handler recognised this disc", Views.Disc);
        h.Window.ShowNotification(request);
        Assert.Equal(0, h.Shell.BringForwardCalls);

        h.Window.NotificationClicked(request);

        Assert.Equal(1, h.Shell.BringForwardCalls);
    }

    // @spec UI-073
    [Fact]
    public void Clicking_a_needs_a_name_notification_shows_that_discs_naming_question()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            NeedsName = new[]
            {
                new NeedsNameEntry(Views.Disc, PartKind.AudioTracks, 15, TimeSpan.FromMinutes(58), Inserted, new SuggestedText(null, null)),
            },
        });

        h.Window.NotificationClicked(new NotificationRequest(NotificationKind.NeedsName, "Needs a name — check the label", Views.Disc));

        Assert.Equal(new[] { (Views.Disc, PartKind.AudioTracks) }, h.Session.OpenQuestionRequests);
    }

    // @spec UI-074
    [Fact]
    public void Clicking_a_problem_notification_shows_that_problems_details()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Problems = new[]
            {
                new ProblemView(new DiscIdentity("other"), Inserted, "Another problem", null, false),
                new ProblemView(Views.Disc, Inserted, "No handler recognised this disc", null, false),
            },
        });

        h.Window.NotificationClicked(new NotificationRequest(NotificationKind.Problem, "No handler recognised this disc", Views.Disc));

        Assert.Equal("No handler recognised this disc", h.Window.ProblemDetails!.Reason);
    }

    // @spec UI-075
    [Theory]
    [InlineData(NotificationKind.DiscRead)]
    [InlineData(NotificationKind.UnfinishedAtClose)]
    public void Clicking_any_other_notification_shows_the_main_view(NotificationKind kind)
    {
        var h = new WindowHarness();
        var problem = new ProblemView(Views.Disc, Inserted, "No handler recognised this disc", null, false);
        h.Show(Views.MainView() with { Problems = new[] { problem } });
        h.Window.OpenProblemDetails(problem);

        h.Window.NotificationClicked(new NotificationRequest(kind, "text", Views.Disc));

        Assert.Null(h.Window.ProblemDetails);
        Assert.Null(h.Window.Setup);
        Assert.Empty(h.Session.OpenQuestionRequests);
        Assert.Equal(1, h.Shell.BringForwardCalls);
    }

    // @spec UI-072
    [Theory]
    [InlineData(SoundKind.Done)]
    [InlineData(SoundKind.NeedsName)]
    [InlineData(SoundKind.Problem)]
    public void Plays_a_sound_once_each_time_session_asks_for_it(SoundKind sound)
    {
        var h = new WindowHarness();

        h.Window.PlaySound(sound);
        Assert.Equal(new[] { sound }, h.Shell.Sounds);

        h.Window.PlaySound(sound);
        Assert.Equal(new[] { sound, sound }, h.Shell.Sounds);
    }

    // @spec UI-072
    [Fact]
    public void Plays_the_sound_session_asks_for_before_the_window_has_shown_anything()
    {
        // No view has been shown and nothing brought forward: the window is not visible.
        var h = new WindowHarness();

        h.Window.PlaySound(SoundKind.Problem);

        Assert.Equal(new[] { SoundKind.Problem }, h.Shell.Sounds);
        Assert.Equal(0, h.Shell.BringForwardCalls);
    }
}
