using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class QuestionRetryTests
{
    private static (SessionHarness Harness, TestDisc Disc) Awaiting()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingCompleteTests.ReadWith(disc, Names.Awaiting);
        return (h, disc);
    }

    // @spec SES-230
    [Fact]
    public void Opening_the_question_of_a_disc_awaiting_an_answer_asks_for_a_retry()
    {
        var (h, disc) = Awaiting();

        h.Act(() => h.Session.OpenNamingQuestion(disc.Id, PartKind.AudioTracks));

        Assert.Contains((RetryTrigger.QuestionOpened, (DiscIdentity?)disc.Id), h.Naming.RetryCalls);
    }

    // @spec SES-231
    [Fact]
    public void A_retry_that_needs_a_name_puts_its_candidates_in_the_open_question()
    {
        var (h, disc) = Awaiting();
        Assert.True(h.View.OpenQuestion!.CouldNotLookUp);

        h.NamingBecomes(disc, PartKind.AudioTracks, Names.NeedsName(new NamingCandidate("r1", "Blur", "Parklife", 1994, 3)));

        Assert.False(h.View.OpenQuestion!.CouldNotLookUp);
        Assert.Null(h.View.OpenQuestion.Failure);
        Assert.Equal("r1", Assert.Single(h.View.OpenQuestion.Candidates).ReleaseId);
    }
}
