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

    private static StageProgress Stage(ReadStage stage, bool repairing = false) => new(
        stage, 1, TracksRead: 3, TracksTotal: 3, TracksLeft: 2, UnsettledSpots: 4, RepairStatus.NotNeeded,
        ReadsDone: 0, ReadsLeft: 4, Repairing: repairing);

    private static void Measure(SessionHarness h, long readAgain = 0)
        => h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(4, 24, null) { ReadAgainBytes = readAgain }));

    // @spec SES-140, SES-222
    [Theory]
    [InlineData(ReadStage.FirstRead, true)]
    [InlineData(ReadStage.SecondRead, true)]
    [InlineData(ReadStage.Rounds, true)]
    [InlineData(ReadStage.Finish, false)]
    public void A_speed_is_given_in_every_stage_that_reads_the_drive(ReadStage stage, bool reading)
    {
        var h = stage == ReadStage.FirstRead ? SessionHarness.Reading(Disc) : At(stage);
        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(stage)));

        Measure(h);

        Assert.Equal(reading ? 4 : null, h.View.Now!.Speed?.Current);
    }

    // @spec SES-222
    [Theory]
    [InlineData(ReadStage.FirstRead)]
    [InlineData(ReadStage.SecondRead)]
    [InlineData(ReadStage.Rounds)]
    public void No_speed_is_given_while_a_repair_is_worked_out_nor_until_the_next_one_measured(ReadStage stage)
    {
        var h = At(stage);
        Measure(h);

        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(stage, repairing: true)));
        h.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(h.View.Now!.Speed);

        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(stage)));
        Assert.Null(h.View.Now!.Speed);
    }

    // @spec SES-223
    [Fact]
    public void The_audio_read_again_is_given_once_the_first_read_is_over()
    {
        var h = SessionHarness.Reading(Disc);
        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(ReadStage.FirstRead)));
        Measure(h);
        Assert.Null(h.View.Now!.Figures!.AudioBytesReadAgain);

        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(ReadStage.SecondRead)));
        Assert.Equal(0, h.View.Now!.Figures!.AudioBytesReadAgain);
        Measure(h, readAgain: 5_000_000);
        Assert.Equal(5_000_000, h.View.Now!.Figures!.AudioBytesReadAgain);

        h.Pipeline(p => p.StageChanged(Disc.Id, Stage(ReadStage.Rounds, repairing: true)));
        Assert.Equal(5_000_000, h.View.Now!.Figures!.AudioBytesReadAgain);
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
