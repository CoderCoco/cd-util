using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class CleaningCardTests
{
    private static SessionView View(bool offered = false, CleanRequest? toClean = null) => new(
        null, new StatusLine("Ready", StatusTone.Working, null), null, null, null, null,
        offered ? new NowView(null, "Disc", Array.Empty<ItemView>(), Array.Empty<string>(), Array.Empty<DiscAction>()) { CleaningOffered = true } : null,
        Array.Empty<FinishingEntry>(), Array.Empty<NeedsNameEntry>(), Array.Empty<UnfinishedEntry>(),
        Array.Empty<ProblemView>(), Array.Empty<FinishedEntry>(), null, true, true, false)
    {
        ToClean = toClean,
    };

    // @spec UI-256
    [Fact]
    public void An_offer_has_the_wiping_steps_and_can_be_taken_or_turned_down()
    {
        var card = CleaningCard.For(View(offered: true))!;

        Assert.True(card.Offer);
        Assert.Contains("center out", card.How);
    }

    // @spec UI-257
    [Fact]
    public void A_disc_set_aside_says_what_was_wrong_and_how_to_carry_on()
    {
        var card = CleaningCard.For(View(toClean: new CleanRequest("Lonely Grill", 12, 12, new[] { 12 }, new[] { 7, 8, 10 })))!;

        Assert.False(card.Offer);
        Assert.Equal(
            "Lonely Grill. All 12 tracks are saved. Parts of track 12 would not read. Tracks 7, 8 and 10 don't match other people's copies.",
            card.Explanation);
        Assert.Contains("Put it straight back in", card.Footer);
    }

    [Fact]
    public void There_is_no_card_when_nothing_is_asked() => Assert.Null(CleaningCard.For(View()));
}
