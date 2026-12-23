using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The rip figures kept in the disc record, and what is provided of a finished disc.</summary>
public class RipFiguresTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static readonly RipFigures Earlier = new(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(30), 5, 1, 40, 4);

    private static TimeSpan Seconds(double n) => TimeSpan.FromSeconds(n);

    private static RipFigures? Saved(SessionHarness h) => h.Records.Get(Disc.Id)!.RipFigures;

    private static void Report(SessionHarness h, ActivityKind kind, int? extraReads = null) =>
        h.Pipeline(p => p.ActivityReported(Disc.Id, new Activity(kind, 1, 100, extraReads)));

    private static void Speed(SessionHarness h, double speed) =>
        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(speed, 48, null)));

    private static void Set(SessionHarness h, int track, Func<DiscItem, DiscItem> change) =>
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == track ? change(i) : i).ToList() }).ToList(),
        });

    // @spec SES-186
    [Fact]
    public void The_figures_are_saved_at_least_once_a_minute_while_a_disc_is_processed()
    {
        var h = SessionHarness.Reading(Disc);

        h.Advance(Seconds(60));
        Assert.InRange(Saved(h)!.TimeSpent, Seconds(1), Seconds(60));

        h.Advance(Seconds(65));
        Assert.InRange(Saved(h)!.TimeSpent, Seconds(65), Seconds(125));
    }

    // @spec SES-186
    [Fact]
    public void Everything_is_added_and_saved_when_processing_ends()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(10));
        Speed(h, 30);
        h.Advance(Seconds(0.5));
        Speed(h, 10);
        h.Advance(Seconds(0.5));
        Speed(h, 6);
        Report(h, ActivityKind.PassesDiffer);
        h.Advance(Seconds(40));
        Report(h, ActivityKind.SpotSettled, 3);
        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveDisconnected));
        h.Advance(Seconds(100));
        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveNotResponding));
        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        h.Advance(Seconds(9));

        h.ReadToEnd(Disc);
        h.Advance(Seconds(600));

        // Two seconds were reported in: a mean of 20 and one of 6.
        Assert.Equal(new RipFigures(Seconds(60), Seconds(40), 3, 2, 26, 2), Saved(h));
    }

    // @spec SES-186
    [Fact]
    public void The_saved_figures_agree_with_those_shown_while_reading()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, ActivityKind.PassesDiffer);
        h.Advance(Seconds(75));
        Report(h, ActivityKind.SpotSettled, 4);
        h.Advance(Seconds(25));
        var shown = h.View.Now!.Figures!;

        h.ReadToEnd(Disc);

        Assert.Equal(
            (shown.TimeSpent, shown.ReReading, shown.ExtraReads),
            (Saved(h)!.TimeSpent, Saved(h)!.ReReading, Saved(h)!.ExtraReads));
    }

    // @spec SES-186
    [Fact]
    public void The_figures_add_to_those_of_an_earlier_run()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record() with { RipFigures = Earlier });
        h.Start();
        h.Insert(Disc);
        h.Advance(Seconds(20));
        Speed(h, 8);
        Report(h, ActivityKind.SpotSettled, 2);

        h.ReadToEnd(Disc);

        Assert.Equal(new RipFigures(Seconds(120), Seconds(30), 7, 1, 48, 5), Saved(h));
    }

    // @spec SES-186
    [Fact]
    public void The_figures_are_saved_when_processing_is_interrupted_by_the_drive_giving_up()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(12));

        h.EndReading(Disc, DiscReadEnd.GaveUp);

        Assert.Equal(Seconds(12), Saved(h)!.TimeSpent);
    }

    // @spec SES-186
    [Fact]
    public void The_figures_are_saved_when_the_app_is_closed()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(12));
        Speed(h, 8);

        h.Act(() => h.Session.CloseAsync(CancellationToken.None));

        Assert.Equal((Seconds(12), 8d, 1), (Saved(h)!.TimeSpent, Saved(h)!.SpeedSum, Saved(h)!.SpeedSeconds));
    }

    // @spec SES-187
    [Fact]
    public void Starting_over_clears_the_figures()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record() with { RipFigures = Earlier });
        h.Start();
        h.Insert(Disc);
        h.Advance(Seconds(20));
        Report(h, ActivityKind.SpotSettled, 2);

        h.Act(() => h.Session.StartOverAsync(CancellationToken.None));
        Assert.Null(Saved(h));

        h.Advance(Seconds(5));
        h.ReadToEnd(Disc);
        Assert.Equal(new RipFigures(Seconds(5), TimeSpan.Zero, 0, 0, 0, 0), Saved(h));
    }

    // @spec SES-187
    [Fact]
    public void Ripping_again_clears_the_figures()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()) with { RipFigures = Earlier });
        h.Start();
        h.Insert(Disc);

        h.Act(() => h.Session.RipAgainAsync(CancellationToken.None));
        Assert.Null(Saved(h));

        h.Advance(Seconds(5));
        h.EndReading(Disc, DiscReadEnd.ReadingComplete);
        Assert.Equal(Seconds(5), Saved(h)!.TimeSpent);
    }

    private static SessionHarness Finished(RipFigures? figures, params Func<DiscItem, DiscItem>[] tracks)
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()) with { RipFigures = figures });
        for (var i = 0; i < tracks.Length; i++)
        {
            Set(h, i + 1, tracks[i]);
        }

        h.Start();
        return h;
    }

    // @spec SES-189
    [Fact]
    public void A_finished_disc_has_its_ring_figures_and_average_speed()
    {
        var h = Finished(
            Earlier,
            i => i with { FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Unchecked, 1350, 135, false) } });

        var entry = Assert.Single(h.View.Finished);

        Assert.Equal(new FinishedFigures(Seconds(100), Seconds(30), 5, 1, 10), entry.Figures);
        Assert.Equal(3, entry.Ring!.Segments.Count);
        Assert.Equal(100, entry.Ring.Percent);
        Assert.Equal(new[] { new RingMark(0.1, 0.01, RingMarkKind.NotChecked) }, entry.Ring.Segments[0].Marks);
    }

    // @spec SES-189
    [Fact]
    public void A_finished_disc_without_rip_figures_has_none_and_one_without_speeds_has_no_average()
    {
        Assert.Null(Assert.Single(Finished(null).View.Finished).Figures);
        Assert.Null(Assert.Single(Finished(Earlier with { SpeedSum = 0, SpeedSeconds = 0 }).View.Finished).Figures!.AverageSpeed);
    }

    // @spec SES-189
    [Fact]
    public void A_finished_disc_has_its_saved_sizes_per_format()
    {
        var h = new SessionHarness();
        h.Files.AddFile(@"D:\Music\MP3\Blur\Parklife\01 - Track 1.mp3", 1000);
        h.Files.AddFile(@"D:\Music\FLAC\Blur\Parklife\01 - Track 1.flac", 50_000);
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed));
        Set(h, 1, i => i with
        {
            LibraryFiles = new[]
            {
                new LibraryFile(LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Track 1.mp3"),
                new LibraryFile(LibraryTree.Flac, @"FLAC\Blur\Parklife\01 - Track 1.flac"),
            },
        });
        h.Start();

        var entry = Assert.Single(h.View.Finished);

        Assert.Equal((1000L, 50_000L, OutputFormats.Both), (entry.Mp3Bytes, entry.FlacBytes, entry.Formats));
    }

    // @spec SES-189
    [Fact]
    public void A_finished_disc_counts_each_tracks_spots_by_kind()
    {
        var h = Finished(
            null,
            i => i with
            {
                RecoveredRegions = new[] { new RecoveredRegion(100, 26), new RecoveredRegion(300, 26), new RecoveredRegion(1000, 26) },
                HardToReadRegions = new[] { new HardToReadRegion(1000, 26), new HardToReadRegion(2000, 26) },
                FlaggedRegions = new[]
                {
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 3000, 26, false, 10),
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 3100, 26, false),
                    new FlaggedRegion(FlaggedRegionKind.Unchecked, 4000, 26, true),
                    new FlaggedRegion(FlaggedRegionKind.Unreadable, 5000, 26, false),
                },
            });

        var items = Assert.Single(h.View.Finished).Items;

        Assert.Equal(new SpotCounts(2, 2, 2, 1, 1), items[0].Counts);
        Assert.Equal(8, items[0].Counts.Total);
        Assert.Equal(new SpotCounts(0, 0, 0, 0, 0), items[1].Counts);
        Assert.Contains(new TrackSpot(RingMarkKind.Voted, 3000, 26), items[0].Spots);
    }

    // @spec SES-188
    [Fact]
    public void A_hard_to_read_region_holding_a_flagged_one_is_not_confirmed_by_three_reads()
    {
        var h = Finished(
            null,
            i => i with
            {
                HardToReadRegions = new[] { new HardToReadRegion(1350, 135) },
                RecoveredRegions = new[] { new RecoveredRegion(1350, 26) },
                FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Unreadable, 1376, 26, false) },
            });

        var spot = Assert.Single(Assert.Single(h.View.Finished).Items[0].Spots);

        Assert.Equal(new TrackSpot(RingMarkKind.Silence, 1376, 26), spot);
    }

    // @spec SES-191
    [Theory]
    [InlineData(true, RingMarkKind.ThreeReads, 1)]
    [InlineData(false, RingMarkKind.HardToReadPending, 0)]
    public void A_hard_region_is_confirmed_only_where_the_check_passed_over_it(bool isChecked, RingMarkKind kind, int counted)
    {
        var h = Finished(
            null,
            i => i with { Checked = isChecked, HardToReadRegions = new[] { new HardToReadRegion(1000, 26) } });

        var entry = Assert.Single(h.View.Finished);

        Assert.Equal(new TrackSpot(kind, 1000, 26), Assert.Single(entry.Items[0].Spots));
        Assert.Equal(kind, Assert.Single(entry.Ring!.Segments[0].Marks).Kind);
        Assert.Equal(new SpotCounts(0, counted, 0, 0, 0), entry.Items[0].Counts);
    }

    // @spec SES-188, SES-191
    [Fact]
    public void Marks_are_ordered_so_a_later_kind_is_drawn_over_an_earlier_one()
    {
        Assert.Equal(
            new[]
            {
                RingMarkKind.HardToReadPending, RingMarkKind.MatchedOnReread, RingMarkKind.ThreeReads,
                RingMarkKind.Voted, RingMarkKind.NotChecked, RingMarkKind.Silence, RingMarkKind.Rebuilt, RingMarkKind.Rated2,
                RingMarkKind.Rated3, RingMarkKind.Rated4, RingMarkKind.Rated5,
            },
            Enum.GetValues<RingMarkKind>());
    }
}
