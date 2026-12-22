using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class StartOverTests
{
    private const string Question = "Start this disc over? Everything read so far will be read again.";

    private static SessionView Offering(params DiscAction[] actions) =>
        Views.MainView() with { Now = Views.Now("Album") with { Actions = actions } };

    private static WindowHarness Offered()
    {
        var h = new WindowHarness();
        h.Show(Offering(DiscAction.StartOver));
        return h;
    }

    // @spec UI-097
    [Fact]
    public void The_button_shows_only_while_session_offers_start_over()
    {
        var h = Offered();
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(h.Window.Main.CanStartOver);

        h.Show(Offering());

        Assert.False(h.Window.Main.CanStartOver);
        Assert.Contains(nameof(h.Window.Main.CanStartOver), changed);
    }

    // @spec UI-098
    [Fact]
    public async Task Clicking_asks_first_and_tells_session_only_when_start_over_is_chosen()
    {
        var h = Offered();
        Assert.Null(h.Window.Main.StartOverQuestion);

        h.Window.Main.AskStartOver();

        Assert.Equal(Question, h.Window.Main.StartOverQuestion);
        Assert.Equal(0, h.Session.StartOverCalls);

        await h.Window.Main.ConfirmStartOverAsync();

        Assert.Equal(1, h.Session.StartOverCalls);
        Assert.Null(h.Window.Main.StartOverQuestion);
    }

    // @spec UI-098
    [Fact]
    public async Task Cancel_closes_the_question_and_tells_session_nothing()
    {
        var h = Offered();
        h.Window.Main.AskStartOver();

        h.Window.Main.CancelStartOver();
        await h.Window.Main.ConfirmStartOverAsync();

        Assert.Null(h.Window.Main.StartOverQuestion);
        Assert.Equal(0, h.Session.StartOverCalls);
    }

    // @spec UI-098
    [Fact]
    public async Task The_question_is_withdrawn_when_the_disc_it_asked_about_is_no_longer_offered()
    {
        var h = Offered();
        h.Window.Main.AskStartOver();

        h.Show(Views.MainView() with { Now = Views.Now("Other") with { Disc = new DiscIdentity("two"), Actions = new[] { DiscAction.StartOver } } });
        await h.Window.Main.ConfirmStartOverAsync();

        Assert.Null(h.Window.Main.StartOverQuestion);
        Assert.Equal(0, h.Session.StartOverCalls);
    }
}
