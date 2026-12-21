using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class OfferedActionsTests
{
    private static readonly DateTimeOffset Inserted = new(2026, 12, 21, 15, 42, 0, TimeSpan.Zero);

    private static FinishedEntry Finished(string id, string name) =>
        new(new DiscIdentity(id), name, Inserted, new[] { Views.Track(1, "First", ItemDisplayState.PlacedChecked) });

    private static WindowHarness Offering(DiscAction action)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album") with { Actions = new[] { action } } });
        return h;
    }

    // @spec UI-076
    [Fact]
    public async Task Offers_rip_again_when_session_offers_it()
    {
        var h = Offering(DiscAction.RipAgain);
        Assert.Equal(new[] { DiscAction.RipAgain }, h.Window.Main.Actions);

        await h.Window.Main.RipAgainAsync();

        Assert.Equal(1, h.Session.RipAgainCalls);
    }

    // @spec UI-076
    [Fact]
    public async Task Offers_try_those_again_when_session_offers_it()
    {
        var h = Offering(DiscAction.TryThoseAgain);
        Assert.Equal(new[] { DiscAction.TryThoseAgain }, h.Window.Main.Actions);

        await h.Window.Main.TryThoseAgainAsync();

        Assert.Equal(1, h.Session.TryThoseAgainCalls);
    }

    // @spec UI-076
    [Fact]
    public async Task Offers_try_again_for_the_disc_in_the_drive_when_session_offers_it()
    {
        var h = Offering(DiscAction.TryAgain);
        Assert.Equal(new[] { DiscAction.TryAgain }, h.Window.Main.Actions);

        await h.Window.Main.TryAgainAsync();

        Assert.Equal(new[] { Views.Disc }, h.Session.TryAgainRequests);
    }

    // @spec UI-077
    [Fact]
    public async Task Forget_this_disc_on_an_unfinished_entry_asks_session_to_forget_that_disc()
    {
        var h = new WindowHarness();
        var first = new UnfinishedEntry(new DiscIdentity("first"), "First", Inserted);
        var second = new UnfinishedEntry(new DiscIdentity("second"), "Second", Inserted);
        h.Show(Views.MainView() with { Unfinished = new[] { first, second } });

        await h.Window.Main.ForgetDiscAsync(second);

        Assert.Equal(new[] { second.Disc }, h.Session.ForgetRequests);
    }

    // @spec UI-078
    [Fact]
    public void Wrong_album_on_a_finished_entry_asks_session_for_that_discs_naming_question()
    {
        var h = new WindowHarness();
        var entry = Finished("done", "Blur – Parklife");
        h.Show(Views.MainView() with { Finished = new[] { entry } });

        h.Window.Main.WrongAlbum(entry);

        Assert.Equal(new[] { (entry.Disc, PartKind.AudioTracks) }, h.Session.OpenQuestionRequests);
    }

    // @spec UI-078
    [Fact]
    public async Task Make_report_on_a_finished_entry_asks_session_for_a_report_of_that_disc()
    {
        var h = new WindowHarness();
        var entry = Finished("done", "Blur – Parklife");
        h.Show(Views.MainView() with { Finished = new[] { entry } });

        await h.Window.Main.MakeReportAsync(entry);

        Assert.Equal(new[] { entry.Disc }, h.Session.MakeReportRequests);
    }

    // @spec SES-081, SES-082
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Try_again_on_a_problem_entry_reaches_session_only_when_the_entry_offers_it(bool offered)
    {
        var h = new WindowHarness();
        var problem = new ProblemView(Views.Disc, Inserted, "1 file of Album could not be saved", null, offered);
        h.Show(Views.MainView() with { Problems = new[] { problem } });

        await h.Window.Main.TryAgainProblemAsync(problem);

        Assert.Equal(offered ? new[] { Views.Disc } : Array.Empty<DiscIdentity>(), h.Session.TryAgainRequests);
    }

    // @spec UI-079
    [Theory]
    [InlineData("blur", "a")]
    [InlineData("PARKL", "a")]
    [InlineData("dummy", "b")]
    [InlineData("Portis", "b")]
    public void The_finished_list_shows_the_entries_whose_artist_or_album_match_the_typed_text(string text, string expected)
    {
        var h = new WindowHarness();
        var a = Finished("a", "Blur – Parklife");
        var b = Finished("b", "Portishead – Dummy");
        h.Show(Views.MainView() with { Finished = new[] { a, b } });

        h.Window.Main.FinishedFilterText = text;
        Assert.Equal(expected, Assert.Single(h.Window.Main.Finished).Disc.Value);

        h.Window.Main.FinishedFilterText = "";
        Assert.Equal(new[] { a, b }, h.Window.Main.Finished);
    }
}
