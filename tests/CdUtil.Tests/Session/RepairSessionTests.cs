using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

public class RepairSessionTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    private static StageProgress At(
        ReadStage stage, int round = 0, RepairStatus repair = RepairStatus.NotNeeded, int done = 0, int left = 0) =>
        new(stage, round, TracksRead: 1, TracksTotal: 3, TracksLeft: 2, UnsettledSpots: 37, repair,
            ReadsDone: done, ReadsLeft: left, Repairing: false);

    private static void Report(SessionHarness h, StageProgress progress) =>
        h.Pipeline(p => p.StageChanged(Disc.Id, progress));

    // @spec SES-167
    [Fact]
    public void Time_left_is_for_the_stage_from_the_average_read_and_waits_for_15_seconds()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, At(ReadStage.FirstRead, done: 0, left: 40));
        h.Advance(Seconds(10));
        Report(h, At(ReadStage.FirstRead, done: 10, left: 30));
        Assert.Null(h.View.Now!.Figures!.TimeLeft);

        h.Advance(Seconds(10));
        Report(h, At(ReadStage.FirstRead, done: 20, left: 20));

        Assert.Equal(20, h.View.Now!.Figures!.TimeLeft!.Value.TotalSeconds, 3);
        Assert.False(h.View.Now!.Figures!.TimeLeftIsAtMost);
    }

    // @spec SES-167
    [Fact]
    public void In_the_rounds_the_time_left_is_at_most_and_is_shown_however_long()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(600));
        Report(h, At(ReadStage.Rounds, 1, done: 0, left: 1003));
        h.Advance(Seconds(30));

        Report(h, At(ReadStage.Rounds, 1, done: 3, left: 1000));

        Assert.Equal(10_000, h.View.Now!.Figures!.TimeLeft!.Value.TotalSeconds, 3);
        Assert.True(h.View.Now!.Figures!.TimeLeftIsAtMost);
    }

    // @spec SES-224
    [Fact]
    public void No_time_left_is_given_while_only_spots_that_stall_the_drive_are_left()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, At(ReadStage.Rounds, 1, done: 0, left: 1003));
        h.Advance(Seconds(30));

        Report(h, At(ReadStage.Rounds, 1, done: 3, left: 1000) with { OnlyStallingSpots = true });

        Assert.Null(h.View.Now!.Figures!.TimeLeft);
    }

    // @spec SES-216
    [Fact]
    public void Repair_is_on_by_default_and_a_change_is_remembered_and_takes_effect_from_the_next_disc()
    {
        Assert.True(new AppSettings(null, null, null, true, true).Repair);
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);
        Assert.True(h.View.Repair);

        h.Act(() => h.Session.SetRepairAsync(false, None));

        Assert.False(h.View.Repair);
        Assert.False(h.Settings.Current!.Repair);
        Assert.True(h.Records.Get(first.Id)!.RepairOn);

        h.Named(first);
        h.ReadToEnd(first);
        h.TakeOut();
        h.Insert(second);

        Assert.True(h.Records.Get(first.Id)!.RepairOn);
        Assert.False(h.Records.Get(second.Id)!.RepairOn);
    }

    // @spec SES-283
    [Fact]
    public void Using_the_card_is_on_by_default_and_a_change_is_remembered()
    {
        Assert.True(new AppSettings(null, null, null, true, true).RepairOnCard);
        var h = SessionHarness.Reading(Disc);
        Assert.True(h.View.RepairOnCard);

        h.Act(() => h.Session.SetRepairOnCardAsync(false, None));

        Assert.False(h.View.RepairOnCard);
        Assert.False(h.Settings.Current!.RepairOnCard);
        Assert.True(h.Settings.Current!.Repair);
    }

    // @spec SES-217
    [Fact]
    public void The_disc_being_read_shows_its_stage_and_what_is_left()
    {
        var h = SessionHarness.Reading(Disc);
        var progress = At(ReadStage.Rounds, 2);
        var changes = h.Events.ViewChanges;

        Report(h, progress);

        Assert.True(h.Events.ViewChanges > changes);
        Assert.Equal(progress, h.View.Now!.Stage);
    }

    // @spec SES-218
    [Theory]
    [InlineData(RepairStatus.NotNeeded)]
    [InlineData(RepairStatus.Rebuilt)]
    [InlineData(RepairStatus.NotYetPossible)]
    [InlineData(RepairStatus.NotAvailable)]
    public void The_outcome_of_the_last_repair_try_is_provided(RepairStatus status)
    {
        var h = SessionHarness.Reading(Disc);

        Report(h, At(ReadStage.SecondRead, repair: status));

        Assert.Equal(status, h.View.Now!.Stage!.Repair);
    }

    // @spec SES-219
    [Fact]
    public void Stopping_here_is_offered_after_the_first_read_and_until_reading_ends()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, At(ReadStage.FirstRead));
        Assert.False(h.View.Now!.CanStopHere);

        Report(h, At(ReadStage.SecondRead));
        Assert.True(h.View.Now!.CanStopHere);
        Report(h, At(ReadStage.Rounds, 3));
        Assert.True(h.View.Now!.CanStopHere);

        h.ReadToEnd(Disc);
        Assert.False(h.View.Now!.CanStopHere);
    }

    // @spec SES-220
    [Fact]
    public void Stopping_here_asks_the_pipeline_to_end_reading_and_completion_follows_as_usual()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, At(ReadStage.Rounds, 1));

        h.Act(() => h.Session.StopHereAsync(None));

        Assert.Equal(Disc.Id, Assert.Single(h.Rip.EndedEarly));
    }

    // @spec SES-221
    [Fact]
    public void A_rebuilt_track_does_not_need_checking()
    {
        var h = SessionHarness.Reading(Disc);
        var rebuilt = new RebuiltInfo(7, 12, new[] { new RecoveredRegion(75, 3) }, 0.99);
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { State = ItemState.Placed, Rebuilt = rebuilt } : i).ToList(),
            }).ToList(),
        });

        Report(h, At(ReadStage.SecondRead, repair: RepairStatus.Rebuilt));

        var track = h.View.Now!.Items[0];
        Assert.NotEqual(ItemDisplayState.Flagged, track.State);
        Assert.NotEqual(ItemDisplayState.PlacedNotChecked, track.State);
        Assert.Equal(rebuilt, track.Rebuilt);
    }

    // @spec UI-230
    [Fact]
    public void A_placed_track_still_being_checked_is_passed_on_as_such()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { State = ItemState.Placed, StillChecking = true } : i).ToList(),
            }).ToList(),
        });

        Report(h, At(ReadStage.SecondRead));

        Assert.True(h.View.Now!.Items[0].StillChecking);
        Assert.False(h.View.Now!.Items[1].StillChecking);
    }

    // @spec RIP-204
    [Fact]
    public void Forgetting_an_unfinished_disc_flags_what_was_not_settled()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record());
        h.Start();

        h.Act(() => h.Session.ForgetDiscAsync(Disc.Id, None));

        Assert.Equal(Disc.Id, Assert.Single(h.Rip.FlaggedUnsettled));
    }
}
