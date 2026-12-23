using System.Windows.Controls;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>The cover search on the cards of discs that are out of the drive.</summary>
public partial class ViewRenderTests
{
    /// <summary>Discs in the lists: one with no cover, one whose chosen cover waits for the save drive.</summary>
    private static SessionView Uncovered()
    {
        static ListCover Cover(CoverState state, byte[]? image = null, bool away = false) =>
            new(new DiscCover(state, null, image, "Half Past Harvest", "Corwin Addy"), away, image is not null && away);

        var view = Listed();
        var finished = view.Finished.ToArray();
        finished[0] = finished[0] with { Items = NoFiles(finished[0]), Cover = Cover(CoverState.NotFound) };
        finished[1] = finished[1] with { Items = NoFiles(finished[1]), Cover = Cover(CoverState.Found, Jpeg(90), away: true) };
        var problems = view.Problems.ToArray();
        problems[0] = problems[0] with { Disc = new DiscIdentity("problem"), ArtFile = null, Cover = Cover(CoverState.NotFound, away: true) };
        return view with { Finished = finished, Problems = problems };

        static ItemView[] NoFiles(FinishedEntry entry) => entry.Items.Select(i => i with { Audio = null }).ToArray();
    }

    private static List<CoverOffer> Offers(MainPanel panel) => Tree(panel).OfType<CoverOffer>().Where(Shows).ToList();

    private static bool Offering(CoverOffer offer) => Tree(offer).OfType<Button>().Any(b => Equals(b.Content, "Search for a cover…") && Shows(b));

    // @spec UI-550, UI-551, UI-552, UI-553
    [Theory]
    [InlineData(MainList.Finished)]
    [InlineData(MainList.Problems)]
    public void A_card_with_no_cover_offers_the_search_and_opens_it_there(MainList list) => OnSta(() =>
    {
        var panel = Listing(Uncovered(), list, $"cover-offer-{list}", 1280, 1400);
        var offer = Offers(panel).First(Offering);

        _ = offer.Album!.Search.OpenSearchAsync();
        Paint($"cover-offer-{list}-open", panel, 1280, 1400);

        var card = Assert.Single(Tree(offer).OfType<CoverSearchCard>(), Shows);
        Assert.Contains(Words(card), w => w.StartsWith(list == MainList.Finished
            ? "The cover is added to the album's saved files."
            : "The album's files can't be reached just now.", StringComparison.Ordinal));
        if (list == MainList.Finished)
        {
            var waiting = Offers(panel).Single(o => o.Album!.Line is not null);
            Assert.Contains(Words(waiting), w => w.StartsWith("The cover is not in the files yet.", StringComparison.Ordinal));
            Assert.Contains(Tree(panel).OfType<CoverView>(), c => c.Picture == waiting.Album!.Picture && c.HasPicture);
        }
    });

    // @spec UI-550
    [Fact]
    public void The_last_disc_offers_it_too() => OnSta(() =>
    {
        var view = Judged();
        var entry = view.LastDisc!.Entry with
        {
            Cover = new ListCover(new DiscCover(CoverState.NotFound, null, null, "Half Past Harvest", "Corwin Addy"), false, false),
        };
        view = view with { LastDisc = view.LastDisc with { Entry = entry }, Finished = view.Finished.Skip(1).Prepend(entry).ToArray() };

        var panel = Listing(view, null, "cover-offer-last", 1280, 1400);

        var card = Assert.Single(Tree(panel).OfType<LastDiscCard>(), Shows);
        Assert.True(Offering(Assert.Single(Tree(card).OfType<CoverOffer>())));
    });

    // @spec UI-554
    [Fact]
    public void A_cover_given_back_its_file_shows_the_file_again() => OnSta(() =>
    {
        var cover = new CoverView { Picture = Jpeg(40) };
        Assert.True(cover.HasPicture);

        cover.Picture = null;

        Assert.False(cover.HasPicture);
    });
}
