using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The cover in the disc header, and the search for one.</summary>
public class CoverTests
{
    private sealed class Chooser : IPictureChooser
    {
        public byte[]? Picture { get; set; } = { 7 };
        public bool Fails { get; set; }

        public Task<byte[]?> ChooseAsync(CancellationToken cancellationToken) =>
            Fails ? Task.FromException<byte[]?>(new IOException("gone")) : Task.FromResult(Picture);
    }

    private readonly FakeSession _session = new();
    private readonly Chooser _chooser = new();
    private readonly WindowViewModel _window;

    public CoverTests()
    {
        _window = new WindowViewModel(
            _session, new FakeSpeech(), new FakeDiagnostics(), new FakeShell(), new FakeAudioPlayer(), pictures: _chooser);
    }

    private CoverViewModel Cover => _window.Main.DiscCover;

    private void Show(CoverState state, int? percent = null, byte[]? image = null)
    {
        _session.View = Views.MainView() with
        {
            Now = Views.Now("Salt & Timber") with
            {
                Cover = new DiscCover(state, percent, image, "Salt & Timber", "The Low Lanterns"),
            },
        };
        _window.ViewChanged();
    }

    private void ShowNothing()
    {
        _session.View = Views.MainView();
        _window.ViewChanged();
    }

    private static CoverChoice Picture(byte tag) => new(new[] { tag }, 600, 600);

    // @spec UI-350
    [Fact]
    public void A_downloading_cover_shows_its_percentage()
    {
        Show(CoverState.Downloading, 60);

        Assert.Equal("60%", Cover.PercentText);
        Assert.Equal("Cover: downloading from MusicBrainz · 60%", Cover.DownloadLine);
        Assert.Equal("Cover loading, 60 percent", Cover.Description);

        Show(CoverState.Downloading);
        Assert.Null(Cover.PercentText);
        Assert.Equal("Cover: downloading from MusicBrainz", Cover.DownloadLine);
    }

    // @spec UI-351
    [Fact]
    public void A_found_cover_is_shown()
    {
        Show(CoverState.Found, image: new byte[] { 1 });

        Assert.True(Cover.IsFound);
        Assert.Equal(new byte[] { 1 }, Cover.Image);
        Assert.False(Cover.CanOfferSearch);
        Assert.Equal("Cover of Salt & Timber", Cover.Description);
    }

    // @spec UI-352
    [Fact]
    public void A_cover_not_found_offers_a_search()
    {
        Show(CoverState.NotFound);

        Assert.Equal("No cover found online", Cover.NotFoundLine);
        Assert.True(Cover.CanOfferSearch);
        Assert.False(Cover.IsSearchOpen);
    }

    // @spec UI-353, UI-354
    [Fact]
    public async Task Opening_the_search_searches_at_once_and_selects_the_first_picture()
    {
        Show(CoverState.NotFound);
        _session.Pictures.AddRange(new[] { Picture(1), Picture(2) });

        await Cover.OpenSearchAsync();

        Assert.True(Cover.IsSearchOpen);
        Assert.Equal("Salt & Timber The Low Lanterns", Cover.SearchText);
        Assert.Equal("Salt & Timber The Low Lanterns", Assert.Single(_session.CoverSearches).Text);
        Assert.Equal(new[] { true, false }, Cover.Choices.Select(c => c.IsSelected));
        Assert.Equal("2 pictures found · 600 × 600 or larger", Cover.SearchStatus);
        Assert.True(Cover.CanUse);

        Cover.Later();
        await Cover.OpenSearchAsync();
        Assert.Single(_session.CoverSearches);
    }

    // @spec UI-354
    [Fact]
    public async Task A_search_says_when_it_found_nothing_or_got_no_answer()
    {
        Show(CoverState.NotFound);
        await Cover.OpenSearchAsync();
        Assert.Equal("No pictures of 600 × 600 or larger found", Cover.SearchStatus);

        _session.CoverSearchAnswer = new CoverSearchResult(false, 0);
        await Cover.SearchAsync();
        Assert.Equal("The search got no answer", Cover.SearchStatus);
    }

    // @spec UI-355
    [Fact]
    public async Task A_picture_from_a_file_is_added_and_selected()
    {
        Show(CoverState.NotFound);
        _session.Pictures.Add(Picture(1));
        await Cover.OpenSearchAsync();

        await Cover.ChooseFileAsync();

        Assert.Equal(new[] { false, true }, Cover.Choices.Select(c => c.IsSelected));

        _chooser.Fails = true;
        await Cover.ChooseFileAsync();
        Assert.Equal("That picture could not be read", Cover.Problem);
        Assert.Equal(2, Cover.Choices.Count);
    }

    // @spec UI-356
    [Fact]
    public async Task Use_this_cover_sends_the_selected_picture_and_says_when_it_fails()
    {
        Show(CoverState.NotFound);
        _session.Pictures.AddRange(new[] { Picture(1), Picture(2) });
        await Cover.OpenSearchAsync();
        Cover.Choose(Cover.Choices[1]);
        _session.CoverUsed = false;

        await Cover.UseAsync();

        Assert.Equal(new byte[] { 2 }, Assert.Single(_session.CoversUsed).Image);
        Assert.Equal("That picture could not be used", Cover.Problem);
    }

    // @spec UI-357
    [Fact]
    public async Task Later_closes_the_search_and_stops_one_under_way()
    {
        Show(CoverState.NotFound);
        _session.HoldCoverSearch = new TaskCompletionSource();
        var search = Cover.OpenSearchAsync();
        Assert.True(Cover.IsSearching);

        Cover.Later();
        await search;

        Assert.False(Cover.IsSearchOpen);
        Assert.False(Cover.IsSearching);
        Assert.True(Cover.CanOfferSearch);
    }

    // @spec UI-358
    [Fact]
    public async Task The_search_closes_when_the_disc_gets_a_cover_or_leaves()
    {
        Show(CoverState.NotFound);
        _session.Pictures.Add(Picture(1));
        await Cover.OpenSearchAsync();

        Show(CoverState.Found, image: new byte[] { 1 });
        Assert.False(Cover.IsSearchOpen);
        Assert.Single(Cover.Choices);

        ShowNothing();
        Assert.False(Cover.IsShown);
        Assert.Empty(Cover.Choices);
        Assert.Equal("", Cover.SearchText);
    }
}
