using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>The words under the `Try repair again` button.</summary>
public class RepairAgainWordsTests
{
    private static string? Of(RetryResult result) => RepairAgainWords.Of(new RepairAgainView(true, true, null, result));

    // @spec UI-582
    [Fact]
    public void A_try_under_way_says_how_far_it_is()
    {
        Assert.Equal("Trying a repair… 42%", RepairAgainWords.Of(new RepairAgainView(true, false, 0.429)));
        Assert.Null(RepairAgainWords.Of(new RepairAgainView(true, true)));
    }

    // @spec UI-583
    [Fact]
    public void A_try_that_ended_says_what_came_of_it()
    {
        Assert.Equal("Repaired. The disc now matches 7 rips.", Of(new RetryResult(RetryOutcome.Repaired, 7)));
        Assert.Equal(
            "Not proven. Attempts to listen to on tracks 2, 3.",
            Of(new RetryResult(RetryOutcome.TooDamaged) { AttemptTracks = new[] { 2, 3 } }));
        Assert.Equal("Not proven: too damaged for the repair data there is.", Of(new RetryResult(RetryOutcome.TooDamaged)));
        Assert.Equal("Can't try: track 4's FLAC file could not be read.", Of(new RetryResult(RetryOutcome.FlacUnread, Track: 4)));
    }
}
