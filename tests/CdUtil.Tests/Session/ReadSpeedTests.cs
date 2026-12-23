using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class ReadSpeedTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");
    private static readonly ReadSpeed Slow = new(4, 48, SlowReadReason.RereadingDamagedSpot);
    private static readonly ReadSpeed Fast = new(38, 48, null);

    private static SessionHarness Measured(TestDisc disc, ReadSpeed speed)
    {
        var h = SessionHarness.Reading(disc);
        h.Pipeline(p => p.ReadSpeedMeasured(disc.Id, speed));
        return h;
    }

    // @spec SES-140
    [Fact]
    public void The_now_view_carries_the_speed_maximum_and_reason_last_reported()
    {
        var h = Measured(Disc, Fast);
        Assert.Equal(Fast, h.View.Now!.Speed);

        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, Slow));

        Assert.Equal(Slow, h.View.Now!.Speed);
    }

    // @spec SES-286
    [Fact]
    public void A_speed_measured_above_the_stated_maximum_raises_it_and_it_does_not_fall_back()
    {
        var h = Measured(Disc, new ReadSpeed(30, 28, null, 40));
        Assert.Equal(30, h.View.Now!.Speed!.Maximum);
        Assert.Equal(30, h.View.Now!.Speeds!.Maximum);

        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(12, 28, null, 40)));

        Assert.Equal(30, h.View.Now!.Speed!.Maximum);
        Assert.Equal(30, h.View.Now!.Speeds!.Maximum);
    }

    // @spec SES-286
    [Fact]
    public void A_measurement_above_the_drives_best_raises_the_maximum_no_further_than_that()
    {
        var h = Measured(Disc, new ReadSpeed(90, 28, null, 40));

        Assert.Equal(40, h.View.Now!.Speed!.Maximum);
    }

    // @spec SES-286
    [Fact]
    public void A_drive_that_states_no_maximum_is_given_none_from_what_was_measured()
    {
        var h = Measured(Disc, new ReadSpeed(30, null, null, 40));

        Assert.Null(h.View.Now!.Speed!.Maximum);
        Assert.Null(h.View.Now!.Speeds!.Maximum);
    }

    // @spec SES-140
    [Fact]
    public void A_speed_reported_for_another_disc_is_not_shown()
    {
        var h = Measured(Disc, Fast);

        h.Pipeline(p => p.ReadSpeedMeasured(new DiscIdentity("disc-B"), Slow));

        Assert.Equal(Fast, h.View.Now!.Speed);
    }

    // @spec SES-141
    [Theory]
    [InlineData(WaitingReason.DriveDisconnected)]
    [InlineData(WaitingReason.DriveNotResponding)]
    [InlineData(WaitingReason.DiscRemoved)]
    [InlineData(WaitingReason.LocalDiskNearlyFull)]
    [InlineData(WaitingReason.WaitingForEncoding)]
    public void No_speed_is_given_while_reading_is_paused(WaitingReason reason)
    {
        var h = Measured(Disc, Fast);

        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        Assert.Null(h.View.Now!.Speed);

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        Assert.Equal(Fast, h.View.Now!.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_once_the_disc_is_taken_out()
    {
        var h = Measured(Disc, Fast);

        h.TakeOut();

        Assert.Null(h.View.Now?.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_once_the_drive_is_lost()
    {
        var h = Measured(Disc, Fast);

        h.LoseDrive();

        Assert.Null(h.View.Now?.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_once_reading_has_finished()
    {
        var h = Measured(Disc, Fast);

        h.ReadToEnd(Disc);

        Assert.Null(h.View.Now?.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_once_every_audio_track_has_been_read()
    {
        var disc = TestDisc.Both("disc-C");
        var h = Measured(disc, Fast);

        h.Change(disc, e => e with
        {
            Parts = e.Parts.Select(p => p.Kind == PartKind.AudioTracks
                ? p with { Items = p.Items.Select(i => i with { State = ItemState.Read }).ToList() }
                : p).ToList(),
        });

        Assert.Null(h.View.Now!.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_while_files_are_being_copied()
    {
        var disc = TestDisc.Both("disc-C");
        var h = Measured(disc, Fast);
        var file = disc.Parts.Single(p => p.Kind == PartKind.AudioFiles).Items[0];

        h.Pipeline(p => p.ItemProgress(new ItemRef(disc.Id, PartKind.AudioFiles, null, file.DiscPath), ReadPass.First, 10));

        Assert.Null(h.View.Now!.Speed);
    }

    // @spec SES-141
    [Fact]
    public void No_speed_is_given_for_a_disc_whose_files_are_copied()
    {
        var disc = TestDisc.FileDisc("disc-F");
        var h = Measured(disc, Fast);

        Assert.Null(h.View.Now!.Speed);
    }
}
