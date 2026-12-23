using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The cover search for a disc in the lists, out of the drive.</summary>
public class AlbumCoverTests
{
    private readonly WindowHarness _h = new();

    private static ListCover Cover(CoverState state, byte[]? image = null, bool away = false, bool waiting = false) =>
        new(new DiscCover(state, null, image, "Super Hits", "Lee Greenwood"), away, waiting);

    private static FinishedEntry Entry(ListCover? cover) =>
        new(Views.Disc, "Lee Greenwood – Super Hits", DateTimeOffset.UnixEpoch, Array.Empty<ItemView>()) { Cover = cover };

    private void Show(ListCover? cover) => _h.Show(Views.MainView() with { Finished = new[] { Entry(cover) } });

    private AlbumCoverViewModel Album => _h.Window.Main.AlbumCoverOf(Views.Disc);

    private static CoverChoice Picture(byte tag) => new(new[] { tag }, 600, 600);

    // @spec UI-550
    [Fact]
    public void A_finished_disc_with_no_cover_offers_a_search()
    {
        Show(Cover(CoverState.NotFound));

        Assert.True(Album.Search.CanOfferSearch);
        Assert.Null(Album.Line);
        Assert.Null(Album.Picture);
    }

    // @spec UI-550
    [Fact]
    public void A_disc_with_a_cover_or_with_nothing_to_say_of_one_offers_none()
    {
        Show(Cover(CoverState.Found, new byte[] { 1 }));
        Assert.False(Album.Search.CanOfferSearch);
        // The card's file has it.
        Assert.Null(Album.Picture);

        Show(null);
        Assert.False(Album.Search.CanOfferSearch);
    }

    // @spec UI-550
    [Fact]
    public void A_problem_disc_and_the_last_disc_offer_one_too()
    {
        _h.Show(Views.MainView() with
        {
            Problems = new[] { new ProblemView(Views.Disc, DateTimeOffset.UnixEpoch, "Could not write", null, false) { Cover = Cover(CoverState.NotFound) } },
        });
        Assert.True(Album.Search.CanOfferSearch);

        var other = new DiscIdentity("last");
        _h.Show(Views.MainView() with
        {
            LastDisc = new LastDiscView(
                Entry(Cover(CoverState.NotFound)) with { Disc = other }, null,
                new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, null),
                new SpeedHistory(Array.Empty<SpeedSample>(), null, DateTimeOffset.UnixEpoch)),
        });
        Assert.True(_h.Window.Main.AlbumCoverOf(other).Search.CanOfferSearch);
    }

    // @spec UI-551
    [Fact]
    public async Task The_search_is_for_that_disc_with_no_disc_in_the_drive()
    {
        _h.Session.Pictures.Add(Picture(1));
        Show(Cover(CoverState.NotFound));

        await Album.Search.OpenSearchAsync();

        Assert.Equal((Views.Disc, "Super Hits Lee Greenwood"), Assert.Single(_h.Session.CoverSearches));
        Assert.True(Album.Search.IsSearchOpen);
        Assert.Single(Album.Search.Choices);

        // The view carries on arriving without closing it.
        Show(Cover(CoverState.NotFound));
        Assert.True(Album.Search.IsSearchOpen);
    }

    // @spec UI-552
    [Fact]
    public void With_the_files_away_the_search_says_the_choice_is_kept()
    {
        Show(Cover(CoverState.NotFound));
        Assert.Equal("The cover is added to the album's saved files.", Album.Search.Note);

        Show(Cover(CoverState.NotFound, away: true));
        Assert.Equal(
            "The album's files can't be reached just now. The cover you choose is kept and added to them when the save drive is back.",
            Album.Search.Note);
    }

    // @spec UI-553
    [Fact]
    public void A_cover_still_to_be_written_is_shown_and_said_to_wait()
    {
        var image = new byte[] { 1 };

        Show(Cover(CoverState.Found, image, away: true, waiting: true));
        Assert.Same(image, Album.Picture);
        Assert.Equal("The cover is not in the files yet. It will be added when the save drive is connected again.", Album.Line);

        Show(Cover(CoverState.Found, image, waiting: true));
        Assert.Equal("The cover is not in the files yet.", Album.Line);

        Show(Cover(CoverState.Found, image));
        Assert.Null(Album.Line);
    }

    // @spec UI-554
    [Fact]
    public async Task A_chosen_cover_shows_at_once_and_the_search_closes()
    {
        _h.Session.Pictures.Add(Picture(1));
        Show(Cover(CoverState.NotFound));
        await Album.Search.OpenSearchAsync();
        var raised = new List<string?>();
        Album.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await Album.Search.UseAsync();
        Show(Cover(CoverState.Found, new byte[] { 1 }));

        Assert.Equal(Views.Disc, Assert.Single(_h.Session.CoversUsed).Disc);
        Assert.Equal(new byte[] { 1 }, Album.Picture);
        Assert.Contains(nameof(AlbumCoverViewModel.Picture), raised);
        Assert.False(Album.Search.IsSearchOpen);
        Assert.False(Album.Search.CanOfferSearch);
    }

    // @spec UI-554
    [Fact]
    public async Task A_cover_chosen_for_the_disc_in_the_drive_shows_on_its_cards_too()
    {
        _h.Session.Pictures.Add(Picture(1));
        _h.Show(Views.MainView() with
        {
            Now = Views.Now("Super Hits") with { Disc = Views.Disc, Cover = Cover(CoverState.NotFound).Cover },
        });
        await _h.Window.Main.DiscCover.OpenSearchAsync();
        await _h.Window.Main.DiscCover.UseAsync();

        Show(Cover(CoverState.Found, new byte[] { 1 }));

        Assert.Equal(new byte[] { 1 }, Album.Picture);
    }
}
