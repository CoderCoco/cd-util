using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>A made-up disc with every rating, painted: its ring, its map, its section bars and the Problems list.</summary>
public partial class ViewRenderTests
{
    private const int OneTrack = 18_000;

    /// <summary>Track 1 is not rated, tracks 2 to 6 are rated 1 to 5, and track 7 is split in two.</summary>
    private static SessionView EveryRating()
    {
        var files = new[] { new LibraryFile(LibraryTree.Flac, "track.flac") };
        var names = new[] { "Harbour Lights", "Paper Moon", "Slow Ferry", "Tin Roof", "Night Market", "Long Way Round", "Low Water" };
        var items = names.Select((name, i) =>
        {
            var heard = i switch
            {
                0 => Array.Empty<HeardSection>(),
                6 => new[] { HeardSection.Rated(3_000, 450, 1), HeardSection.Rated(3_450, 450, 4) },
                _ => new[] { HeardSection.Rated(3_000, 900, i), HeardSection.Rated(10_000, 900, i) },
            };
            var starts = new[] { 3_000, 10_000 };
            return new ItemView(
                PartKind.AudioTracks, i + 1, name, ItemDisplayState.Flagged, null,
                starts.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 900, false)).ToArray(),
                Audio: new TrackAudio(OneTrack, files, @"I:\"),
                Spots: starts.Select(s => new TrackSpot(RingMarkKind.Voted, s, 900)
                {
                    Rating = SectionRatings.RatingOf(new TrackStretch(s, 900), heard, false),
                }).ToArray(),
                Verdict: new TrackVerdict(TrackVerdictKind.Differs, 4))
            {
                Heard = heard,
                Splits = i == 6 ? new[] { new SectionSplit(3_000, 900, new[] { 3_450 }) } : null,
            };
        }).ToArray();

        var parts = items.Select(item => new[] { 3_000, 10_000 }
            .SelectMany(s => SectionRatings.Cut(new TrackStretch(s, 900), item.Heard, false)).ToArray()).ToArray();
        var segments = parts.Select(track => new RingSegment(
            100, 1,
            track.Where(p => p.Rating != 1)
                .Select(p => new RingMark(
                    (double)p.Stretch.StartSector / OneTrack, (double)p.Stretch.LengthSectors / OneTrack,
                    p.Rating is { } rating ? RingMarkKind.Rated2 + (rating - 2) : RingMarkKind.Voted))
                .ToArray(),
            false)).ToArray();
        var runs = new List<DiscMapRun> { new(0, DiscMapStatus.Agreed) };
        for (var i = 0; i < parts.Length; i++)
        {
            foreach (var (stretch, rating) in parts[i])
            {
                var status = rating switch
                {
                    null => DiscMapStatus.Voted,
                    1 => DiscMapStatus.SoundsFine,
                    _ => DiscMapStatus.Rated2 + (rating.Value - 2),
                };
                runs.Add(new DiscMapRun(i * OneTrack + stretch.StartSector, status));
                runs.Add(new DiscMapRun(i * OneTrack + stretch.EndSector, DiscMapStatus.Agreed));
            }
        }

