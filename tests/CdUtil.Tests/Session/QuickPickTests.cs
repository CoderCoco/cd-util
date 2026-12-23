using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class QuickPickTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("one");
    private static readonly NamingCandidate Dreams = new("r1", "The Oak Ridge Boys", "American Dreams", 1989, 10);
    private static readonly NamingCandidate Solo = new("r2", "Gordon Lightfoot", "Solo", 2020, 10);

    private static SessionHarness Offered(params NamingCandidate[] candidates)
    {
        var h = SessionHarness.Reading(Disc);
        h.NamingBecomes(Disc, PartKind.AudioTracks, Names.NeedsName(candidates));
        return h;
    }

    // @spec SES-240, SES-241
    [Fact]
    public void Close_matches_are_offered_while_the_disc_is_read_and_told_of_once()
    {
        var h = Offered(Dreams, Solo, Dreams with { ReleaseId = "r3" });
        h.NamingBecomes(Disc, PartKind.AudioTracks, Names.NeedsName(Dreams, Solo));

        Assert.Equal(new[] { "r1", "r2" }, h.View.Now!.NameChoices.Select(c => c.ReleaseId));
        Assert.DoesNotContain("This disc will need a name when it finishes", h.View.Now.Messages);
        Assert.Single(h.Events.Notifications, n => n.Kind == NotificationKind.NeedsName);
        Assert.Null(h.Events.QuestionOnScreen);
    }

    // @spec SES-240
    [Fact]
    public void A_disc_with_no_close_match_is_not_offered_any()
    {
        var h = Offered();

        Assert.Empty(h.View.Now!.NameChoices);
        Assert.Contains("This disc will need a name when it finishes", h.View.Now.Messages);
    }

    // @spec SES-242
    [Fact]
    public void A_pick_goes_to_Naming_while_reading_carries_on()
    {
        var h = Offered(Dreams, Solo);
        h.Naming.HeldPick = new TaskCompletionSource<bool>();

        h.Act(() => { _ = h.Session.ChooseNameAsync(Disc.Id, Dreams, None); });

        Assert.Equal((Disc.Id, PartKind.AudioTracks, Dreams), Assert.Single(h.Naming.ChooseCalls));
        Assert.True(h.View.DiscBeingRead);
    }

    // @spec SES-243
    [Fact]
    public void Asking_for_the_full_question_takes_the_choices_away_until_it_is_put_off()
    {
        var h = Offered(Dreams);

        h.Act(() => h.Session.OpenNamingQuestion(Disc.Id, PartKind.AudioTracks));
        Assert.Empty(h.View.Now!.NameChoices);

        h.Act(() => h.Session.Later());
        Assert.Single(h.View.Now!.NameChoices);
    }

    // @spec SES-244
    [Fact]
    public void A_pick_that_lands_after_the_reading_closes_the_question_opened_meanwhile()
    {
        var h = Offered(Dreams);
        var held = h.Naming.HeldPick = new TaskCompletionSource<bool>();
        h.Act(() => { _ = h.Session.ChooseNameAsync(Disc.Id, Dreams, None); });
        h.ReadToEnd(Disc);
        Assert.NotNull(h.Events.QuestionOnScreen);

        h.Act(() => held.SetResult(true));

        Assert.Null(h.Events.QuestionOnScreen);
    }
}
