using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The disc map: the whole disc drawn as a spiral.</summary>
public class DiscMapTests
{
    private const int Total = 300_000;

    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, Total);

    private static DiscMap Map(params (int Start, DiscMapStatus Status)[] runs) => new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 100_000) },
        runs.Select(r => new DiscMapRun(r.Start, r.Status)).ToArray(),
        Total);

    private static DiscMap Clean => Map((0, DiscMapStatus.Agreed));

    private static double Radius(MapPoint p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);

    private static double Distance(MapPoint a, MapPoint b) => Radius(new MapPoint(a.X - b.X, a.Y - b.Y));

    private static DiscMapView Square => new(600, 600);

    // @spec UI-166
    [Fact]
    public void The_spiral_runs_from_the_inner_radius_of_the_audio_outward()
    {
        Assert.Equal(0, DiscMapGeometry.PointAt(Spiral, 0).X, 9);
        Assert.Equal(-Spiral.Inner, Radius(DiscMapGeometry.PointAt(Spiral, 0)) * -1, 9);
        Assert.Equal(Spiral.Outer, Radius(DiscMapGeometry.PointAt(Spiral, 1)), 9);

        var turned = 0d;
        var before = DiscMapGeometry.PointAt(Spiral, 0);
        for (var i = 1; i <= 20_000; i++)
        {
            var point = DiscMapGeometry.PointAt(Spiral, i / 20_000d);
            Assert.True(Radius(point) > Radius(before));
            turned += Math.Atan2(before.X * point.Y - before.Y * point.X, before.X * point.X + before.Y * point.Y);
            before = point;
        }

        Assert.Equal(Spiral.TurnCount, turned / (2 * Math.PI), 6);
    }

    // @spec UI-166
    [Fact]
    public void Place_along_the_spiral_is_in_proportion_by_length_of_line()
    {
        const int Steps = 300_000;
        var length = 0d;
        var quarter = 0d;
        var before = DiscMapGeometry.PointAt(Spiral, 0);
        for (var i = 1; i <= Steps; i++)
        {
            var point = DiscMapGeometry.PointAt(Spiral, i / (double)Steps);
            length += Distance(before, point);
            before = point;
            if (i == Steps / 4)
            {
                quarter = length;
            }
        }

        Assert.InRange(quarter / length, 0.2499, 0.2501);
        Assert.InRange(DiscMapGeometry.LineLength(Spiral) / length, 0.999, 1.001);
    }

    // @spec UI-169
    [Theory]
    [InlineData(0.0001)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.999)]
    public void A_point_of_the_spiral_gives_back_its_place(double share)
    {
        Assert.Equal(share, DiscMapGeometry.ShareAt(Spiral, DiscMapGeometry.PointAt(Spiral, share))!.Value, 5);
    }

    // @spec UI-169
    [Fact]
    public void Off_the_spiral_there_is_no_place()
    {
        Assert.Null(DiscMapGeometry.ShareAt(Spiral, new MapPoint(0, 0)));
        Assert.Null(DiscMapGeometry.ShareAt(Spiral, new MapPoint(1.1, 0)));
    }

    // @spec UI-166
    [Fact]
    public void Runs_become_strokes_that_cover_the_line_without_overlapping()
    {
        var strokes = DiscMapGeometry.Strokes(Map((0, DiscMapStatus.Agreed), (150_000, DiscMapStatus.NotRead)), 100_000);

        Assert.Equal(
            new[] { new DiscMapStroke(0, 0.5, DiscMapStatus.Agreed), new DiscMapStroke(0.5, 1, DiscMapStatus.NotRead) },
            strokes);
    }

    // @spec UI-167
    [Theory]
    [InlineData(DiscMapStatus.HardToReadPending)]
    [InlineData(DiscMapStatus.MatchedOnReread)]
    [InlineData(DiscMapStatus.ThreeReads)]
    [InlineData(DiscMapStatus.Voted)]
    [InlineData(DiscMapStatus.NotChecked)]
    [InlineData(DiscMapStatus.Silence)]
    public void A_spot_is_at_least_three_pixels_long(DiscMapStatus kind)
    {
        var strokes = DiscMapGeometry.Strokes(
            Map((0, DiscMapStatus.Agreed), (90_000, kind), (90_001, DiscMapStatus.Agreed)), 1000);

        var spot = strokes.Single(s => s.Status == kind);
        Assert.Equal(3, (spot.To - spot.From) * 1000, 6);
        Assert.InRange(0.3, spot.From, spot.To);
    }

    // @spec UI-167
    [Fact]
    public void A_spot_at_the_very_end_keeps_its_length()
    {
        var strokes = DiscMapGeometry.Strokes(Map((0, DiscMapStatus.Agreed), (Total - 1, DiscMapStatus.Voted)), 1000);

        Assert.Equal(3, (strokes[^1].To - strokes[^1].From) * 1000, 6);
        Assert.Equal(1, strokes[^1].To, 9);
    }

    // @spec UI-167
    [Theory]
    [InlineData(DiscMapStatus.NotRead, DiscMapStatus.Agreed)]
    [InlineData(DiscMapStatus.Agreed, DiscMapStatus.ReadOnce)]
    [InlineData(DiscMapStatus.ReadOnce, DiscMapStatus.HardToReadPending)]
    [InlineData(DiscMapStatus.Agreed, DiscMapStatus.ReadNotVerified)]
    [InlineData(DiscMapStatus.ReadNotVerified, DiscMapStatus.HardToReadPending)]
    [InlineData(DiscMapStatus.HardToReadPending, DiscMapStatus.MatchedOnReread)]
    [InlineData(DiscMapStatus.MatchedOnReread, DiscMapStatus.ThreeReads)]
    [InlineData(DiscMapStatus.ThreeReads, DiscMapStatus.Voted)]
    [InlineData(DiscMapStatus.Voted, DiscMapStatus.NotChecked)]
    [InlineData(DiscMapStatus.NotChecked, DiscMapStatus.Silence)]
    public void Where_a_pixel_covers_several_statuses_the_later_in_order_wins(DiscMapStatus under, DiscMapStatus over)
    {
        // Ten sectors to a pixel: the fiftieth pixel holds both.
        foreach (var (first, second) in new[] { (under, over), (over, under) })
        {
            var strokes = DiscMapGeometry.Strokes(
                Map((0, first), (Total / 2 + 5, second)), Total / 10);

            var at = strokes.Single(s => s.From <= 0.500001 && 0.500001 < s.To);
            Assert.Equal(over, at.Status);
        }
    }

    // @spec UI-170
    [Fact]
    public void The_wheel_zooms_about_the_pointer_from_the_whole_disc_to_40_times()
    {
        var pointer = new MapPoint(450, 200);
        var under = Square.ToDisc(pointer);

        var zoomed = Square.ZoomedAbout(pointer, 3);

        Assert.True(zoomed.Zoom > 1);
        Assert.Equal(pointer.X, zoomed.ToScreen(under).X, 6);
        Assert.Equal(pointer.Y, zoomed.ToScreen(under).Y, 6);
        Assert.Equal(40, Square.ZoomedAbout(pointer, 100).Zoom, 9);
        Assert.Equal(Square, zoomed.ZoomedAbout(pointer, -100));
    }

    // @spec UI-170
    [Fact]
    public void The_whole_disc_fits_and_dragging_moves_it()
    {
        var edge = Square.ToScreen(new MapPoint(1, 0));
        Assert.InRange(edge.X, 500, 600);
        Assert.Equal(new MapPoint(300, 300), Square.ToScreen(new MapPoint(0, 0)));

        var zoomed = Square.ZoomedAbout(new MapPoint(300, 300), 5);
        var moved = zoomed.Dragged(30, -20);

        Assert.Equal(330, moved.ToScreen(new MapPoint(0, 0)).X, 6);
        Assert.Equal(280, moved.ToScreen(new MapPoint(0, 0)).Y, 6);
        Assert.Equal(Square, moved.Whole());
    }

    // @spec UI-170
    [Fact]
    public void The_disc_cannot_be_dragged_out_of_sight()
    {
        var zoomed = Square.ZoomedAbout(new MapPoint(300, 300), 5).Dragged(1e9, 1e9);

        var centre = zoomed.ToDisc(new MapPoint(300, 300));
        Assert.True(Radius(centre) <= 1.000001);
    }

    // @spec UI-166, UI-170
    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void A_stretch_is_drawn_only_where_it_is_on_screen(int notches)
    {
        var view = Square.ZoomedAbout(new MapPoint(300, 80), notches);

        var lines = DiscMapGeometry.Path(Spiral, view, 0, 1);

        var points = lines.SelectMany(l => l).ToList();
        Assert.NotEmpty(points);
        Assert.InRange(points.Count, 1000, 100_000);
        Assert.All(points, p =>
        {
            Assert.InRange(p.X, -50, 650);
            Assert.InRange(p.Y, -50, 650);
        });
    }

    // @spec UI-166
    [Fact]
    public void A_short_stretch_is_one_line_from_its_start_to_its_end()
    {
        var line = DiscMapGeometry.Path(Spiral, Square, 0.5, 0.50001).Single();

        Assert.Equal(Square.ToScreen(DiscMapGeometry.PointAt(Spiral, 0.5)).X, line[0].X, 6);
        Assert.Equal(Square.ToScreen(DiscMapGeometry.PointAt(Spiral, 0.50001)).Y, line[^1].Y, 6);
    }

    // @spec UI-168
    [Fact]
    public void Each_track_start_has_a_line_across_the_spiral_and_its_number_beside_it()
    {
        var marks = DiscMapGeometry.TrackMarks(Clean, Square);

        Assert.Equal(new[] { 1, 2 }, marks.Select(m => m.Number));
        var start = Square.ToScreen(DiscMapGeometry.PointAt(Spiral, 1 / 3d));
        var mark = marks[1];
        // The start is half way along the line across.
        Assert.Equal(start.X, (mark.From.X + mark.To.X) / 2, 6);
        Assert.Equal(start.Y, (mark.From.Y + mark.To.Y) / 2, 6);
        Assert.InRange(Distance(mark.From, mark.To), 6, 30);
        Assert.InRange(Distance(mark.Label, start), 4, 30);
    }

    private static readonly DiscMap Damaged = new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 100_000) },
        new[]
        {
            new DiscMapRun(0, DiscMapStatus.Agreed),
            new DiscMapRun(100_000 + 75 * 151, DiscMapStatus.Voted),
            new DiscMapRun(100_000 + 75 * 152, DiscMapStatus.ReadOnce),
            new DiscMapRun(200_000, DiscMapStatus.NotRead),
        },
        Total);

    private static SessionView Reading(DiscMap? map) => Views.MainView() with
    {
        DiscBeingRead = true,
        Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with { Map = map },
    };

    private static FinishedEntry Done(DiscIdentity disc, DiscMap? map) => new(
        disc, "Old album", new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), Array.Empty<ItemView>(), Map: map);

    private static (WindowHarness, DiscMapViewModel) Opened(DiscMap map)
    {
        var h = new WindowHarness();
        h.Show(Reading(map));
        DiscMapViewModel? asked = null;
        h.Window.DiscMapRequested += m => asked = m;
        h.Window.Main.OpenDiscMap(Views.Disc);
        return (h, asked!);
    }

    private static MapPoint Over(DiscMapViewModel model, int sector)
    {
        model.Resize(600, 600);
        return model.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (sector + 0.5) / Total));
    }

    // @spec UI-169
    [Theory]
    [InlineData(75 * 2, "Track 1 · 0:02.0 · sector 150 · both reads agreed")]
    [InlineData(111_362, "Track 2 · 2:31.4 · sector 111362 · pieced together by vote")]
    [InlineData(150_000, "Track 2 · 11:06.6 · sector 150000 · read once, not yet checked")]
    [InlineData(250_000, "Track 2 · 33:20.0 · sector 250000 · not read yet")]
    public void The_sector_under_the_pointer_is_described(int sector, string expected)
    {
        var (_, model) = Opened(Damaged);

        model.Hover(Over(model, sector));

        Assert.Equal(expected, model.HoverText);
    }

    // @spec UI-471, UI-472, UI-474, UI-475
    [Fact]
    public void The_side_of_the_map_says_which_disc_what_is_pointed_at_and_the_zoom()
    {
        var (_, model) = Opened(Damaged);
        Assert.Equal(("Album", null, null), (model.Album, model.Artist, model.HoverPlace));
        Assert.StartsWith($"{Damaged.Tracks.Count} tracks · ", model.TracksText);
        Assert.Matches("ends \\d+ mm from the center", model.EndText);
        Assert.Null(model.Tag);

        model.Hover(Over(model, 111_362));
        Assert.Equal("Track 2 · 2:31.4 · sector 111362", model.HoverPlace);
        Assert.Equal("pieced together by vote", model.HoverStatus!.Name);

        Assert.Equal("100%", model.ZoomText);
        model.ZoomIn();
        Assert.Equal("125%", model.ZoomText);
        model.ZoomOut();
        Assert.Equal("100%", model.ZoomText);
    }

    // @spec UI-169, UI-172, UI-175, UI-176
    [Theory]
    [InlineData(DiscMapStatus.HardToReadPending, "hard to read, check pending")]
    [InlineData(DiscMapStatus.ReadNotVerified, "read, not verified")]
    public void A_status_awaiting_or_without_a_check_is_named_in_the_legend_and_under_the_pointer(DiscMapStatus status, string name)
    {
        var (_, model) = Opened(Map((0, status), (100_000, DiscMapStatus.NotRead)));

        model.Hover(Over(model, 75 * 2));

        Assert.Equal("Track 1 · 0:02.0 · sector 150 · " + name, model.HoverText);
        Assert.Contains(new DiscMapLegendEntry(status, name), model.Legend);
    }

    // @spec UI-169
    [Fact]
    public void Off_the_spiral_nothing_is_described()
    {
        var (_, model) = Opened(Damaged);
        model.Hover(Over(model, 100));

        model.Hover(new MapPoint(300, 300));

        Assert.Null(model.HoverText);
    }

    // @spec UI-172
    [Fact]
    public void The_legend_names_each_colour_used()
    {
        var (_, model) = Opened(Damaged);

        Assert.Equal(
            new[] { "not read", "read once", "both reads agreed", "pieced together by vote" },
            model.Legend.Select(e => e.Name));
    }

    // @spec UI-165
    [Fact]
    public void Opening_a_disc_already_open_gives_the_same_map_to_bring_forward()
    {
        var h = new WindowHarness();
        var other = new DiscIdentity("older");
        h.Show(Reading(Clean) with { Finished = new[] { Done(other, Clean) } });
        var asked = new List<DiscMapViewModel>();
        h.Window.DiscMapRequested += asked.Add;

        h.Window.Main.OpenDiscMap(Views.Disc);
        h.Window.Main.OpenDiscMap(Views.Disc);
        h.Window.Main.OpenDiscMap(other);

        Assert.Same(asked[0], asked[1]);
        Assert.NotSame(asked[0], asked[2]);
        Assert.Equal(("Album", "Old album"), (asked[0].Title, asked[2].Title));

        h.Window.CloseDiscMap(asked[0]);
        h.Window.Main.OpenDiscMap(Views.Disc);
        Assert.NotSame(asked[0], asked[3]);
    }

    // @spec UI-165
    [Fact]
    public void A_ring_offers_the_map_only_where_there_is_one()
    {
        var h = new WindowHarness();
        h.Show(Reading(null) with { Finished = new[] { Done(new DiscIdentity("older"), null) } });
        var asked = new List<DiscMapViewModel>();
        h.Window.DiscMapRequested += asked.Add;

        h.Window.Main.OpenDiscMap(Views.Disc);

        Assert.Empty(asked);
        Assert.Null(h.Window.Main.DiscMapDisc);
        Assert.False(h.Window.Main.FinishedDiscs.Single().HasDiscMap);

        h.Show(Reading(Clean) with { Finished = new[] { Done(new DiscIdentity("older"), Clean) } });

        Assert.Equal(Views.Disc, h.Window.Main.DiscMapDisc);
        Assert.True(h.Window.Main.FinishedDiscs.Single().HasDiscMap);
    }

    // @spec UI-171
    [Fact]
    public void An_open_map_follows_the_disc_and_says_while_it_is_processed()
    {
        var (h, model) = Opened(Clean);
        Assert.True(model.BeingProcessed);
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Show(Reading(Damaged));

        Assert.Equal(Damaged.Runs, model.Map!.Runs);
        Assert.Contains(nameof(model.Map), changed);
        changed.Clear();
        h.Show(Reading(Damaged with { Runs = Damaged.Runs.ToArray() }));
        Assert.DoesNotContain(nameof(model.Map), changed);

        h.Show(Views.MainView() with { Finished = new[] { Done(Views.Disc, Clean) } });

        Assert.Equal(Clean.Runs, model.Map!.Runs);
        Assert.False(model.BeingProcessed);
    }

    // @spec UI-171
    [Fact]
    public void A_map_of_a_disc_no_longer_listed_stays_as_it_was()
    {
        var (h, model) = Opened(Damaged);

        h.Show(Views.MainView());

        Assert.Equal(Damaged.Runs, model.Map!.Runs);
        Assert.Equal("Album", model.Title);
        Assert.False(model.BeingProcessed);
    }
}
