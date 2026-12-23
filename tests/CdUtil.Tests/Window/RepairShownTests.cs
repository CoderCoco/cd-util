using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class RepairShownTests
{
    private static StageProgress Stage(bool repairing, RepairStatus repair = RepairStatus.NotNeeded) =>
        new(ReadStage.SecondRead, 0, 1, 1, 0, 1, repair, 1, 0, repairing) { Trying = repairing ? new RepairProgress(1, 2, 0.6) : null };

    private static MainViewModel Show(StageProgress stage, ItemView item)
    {
        var now = Views.Now("Album", new[] { item }) with
        {
            Stage = stage,
            Ring = new DiscRing(Array.Empty<RingSegment>(), 100, 1, 1),
        };
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = now });
        return h.Window.Main;
    }

    private static ItemView Differing() => Views.Track(1, "Song", ItemDisplayState.PlacedNotChecked) with
    {
        Verdict = new TrackVerdict(TrackVerdictKind.Differs),
        StillChecking = true,
    };

    // @spec UI-293
    [Fact]
    public void How_far_a_repair_has_got_is_given_only_while_one_is_tried()
    {
        Assert.Equal(0.6, Show(Stage(true), Differing()).RepairShare);
        Assert.Null(Show(Stage(false), Differing()).RepairShare);
    }

    // @spec UI-295
    [Fact]
    public void A_repair_that_worked_is_what_the_ring_says()
    {
        var rebuilt = new RebuiltInfo(7, 1234, new[] { new RecoveredRegion(10, 1) }, 0.999);
        var item = Views.Track(1, "Song", ItemDisplayState.Repaired) with { Rebuilt = rebuilt };

        var main = Show(Stage(false, RepairStatus.Rebuilt), item);

        Assert.Equal("Repaired\n1 track", main.RingPercentText);
        Assert.Null(main.RingCountText);
    }

    // @spec UI-296
    [Fact]
    public void A_track_a_repair_could_not_mend_says_it_was_not_changed()
    {
        var failed = Show(Stage(false, RepairStatus.NotYetPossible), Differing());
        Assert.EndsWith("A repair from other copies did not change it.", failed.Items[0].Hover);
        Assert.Null(failed.Items[0].RipText);

        var untried = Show(Stage(false), Differing());
        Assert.DoesNotContain("did not change", untried.Items[0].Hover);
    }
}
