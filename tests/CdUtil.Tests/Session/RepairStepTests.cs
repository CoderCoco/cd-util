using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class RepairStepTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("one");

    private static void Stage(SessionHarness h, bool repairing) => h.Pipeline(events => events.StageChanged(
        Disc.Id, new StageProgress(ReadStage.SecondRead, 0, 3, 3, 0, 1, RepairStatus.NotNeeded, 3, 0, repairing)));

    // @spec SES-236
    [Fact]
    public void A_repair_being_tried_is_the_current_step()
    {
        var h = SessionHarness.Reading(Disc);
        h.Pipeline(events => events.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 3, null), ReadPass.Second, 100));

        Stage(h, repairing: true);

        Assert.Equal(StepKind.Repairing, h.View.Now!.Step!.Kind);

        Stage(h, repairing: false);

        Assert.NotEqual(StepKind.Repairing, h.View.Now!.Step?.Kind);
    }
}
