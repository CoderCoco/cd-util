using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>The words under the `Try repair again` button.</summary>
public class RepairAgainWordsTests
{
    private static string? Of(RetryResult result) => RepairAgainWords.Of(new RepairAgainView(true, true, null, result));

    // @spec UI-593
    [Fact]
    public void A_try_under_way_says_where_it_runs_its_step_and_how_far_it_is()
    {
        Assert.Equal(
            "Repairing on the graphics card: reading back the saved files… 42%",
            RepairAgainWords.Of(new RepairAgainView(true, false, 0.429) { OnCard = true }));
        Assert.Equal(
            "Repairing on the graphics card: checking against 222 rips' repair data… 7%",
            RepairAgainWords.Of(new RepairAgainView(true, false, 0.07) { OnCard = true, Step = RetryStep.Checking, Rips = 222 }));
        Assert.Equal(
            "Repairing on the processor: searching the unsure spots… 90%",
            RepairAgainWords.Of(new RepairAgainView(true, false, 0.9) { Step = RetryStep.Searching, Rips = 222 }));
        Assert.Null(RepairAgainWords.Of(new RepairAgainView(true, true)));
    }

    // @spec UI-594
    [Fact]
    public void A_try_that_ended_says_what_came_of_it_and_how_close_it_came()
    {
        Assert.Equal(
            "Repaired on the graphics card. The disc now matches 7 rips.",
            Of(new RetryResult(RetryOutcome.Repaired, 7) { OnCard = true }));
        Assert.Equal("Repaired on the processor. The disc now matches 7 rips.", Of(new RetryResult(RetryOutcome.Repaired, 7)));
        Assert.Equal(
            "Not proven: the damage is spread over the whole disc. 0 of 11,760 parts could be mended. Reading it again may help.",
            Of(new RetryResult(RetryOutcome.TooDamaged) { Columns = 11760 }));
        Assert.Equal(
            "Not proven: 11,747 of 11,760 parts mended, 13 left. Attempts to listen to on tracks 2, 3.",
            Of(new RetryResult(RetryOutcome.TooDamaged) { Mended = 11747, Columns = 11760, AttemptTracks = new[] { 2, 3 } }));
        Assert.Equal(
            "Not proven: 6,000 of 11,760 parts mended, 5,760 left. Reading it again may help.",
            Of(new RetryResult(RetryOutcome.TooDamaged) { Mended = 6000, Columns = 11760 }));
        Assert.Equal("Not proven: too damaged for the repair data there is.", Of(new RetryResult(RetryOutcome.TooDamaged)));
        Assert.Equal("Can't try: track 4's FLAC file could not be read.", Of(new RetryResult(RetryOutcome.FlacUnread, Track: 4)));
    }
}
