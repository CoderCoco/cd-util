using System.Windows;
using System.Windows.Controls;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>The Problems and Finished lists, the disc map's window and the offered spots, with everything that can be rated.</summary>
public partial class ViewRenderTests
{
    private static readonly DiscIdentity Rated = new("last");

    /// <summary>The disc that came out last, with a repaired track, a rated one, and one called not fine before there were ratings.</summary>
    private static SessionView Judged(bool inDrive = false)
    {
        var view = Ejected();
        var entry = view.LastDisc!.Entry;
        var items = entry.Items.ToArray();
        items[2] = items[2] with
        {
            Rebuilt = new RebuiltInfo(109, 5230, new[] { new RecoveredRegion(75 * 60, 75), new RecoveredRegion(75 * 130, 40) }, 0.998),
            AsReadFiles = new[] { @"C:\work\asread.wav" },
            Spots = new[] { new TrackSpot(RingMarkKind.Rebuilt, 75 * 60, 75), new TrackSpot(RingMarkKind.Rebuilt, 75 * 130, 40) },
        };
        items[5] = items[5] with
        {
            Heard = new[] { new HeardSection(12_850, 60, false) },
            Spots = new[]
            {
                new TrackSpot(RingMarkKind.Voted, 11_775, 60), new TrackSpot(RingMarkKind.Voted, 11_900, 60),
                new TrackSpot(RingMarkKind.Voted, 12_850, 60), new TrackSpot(RingMarkKind.MatchedOnReread, 2_000, 60),
            },
        };
        items[6] = items[6] with { Heard = new[] { HeardSection.Rated(3_075, 485, 4) }, Mark = new DamageMark(120, false) };
        items[8] = items[8] with { Verdict = new TrackVerdict(TrackVerdictKind.Differs, 109), SoundsFine = true };
        entry = entry with { Items = items };
        view = view with { LastDisc = view.LastDisc with { Entry = entry }, Finished = view.Finished.Prepend(entry).ToArray() };
        return !inDrive ? view : view with
        {
            LastDisc = null,
            DiscBeingRead = false,
            Now = new NowView(
                Rated, entry.Name, items.Select(i => i with { CanReadAgain = true }).ToArray(), Array.Empty<string>(), new[] { DiscAction.RipAgain }),
        };
    }

    public static TheoryData<bool, int, int> Looks => new()
    {
        { true, 2560, 1300 }, { false, 2560, 1300 }, { true, 1280, 860 }, { false, 1280, 860 },
    };

    private static MainPanel Listing(SessionView view, MainList? list, string name, int width, int height)
    {
        var root = Root(view);
        if (list is { } open)
        {
            root.Main.OpenList(open);
        }

        var panel = new MainPanel { DataContext = root.Main, Root = root };
        Paint(name, panel, width, height);
        Paint(name, panel, width, height);
        return panel;
    }

    private static FinishedTrackRow RowOf(DependencyObject from, int track) => Tree(from).OfType<FinishedTrackRow>()
        .First(r => r.DataContext is FinishedTrackViewModel row && row.TrackNumber == track && r.Disc!.Disc == Rated);

    private static Button In(DependencyObject from, string content) =>
        Tree(from).OfType<Button>().Single(b => Equals(b.Content, content) && Shows(b));

    // @spec UI-468, UI-469, UI-510, UI-512, UI-513
    [Theory]
    [MemberData(nameof(Looks))]
    public void The_lists_show_what_can_be_rated(bool dark, int width, int height) => OnSta(() =>
    {
        AppTheme.Dark = dark;
        var look = $"{(dark ? "dark" : "light")}-{width}";

        var problems = Listing(Judged(), MainList.Problems, $"lists-problems-{look}", width, height);
        Assert.Contains(Tree(problems).OfType<RatingGuideCard>(), Shows);
        Assert.Contains(Tree(problems).OfType<ListenTrackView>(), Shows);

        var finished = Listing(Judged(), MainList.Finished, $"lists-finished-{look}", width, height);
        foreach (var row in ((MainViewModel)finished.DataContext).FinishedDiscs[0].Tracks.Where(t => t.TrackNumber is 3 or 6)) row.ToggleOpen();
        Paint($"lists-finished-open-{look}", finished, width, height);
        Assert.Contains("Verified", Words(RowOf(finished, 1)));
        Assert.Contains("Verified", Words(RowOf(finished, 9)));
        Assert.True(Tree(RowOf(finished, 3)).OfType<SectionPlayer>().Count(Shows) == 2);
        Assert.DoesNotContain(Tree(RowOf(finished, 1)).OfType<SectionPlayer>(), Shows);

        // The rows further down, and a verified one and a list of spots opened.
        var tracks = ((MainViewModel)finished.DataContext).FinishedDiscs[0].Tracks;
        tracks[0].ToggleOpen();
        tracks[5].ToggleSpots();
        Paint($"lists-finished-tall-{look}", finished, width, 3400);
        var plain = Assert.Single(Tree(RowOf(finished, 1)).OfType<SectionPlayer>().Where(Shows));
        Assert.DoesNotContain(Tree(plain).OfType<RateButton>(), Shows);
        Assert.Contains(Tree(plain).OfType<PlayheadMark>(), Shows);
        Assert.Contains("Not fine", Words(RowOf(finished, 6)));

        Listing(Judged() with { LastDisc = null }, null, $"lists-listen-{look}", width, height);
        Listing(Judged(), null, $"lists-last-{look}", width, height);
    });

