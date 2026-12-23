using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The disc ring of the Now view.</summary>
public class DiscRingTests
{
    private const long TrackBytes = TestDisc.TrackSectors * 2352L;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static DiscRing Ring(SessionHarness h) => h.View.Now!.Ring!;

    private static IEnumerable<double> Filled(SessionHarness h) => Ring(h).Segments.Select(s => s.Filled);

    private static SessionHarness With(TestDisc disc, params ItemState[] states)
    {
        var h = SessionHarness.Reading(disc);
        h.Change(disc, e => e.Items(PartKind.AudioTracks, states));
        return h;
    }

    private static void Progress(SessionHarness h, TestDisc disc, int track, ReadPass pass, double percent) =>
        h.Pipeline(p => p.ItemProgress(new ItemRef(disc.Id, PartKind.AudioTracks, track, null), pass, percent));

    private static void Set(SessionHarness h, TestDisc disc, int track, Func<DiscItem, DiscItem> change) =>
        h.Change(disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == track ? change(i) : i).ToList() }).ToList(),
        });

    // @spec SES-161
    [Fact]
    public void There_is_one_segment_per_item_in_list_order_weighted_in_bytes()
    {
        var disc = TestDisc.Both("disc-C");
        var h = SessionHarness.Reading(disc);

        Assert.Equal(
            new[] { TrackBytes, TrackBytes, TrackBytes, 5_000_000L, 5_000_000L },
            Ring(h).Segments.Select(s => s.Weight));
    }

    // @spec SES-161
    [Fact]
    public void There_is_no_ring_when_there_is_no_disc()
    {
        var h = SessionHarness.Started();

        Assert.Null(h.View.Now?.Ring);
    }

    // @spec SES-162
    [Fact]
    public void Placed_unreadable_and_read_tracks_are_full_and_failed_ones_nine_tenths()
    {
        var disc = TestDisc.AudioCd("disc-B", tracks: 5);
        var h = With(disc, ItemState.Placed, ItemState.Unreadable, ItemState.Read, ItemState.Failed, ItemState.Pending);

        Assert.Equal(new[] { 1, 1, 1, 0.9, 0 }, Filled(h));
    }

    // @spec SES-162
    [Theory]
    [InlineData(true, ReadPass.First, 50, 0.5)]
    [InlineData(true, ReadPass.First, 100, 1)]
    [InlineData(true, ReadPass.Second, 50, 1)]
    [InlineData(false, ReadPass.First, 50, 0.5)]
    public void A_track_being_read_fills_through_its_passes(bool verify, ReadPass pass, double percent, double expected)
    {
        var h = With(Disc, ItemState.Reading, ItemState.Pending, ItemState.Pending);
        h.Change(Disc, e => e with { VerifyOn = verify });

        Progress(h, Disc, 1, pass, percent);

        Assert.Equal(expected, Ring(h).Segments[0].Filled, 9);
        Assert.Equal(0, Ring(h).Segments[1].Filled);
    }

    // @spec SES-162
    [Fact]
    public void A_file_being_copied_fills_to_nine_tenths()
    {
        var disc = TestDisc.Both("disc-C");
        var h = SessionHarness.Reading(disc);
        var file = disc.Parts.Single(p => p.Kind == PartKind.AudioFiles).Items[0];

        h.Pipeline(p => p.ItemProgress(new ItemRef(disc.Id, PartKind.AudioFiles, null, file.DiscPath), ReadPass.First, 50));

        Assert.Equal(0.45, Ring(h).Segments[3].Filled, 9);
    }

    // @spec SES-162
    [Fact]
    public void A_placed_track_being_read_again_fills_as_it_is_read()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()));
        h.Start();
        h.Insert(Disc);
        h.Act(() => h.Session.RipAgainAsync(CancellationToken.None));

        Progress(h, Disc, 1, ReadPass.First, 50);

        Assert.Equal(new[] { 0.225, 1, 1 }, Filled(h));
    }

    // @spec SES-163
    [Fact]
    public void Recovered_and_flagged_regions_are_marks_as_shares_of_the_track()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Unreadable, ItemState.Pending);
        Set(h, Disc, 1, i => i with
        {
            RecoveredRegions = new[] { new RecoveredRegion(1350, 135) },
            FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 6750, 1350, false) },
        });

        var segments = Ring(h).Segments;

        Assert.Equal(
            new[] { new RingMark(0.1, 0.01, RingMarkKind.MatchedOnReread), new RingMark(0.5, 0.1, RingMarkKind.Voted) },
            segments[0].Marks);
        Assert.False(segments[0].Unreadable);
        Assert.True(segments[1].Unreadable);
        Assert.Empty(segments[2].Marks);
    }

    // @spec SES-164
    [Fact]
    public void The_overall_percentage_is_the_weighted_mean_rounded_down()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Read, ItemState.Pending);

        Assert.Equal(66, Ring(h).Percent); // (1 + 1 + 0) / 3
    }

    // @spec SES-164
    [Fact]
    public void Heavier_items_count_for_more()
    {
        var disc = TestDisc.Both("disc-C");
        var h = With(disc, ItemState.Placed, ItemState.Placed, ItemState.Placed);

        var expected = (int)(100.0 * 3 * TrackBytes / (3 * TrackBytes + 10_000_000));
        Assert.Equal(expected, Ring(h).Percent);
    }

    // @spec SES-164
    [Theory]
    [InlineData(ItemState.Placed, 100)]
    [InlineData(ItemState.Read, 100)]
    [InlineData(ItemState.Failed, 90)]
    public void Whole_shares_are_not_lost_to_rounding(ItemState state, int expected)
    {
        var disc = TestDisc.AudioCd("disc-B", tracks: 17);
        var h = With(disc, Enumerable.Repeat(state, 17).ToArray());

        Assert.Equal(expected, Ring(h).Percent);
    }

    // @spec SES-165
    [Fact]
    public void The_ring_counts_placed_items_and_all_items()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Unreadable, ItemState.Read);

        Assert.Equal(1, Ring(h).Placed);
        Assert.Equal(3, Ring(h).Total);
    }

    // @spec RIP-162
    [Fact]
    public void Starting_over_clears_recovered_regions()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Reading, ItemState.Pending);
        Set(h, Disc, 1, i => i with { RecoveredRegions = new[] { new RecoveredRegion(0, 26) } });

        h.Act(() => h.Session.StartOverAsync(CancellationToken.None));

        Assert.All(h.Records.Get(Disc.Id)!.Parts[0].Items, i => Assert.Empty(i.RecoveredRegions));
    }

    // @spec SES-179, SES-188
    [Fact]
    public void A_hard_to_read_region_with_nothing_flagged_is_a_mark_confirmed_by_three_reads()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Pending, ItemState.Pending);
        Set(h, Disc, 1, i => i with { HardToReadRegions = new[] { new HardToReadRegion(1350, 135) } });

        Assert.Equal(new[] { new RingMark(0.1, 0.01, RingMarkKind.ThreeReads) }, Ring(h).Segments[0].Marks);
    }
}
