using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The dashboard shown beside the track list in a wide window.</summary>
public class DashboardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

    private static DiscFigures Figures() => new(
        TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, null);

    private static SessionView View(DiscFigures? figures, SpeedHistory? speeds = null, ReadSpeed? speed = null, RunTotals? run = null) =>
        Views.MainView() with
        {
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with
            {
                Figures = figures,
                Speeds = speeds,
                Speed = speed,
            },
            Run = run,
        };

    private static DashboardViewModel Show(DiscFigures? figures, SpeedHistory? speeds = null, ReadSpeed? speed = null, RunTotals? run = null)
    {
        var h = new WindowHarness();
        h.Show(View(figures, speeds, speed, run));
        return h.Window.Main.Dashboard;
    }

    private static SpeedSample Sample(double secondsAgo, double speed, bool rereading = false) =>
        new(Now.AddSeconds(-secondsAgo), speed, rereading);

    private static SpeedChart Chart(double? maximum, params SpeedSample[] samples) =>
        Show(Figures(), new SpeedHistory(samples, maximum, Now)).Chart;

    // @spec UI-118
    [Theory]
    [InlineData(1100, true, true)]
    [InlineData(1600, true, true)]
    [InlineData(1099.5, true, false)]
    [InlineData(1600, false, false)]
    public void The_dashboard_shows_from_1100_pixels_when_there_are_figures(double width, bool figures, bool shown)
    {
        Assert.Equal(shown, DashboardLayout.Shows(width, figures));
        Assert.Equal(0.4, DashboardLayout.ListShare);
    }

    // @spec UI-118
    [Fact]
    public void There_are_figures_only_while_session_gives_them()
    {
        var h = new WindowHarness();
        h.Show(View(Figures()));
        Assert.True(h.Window.Main.Dashboard.HasFigures);

        h.Show(View(null));

        Assert.False(h.Window.Main.Dashboard.HasFigures);
    }

    // @spec UI-119
    [Theory]
    [InlineData(160)]
    public void The_disc_map_is_at_least_160_across(double least) => Assert.True(DashboardLayout.DiscMapSize >= least);

    // @spec UI-120
    [Fact]
    public void The_chart_puts_the_last_five_minutes_left_to_right_under_the_limit()
    {
        var chart = Chart(40, Sample(300, 0), Sample(150, 20), Sample(0, 40));

        var top = 40 * 1.15;
        Assert.Equal(new[] { new ChartPoint(0, 0), new ChartPoint(0.5, 20 / top), new ChartPoint(1, 40 / top) }, chart.Points);
        Assert.Equal(40 / top, chart.LimitY!.Value, 9);
        Assert.Equal("now 40x", chart.NowText);
    }

    // @spec UI-120
    [Fact]
    public void With_no_known_maximum_there_is_no_limit_line_and_the_fastest_speed_sets_the_height()
    {
        var chart = Chart(null, Sample(10, 10), Sample(0, 5));

        Assert.Null(chart.LimitY);
        Assert.Equal(1 / 1.15, chart.Points[0].Y, 9);
    }

    // @spec UI-120
    [Fact]
    public void Stretches_spent_re_reading_are_shaded_up_to_the_report_that_says_so()
    {
        var chart = Chart(40,
            Sample(300, 30), Sample(240, 4, true), Sample(180, 4, true), Sample(150, 30), Sample(60, 30), Sample(0, 3, true));

        Assert.Equal(new[] { new ChartSpan(0, 0.4), new ChartSpan(0.8, 1) }, chart.Shaded);
    }

    // @spec UI-120
    [Theory]
    [InlineData(7.5, "now 8x")]
    [InlineData(0.4, "now under 1x")]
    public void The_latest_speed_is_stated(double speed, string text) =>
        Assert.Equal(text, Chart(40, Sample(1, 30), Sample(0, speed)).NowText);

    // @spec UI-120
    [Fact]
    public void A_long_history_is_drawn_one_point_to_the_second()
    {
        var samples = Enumerable.Range(0, 3000).Select(i => Sample(299.9 - i * 0.1, 10)).ToArray();

        Assert.InRange(Chart(40, samples).Points.Count, 250, 301);
    }

    // @spec UI-120
    [Fact]
    public void With_no_speeds_the_chart_is_empty()
    {
        var chart = Chart(40);

        Assert.Empty(chart.Points);
        Assert.Empty(chart.Shaded);
        Assert.Null(chart.NowText);
    }

    // @spec UI-121
    [Fact]
    public void Time_on_the_disc_and_the_time_left_are_shown()
    {
        var tile = Show(Figures() with { TimeSpent = new TimeSpan(1, 2, 3), TimeLeft = TimeSpan.FromSeconds(241) }).TimeTile!;

        Assert.Equal(new DashboardTile("Time on disc", "1:02:03", "about 5 min left"), tile);
    }

    // @spec UI-121
    [Fact]
    public void With_no_estimate_only_the_time_spent_is_shown()
    {
        var tile = Show(Figures() with { TimeSpent = TimeSpan.FromSeconds(59.9) }).TimeTile!;

        Assert.Equal(("0:00:59", (string?)null), (tile.Value, tile.Detail));
    }

    // @spec UI-122
    [Fact]
    public void Trouble_spots_are_the_recovered_and_the_flagged_together() =>
        Assert.Equal(
            new DashboardTile("Trouble spots", "5", "3 recovered, 2 to check"),
            Show(Figures() with { Recovered = 3, Flagged = 2 }).TroubleTile);

    // @spec UI-123
    [Theory]
    [InlineData(0, "under a minute spent re-reading")]
    [InlineData(59, "under a minute spent re-reading")]
    [InlineData(89, "1 min spent re-reading")]
    [InlineData(150, "3 min spent re-reading")]
    public void Extra_reads_are_shown_with_the_time_they_took(int seconds, string detail) =>
        Assert.Equal(
            new DashboardTile("Extra reads", "17", detail),
            Show(Figures() with { ExtraReads = 17, ReReading = TimeSpan.FromSeconds(seconds) }).ExtraReadsTile);

    // @spec UI-124
    [Theory]
    [InlineData(0, 10, "~4970 rpm")]
    [InlineData(300000, 24, "~5210 rpm")]
    public void The_spin_is_worked_out_from_the_speed_and_the_position(int position, double speed, string value)
    {
        // At the start the radius is 25 mm, at 300,000 sectors the square root of 625 + 2649.
        var tile = Show(Figures() with { PositionSectors = position }, speed: new ReadSpeed(speed, 40, null)).SpinTile!;

        Assert.Equal(new DashboardTile("Disc spin (estimate)", value, "worked out from the speed"), tile);
    }

    // @spec UI-125
    [Fact]
    public void There_is_no_spin_estimate_without_a_speed_or_a_position()
    {
        Assert.Null(Show(Figures() with { PositionSectors = 100 }).SpinTile);
        Assert.Null(Show(Figures(), speed: new ReadSpeed(10, 40, null)).SpinTile);
    }

    // @spec UI-126
    [Fact]
    public void The_size_of_each_chosen_format_and_the_track_counts_are_shown()
    {
        var dashboard = Show(Figures() with
        {
            Mp3Bytes = 50L * 1024 * 1024,
            FlacBytes = 3L << 29,
            TracksPlaced = 4,
            TracksEncoding = 2,
            TracksWaiting = 1,
        });

        Assert.Equal(new[] { new SavedFormat("MP3", "50 MB"), new SavedFormat("FLAC", "1.5 GB") }, dashboard.Saved);
        Assert.Equal("4 saved · 2 converting · 1 waiting", dashboard.TracksLine);
    }

    // @spec UI-126
    [Fact]
    public void A_format_not_chosen_for_the_disc_has_no_row() =>
        Assert.Equal(
            new[] { new SavedFormat("FLAC", "0 MB") },
            Show(Figures() with { Formats = OutputFormats.Flac, Mp3Bytes = 5 }).Saved);

    // @spec UI-127
    [Theory]
    [InlineData(1, 0, "This run: 1 disc, 0 h 0 min")]
    [InlineData(12, 26 * 3600 + 5 * 60 + 59, "This run: 12 discs, 26 h 5 min")]
    public void Run_totals_are_shown(int discs, int seconds, string line) =>
        Assert.Equal(line, Show(Figures(), run: new RunTotals(discs, TimeSpan.FromSeconds(seconds))).RunLine);

    private static FlaggedRegion Region(int seconds) => new(FlaggedRegionKind.Disagreement, 75 * seconds, 75, false);

    private static (MainViewModel Main, WindowHarness Harness) Tracks(params FlaggedRegion[][] regions)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Now = Views.Now("Album", regions
                .Select((r, i) => Views.Track(i + 1, "Song", ItemDisplayState.Flagged, null, r)).ToArray()),
        });
        return (h.Window.Main, h);
    }

    // @spec UI-128
    [Fact]
    public void A_row_with_one_region_lists_it_and_one_with_more_says_how_many()
    {
        var (main, _) = Tracks(new[] { Region(1) }, new[] { Region(1), Region(2), Region(3) });

        Assert.Null(main.Items[0].SpotsText);
        Assert.Single(main.Items[0].RowRegions);
        Assert.Equal("3 spots to check", main.Items[1].SpotsText);
        Assert.Empty(main.Items[1].RowRegions);
        Assert.Empty(main.Items[1].RegionsUnder);
    }

    // @spec UI-128
    [Fact]
    public void The_regions_are_listed_under_the_row_only_while_it_is_selected()
    {
        var (main, _) = Tracks(new[] { Region(1), Region(2) }, new[] { Region(3), Region(4) });

        main.SelectedItem = main.Items[0];
        Assert.Equal(2, main.Items[0].RegionsUnder.Count);
        Assert.Empty(main.Items[1].RegionsUnder);

        main.SelectedItem = main.Items[1];
        Assert.Empty(main.Items[0].RegionsUnder);
        Assert.Equal(2, main.Items[1].RegionsUnder.Count);

        main.SelectedItem = null;
        Assert.Empty(main.Items[1].RegionsUnder);
    }
}