        // Where one part ends at the next one's start, the later run is the one that says it.
        var map = runs.GroupBy(r => r.StartSector).Select(g => g.MaxBy(r => r.Status != DiscMapStatus.Agreed)!).ToArray();
        var entry = new FinishedEntry(
            new DiscIdentity("rated-disc"), "The Low Lanterns – Salt & Timber", Now, items, new DiscRing(segments, 100, 7, 7),
            new FinishedFigures(new TimeSpan(0, 28, 0), TimeSpan.FromSeconds(600), 40, 1, 8.1),
            Map: new DiscMap(
                items.Select((_, i) => new DiscMapTrack(i + 1, i * OneTrack)).ToArray(), map, items.Length * OneTrack));
        return MidRead() with
        {
            Now = null, Finished = new[] { entry }, Problems = Array.Empty<ProblemView>(), SaveDriveMessage = null,
            Activities = null, Status = MidRead().Status with { Text = "Ready for a disc" },
        };
    }

    /// <summary>Writes what was painted at twice its size, where renders are asked for.</summary>
    private static void Save(string name, Visual view, int width, int height)
    {
        if (Environment.GetEnvironmentVariable("CDUTIL_RENDER_DIR") is not { Length: > 0 } folder)
        {
            return;
        }

        var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    // The disc map is drawn off the thread, and comes in on a later pass.
    private static void Settle(FrameworkElement view, int width, int height)
    {
        Paint("rated-settle", view, width, height);
        Thread.Sleep(300);
        Paint("rated-settle", view, width, height);
    }

    // @spec UI-153, UI-530, UI-531
    [Fact]
    public void A_disc_with_every_rating_shows_their_colours_on_the_ring_and_the_map() => OnSta(() =>
    {
        AppTheme.Dark = true;
        var root = Model(EveryRating());
        root.Main.OpenList(MainList.Finished);
        DiscMapViewModel? map = null;
        root.DiscMapRequested += m => map = m;
        root.Main.OpenDiscMap(new DiscIdentity("rated-disc"));
        var disc = root.Main.FinishedDiscs[0];

        var list = new MainPanel { DataContext = root.Main, Width = 760, Height = 900 };
        var window = Unwindowed(new DiscMapWindow(map!, () => { }));
        window.Width = 1300;
        window.Height = 900;
        var both = new StackPanel { Orientation = Orientation.Horizontal, Background = AppTheme.Brush("SurfaceBrush") };
        both.Children.Add(list);
        both.Children.Add(window);
        Settle(both, 2060, 900);
        Save("ring-and-map", both, 2060, 900);

        var names = new[] { "Barely there", "Noticeable", "Bad", "Ruined" };
        Assert.All(names, n => Assert.Contains(disc.Legend, e => RingGeometry.Name(e.Kind) == n));
        Assert.All(names, n => Assert.Contains(map!.Legend, e => e.Name == n));
    });

    // @spec UI-461, UI-532
    [Fact]
    public void Section_bars_take_the_rating_colours() => OnSta(() =>
    {
        AppTheme.Dark = true;
        var root = Model(EveryRating());
        root.Main.OpenList(MainList.Finished);
        var disc = root.Main.FinishedDiscs[0];
        foreach (var track in disc.Tracks.Where(t => !t.IsOpen))
        {
            track.ToggleOpen();
        }

        disc.Tracks[6].Players[0].OpenSplit();
        var panel = new MainPanel { DataContext = root.Main };
        Settle(panel, 760, 3600);
        Save("section-bars", panel, 760, 3600);

        Assert.Equal(new int?[] { 1, 4 }, disc.Tracks[6].Players[0].Marks.Select(m => m.Rating));
    });

    // @spec UI-469, UI-538, UI-539
    [Theory]
    [InlineData("normal", 760, 860)]
    [InlineData("wide", 2560, 1100)]
    public void The_help_card_stays_put_while_the_problems_scroll(string name, int width, int height) => OnSta(() =>
    {
        AppTheme.Dark = true;
        var root = Model(EveryRating());
        root.Main.OpenList(MainList.Problems);
        foreach (var track in root.Main.DamagedDiscs.SelectMany(d => d.Tracks)) track.Fold.Toggle();
        var panel = new MainPanel { DataContext = root.Main };
        Settle(panel, width, height);
        var guide = Tree(panel).OfType<RatingGuideCard>().Single(Shows);
        var list = (ItemsControl)panel.FindName("ProblemList");
        DependencyObject above = list;
        while (above is not ScrollViewer)
        {
            above = VisualTreeHelper.GetParent(above);
        }

        var scroller = (ScrollViewer)above;
        var at = guide.TranslatePoint(new Point(), panel);
        var listed = list.TranslatePoint(new Point(), panel);

        scroller.ScrollToVerticalOffset(500);
        Settle(panel, width, height);
        Save($"problems-{name}-scrolled", panel, width, height);

        Assert.True(scroller.VerticalOffset > 0);
        Assert.Equal(at, guide.TranslatePoint(new Point(), panel));
        Assert.Contains(Tree(guide).OfType<TextBlock>(), t => Shows(t) && t.Text == "Barely there");
        var wide = name == "wide";
        Assert.Equal(wide, root.Main.RatingGuide.IsOpen);
        if (wide)
        {
            Assert.True(at.X > listed.X + list.ActualWidth);
        }
        else
        {
            Assert.True(at.Y + guide.ActualHeight <= scroller.TranslatePoint(new Point(), panel).Y + 1);
        }
    });

    // @spec UI-284, UI-540
    [Fact]
    public void Album_cards_show_how_each_disc_stands() => OnSta(() =>
    {
        AppTheme.Dark = true;
        var files = new[] { new LibraryFile(LibraryTree.Flac, "track.flac") };
        ItemView Differs(int number, params int[] ratings) => new(
            PartKind.AudioTracks, number, "Song", ItemDisplayState.Flagged, null,
            new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 75, false) },
            Audio: new TrackAudio(OneTrack, files, @"I:\"), Verdict: new TrackVerdict(TrackVerdictKind.Differs, 4))
        {
            Heard = ratings.Select(r => HeardSection.Rated(750, 75, r)).ToArray(),
            SoundsFine = ratings is [1],
        };
        var albums = new (string Name, ItemView Track, string Status)[]
        {
            ("Checked By Ear", Differs(1, 1), "Verified"), ("Faint Ticks", Differs(1, 2), "Barely there"),
            ("Not Heard Yet", Differs(1), "Scratched"), ("A Few Clicks", Differs(1, 3), "Flawed"),
            ("Stutters", Differs(1, 4), "Damaged"), ("Garbled", Differs(1, 5), "Ruined"),
        };
        var finished = albums.Select((a, i) => new FinishedEntry(
            new DiscIdentity("album" + i), "The Low Lanterns – " + a.Name, Now.AddMinutes(-i), new[] { a.Track })).ToArray();
        var root = Model(MidRead() with
        {
            Now = null, Finished = finished, Problems = Array.Empty<ProblemView>(), SaveDriveMessage = null,
            Activities = null, Status = MidRead().Status with { Text = "Ready for a disc" },
        });
        root.Main.OpenList(MainList.Finished);
        root.Main.FinishedDiscs[0].ToggleOpen();
        var panel = new MainPanel { DataContext = root.Main };
        Settle(panel, 760, 1150);
        Save("album-badges", panel, 760, 1150);

        Assert.Equal(albums.Select(a => a.Status), root.Main.FinishedDiscs.Select(d => d.Tag?.Text));
        var words = Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
        Assert.All(albums, a => Assert.Contains(a.Status, words));
    });
}
