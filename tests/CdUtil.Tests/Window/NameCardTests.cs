using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class NameCardTests
{
    private static readonly DiscIdentity Disc = new("one");

    private static SessionView View(params NamingCandidate[] choices) => new(
        null, new StatusLine("Ready", StatusTone.Working, null), null, null, null, null,
        new NowView(Disc, "Disc", Array.Empty<ItemView>(), Array.Empty<string>(), Array.Empty<DiscAction>()) { NameChoices = choices },
        Array.Empty<FinishingEntry>(), Array.Empty<NeedsNameEntry>(), Array.Empty<UnfinishedEntry>(),
        Array.Empty<ProblemView>(), Array.Empty<FinishedEntry>(), null, true, true, false);

    // @spec UI-262
    [Fact]
    public void Each_choice_is_one_button_with_artist_album_and_year()
    {
        var card = NameCard.For(View(
            new NamingCandidate("r1", "Artist", "Album", 1989, 10),
            new NamingCandidate("r2", "Other", "Record", null, 10)))!;

        Assert.Equal(new[] { "Artist – Album (1989)", "Other – Record" }, card.Choices.Select(c => c.Label));
    }

    // @spec UI-262
    [Fact]
    public void There_is_no_card_without_choices() => Assert.Null(NameCard.For(View()));
}
