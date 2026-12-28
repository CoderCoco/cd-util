using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>What Session says while the drive is stuck and nothing is being read.</summary>
public class CurrentStepTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static TimeSpan Seconds(double n) => TimeSpan.FromSeconds(n);

    private static void Progress(SessionHarness h, int track, double percent, ReadPass pass = ReadPass.First) =>
        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, track, null), pass, percent));

    private static void Report(SessionHarness h, Activity activity) =>
        h.Pipeline(p => p.ActivityReported(Disc.Id, activity));

    private static void PassStarted(SessionHarness h, int track = 1, ReadPass pass = ReadPass.First) =>
        Report(h, new Activity(ActivityKind.PassStarted, track, Pass: pass));

    private static Activity Retrying(int attempt = 2, bool further = false) =>
        new(ActivityKind.UnreadableRetrying, 1, 540, Attempt: attempt, AttemptLimit: 9, FurtherRetry: further);

    private static readonly Activity ReRead = new(ActivityKind.ReReadStarting, 1, 540, Attempt: 3, AttemptLimit: 8);

    private static void Speed(SessionHarness h, double speed) =>
        h.Pipeline(p => p.ReadSpeedMeasured(Disc.Id, new ReadSpeed(speed, 48, null, 40)));

    private static ReadSpeed Zero(SlowReadReason reason) => new(0, 48, reason, 40);

    private static CurrentStep? Step(SessionHarness h) => h.View.Now!.Step;

    private static (double Seconds, double Speed, bool Rereading)[] History(SessionHarness h, DateTimeOffset from) =>
        h.View.Now!.Speeds!.Samples.Select(s => ((s.Time - from).TotalSeconds, s.Speed, s.Rereading)).ToArray();

    // ---- speed while nothing is read ----

    // @spec SES-174
    [Fact]
    public void With_no_speed_since_reading_started_five_seconds_ago_the_speed_is_zero_and_the_drive_struggling()
    {
        var h = SessionHarness.Reading(Disc);
        h.Advance(Seconds(4.9));
        Assert.Null(h.View.Now!.Speed);

        h.Advance(Seconds(0.1));

        Assert.Equal(new ReadSpeed(0, null, SlowReadReason.StrugglingToReadSpot), h.View.Now!.Speed);
    }

    // @spec SES-174
    [Fact]
    public void Five_seconds_after_the_last_speed_it_is_zero_with_the_maxima_last_reported()
    {
        var h = SessionHarness.Reading(Disc);
        Speed(h, 30);
        h.Advance(Seconds(4.9));
        Assert.Equal(30, h.View.Now!.Speed!.Current);

        h.Advance(Seconds(0.1));
        Assert.Equal(Zero(SlowReadReason.StrugglingToReadSpot), h.View.Now!.Speed);

        Speed(h, 12);
        Assert.Equal(12, h.View.Now!.Speed!.Current);
    }

    // @spec SES-174
    [Theory]
    [InlineData(ActivityKind.PassesDiffer, SlowReadReason.RereadingDamagedSpot)]
    [InlineData(ActivityKind.ReReadStarting, SlowReadReason.RereadingDamagedSpot)]
    [InlineData(ActivityKind.UnreadableRetrying, SlowReadReason.StrugglingToReadSpot)]
    [InlineData(ActivityKind.SpotSettled, SlowReadReason.StrugglingToReadSpot)]
    public void The_reason_follows_the_latest_activity_for_the_track(ActivityKind kind, SlowReadReason reason)
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);
        Speed(h, 30);
        Report(h, new Activity(ActivityKind.PassesDiffer, 1, 540));
        Report(h, new Activity(kind, 1, 540));
        Report(h, new Activity(ActivityKind.SpeedChanged));
        h.Advance(Seconds(6));

        Assert.Equal(Zero(reason), h.View.Now!.Speed);
    }

    // @spec SES-174
    [Fact]
    public void No_speed_is_given_while_paused_and_the_five_seconds_start_again_on_resuming()
    {
        var h = SessionHarness.Reading(Disc);
        Speed(h, 30);
        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveNotResponding));
        h.Advance(Seconds(60));
        Assert.Null(h.View.Now!.Speed);

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        h.Advance(Seconds(4));

        Assert.Equal(30, h.View.Now!.Speed!.Current);
    }

    // @spec SES-175
    [Fact]
    public void The_history_has_a_zero_every_two_seconds_since_the_last_speed()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        Speed(h, 30);
        h.Advance(Seconds(7));

        Assert.Equal(new[] { (0d, 30d, false), (2d, 0d, false), (4d, 0d, false), (6d, 0d, false) }, History(h, start));
    }

    // @spec SES-175
    [Fact]
    public void The_history_has_zeros_since_reading_started_marked_re_reading_where_that_is_the_reason()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        PassStarted(h);
        Report(h, ReRead);
        h.Advance(Seconds(5));

        Assert.Equal(new[] { (2d, 0d, true), (4d, 0d, true) }, History(h, start));
    }

    // @spec SES-175
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_zeros_of_a_stall_stay_in_the_history_after_it(bool endedByAPause)
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        Speed(h, 30);
        h.Advance(Seconds(7));

        if (endedByAPause)
        {
            h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveNotResponding));
        }
        else
        {
            Speed(h, 20);
        }

        var zeros = new[] { (0d, 30d, false), (2d, 0d, false), (4d, 0d, false), (6d, 0d, false) };
        Assert.Equal(endedByAPause ? zeros : zeros.Append((7d, 20d, false)), History(h, start));
    }

    // @spec SES-175
    [Fact]
    public void Speeds_arriving_often_enough_add_no_zeros()
    {
        var h = SessionHarness.Reading(Disc);
        Speed(h, 30);
        h.Advance(Seconds(4));
        Speed(h, 31);
        h.Advance(Seconds(4));

        Assert.Equal(new[] { 30d, 31d }, h.View.Now!.Speeds!.Samples.Select(s => s.Speed));
    }

    // ---- the current step ----

    // @spec SES-176
    [Fact]
    public void A_track_is_being_read_for_the_first_time_or_checked_since_the_latest_report()
    {
        var h = SessionHarness.Reading(Disc);
        var start = h.Clock.Now;
        PassStarted(h);
        h.Advance(Seconds(7));

        Assert.Equal(new CurrentStep(StepKind.FirstRead, 1, null, null, null, start, start + Seconds(7)), Step(h));

        Progress(h, 2, 50, ReadPass.Second);

        // A read says how far into the track it has got.
        var half = Disc.Description.TableOfContents.Value!.Tracks.Single(t => t.Number == 2).LengthSectors / 2;
        Assert.Equal(new CurrentStep(StepKind.Checking, 2, half, null, null, start + Seconds(7), start + Seconds(7)), Step(h));
    }

    // @spec SES-176
    [Theory]
    [InlineData(ActivityKind.UnreadableRetrying, StepKind.Retrying)]
    [InlineData(ActivityKind.ReReadStarting, StepKind.ReReading)]
    public void A_retry_or_a_re_read_gives_the_position_attempt_and_limit(ActivityKind kind, StepKind step)
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);
        h.Advance(Seconds(3));
        var since = h.Clock.Now;
        Report(h, new Activity(kind, 1, 540, Attempt: 3, AttemptLimit: 9));
        Report(h, new Activity(ActivityKind.SpeedChanged));
        h.Advance(Seconds(12));

        Assert.Equal(new CurrentStep(step, 1, 540, 3, 9, since, since + Seconds(12)), Step(h));
    }

    // @spec SES-176
    [Fact]
    public void A_further_retry_keeps_the_attempt_number_current()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, Retrying());
        h.Advance(Seconds(4));
        Report(h, Retrying(3, further: true));

        Assert.Equal((3, h.Clock.Now), (Step(h)!.Attempt, Step(h)!.Since));
    }

    // @spec SES-176
    [Theory]
    [InlineData(ActivityKind.SpotRead)]
    [InlineData(ActivityKind.SpotSettled)]
    [InlineData(ActivityKind.DisagreementRecorded)]
    [InlineData(ActivityKind.RegionSkipped)]
    [InlineData(null)]
    public void Once_the_spot_is_dealt_with_the_step_is_the_pass_again(ActivityKind? end)
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);
        Report(h, Retrying());

        if (end is { } kind)
        {
            Report(h, new Activity(kind, 1, 540));
        }
        else
        {
            Progress(h, 1, 40);
        }

        var length = Disc.Description.TableOfContents.Value!.Tracks.Single(t => t.Number == 1).LengthSectors;
        Assert.Equal(
            (StepKind.FirstRead, 1, end is null ? (int?)(int)(length * 0.4) : null),
            (Step(h)!.Kind, Step(h)!.TrackNumber!.Value, Step(h)!.PositionSectors));
    }

    // @spec SES-176
    [Theory]
    [InlineData(WaitingReason.DriveDisconnected, StepKind.WaitingForDrive)]
    [InlineData(WaitingReason.DriveNotResponding, StepKind.WaitingForDrive)]
    [InlineData(WaitingReason.LocalDiskNearlyFull, StepKind.WaitingForLocalDisk)]
    [InlineData(WaitingReason.WaitingForEncoding, StepKind.WaitingForConversion)]
    public void A_wait_is_the_step_since_it_began_and_reading_is_the_step_since_it_resumed(WaitingReason reason, StepKind step)
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);
        h.Advance(Seconds(10));
        var since = h.Clock.Now;
        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        h.Advance(Seconds(30));

        Assert.Equal((step, since), (Step(h)!.Kind, Step(h)!.Since));

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        Assert.Equal((StepKind.FirstRead, h.Clock.Now), (Step(h)!.Kind, Step(h)!.Since));
    }

    // @spec SES-176
    [Fact]
    public void A_disc_held_for_room_is_waiting_for_the_save_drive()
    {
        var h = SessionHarness.Started();
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);
        var since = h.Clock.Now;
        h.Insert(Disc);
        h.Advance(Seconds(30));

        Assert.Equal(new CurrentStep(StepKind.WaitingForSaveDrive, null, null, null, null, since, since + Seconds(30)), Step(h));
    }

    // @spec SES-177
    [Fact]
    public void There_is_no_step_once_reading_has_ended()
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);
        h.ReadToEnd(Disc);

        Assert.Null(h.View.Now?.Step);
    }

    // ---- the activity list ----

    // @spec SES-156
    [Fact]
    public void Re_reads_and_further_retries_add_no_activity_entry()
    {
        var h = SessionHarness.Reading(Disc);
        Report(h, Retrying());
        Report(h, ReRead);
        Report(h, Retrying(3, further: true));

        Assert.Equal(new[] { Retrying() }, h.View.Activities!.Select(a => a.Activity));
    }

    // @spec SES-178
    [Theory]
    [InlineData(ActivityKind.ReadingBySector, StepKind.ReadingBySector)]
    [InlineData(ActivityKind.TryingSilenceAgain, StepKind.TryingSilenceAgain)]
    public void A_silent_stretch_the_pipeline_reports_is_the_step_until_something_later(ActivityKind kind, StepKind step)
    {
        var h = SessionHarness.Reading(Disc);
        PassStarted(h);

        Report(h, new Activity(kind, 1, 540));

        Assert.Equal((step, 1, 540), (Step(h)!.Kind, Step(h)!.TrackNumber!.Value, Step(h)!.PositionSectors!.Value));
        Report(h, new Activity(ActivityKind.PassesDiffer, 1, 1040));
        Assert.Equal(StepKind.FirstRead, Step(h)!.Kind);

        Report(h, new Activity(kind, 1, 540));
        Progress(h, 1, 10);
        Assert.Equal(StepKind.FirstRead, Step(h)!.Kind);
    }

    // @spec SES-156, SES-178
    [Fact]
    public void Reports_of_a_silent_stretch_add_no_activity_entry()
    {
        var h = SessionHarness.Reading(Disc);

        Report(h, new Activity(ActivityKind.ReadingBySector, 1, 540));
        Report(h, new Activity(ActivityKind.TryingSilenceAgain, 1, 540));

        Assert.Empty(h.View.Activities ?? Array.Empty<TimedActivity>());
    }
}
