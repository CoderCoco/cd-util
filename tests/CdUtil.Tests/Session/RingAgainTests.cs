using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Session;

public class RingAgainTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("one");

    private static void Stage(SessionHarness h, ReadStage stage, int round = 0) => h.Pipeline(events => events.StageChanged(
        Disc.Id, new StageProgress(stage, round, 3, 3, 1, 1, RepairStatus.NotNeeded, 0, 1, false)));

    private static void Progress(SessionHarness h, int track, ReadPass pass, double percent) => h.Pipeline(events =>
        events.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, track, null), pass, percent));

    private static void Set(SessionHarness h, int track, ItemState state, bool checking) => h.Change(Disc, e => e with
    {
        Parts = e.Parts.Select(p => p with
        {
            Items = p.Items.Select(i => i.TrackNumber == track ? i with { State = state, StillChecking = checking } : i).ToList(),
        }).ToList(),
    });

    private static RingSegment Segment(SessionHarness h, int track) => h.View.Now!.Ring!.Segments[track - 1];

    // @spec SES-162
    [Fact]
    public void The_first_read_fills_a_track_from_empty_to_full()
    {
        var h = SessionHarness.Reading(Disc);
        Set(h, 1, ItemState.Reading, false);
        Stage(h, ReadStage.FirstRead);

        Progress(h, 1, ReadPass.First, 50);
        Assert.Equal(0.5, Segment(h, 1).Filled, 3);

        Set(h, 1, ItemState.Read, true);
        Progress(h, 2, ReadPass.First, 10);
        Assert.Equal(1, Segment(h, 1).Filled, 3);
        Assert.Null(Segment(h, 1).Again);
    }

    // @spec SES-234
    [Fact]
    public void Only_a_track_still_being_checked_is_shown_as_read_again()
    {
        var h = SessionHarness.Reading(Disc);
        Set(h, 1, ItemState.Placed, false);
        Set(h, 2, ItemState.Placed, true);
        Set(h, 3, ItemState.Placed, true);

        Stage(h, ReadStage.SecondRead);
        Progress(h, 2, ReadPass.Second, 40);

        Assert.Null(Segment(h, 1).Again);
        Assert.Equal(0.4, Segment(h, 2).Again!.Value, 3);
        Assert.Equal(0, Segment(h, 3).Again);

        // Reading the next does not take back what this one had got to.
        Progress(h, 3, ReadPass.Second, 20);
        Assert.Equal(0.4, Segment(h, 2).Again!.Value, 3);
    }

    // @spec SES-235
    [Fact]
    public void In_the_rounds_it_fills_as_the_tries_are_used_and_never_falls_back()
    {
        var h = SessionHarness.Reading(Disc);
        Set(h, 2, ItemState.Placed, true);

        Stage(h, ReadStage.Rounds, 4);
        Assert.Equal(3.0 / 8, Segment(h, 2).Again!.Value, 3);

        // The spots that stall the drive start their own rounds from one.
        Stage(h, ReadStage.Rounds, 1);
        Assert.Equal(3.0 / 8, Segment(h, 2).Again!.Value, 3);
    }

    // @spec UI-259
    [Fact]
    public void A_track_read_again_is_drawn_faint_and_filled_over()
    {
        var segment = new RingSegment(1, 1, Array.Empty<RingMark>(), false) { Again = 0.5 };

        var arcs = RingGeometry.Arcs(new DiscRing(new[] { segment }, 100, 1, 1));

        Assert.Equal(new[] { RingArcKind.AgainWaiting, RingArcKind.Again }, arcs.Select(a => a.Kind));
        Assert.Equal(180, arcs[1].Sweep, 3);
    }
}
