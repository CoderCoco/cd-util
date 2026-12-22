using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class PickFailedTests
{
    private static readonly NamingCandidate One = new("release-1", "Blur", "Parklife", 1994, 3);
    private static readonly NamingCandidate Two = new("release-2", "Blur", "Parklife (reissue)", 2012, 3);

    // @spec SES-129
    [Fact]
    public void A_pick_that_did_not_succeed_keeps_the_question_open_as_it_was_and_tells_the_window()
    {
        var disc = TestDisc.AudioCd("disc-pick-failed");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, new PartNaming(NamingStatus.NeedsName, null, new[] { One, Two }, false));
        h.Act(() => h.Session.OpenNamingQuestion(disc.Id, PartKind.AudioTracks));
        h.Act(() => h.Session.SetQuestionText("Park", "Blu"));
        var opened = h.Events.OpenedQuestions.Count;
        var closed = h.Events.ClosedQuestions;
        h.Naming.PickFails = true;

        var applied = h.Act(() => h.Session.ChooseAsync(One, CancellationToken.None));

        Assert.False(applied);
        Assert.Single(h.Naming.ChooseCalls);
        // Closing and reopening would lose the search results the window holds.
        Assert.Equal(closed, h.Events.ClosedQuestions);
        Assert.Equal(opened, h.Events.OpenedQuestions.Count);
        var question = Assert.IsType<NamingQuestion>(h.View.OpenQuestion);
        Assert.Equal(disc.Id, question.Disc);
        Assert.Equal(new[] { One, Two }, question.Candidates);
        Assert.Equal(("Park", "Blu"), (question.AlbumText, question.ArtistText));

        // The question is still the open one, so the person can pick again.
        h.Naming.PickFails = false;
        Assert.True(h.Act(() => h.Session.ChooseAsync(Two, CancellationToken.None)));
        Assert.Equal(2, h.Naming.ChooseCalls.Count);
        Assert.Null(h.View.OpenQuestion);
    }

    // @spec SES-130, SES-131
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Later_while_a_pick_is_being_fetched_closes_the_question_and_the_pick_still_counts(bool succeeds)
    {
        var disc = TestDisc.AudioCd("disc-pick-later");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, new PartNaming(NamingStatus.NeedsName, null, new[] { One, Two }, false));
        h.Act(() => h.Session.OpenNamingQuestion(disc.Id, PartKind.AudioTracks));
        var held = new TaskCompletionSource<bool>();
        h.Naming.HeldPick = held;
        Task<bool>? pick = null;
        h.Act(() => (Task)(pick = h.Session.ChooseAsync(One, CancellationToken.None)));
        Assert.NotNull(h.View.OpenQuestion);

        h.Act(() => h.Session.Later());

        Assert.Null(h.View.OpenQuestion);
        var closed = h.Events.ClosedQuestions;
        var opened = h.Events.OpenedQuestions.Count;

        h.Act(() => held.SetResult(succeeds));

        Assert.True(pick!.IsCompletedSuccessfully);
        // Its question is closed, so a failure is not reported (SES-131).
        Assert.True(pick.Result);
        Assert.Equal(closed, h.Events.ClosedQuestions);
        Assert.Equal(opened, h.Events.OpenedQuestions.Count);
        Assert.Null(h.View.OpenQuestion);
        Assert.Equal(succeeds ? NamingStatus.ByPerson : NamingStatus.NeedsName, h.Records.Get(disc.Id)!.Parts[0].Naming.Status);
    }

    // @spec SES-131
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_pick_coming_back_unapplied_after_its_question_closed_is_not_reported_and_changes_no_other(bool sameDisc)
    {
        var disc = TestDisc.AudioCd("disc-pick-stale");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, new PartNaming(NamingStatus.NeedsName, null, new[] { One, Two }, false));
        var other = disc.Id;
        if (!sameDisc)
        {
            other = new DiscIdentity("disc-pick-other");
            h.Records.Put(h.Records.Get(disc.Id)! with { Identity = other });
        }

        h.Act(() => h.Session.OpenNamingQuestion(disc.Id, PartKind.AudioTracks));
        var held = new TaskCompletionSource<bool>();
        h.Naming.HeldPick = held;
        Task<bool>? pick = null;
        h.Act(() => (Task)(pick = h.Session.ChooseAsync(One, CancellationToken.None)));
        h.Act(() => h.Session.Later());
        h.Act(() => h.Session.OpenNamingQuestion(other, PartKind.AudioTracks));
        h.Act(() => h.Session.SetQuestionText("Park", "Blu"));
        var question = h.View.OpenQuestion;
        Assert.Equal(other, question!.Disc);
        var closed = h.Events.ClosedQuestions;
        var opened = h.Events.OpenedQuestions.Count;

        h.Act(() => held.SetResult(false));

        Assert.True(pick!.IsCompletedSuccessfully);
        // False is how the window is told that a pick did not succeed.
        Assert.True(pick.Result);
        Assert.Equal(question, h.View.OpenQuestion);
        Assert.Equal(closed, h.Events.ClosedQuestions);
        Assert.Equal(opened, h.Events.OpenedQuestions.Count);
    }
}
