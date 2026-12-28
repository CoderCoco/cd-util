using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>The words under the `Try repair again` button, and their detail on hover.</summary>
public class RepairAgainWordsTests
{
    private static RepairAgainView Ended(RetryResult result) => new(true, true, null, result);

    private static string? Of(RetryResult result) => RepairAgainWords.Of(Ended(result));

    private static string? Detail(RetryResult result) => RepairAgainWords.Detail(Ended(result));

    // @spec UI-593
    [Fact]
    public void A_try_under_way_names_its_step_and_how_far_it_is()
    {
        Assert.Equal("Reading back files… 42%", RepairAgainWords.Of(new RepairAgainView(true, false, 0.429) { OnCard = true }));
        Assert.Equal(
            "Checking repair data… 7%",
            RepairAgainWords.Of(new RepairAgainView(true, false, 0.07) { OnCard = true, Step = RetryStep.Checking, Rips = 222 }));
        Assert.Equal("Searching unsure spots… 90%", RepairAgainWords.Of(new RepairAgainView(true, false, 0.9) { Step = RetryStep.Searching }));
        Assert.Null(RepairAgainWords.Of(new RepairAgainView(true, true)));
    }

    // @spec UI-594
    [Fact]
    public void A_try_that_ended_says_in_a_few_words_what_came_of_it()
    {
        Assert.Equal("Repaired.", Of(new RetryResult(RetryOutcome.Repaired, 7) { OnCard = true }));
        Assert.Equal("Nothing to repair.", Of(new RetryResult(RetryOutcome.AlreadyMatches)));
        Assert.Equal("Couldn't repair: too damaged.", Of(new RetryResult(RetryOutcome.TooDamaged) { Columns = 11760 }));
        Assert.Equal(
            "Couldn't repair. Attempts on tracks 2, 3.",
            Of(new RetryResult(RetryOutcome.TooDamaged) { Mended = 11747, Columns = 11760, AttemptTracks = new[] { 2, 3 } }));
        Assert.Equal("Couldn't repair. Attempts on track 2.", Of(new RetryResult(RetryOutcome.TooDamaged) { AttemptTracks = new[] { 2 } }));
        Assert.Equal("No repair data for this disc.", Of(new RetryResult(RetryOutcome.NoRepairData)));
        Assert.Equal("Can't try: track 4's FLAC can't be read.", Of(new RetryResult(RetryOutcome.FlacUnread, Track: 4)));
        Assert.Equal("Couldn't try. See the log.", Of(new RetryResult(RetryOutcome.Failed)));
    }

    // @spec UI-622
    [Fact]
    public void The_full_detail_is_given_on_hover()
    {
        Assert.Equal(
            "Repairing on the graphics card: checking against 222 rips' repair data",
            RepairAgainWords.Detail(new RepairAgainView(true, false, 0.07) { OnCard = true, Step = RetryStep.Checking, Rips = 222 }));
        Assert.Equal(
            "Repairing on the processor: reading back the saved files",
            RepairAgainWords.Detail(new RepairAgainView(true, false, 0.1)));
        Assert.Equal("Repaired on the graphics card. The disc now matches 7 rips.", Detail(new RetryResult(RetryOutcome.Repaired, 7) { OnCard = true }));
        Assert.Equal(
            "Not proven: the damage is spread over the whole disc. 0 of 11,760 parts could be mended. Reading it again may help.",
            Detail(new RetryResult(RetryOutcome.TooDamaged) { Columns = 11760 }));
        Assert.Equal(
            "Not proven: 11,747 of 11,760 parts mended, 13 left. Attempts to listen to on tracks 2, 3.",
            Detail(new RetryResult(RetryOutcome.TooDamaged) { Mended = 11747, Columns = 11760, AttemptTracks = new[] { 2, 3 } }));
        Assert.Equal("Can't try: track 4's FLAC file could not be read.", Detail(new RetryResult(RetryOutcome.FlacUnread, Track: 4)));
        Assert.Null(RepairAgainWords.Detail(new RepairAgainView(true, true)));
    }
}
