using CdUtil.App.Shell;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Shell;

/// <summary>Where a notification goes and where its click arrives, with no Windows and no window.</summary>
public class NotificationTests
{
    private readonly FakeNotifier _notifier = new();
    private readonly FakePopups _popups = new();
    private readonly List<NotificationRequest> _clicks = new();

    private static readonly NotificationRequest Read =
        new(NotificationKind.DiscRead, "An Album is read. Next disc.", new DiscIdentity("disc-1"));

    private Notifications Make(Func<IEnumerable<string>>? knownTexts = null, bool handled = true)
    {
        var notifications = new Notifications(_notifier, _popups, action => action()) { KnownTexts = knownTexts };
        if (handled)
        {
            notifications.Clicked = _clicks.Add;
        }

        return notifications;
    }

    // @spec UI-070, UI-082
    [Fact]
    public void Each_request_is_one_Windows_notification_and_no_popup()
    {
        var notifications = Make();
        Assert.Empty(_notifier.Sent);

        notifications.Show(Read);
        notifications.Show(Read);

        Assert.Equal(2, _notifier.Sent.Count);
        Assert.All(_notifier.Sent, s => Assert.Equal((Read, "CD Ripper", Read.Text), s));
        Assert.Empty(_popups.Shown);
    }

    // @spec UI-083
    [Theory]
    [InlineData(NotifierState.Unavailable, true)]
    [InlineData(NotifierState.Enabled, false)]
    public void When_Windows_does_not_take_it_a_popup_shows_the_text_and_acts_as_it(NotifierState state, bool sends)
    {
        _notifier.State = state;
        _notifier.Sends = sends;

        Make().Show(Read);

        Assert.Empty(_notifier.Sent);
        var popup = Assert.Single(_popups.Shown);
        // @spec UI-496
        Assert.Equal(Read.Kind, Assert.Single(_popups.Kinds));
        Assert.Equal(Read.Text, popup.Text);
        Assert.Empty(_clicks);
        popup.Click();
        Assert.Equal(Read, Assert.Single(_clicks));
    }

    // @spec UI-084
    [Fact]
    public void Switched_off_in_Windows_settings_means_nothing_is_sent_or_shown()
    {
        _notifier.State = NotifierState.DisabledByUser;

        Make().Show(Read);

        Assert.Empty(_notifier.Sent);
        Assert.Empty(_popups.Shown);
    }

    // @spec UI-071, UI-073, UI-074, UI-075
    [Theory]
    [InlineData(NotificationKind.DiscRead, "disc-1")]
    [InlineData(NotificationKind.NeedsName, "a;b=c&d%20 e")]
    [InlineData(NotificationKind.Problem, "disc-2")]
    [InlineData(NotificationKind.UnfinishedAtClose, null)]
    public void A_click_on_a_Windows_notification_arrives_with_its_request(NotificationKind kind, string? disc)
    {
        var request = new NotificationRequest(kind, "Some text", disc is null ? null : new DiscIdentity(disc));
        var notifications = Make();
        notifications.Show(request);

        _notifier.Click(request);

        Assert.Equal(request, Assert.Single(_clicks));
    }

    // @spec UI-071, UI-074
    [Fact]
    public void A_click_from_an_earlier_run_recovers_the_text_from_what_is_listed()
    {
        var problem = new NotificationRequest(NotificationKind.Problem, "Too scratched", new DiscIdentity("disc-3"));
        Make(() => new[] { "Another reason", "Too scratched" });

        _notifier.Click(problem);

        Assert.Equal(problem, Assert.Single(_clicks));
    }

    // @spec UI-071, UI-075
    [Fact]
    public void A_click_whose_text_is_no_longer_known_keeps_kind_and_disc()
    {
        Make();

        _notifier.Click(Read);

        Assert.Equal(Read with { Text = "" }, Assert.Single(_clicks));
    }

    // @spec UI-071
    [Fact]
    public void The_arguments_carry_only_the_kind_the_disc_and_a_digest_of_the_text()
    {
        var request = new NotificationRequest(
            NotificationKind.Problem, @"Couldn't write C:\Users\someone\Music", new DiscIdentity("disc-4"));

        var arguments = NotificationArguments.Encode(request);

        Assert.Equal(new[] { "disc", "kind", "text" }, arguments.Keys.Order());
        Assert.DoesNotContain(arguments.Values, v => v.Contains("someone"));
        Assert.Null(NotificationArguments.Decode(new Dictionary<string, string>(), Array.Empty<string>()));
        Assert.Null(NotificationArguments.Decode(
            new Dictionary<string, string> { ["kind"] = "99" }, Array.Empty<string>()));
    }

    // @spec UI-085
    [Fact]
    public void A_click_that_arrives_before_the_app_is_ready_is_delivered_once_it_is()
    {
        var notifications = Make(handled: false);
        _notifier.Click(Read);

        notifications.Clicked = _clicks.Add;
        notifications.Clicked = _clicks.Add;

        Assert.Equal(Read with { Text = "" }, Assert.Single(_clicks));
    }

    // @spec UI-071
    [Fact]
    public void A_click_is_handled_on_the_UI_thread()
    {
        var posted = new List<Action>();
        _ = new Notifications(_notifier, _popups, posted.Add) { Clicked = _clicks.Add };

        _notifier.Click(Read);

        Assert.Empty(_clicks);
        Assert.Single(posted)();
        Assert.Single(_clicks);
    }

    private sealed class FakePopups : INotificationPopups
    {
        public List<(string Text, Action Click)> Shown { get; } = new();

        public List<NotificationKind> Kinds { get; } = new();

        public void Show(string text, NotificationKind kind, Action clicked)
        {
            Kinds.Add(kind);
            Shown.Add((text, clicked));
        }
    }
}
