using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The disc ring of the main view.</summary>
public class DiscRingTests
{
    private static RingSegment Segment(long weight, double filled = 0, bool unreadable = false, params RingMark[] marks) =>
        new(weight, filled, marks, unreadable);

    private static DiscRing Ring(params RingSegment[] segments) => new(segments, 41, 5, 15);

    private static WindowHarness Show(DiscRing? ring, PartKind part = PartKind.AudioTracks)
    {
        var h = new WindowHarness();
        Show(h, ring, part);
        return h;
    }

    private static void Show(WindowHarness h, DiscRing? ring, PartKind part = PartKind.AudioTracks) =>
        h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10) with { Part = part }) with { Ring = ring },
        });

    private static IReadOnlyList<RingArc> Arcs(params RingSegment[] segments) => Show(Ring(segments)).Window.Main.RingArcs;

    private static void AssertArcs(IReadOnlyList<RingArc> actual, params RingArc[] expected)
    {
        Assert.Equal(expected.Select(a => a.Kind), actual.Select(a => a.Kind));
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Start, actual[i].Start, 6);
            Assert.Equal(expected[i].Sweep, actual[i].Sweep, 6);
        }
    }

    // @spec UI-111
    [Fact]
    public void Arcs_follow_each_other_clockwise_by_weight_with_a_gap() =>
        AssertArcs(
            Arcs(Segment(1), Segment(3)),
            new RingArc(0, 88.5, RingArcKind.Track),
            new RingArc(90, 268.5, RingArcKind.Track));

    // @spec UI-111
    [Fact]
    public void A_ring_of_one_segment_has_no_gap() =>
        AssertArcs(Arcs(Segment(7)), new RingArc(0, 360, RingArcKind.Track));

    // @spec UI-111
    [Fact]
    public void A_segment_too_small_for_the_gap_is_still_drawn() =>
        Assert.All(
            Arcs(Enumerable.Range(0, 500).Select(_ => Segment(1)).ToArray()),
            a => Assert.True(a.Sweep > 0));

    // @spec UI-112
    [Fact]
    public void The_filled_share_is_drawn_from_the_start_of_the_arc_over_the_track() =>
        AssertArcs(
            Arcs(Segment(1, 1), Segment(1, 0.5)),
            new RingArc(0, 178.5, RingArcKind.Track),
            new RingArc(0, 178.5, RingArcKind.Fill),
            new RingArc(180, 178.5, RingArcKind.Track),
            new RingArc(180, 89.25, RingArcKind.Fill));

    // @spec UI-113
    [Fact]
    public void Marks_are_drawn_over_the_arc_at_their_position() =>
        AssertArcs(
            Arcs(Segment(1, 1, false, new RingMark(0.25, 0.5, RingMarkKind.MatchedOnReread), new RingMark(0.75, 0.1, RingMarkKind.NotChecked))),
            new RingArc(0, 360, RingArcKind.Track),
            new RingArc(0, 360, RingArcKind.Fill),
            new RingArc(90, 180, RingArcKind.MatchedOnReread),
            new RingArc(270, 36, RingArcKind.NotChecked));

    // @spec UI-113
    [Fact]
    public void A_short_mark_is_at_least_3_degrees_and_stays_within_its_arc()
    {
        var arcs = Arcs(Segment(1, 0, false, new RingMark(0.999, 0.001, RingMarkKind.NotChecked)), Segment(1));

        var mark = Assert.Single(arcs, a => a.Kind == RingArcKind.NotChecked);
        Assert.Equal(3, mark.Sweep, 6);
        Assert.Equal(178.5, mark.Start + mark.Sweep, 6);
    }

    // @spec UI-113
    [Fact]
    public void A_mark_on_an_arc_shorter_than_3_degrees_covers_only_that_arc()
    {
        var arcs = Arcs(Segment(1, 0, false, new RingMark(0, 0.1, RingMarkKind.MatchedOnReread)), Segment(199));

        var mark = Assert.Single(arcs, a => a.Kind == RingArcKind.MatchedOnReread);
        Assert.Equal(0, mark.Start, 6);
        Assert.Equal(arcs[0].Sweep, mark.Sweep, 6);
    }

    // @spec UI-114
    [Fact]
    public void An_unreadable_items_whole_arc_is_in_the_problem_colour() =>
        AssertArcs(
            Arcs(Segment(1, 1, true, new RingMark(0, 1, RingMarkKind.NotChecked)), Segment(1)),
            new RingArc(0, 178.5, RingArcKind.Unreadable),
            new RingArc(180, 178.5, RingArcKind.Track));

    // @spec UI-115, UI-116
    [Fact]
    public void The_percentage_and_the_count_of_tracks_are_shown()
    {
        var main = Show(Ring(Segment(1))).Window.Main;

        Assert.Equal("41%", main.RingPercentText);
        Assert.Equal("5 of 15 tracks", main.RingCountText);
    }

    // @spec UI-116
    [Fact]
    public void A_disc_with_no_audio_tracks_counts_files() =>
        Assert.Equal("5 of 15 files", Show(Ring(Segment(1)), PartKind.AudioFiles).Window.Main.RingCountText);

    // @spec UI-117
    [Fact]
    public void With_no_ring_there_are_no_arcs_and_no_count()
    {
        var h = Show(Ring(Segment(1)));

        Show(h, null);

        Assert.Empty(h.Window.Main.RingArcs);
        Assert.Null(h.Window.Main.RingPercentText);
        Assert.Null(h.Window.Main.RingCountText);
    }

    // @spec UI-111, UI-112
    [Fact]
    public void The_window_is_told_when_the_arcs_change_and_not_otherwise()
    {
        var h = Show(Ring(Segment(1)));
        var raised = 0;
        h.Window.Main.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(MainViewModel.RingArcs) ? 1 : 0;

        Show(h, Ring(Segment(1)));
        Assert.Equal(0, raised);

        Show(h, Ring(Segment(1, 0.5)));
        Assert.Equal(1, raised);
    }

    // @spec UI-152
    [Fact]
    public void Each_kind_of_mark_is_drawn_in_its_own_colour_a_later_kind_over_an_earlier_one() =>
        Assert.Equal(
            new[]
            {
                RingArcKind.Track, RingArcKind.HardToReadPending, RingArcKind.MatchedOnReread, RingArcKind.ThreeReads,
                RingArcKind.Voted, RingArcKind.NotChecked, RingArcKind.Silence, RingArcKind.Rebuilt, RingArcKind.Rated2,
                RingArcKind.Rated3, RingArcKind.Rated4, RingArcKind.Rated5,
            },
            Arcs(Segment(1, 0, false,
                Enum.GetValues<RingMarkKind>().Reverse().Select(k => new RingMark(0.1, 0.1, k)).ToArray())).Select(a => a.Kind));
}
