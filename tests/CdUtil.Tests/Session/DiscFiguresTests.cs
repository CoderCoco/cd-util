using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The disc figures, speed history and run totals.</summary>
public class DiscFiguresTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static DiscFigures Figures(SessionHarness h) => h.View.Now!.Figures!;

    private static TimeSpan Seconds(double n) => TimeSpan.FromSeconds(n);

    private static void Progress(SessionHarness h, TestDisc disc, int track, double percent, ReadPass pass = ReadPass.First) =>
        h.Pipeline(p => p.ItemProgress(new ItemRef(disc.Id, PartKind.AudioTracks, track, null), pass, percent));

    private static void Report(SessionHarness h, ActivityKind kind, int? extraReads = null) =>
        h.Pipeline(p => p.ActivityReported(Disc.Id, new Activity(kind, 1, 100, extraReads)));

    private static void Speed(SessionHarness h, double speed, double? maximum = 48, SlowReadReason? reason = null) =>
        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(speed, maximum, reason)));

    private static void Set(SessionHarness h, TestDisc disc, int track, Func<DiscItem, DiscItem> change) =>
        h.Change(disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == track ? change(i) : i).ToList() }).ToList(),
        });

    // @spec SES-166
    [Fact]
    public void There_are_no_figures_when_there_is_no_disc() =>
        Assert.Null(SessionHarness.Started().View.Now?.Figures);

    // @spec SES-166
    [Fact]
    public void Time_spent_counts_from_the_start_of_reading()
    {
        var h = SessionHarness.Reading(Disc);

        h.Advance(Seconds(90));

        Assert.Equal(Seconds(90), Figures(h).TimeSpent);
    }

    // @spec SES-166
    [Theory]
    [InlineData(WaitingReason.DriveDisconnected)]
    [InlineData(WaitingReason.DriveNotResponding)]
    [InlineData(WaitingReason.DiscRemoved)]
    [InlineData(WaitingReason.LocalDiskNearlyFull)]
    [InlineData(WaitingReason.WaitingForEncoding)]
    public void Time_spent_waiting_is_not_counted(WaitingReason reason)
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(10));
        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        h.Advance(Seconds(100));

        Assert.Equal(Seconds(10), Figures(h).TimeSpent);

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        h.Advance(Seconds(5));
        Assert.Equal(Seconds(15), Figures(h).TimeSpent);
    }

    // @spec SES-166
    [Fact]
    public void Time_spent_stops_when_reading_ends()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(60));
        h.ReadToEnd(Disc);

        h.Advance(Seconds(60));

        Assert.Equal(Seconds(60), Figures(h).TimeSpent);
    }

    // @spec SES-167
    [Fact]
    public void Time_left_is_in_proportion_to_the_progress_made()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(120));

        // Half of one of three tracks in the first read: a sixth of the disc.
        Progress(h, Disc, 1, 50);

        Assert.Equal(120 * (1 - (1 / 6.0)) / (1 / 6.0), Figures(h).TimeLeft!.Value.TotalSeconds, 3);
    }

    // @spec SES-167
    [Theory]
    [InlineData(14, 50, false)] // under 15 seconds since reading started
    [InlineData(15, 50, true)]
    [InlineData(15, 5.85, false)] // risen by 1.95 points
    [InlineData(15, 6.3, true)] // risen by 2.1 points
    [InlineData(1000, 14, false)] // the estimate would be over 3 hours
    public void Time_left_waits_for_enough_to_divide_by(int seconds, double percent, bool given)
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(seconds));

        Progress(h, Disc, 1, percent);

        Assert.Equal(given, Figures(h).TimeLeft is not null);
    }

    // @spec SES-167
    [Fact]
    public void The_fifteen_seconds_run_from_the_start_of_reading_through_a_wait()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(5));
        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveNotResponding));
        h.Advance(Seconds(10));
        h.Pipeline(p => p.ReadingResumed(Disc.Id));

        Progress(h, Disc, 1, 50);

        // 15 seconds have passed, of which 5 were spent reading; the estimate is worked from the 5.
        Assert.Equal(5 * (1 - (1 / 6.0)) / (1 / 6.0), Figures(h).TimeLeft!.Value.TotalSeconds, 3);
    }

    // @spec SES-167
    [Fact]
    public void There_is_no_time_left_at_one_hundred_percent()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(200));

        h.Change(Disc, e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Placed));
        Speed(h, 1);

        Assert.Null(Figures(h).TimeLeft);
    }

    // @spec SES-167
    [Fact]
    public void Progress_made_before_reading_last_started_is_not_counted()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Reading, ItemState.Pending));
        h.Start();
        h.Insert(Disc);
        // Resumed half way through the second track: (1 + 0.5) / 3 is where this reading starts.
        Progress(h, Disc, 2, 50);
        h.Advance(Seconds(200));

        Progress(h, Disc, 2, 100); // (1 + 1) / 3

        Assert.Equal(200 * (1 - (2 / 3.0)) / (0.5 / 3), Figures(h).TimeLeft!.Value.TotalSeconds, 3);
    }

    // @spec SES-168
    [Fact]
    public void Recovered_and_flagged_regions_are_counted_from_the_record()
    {
        var h = SessionHarness.Reading(Disc);
        var flagged = new FlaggedRegion(FlaggedRegionKind.Disagreement, 0, 75, false);
        Set(h, Disc, 1, i => i with { RecoveredRegions = new[] { new RecoveredRegion(0, 26), new RecoveredRegion(100, 26) } });
        Set(h, Disc, 2, i => i with { FlaggedRegions = new[] { flagged, flagged, flagged } });
        Speed(h, 1);

        Assert.Equal((2, 3), (Figures(h).Recovered, Figures(h).Flagged));
    }

    // @spec SES-215
    [Fact]
    public void Regions_so_far_are_counted_as_voted_without_flagging_the_track()
    {
        var h = SessionHarness.Reading(Disc);
        var voted = new FlaggedRegion(FlaggedRegionKind.Disagreement, 0, 26, false, 10);
        Set(h, Disc, 1, i => i with { State = ItemState.Reading, RegionsSoFar = new[] { voted } });
        Speed(h, 1);

        Assert.Equal((1, 1), (Figures(h).Flagged, Figures(h).Spots!.Voted));
        Assert.Empty(h.View.Now!.Items[0].FlaggedRegions);
        Assert.NotEqual(ItemDisplayState.Flagged, h.View.Now!.Items[0].State);
    }

    // @spec SES-169

    [Fact]
    public void Extra_reads_are_added_up()
    {
        var h = SessionHarness.Reading(Disc);

        Report(h, ActivityKind.SpotSettled, 3);
        Report(h, ActivityKind.SpotSettled, 1);

        Assert.Equal(4, Figures(h).ExtraReads);
    }

    // @spec SES-169
    [Theory]
    [InlineData(ActivityKind.SpotSettled)]
    [InlineData(ActivityKind.DisagreementRecorded)]
    [InlineData(ActivityKind.RegionSkipped)]
    public void Re_reading_time_runs_from_the_passes_differing_to_the_report_that_ends_it(ActivityKind end)
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(10));
        Report(h, ActivityKind.PassesDiffer);
        h.Advance(Seconds(40));
        Report(h, end);
        h.Advance(Seconds(100));
        Report(h, end);
        Report(h, ActivityKind.PassesDiffer);
        h.Advance(Seconds(5));
        Report(h, end);

        Assert.Equal(Seconds(45), Figures(h).ReReading);
    }

    // @spec SES-170
    [Fact]
    public void Sizes_are_totalled_for_each_format_from_the_files_placed()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Pending));
        h.Files.AddFile(@"D:\Music\MP3\Blur\Parklife\01 - Track 1.mp3", 1000);
        h.Files.AddFile(@"D:\Music\MP3\Blur\Parklife\02 - Track 2.mp3", 200);
        h.Files.AddFile(@"D:\Music\FLAC\Blur\Parklife\01 - Track 1.flac", 50_000);
        Speed(h, 1);

        Assert.Equal((1200L, 50_000L, OutputFormats.Both), (Figures(h).Mp3Bytes, Figures(h).FlacBytes, Figures(h).Formats));
    }

    // @spec SES-170
    [Fact]
    public void Tracks_are_counted_as_placed_encoding_or_waiting()
    {
        var disc = TestDisc.AudioCd("disc-B", tracks: 6);
        var h = SessionHarness.Reading(disc);
        h.Change(disc, e => e.Items(PartKind.AudioTracks,
            ItemState.Placed, ItemState.Read, ItemState.Read, ItemState.Read, ItemState.Failed, ItemState.Pending));

        h.Pipeline(p => p.ItemEncoding(new ItemRef(disc.Id, PartKind.AudioTracks, 2, null)));

        var figures = Figures(h);
        Assert.Equal((1, 1, 2), (figures.TracksPlaced, figures.TracksEncoding, figures.TracksWaiting));
    }

    // @spec SES-171
    [Fact]
    public void The_speed_history_holds_each_reported_speed_with_its_time()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        Speed(h, 30);
        h.Advance(Seconds(2));
        Speed(h, 4, 40, SlowReadReason.RereadingDamagedSpot);
        h.Advance(Seconds(2));
        Speed(h, 8, null, SlowReadReason.SlowedAfterReadProblem);

        var history = h.View.Now!.Speeds!;

        Assert.Equal(
            new[] { new SpeedSample(start, 30, false), new SpeedSample(start + Seconds(2), 4, true), new SpeedSample(start + Seconds(4), 8, false) },
            history.Samples);
        Assert.Equal(40, history.Maximum);
        Assert.Equal(start + Seconds(4), history.AsOf);
    }

    // @spec SES-171
    [Fact]
    public void The_speeds_reported_in_one_second_of_the_clock_make_one_entry_with_their_mean()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        h.Advance(Seconds(0.2));
        Speed(h, 30);
        h.Advance(Seconds(0.3));
        Speed(h, 4, 40, SlowReadReason.RereadingDamagedSpot);
        h.Advance(Seconds(0.3));
        Speed(h, 8);
        h.Advance(Seconds(0.3));
        Speed(h, 20);

        Assert.Equal(
            new[] { new SpeedSample(start, 14, true), new SpeedSample(start + Seconds(1), 20, false) },
            h.View.Now!.Speeds!.Samples);
    }

    // @spec SES-171
    [Fact]
    public void Every_second_keeps_one_entry_however_many_speeds_were_reported()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        for (var i = 0; i < 1000; i++)
        {
            Speed(h, i % 10 < 5 ? 10 : 20);
            h.Advance(Seconds(0.1));
        }

        var samples = h.View.Now!.Speeds!.Samples;

        Assert.Equal(Enumerable.Range(0, 100).Select(i => start + Seconds(i)), samples.Select(s => s.Time));
        Assert.All(samples, s => Assert.Equal(15, s.Speed, 9));
    }

    // @spec SES-171, SES-175
    [Fact]
    public void A_speed_reported_in_the_second_of_a_zero_entry_takes_its_place()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        h.Advance(Seconds(6.2));
        Speed(h, 30);

        Assert.Equal(
            new[] { (2d, 0d), (4d, 0d), (6d, 30d) },
            h.View.Now!.Speeds!.Samples.Select(s => ((s.Time - start).TotalSeconds, s.Speed)));
    }

    // @spec SES-171
    [Fact]
    public void Speeds_older_than_five_minutes_are_left_out()
    {
        var h = SessionHarness.Reading(Disc);
        Speed(h, 30);
        h.Advance(Seconds(1));
        Speed(h, 31);

        h.Advance(Seconds(299.5));

        // The zeros of the silence that followed are in the history too (SES-175).
        Assert.Equal(new[] { 31d }, h.View.Now!.Speeds!.Samples.Where(s => s.Speed > 0).Select(s => s.Speed));
    }

    // @spec SES-171
    [Fact]
    public void Another_discs_speed_is_not_in_the_history()
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.ReadSpeedMeasured(new DiscIdentity("disc-B"), new ReadSpeed(3, 48, null)));

        Assert.Empty(h.View.Now!.Speeds!.Samples);
    }

    // @spec SES-172
    [Fact]
    public void The_position_being_read_is_counted_from_the_start_of_the_disc()
    {
        var h = SessionHarness.Reading(Disc);

        Progress(h, Disc, 2, 50);

        Assert.Equal(TestDisc.TrackSectors + TestDisc.TrackSectors / 2, Figures(h).PositionSectors);
    }

    // @spec SES-172
    [Fact]
    public void There_is_no_position_while_paused_or_once_reading_has_ended()
    {
        var h = SessionHarness.Reading(Disc);
        Progress(h, Disc, 2, 50);

        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DiscRemoved));
        Assert.Null(Figures(h).PositionSectors);

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        h.ReadToEnd(Disc);
        Assert.Null(Figures(h).PositionSectors);
    }

    // @spec SES-173
    [Fact]
    public void Run_totals_count_discs_read_and_time_since_the_app_started()
    {
        var h = SessionHarness.Started();
        Assert.Equal(new RunTotals(0, TimeSpan.Zero), h.View.Run);

        h.Insert(Disc);
        h.Advance(Seconds(600));
        h.ReadToEnd(Disc);

        Assert.Equal(new RunTotals(1, Seconds(600)), h.View.Run);
    }

    // @spec SES-179
    [Fact]
    public void Hard_to_read_regions_are_counted_from_the_record()
    {
        var h = SessionHarness.Reading(Disc);
        Set(h, Disc, 1, i => i with { HardToReadRegions = new[] { new HardToReadRegion(0, 26), new HardToReadRegion(100, 26) } });
        Set(h, Disc, 2, i => i with { HardToReadRegions = new[] { new HardToReadRegion(26, 26) } });
        Speed(h, 1);

        Assert.Equal((3, 0, 0), (Figures(h).HardToRead, Figures(h).Recovered, Figures(h).Flagged));
    }

    private static long Track(TestDisc disc, int number) =>
        disc.Description.TableOfContents.Value!.Tracks.Single(t => t.Number == number).LengthSectors * 2352L;

    // @spec SES-210
    [Fact]
    public void The_audio_total_is_the_length_of_every_audio_track()
    {
        var h = SessionHarness.Reading(Disc);

        Assert.Equal(Disc.Description.TableOfContents.Value!.Tracks.Sum(t => t.LengthSectors * 2352L), Figures(h).AudioBytesTotal);
        Assert.Equal(0, Figures(h).AudioBytesRead);
    }

    // @spec SES-211
    [Fact]
    public void Audio_read_grows_through_the_first_pass_and_not_through_the_check()
    {
        var h = SessionHarness.Reading(Disc);

        Progress(h, Disc, 1, 50);
        Assert.Equal(Track(Disc, 1) / 2, Figures(h).AudioBytesRead);

        Progress(h, Disc, 1, 10, ReadPass.Second);
        Assert.Equal(Track(Disc, 1), Figures(h).AudioBytesRead);
    }

    // @spec SES-211
    [Theory]
    [InlineData(ItemState.Read, true)]
    [InlineData(ItemState.Placed, true)]
    [InlineData(ItemState.Failed, true)]
    [InlineData(ItemState.Unreadable, false)]
    [InlineData(ItemState.Pending, false)]
    public void A_track_not_being_read_counts_in_full_or_not_at_all(ItemState state, bool counts)
    {
        var h = SessionHarness.Reading(Disc);

        Set(h, Disc, 2, i => i with { State = state });

        Assert.Equal(counts ? Track(Disc, 2) : 0, Figures(h).AudioBytesRead);
    }
}