    // @spec UI-589, UI-590, UI-591
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_section_offers_its_attempts_to_hear_and_use(bool dark) => OnSta(() =>
    {
        AppTheme.Dark = dark;
        var view = Judged();
        var entry = view.Finished[0];
        var items = entry.Items.ToArray();
        items[5] = items[5] with
        {
            Attempts = new[]
            {
                new AttemptView(1, 30, new[] { new AttemptPlace(new RecoveredRegion(11_780, 20), @"C:\work\r.wav", @"C:\work\a1.wav") }),
                new AttemptView(2, 41, new[] { new AttemptPlace(new RecoveredRegion(11_780, 20), @"C:\work\r.wav", @"C:\work\a2.wav") }),
            },
            ChosenAttempt = 2,
        };
        entry = entry with { Items = items };
        view = view with { LastDisc = view.LastDisc! with { Entry = entry }, Finished = view.Finished.Skip(1).Prepend(entry).ToArray() };

        var panel = Listing(view, MainList.Finished, $"lists-attempts-{(dark ? "dark" : "light")}", 1280, 2400);
        var tracks = ((MainViewModel)panel.DataContext).FinishedDiscs[0].Tracks;
        if (!Tree(RowOf(panel, 6)).OfType<SectionPlayer>().Any(Shows)) tracks[5].ToggleOpen();
        Paint($"lists-attempts-{(dark ? "dark" : "light")}", panel, 1280, 2400);

        var words = Words(RowOf(panel, 6));
        Assert.Contains("Attempts", words);
        Assert.Contains("Attempt 1 · solved parts", words);
        Assert.Contains("Attempt 2 · solved and filled", words);
        Assert.Contains("Chosen by ear", words);
        Assert.Contains("Go back to as read", words);
        Assert.Single(Tree(RowOf(panel, 6)).OfType<Button>().Where(b => Equals(b.Content, "Use this") && Shows(b)));
    });

    // @spec UI-593, UI-594, UI-622
    [Theory]
    [InlineData("working")]
    [InlineData("spread")]
    [InlineData("close")]
    [InlineData("repaired")]
    public void A_repair_try_shows_what_it_is_doing_and_what_came_of_it(string state) => OnSta(() =>
    {
        AppTheme.Dark = false;
        var view = Judged();
        var again = state switch
        {
            "working" => new RepairAgainView(true, false, 0.4) { OnCard = true, Step = RetryStep.Checking, Rips = 222 },
            "spread" => new RepairAgainView(true, true, null, new RetryResult(RetryOutcome.TooDamaged) { Columns = 11760, OnCard = true }),
            "close" => new RepairAgainView(true, true, null,
                new RetryResult(RetryOutcome.TooDamaged) { Mended = 11747, Columns = 11760, OnCard = true, AttemptTracks = new[] { 2, 3 } }),
            _ => new RepairAgainView(false, false, null, new RetryResult(RetryOutcome.Repaired, 222) { OnCard = true }),
        };
        var entry = view.Finished[0] with { RepairAgain = again };
        view = view with { LastDisc = view.LastDisc! with { Entry = entry }, Finished = view.Finished.Skip(1).Prepend(entry).ToArray() };

        var panel = Listing(view, MainList.Finished, $"lists-repair-{state}", 1280, 2400);

        var line = RepairAgainWords(state);
        // @spec UI-622
        Assert.Contains(Tree(panel).OfType<TextBlock>(), b => b.Text == line && Shows(b) && b.ToolTip is string { Length: > 0 });
    });

    private static string RepairAgainWords(string state) => state switch
    {
        "working" => "Checking repair data… 40%",
        "spread" => "Couldn't repair: too damaged.",
        "close" => "Couldn't repair. Attempts on tracks 2, 3.",
        _ => "Repaired.",
    };

