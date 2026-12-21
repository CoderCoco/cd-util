using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class GeneralTests
{
    // @spec UI-001
    [Fact]
    public async Task Changing_verify_is_a_request_to_session_and_the_setting_shown_stays_sessions()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Verify = true });

        await h.Window.Main.SetVerifyAsync(false);

        Assert.Equal(new[] { false }, h.Session.VerifyRequests);
        Assert.True(h.Window.Main.Verify);

        h.Show(Views.MainView() with { Verify = false });

        Assert.False(h.Window.Main.Verify);
    }

    // @spec UI-001
    [Fact]
    public void Picking_a_needs_a_name_entry_asks_session_to_open_its_question()
    {
        var h = new WindowHarness();
        var entry = new NeedsNameEntry(
            Views.Disc, PartKind.AudioFiles, 7, TimeSpan.FromMinutes(31),
            new DateTimeOffset(2026, 12, 21, 10, 5, 0, TimeSpan.Zero), new SuggestedText(null, null));
        h.Show(Views.MainView() with { NeedsName = new[] { entry } });

        h.Window.Main.AskForName(entry);

        Assert.Equal(new[] { (Views.Disc, PartKind.AudioFiles) }, h.Session.OpenQuestionRequests);
        Assert.Null(h.Window.NamingQuestion);
    }

    // @spec UI-001
    [Fact]
    public void Shows_setup_only_while_session_shows_setup()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { Setup = Views.Setup() });
        Assert.NotNull(h.Window.Setup);

        h.Show(Views.MainView());
        Assert.Null(h.Window.Setup);
    }

    // @spec UI-002
    [Fact]
    public void A_bound_screen_is_told_when_the_status_line_changes()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView());
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Show(Views.MainView() with { Status = new StatusLine("Reading", StatusTone.Working, null) });

        Assert.Contains("StatusText", changed);
        Assert.Equal("Reading", h.Window.Main.StatusText);
    }
}
