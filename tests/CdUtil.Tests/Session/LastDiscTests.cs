using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The disc that left the drive, kept on view until another goes in.</summary>
public class LastDiscTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");
    private static readonly TestDisc Other = TestDisc.AudioCd("disc-B");

    private static SessionHarness Read()
    {
        var h = SessionHarness.Reading(Disc);
        h.Named(Disc);
        h.ReadToEnd(Disc);
        return h;
    }

    private static SessionHarness ReadAndOut()
    {
        var h = Read();
        h.TakeOut();
        return h;
    }

    // @spec SES-320, SES-321
    [Fact]
    public void The_disc_that_left_is_provided_with_when_it_came_out()
    {
        var h = SessionHarness.Reading(Disc);
        h.Named(Disc);
        Assert.Null(h.View.LastDisc);
        h.ReadToEnd(Disc);
        Assert.Null(h.View.LastDisc);
        h.Advance(TimeSpan.FromSeconds(3));
        var removed = h.Clock.Now;

        h.TakeOut();
        h.Advance(TimeSpan.FromMinutes(10));

        var last = h.View.LastDisc!;
        Assert.Null(h.View.Now);
        Assert.Equal(Disc.Id, last.Entry.Disc);
        Assert.Equal(removed, last.CameOut);
        Assert.NotEmpty(last.Entry.Items);
        Assert.NotNull(last.Entry.Ring);
        Assert.NotNull(last.Entry.Map);
        Assert.Null(last.Figures.TimeLeft);
    }

    // @spec SES-320
    [Fact]
    public void Another_disc_going_in_takes_its_place()
    {
        var h = ReadAndOut();

        h.Insert(Other);

        Assert.Null(h.View.LastDisc);
    }

    // @spec SES-321
    [Fact]
    public void A_lost_drive_gives_no_time()
    {
        var h = Read();

        h.LoseDrive();

        Assert.Null(h.View.LastDisc!.CameOut);
    }

    // @spec SES-322, SES-321
    [Fact]
    public void After_starting_the_newest_finished_disc_is_the_last_one()
    {
        var h = ReadAndOut();
        h.CompleteDisc(Disc);

        h.Restart();

        Assert.Equal(Disc.Id, h.View.LastDisc!.Entry.Disc);
        Assert.Null(h.View.LastDisc.CameOut);
        Assert.Empty(h.View.LastDisc.Speeds.Samples);
    }

    // @spec SES-323
    [Fact]
    public void A_disc_with_no_record_leaves_no_last_disc()
    {
        var h = ReadAndOut();
        h.CompleteDisc(Disc);

        h.Insert(TestDisc.Unclaimed("disc-C", "Unrecognised disc layout"));
        h.TakeOut();

        Assert.Null(h.View.LastDisc);
    }

    // @spec SES-320
    [Fact]
    public void A_disc_that_is_forgotten_is_not_kept_on_view()
    {
        var h = SessionHarness.Reading(Disc);
        h.EndReading(Disc, DiscReadEnd.GaveUp);
        h.TakeOut();
        Assert.Equal(Disc.Id, h.View.LastDisc!.Entry.Disc);

        h.Act(() => h.Session.ForgetDiscAsync(Disc.Id, CancellationToken.None));

        Assert.Null(h.View.LastDisc);
    }

    // @spec SES-324
    [Fact]
    public void Time_and_extra_reads_are_those_of_the_rip_figures()
    {
        var h = ReadAndOut();
        h.Change(Disc, e => e with
        {
            RipFigures = new RipFigures(TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(5), 640, 0, 62, 10),
        });

        var last = h.View.LastDisc!;

        Assert.Equal(TimeSpan.FromMinutes(9), last.Figures.TimeSpent);
        Assert.Equal(TimeSpan.FromMinutes(5), last.Figures.ReReading);
        Assert.Equal(640, last.Figures.ExtraReads);
    }

    // @spec SES-325
    [Fact]
    public void The_speeds_are_kept_as_they_stood()
    {
        var h = SessionHarness.Reading(Disc);
        h.Named(Disc);
        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(8, 24, null, 40)));
        var at = h.View.Now!.Speeds!.Samples[^1].Time;
        h.ReadToEnd(Disc);
        h.TakeOut();

        h.Advance(TimeSpan.FromMinutes(20));

        var speeds = h.View.LastDisc!.Speeds;
        Assert.Equal(8, Assert.Single(speeds.Samples).Speed);
        Assert.Equal(at, speeds.AsOf);
    }
}
