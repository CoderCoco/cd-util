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

    // Without the lag of UI-580, so that a place is that of an entry's own age.
    private static SpeedChart Chart(double? maximum, params SpeedSample[] samples) =>
        Show(Figures(), new SpeedHistory(samples, maximum, Now)).Chart with { Lag = default };

    // @spec UI-118, UI-402, UI-403
    [Theory]
    [InlineData(2560, WindowAreas.Wide)]
    [InlineData(1900, WindowAreas.Wide)]
    [InlineData(1899.5, WindowAreas.Normal)]
    [InlineData(1000, WindowAreas.Normal)]
    [InlineData(999.5, WindowAreas.Narrow)]
    [InlineData(460, WindowAreas.Narrow)]
    public void The_window_shows_as_many_areas_as_its_width_has_room_for(double width, WindowAreas areas) =>
        Assert.Equal(areas, DashboardLayout.For(width));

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

    private static readonly DiscIdentity DiscA = new("disc-A");

    private static SpeedDrawing Drawn(SpeedChart chart, double elapsed = 0) => chart.At(Now.AddSeconds(elapsed));

    // @spec UI-120, UI-149
    [Fact]
    public void The_chart_puts_the_last_five_minutes_left_to_right_under_the_limit()
    {
        var chart = Chart(40, Sample(300, 0), Sample(295, 20), Sample(0, 40));

        Assert.Equal(52, chart.Top);
        Assert.Equal(
            new[] { new ChartPoint(0, 0), new ChartPoint(1 - 295.0 / 300, 20.0 / 52), new ChartPoint(1, 40.0 / 52) },
            Drawn(chart).Points);
        Assert.Equal(40.0 / 52, chart.LimitY!.Value, 9);
    }

    // @spec UI-149
    [Fact]
    public void Each_entry_is_placed_by_how_long_ago_its_second_was_and_moves_left_without_changing_height()
    {
        var chart = Chart(40, Sample(299, 8), Sample(3, 20), Sample(2, 30));

        var later = Drawn(chart, 1.5);

        // The oldest has moved off the left edge.
        Assert.Equal(new[] { new ChartPoint(1 - 4.5 / 300, 20.0 / 52), new ChartPoint(1 - 3.5 / 300, 30.0 / 52) }, later.Points);
    }

    // @spec UI-140
    [Fact]
    public void The_line_ends_at_the_latest_entry_and_is_broken_across_more_than_ten_seconds()
    {
        var drawn = Drawn(Chart(40, Sample(30, 20), Sample(20, 20), Sample(9, 10), Sample(6, 10)));

        Assert.Equal(
            new[]
            {
                new[] { new ChartPoint(0.9, 20.0 / 52), new ChartPoint(1 - 20.0 / 300, 20.0 / 52) },
                new[] { new ChartPoint(1 - 9.0 / 300, 10.0 / 52), new ChartPoint(1 - 6.0 / 300, 10.0 / 52) },
            },
            drawn.Lines);
    }

    // @spec UI-150
    [Theory]
    [InlineData(16.0, 10, 20)] // 1.25 times the maximum, already a multiple of 4x
    [InlineData(24.0, 10, 32)]
    [InlineData(40.0, 39, 52)]
    [InlineData(16.0, 30, 32)] // an entry above that is still held
    [InlineData(null, 10, 16)]
    [InlineData(null, 0, 4)]
    public void The_top_of_the_chart_is_a_clean_multiple_above_the_maximum_or_the_highest_entry(double? maximum, double speed, double top) =>
        Assert.Equal(top, Chart(maximum, Sample(1, speed)).Top);

    // @spec UI-150
    [Fact]
    public void The_scale_is_not_lowered_while_the_same_disc_is_shown()
    {
        var h = new WindowHarness();
        double Top(DiscIdentity disc, double? maximum, params SpeedSample[] samples)
        {
            var view = View(Figures(), new SpeedHistory(samples, maximum, Now));
            h.Show(view with { Now = view.Now! with { Disc = disc } });
            return h.Window.Main.Dashboard.Chart.Top;
        }

        Assert.Equal(52, Top(DiscA, null, Sample(1, 40)));
        Assert.Equal(52, Top(DiscA, null, Sample(1, 4)));
        Assert.Equal(52, Top(DiscA, 8, Sample(1, 4)));
        Assert.Equal(60, Top(DiscA, 48, Sample(1, 4)));
        Assert.Equal(12, Top(new DiscIdentity("disc-B"), 8, Sample(1, 4)));
    }

    // @spec UI-120
    [Fact]
    public void With_no_known_maximum_there_is_no_limit_line_and_the_fastest_speed_sets_the_height()
    {
        var chart = Chart(null, Sample(10, 8), Sample(0, 4));

        Assert.Null(chart.LimitY);
        Assert.Equal(8.0 / 12, Drawn(chart).Points[0].Y, 9);
    }

    // @spec UI-120
    [Fact]
    public void Stretches_spent_re_reading_are_shaded_up_to_the_report_that_says_so()
    {
        var chart = Chart(40,
            Sample(300, 30), Sample(240, 4, true), Sample(180, 4, true), Sample(150, 30), Sample(60, 30), Sample(0, 3, true));

        Assert.Equal(new[] { new ChartSpan(0, 0.4), new ChartSpan(0.8, 1) }, Drawn(chart).Shaded);
        // The shading moves left with the line.
        Assert.Equal(
            new[] { (0d, 0.3), (0.7, 0.9) },
            Drawn(chart, 30).Shaded.Select(s => (Math.Round(s.From, 9), Math.Round(s.To, 9))));
    }

    // @spec UI-265
    [Theory]
    [InlineData(0)]
    [InlineData(1.9)]
    [InlineData(30)]
    [InlineData(299)]
    public void While_the_latest_entry_is_zero_the_line_stays_at_the_right_edge(double later)
    {
        var chart = Chart(40, Sample(60, 30), Sample(58, 0), Sample(4, 0));

        var drawn = Drawn(chart, later);

        Assert.Equal(new ChartPoint(1, 0), drawn.Points[^1]);
        Assert.Single(drawn.Lines);
    }

    // @spec UI-265
    [Fact]
    public void A_reading_that_resumes_after_a_long_idle_rises_from_zero_without_a_break()
    {
        var chart = Chart(40, Sample(120, 30), Sample(114, 0), Sample(0, 20));

        var drawn = Drawn(chart);

        var line = Assert.Single(drawn.Lines);
        // Flat at zero up to the reading that ended it.
        Assert.Equal(new ChartPoint(1, 0), line[^2]);
        Assert.Equal(new ChartPoint(1, 20.0 / chart.Top), line[^1]);
    }

    // @spec UI-265
    [Fact]
    public void A_zero_that_has_scrolled_off_is_still_held_from_the_left_edge()
    {
        var chart = Chart(40, Sample(4, 0));

        var line = Assert.Single(Drawn(chart, 400).Lines);

        Assert.Equal(new[] { new ChartPoint(0, 0), new ChartPoint(1, 0) }, line);
    }

    // @spec UI-149
    [Fact]
    public void The_chart_moves_until_its_latest_entry_has_scrolled_off()
    {
        var chart = Chart(40, Sample(100, 30), Sample(10, 0));

        Assert.True(chart.MovesAt(chart.AsOf.AddSeconds(289)));
        Assert.False(chart.MovesAt(chart.AsOf.AddSeconds(291)));
        Assert.False(Chart(40).MovesAt(chart.AsOf));
    }

    // @spec UI-120
    [Fact]
    public void With_no_speeds_the_chart_is_empty()
    {
        var chart = Chart(40);
        var drawn = Drawn(chart);

        Assert.Empty(drawn.Points);
        Assert.Empty(drawn.Shaded);
    }

    // @spec UI-580
    [Fact]
    public void A_lagging_chart_grows_its_line_and_shading_up_to_the_right_edge_between_entries()
    {
        var chart = Chart(40, Sample(2, 10, true), Sample(0, 30, true)) with { Lag = TimeSpan.FromSeconds(3) };

        // The edge stands 2 seconds, then 1 second, behind the latest entry.
        var earlier = Drawn(chart, 1);
        var later = Drawn(chart, 2);

        Assert.Equal(new ChartPoint(1, 10.0 / 52), earlier.Points[^1]);
        Assert.Equal(1, later.Points[^1].X);
        Assert.Equal(20.0 / 52, later.Points[^1].Y, 9);
        Assert.Equal(1, Assert.Single(later.Shaded).To);
        Assert.True(chart.MovesAt(chart.AsOf.AddSeconds(302)));
        Assert.False(chart.MovesAt(chart.AsOf.AddSeconds(304)));
    }

    // @spec UI-580
    [Fact]
    public void The_left_end_of_the_line_slides_out_rather_than_dropping_a_point_at_a_time()
    {
        var chart = Chart(40, Sample(300, 10), Sample(292, 30));

        var drawn = Drawn(chart, 4);

        Assert.Equal(0, drawn.Points[0].X);
        Assert.Equal(20.0 / 52, drawn.Points[0].Y, 9);
    }

    // @spec UI-580
    [Fact]
    public void The_dashboard_of_a_disc_being_read_draws_its_graphs_behind_the_present()
    {
        var h = new WindowHarness();
        var view = View(Figures(), new SpeedHistory(new[] { Sample(1, 4) }, 40, Now));
        h.Show(view);

        Assert.Equal(TimeSpan.FromSeconds(3), h.Window.Main.Dashboard.Chart.Lag);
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
    public void Trouble_spots_are_all_that_needed_extra_checking_by_kind() =>
        Assert.Equal(
            new DashboardTile("Trouble spots", "9", "3 matched · 1 triple-matched · 2 voted · 2 not checked · 1 silent"),
            Show(Figures() with { Spots = new SpotCounts(3, 1, 2, 2, 1) }).TroubleTile);

    // @spec UI-122
    [Fact]
    public void Kinds_there_are_none_of_are_left_out_of_the_trouble_line()
    {
        Assert.Equal(
            new DashboardTile("Trouble spots", "4", "4 triple-matched"),
            Show(Figures() with { Spots = new SpotCounts(0, 4, 0, 0, 0) }).TroubleTile);
        Assert.Equal(new DashboardTile("Trouble spots", "0", null), Show(Figures()).TroubleTile);
    }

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
    [Theory]
    [InlineData(null, 100, "not reading")]
    [InlineData(10.0, null, "not reading")]
    [InlineData(null, null, "not reading")]
    [InlineData(0.0, 100, "stalled on a spot")]
    [InlineData(0.0, null, "stalled on a spot")]
    public void Without_a_spin_estimate_the_tile_stays_and_says_why(double? speed, int? position, string why)
    {
        var tile = Show(
            Figures() with { PositionSectors = position },
            speed: speed is { } current ? new ReadSpeed(current, 40, null) : null).SpinTile;

        Assert.Equal(new DashboardTile("Disc spin (estimate)", "—", why), tile);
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

    // @spec UI-212, UI-213
    [Fact]
    public void The_speedometer_shows_the_speed_on_the_charts_scale()
    {
        var dashboard = Show(Figures(), new SpeedHistory(new[] { Sample(0, 38) }, 40, Now), new ReadSpeed(38, 40, null));

        Assert.Equal(38, dashboard.DialSpeed);
        Assert.Equal(dashboard.Chart.Top, dashboard.DialTop);
        Assert.Equal(40, dashboard.DialLimit);
        Assert.Equal("6.4 MB/s", dashboard.DialValue);
        Assert.Equal("38x", dashboard.DialDetail);
        Assert.False(dashboard.DialNeedsAttention);
    }

    // @spec UI-214
    [Fact]
    public void A_stalled_read_rests_the_needle_and_asks_for_attention()
    {
        var dashboard = Show(Figures(), speed: new ReadSpeed(0, 40, SlowReadReason.RereadingDamagedSpot));

        Assert.Equal(0, dashboard.DialSpeed);
        Assert.Equal("0 KB/s", dashboard.DialValue);
        Assert.Equal("stalled on a spot", dashboard.DialDetail);
        Assert.True(dashboard.DialNeedsAttention);
    }

    // @spec UI-215
    [Fact]
    public void With_no_speed_the_speedometer_says_it_is_not_reading()
    {
        var dashboard = Show(Figures());

        Assert.Equal(0, dashboard.DialSpeed);
        Assert.Equal("—", dashboard.DialValue);
        Assert.Equal("not reading", dashboard.DialDetail);
        Assert.False(dashboard.DialNeedsAttention);
    }

    // @spec UI-217
    [Fact]
    public void The_audio_read_stands_beside_the_speedometer_while_it_is_known()
    {
        Assert.Equal(
            "412 of 702 MB",
            Show(Figures() with { AudioBytesRead = 432_013_312, AudioBytesTotal = 736_100_000 }).AudioRead);
        Assert.Null(Show(Figures()).AudioRead);
    }

    // @spec UI-248
    [Fact]
    public void While_the_disc_is_checked_the_audio_read_again_is_shown_in_its_place()
    {
        var figures = Figures() with { AudioBytesRead = 736_100_000, AudioBytesTotal = 736_100_000 };
        Assert.Equal("Read from this disc", Show(figures).AudioReadLabel);

        var checking = Show(figures with { AudioBytesReadAgain = 125_900_000 });

        Assert.Equal("Read again to check", checking.AudioReadLabel);
        Assert.Equal("120 MB", checking.AudioRead);
    }
}
