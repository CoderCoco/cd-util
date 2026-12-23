using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Where the drive is, after the first read has left every track read.</summary>
public class StagePositionTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness At(ReadStage stage)
    {
        var h = SessionHarness.Reading(Disc);
        h.Records.Mutate(Disc.Id, e => e.Move(ItemState.Pending, ItemState.Read).Move(ItemState.Reading, ItemState.Read));
        h.Pipeline(p => p.StageChanged(Disc.Id, new StageProgress(
            stage, 1, TracksRead: 3, TracksTotal: 3, TracksLeft: 2, UnsettledSpots: 4, RepairStatus.NotNeeded,
            ReadsDone: 0, ReadsLeft: 4, Repairing: false)));
        return h;
    }

    // @spec SES-172, SES-176
    [Fact]
    public void The_second_read_gives_its_position_and_step()
    {
        var h = At(ReadStage.SecondRead);

        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 2, null), ReadPass.Second, 50));

        Assert.Equal(TestDisc.TrackSectors + TestDisc.TrackSectors / 2, h.View.Now!.Figures!.PositionSectors);
        Assert.Equal(StepKind.Checking, h.View.Now!.Step!.Kind);
    }

    // @spec SES-172, SES-176
    [Fact]
    public void A_round_gives_the_spot_being_read_again()
    {
        var h = At(ReadStage.Rounds);

        h.Pipeline(p => p.ActivityReported(
            Disc.Id, new Activity(ActivityKind.ReReadStarting, 2, 100, Attempt: 2, AttemptLimit: 8)));

        Assert.Equal(TestDisc.TrackSectors + 100, h.View.Now!.Figures!.PositionSectors);
        Assert.Equal(StepKind.ReReading, h.View.Now!.Step!.Kind);
        Assert.Equal(100, h.View.Now!.Step!.PositionSectors);
    }
}