    // @spec UI-510
    [Fact]
    public void Pressing_a_row_opens_and_folds_it() => OnSta(() =>
    {
        var panel = Listing(Judged(), MainList.Finished, "lists-press", 1280, 2400);
        var row = RowOf(panel, 1);
        var head = (Button)row.FindName("Head");
        Assert.True(head.ActualWidth >= row.ActualWidth);
        Assert.Contains("\uE76C", Words(row));

        Press(head);
        Paint("lists-press", panel, 1280, 2400);
        Assert.Contains("\uE70D", Words(row));
        Assert.Single(Tree(row).OfType<SectionPlayer>().Where(Shows));

        Press(head);
        Paint("lists-press", panel, 1280, 2400);
        Assert.DoesNotContain(Tree(row).OfType<SectionPlayer>(), Shows);
    });

    // @spec UI-518
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_track_rows_words_leave_its_title_room(bool inDrive) => OnSta(() =>
    {
        var panel = Listing(Judged(inDrive), null, $"lists-titles-{inDrive}", 1280, 1300);
        var area = Part<DiscArea>(panel, "Disc");
        foreach (var song in Songs)
        {
            var titles = Tree(area).OfType<TextBlock>().Where(t => Shows(t) && t.Text == song).ToList();
            Assert.NotEmpty(titles);
            Assert.All(titles, t => Assert.True(t.ActualWidth > 60 && t.ActualHeight < 50, $"{song}: {t.ActualWidth} by {t.ActualHeight}"));
        }
    });

    // @spec UI-220, UI-275, UI-515, UI-516
    [Fact]
    public void Reading_again_is_offered_with_the_disc_in_and_explained_with_it_out() => OnSta(() =>
    {
        var away = Listing(Judged(), MainList.Finished, "lists-out", 1280, 3400);
        var card = Tree(away).OfType<FinishedTrackRow>().First();
        // Reading again is one of a row's details.
        ((FinishedTrackViewModel)RowOf(away, 6).DataContext).ToggleOpen();
        ((FinishedTrackViewModel)RowOf(away, 6).DataContext).ToggleSpots();
        Paint("lists-out-details", away, 1280, 3400);
        Assert.False(In(RowOf(away, 6), "Read this track again").IsEnabled);
        Assert.Contains("Put the disc back in to read it again", Words(RowOf(away, 6)));
        Assert.Contains("Put it back in to rip it again", Words(away));
        // @spec UI-537
        Assert.DoesNotContain(Tree(RowOf(away, 6)).OfType<Button>(), b => Equals(b.Content, "Sounds fine") && Shows(b));
        Assert.NotNull(card.Main);

        var root = Root(Judged(inDrive: true));
        root.Main.OpenList(MainList.Finished);
        var here = new MainPanel { DataContext = root.Main, Root = root };
        Paint("lists-in", here, 1280, 3400);
        ((FinishedTrackViewModel)RowOf(here, 6).DataContext).ToggleOpen();
        ((FinishedTrackViewModel)RowOf(here, 6).DataContext).ToggleSpots();
        Paint("lists-in-details", here, 1280, 3400);
        Assert.True(In(RowOf(here, 6), "Read this track again").IsEnabled);
        Assert.Contains(
            Tree(here).OfType<Button>(),
            b => Equals(b.Content, "Rip again") && b.IsEnabled && Shows(b) && b.DataContext is FinishedDiscViewModel { Disc: var disc } && disc == Rated);
    });

    // @spec UI-315, UI-471, UI-472, UI-473, UI-474, UI-475
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_disc_map_stands_beside_what_it_says(bool dark) => OnSta(() =>
    {
        AppTheme.Dark = dark;
        var look = dark ? "dark" : "light";
        foreach (var (width, height) in new[] { (1500, 1040), (1240, 820), (760, 600) })
        {
            var root = Root(Judged());
            DiscMapViewModel? map = null;
            root.DiscMapRequested += m => map = m;
            root.Main.OpenDiscMap(Rated);
            var window = Unwindowed(new DiscMapWindow(map!, () => { }));
            var name = $"lists-map-{look}-{width}";
            Paint(name, window, width, height);
            Assert.Contains("Half Past Harvest", Words(window));
            Assert.Contains("Click a spot on the disc to hear it.", Words(window));
            Assert.Contains("100%", Words(window));

            var spiral = DiscSpiral.Of(map!.Map!);
            var at = map.View.ToScreen(DiscMapGeometry.PointAt(spiral, (5 * 18_000 + 11_800) / 216_000d));
            map.Hover(at);
            map.Click(at);
            Paint(name, window, width, height);
            Assert.Contains(Words(window), w => w.StartsWith("Track 6 · ", StringComparison.Ordinal));
            Assert.Contains(Tree(window).OfType<SectionPlayer>(), Shows);

            Press(In(window, "+"));
            Assert.Equal("125%", map.ZoomText);
            Press(In(window, "Whole disc"));
            Assert.Equal("100%", map.ZoomText);
        }
    });
}
