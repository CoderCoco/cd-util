using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The pieces saying what the app is doing this moment.</summary>
public class CurrentStepTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

    private static CurrentStep Step(StepKind kind, double seconds = 0, int? attempt = null, int? limit = null, int? position = null) =>
        new(kind, 3, position ?? (attempt is null ? null : 13050), attempt, limit, Since, Since.AddSeconds(seconds));

    private static void Show(WindowHarness h, CurrentStep? step, bool beingRead = true, ReadSpeed? speed = null) => h.Show(Views.MainView() with
    {
        DiscBeingRead = beingRead,
        Now = Views.Now("Album", Views.Track(3, "Third", ItemDisplayState.Reading, 10)) with { Step = step, Speed = speed },
    });

    private static WindowHarness Showing(CurrentStep? step)
    {
        var h = new WindowHarness();
        Show(h, step);
        return h;
    }

    private static StepCard Card(CurrentStep step) => Showing(step).Window.Main.Step!;

    // @spec UI-131, UI-143, UI-579, UI-580, UI-581
    [Theory]
    [InlineData(StepKind.FirstRead, "Reading for the first time", null, null)]
    [InlineData(StepKind.Checking, "Checking against the first read", null, "Anything that differs is read again later.")]
    [InlineData(StepKind.Retrying, "Waiting for the drive to read a spot", null, null)]
    [InlineData(StepKind.ReReading, "Re-reading a damaged spot", null,
        "Stops once reads agree. If they never do, the spot is marked for you to check.")]
    [InlineData(StepKind.ReadingBySector, "Reading a spot one small piece at a time", null,
        "A piece it still can't get is left silent and marked for you to check.")]
    [InlineData(StepKind.TryingSilenceAgain, "Trying again for missing audio", null,
        "Keeps the audio only if two reads agree; otherwise the silence stays.")]
    [InlineData(StepKind.Repairing, "Working out a repair", "The drive is not needed for this.", null)]
    [InlineData(StepKind.WaitingForDrive, "Waiting for the drive to come back", null, "Carries on when the drive answers again.")]
    [InlineData(StepKind.WaitingForSaveDrive, "Waiting for room on the save drive", null, "Goes ahead once there is room on it.")]
    [InlineData(StepKind.WaitingForLocalDisk, "Waiting for room on this computer's disk", null,
        "Carries on by itself once there is room.")]
    [InlineData(StepKind.WaitingForConversion, "Waiting for conversion to catch up", null, "Carries on by itself once there is room.")]
    public void Each_step_has_a_headline_and_says_only_what_the_app_does_next(StepKind kind, string headline, string? note, string? next)
    {
        var card = Card(Step(kind));

        Assert.Equal((headline, note, next), (card.Headline, card.Note, card.Next));
    }

    // @spec UI-148
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void Starting_over_waits_for_the_drive_and_then_reads_again(double seconds)
    {
        var card = Card(Step(StepKind.StartingOver, seconds));

        Assert.Equal("Starting this disc over", card.Headline);
        Assert.Equal("Waiting for the drive to finish what it is doing.", card.Note);
        Assert.Equal("Reads the disc again from the beginning.", card.Next);
    }

    // @spec UI-578
    [Theory]
    [InlineData(StepKind.FirstRead, 5460, "Track 3, at 1:12")]
    [InlineData(StepKind.FirstRead, null, null)]
    [InlineData(StepKind.ReReading, null, null)]
    [InlineData(StepKind.ReReading, 13050, "Track 3, at 2:54.0")]
    public void The_place_is_said_only_where_there_is_a_position_the_tracks_do_not_show(StepKind kind, int? position, string? where) =>
        Assert.Equal(where, Card(Step(kind, position: position)).Where);

    // @spec UI-578
    [Fact]
    public void A_step_of_no_track_has_no_place() =>
        Assert.Null(Card(new CurrentStep(StepKind.Repairing, null, null, null, null, Since, Since)).Where);

    // @spec UI-604
    [Theory]
    [InlineData(StepKind.FirstRead, null, 0, "Copying the audio from the disc")]
    [InlineData(StepKind.FirstRead, 5460, 0, "Track 3, at 1:12")]
    [InlineData(StepKind.Checking, null, 0, "Reading it again to compare")]
    [InlineData(StepKind.Checking, 5460, 0, "Track 3, at 1:12")]
    [InlineData(StepKind.ReReading, 13050, 23, "Track 3, at 2:54.0 · try 4 of 8 · 23 s")]
    [InlineData(StepKind.ReadingBySector, 13050, 0, "Track 3, at 2:54.0")]
    [InlineData(StepKind.WaitingForDrive, null, 0, "Carries on when the drive answers")]
    [InlineData(StepKind.StartingOver, null, 0, "Waiting for the drive to finish")]
    public void Every_step_has_one_line_under_its_headline(StepKind kind, int? position, double seconds, string line) =>
        Assert.Equal(line, Card(Step(kind, seconds, kind == StepKind.ReReading ? 4 : null, kind == StepKind.ReReading ? 8 : null, position)).Line);

    // @spec UI-582, UI-604
    [Fact]
    public void A_read_slowed_by_the_app_says_so_on_that_line()
    {
        var h = new WindowHarness();

        Show(h, Step(StepKind.Checking), speed: new ReadSpeed(4, 48, SlowReadReason.SlowedAfterReadProblem));

        Assert.EndsWith("Slowed down after a read problem on this disc", h.Window.Main.Step!.Line);
    }

    // @spec UI-130
    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(7, "0:00.0")]
    [InlineData(8, "0:00.1")]
    [InlineData(74, "0:00.9")]
    [InlineData(75, "0:01.0")]
    [InlineData(4499, "0:59.9")]
    [InlineData(4500, "1:00.0")]
    [InlineData(283500, "63:00.0")]
    public void A_position_is_minutes_seconds_and_tenths_rounded_down(int sectors, string time) =>
        Assert.Equal($"Track 3, at {time}", Card(Step(StepKind.ReReading, position: sectors)).Where);

    // @spec UI-132
    [Theory]
    [InlineData(StepKind.Retrying)]
    [InlineData(StepKind.ReReading)]
    public void A_retry_or_re_read_gives_the_try_in_words_and_marks(StepKind kind)
    {
        var made = Card(Step(kind, 0, 4, 8)).Try!;

        Assert.Equal("4 of 8", made.Text);
        Assert.Equal(new[] { true, true, true, true, false, false, false, false }, made.Marks);
    }

    // @spec UI-132
    [Fact]
    public void Another_step_gives_no_try() => Assert.Null(Card(Step(StepKind.FirstRead)).Try);

    // @spec UI-133
    [Theory]
    [InlineData(2.9, null)]
    [InlineData(3, "3 s")]
    [InlineData(59.9, "59 s")]
    [InlineData(60, "1 min 0 s")]
    [InlineData(125.5, "2 min 5 s")]
    public void The_time_so_far_is_said_from_three_seconds(double seconds, string? words) =>
        Assert.Equal(words, Card(Step(StepKind.ReReading, seconds, 4, 8)).TimeSoFar);

    // @spec UI-134
    [Theory]
    [InlineData(StepKind.Retrying, 9.9, false)]
    [InlineData(StepKind.Retrying, 10, true)]
    [InlineData(StepKind.ReReading, 30, false)]
    [InlineData(StepKind.FirstRead, 30, false)]
    public void A_retry_of_ten_seconds_needs_attention(StepKind kind, double seconds, bool attention) =>
        Assert.Equal(attention, Showing(Step(kind, seconds, 2, 9)).Window.Main.CurrentStepNeedsAttention);

    // @spec UI-135
    [Fact]
    public void There_are_no_pieces_without_a_current_step_and_changes_are_announced()
    {
        var h = Showing(Step(StepKind.Retrying, 12, 2, 9));
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Show(h, null);

        Assert.Null(h.Window.Main.Step);
        Assert.False(h.Window.Main.CurrentStepNeedsAttention);
        Assert.Contains(nameof(h.Window.Main.Step), changed);
        Assert.Contains(nameof(h.Window.Main.CurrentStepNeedsAttention), changed);
    }

    // @spec UI-130, UI-131
    [Fact]
    public void The_pieces_are_written_the_same_in_every_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        try
        {
            var card = Card(Step(StepKind.ReReading, 12, 2, 8));

            Assert.Equal(("Track 3, at 2:54.0", "2 of 8", "12 s"), (card.Where, card.Try!.Text, card.TimeSoFar));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // @spec UI-136
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void A_disc_is_being_processed_while_it_is_read_or_has_a_step(bool beingRead, bool step, bool processing)
    {
        var h = new WindowHarness();

        Show(h, step ? Step(StepKind.WaitingForSaveDrive) : null, beingRead);

        Assert.Equal(processing, h.Window.Main.DiscBeingProcessed);
    }

    // @spec UI-582
    [Theory]
    [InlineData(SlowReadReason.SlowedAfterReadProblem, "Slowed down after a read problem on this disc")]
    [InlineData(SlowReadReason.DriveLimitedForDisc, "The drive has limited its speed for this disc")]
    [InlineData(SlowReadReason.DriveChoosing, null)]
    [InlineData(SlowReadReason.RereadingDamagedSpot, null)]
    [InlineData(SlowReadReason.StrugglingToReadSpot, null)]
    [InlineData(null, null)]
    public void Only_a_reason_for_slowness_told_nowhere_else_is_given(SlowReadReason? reason, string? words)
    {
        var h = new WindowHarness();

        Show(h, Step(StepKind.FirstRead), speed: new ReadSpeed(4, 48, reason));

        Assert.Equal(words, h.Window.Main.SpeedNote);
    }

    // @spec UI-582
    [Fact]
    public void There_is_no_speed_note_without_a_read_speed()
    {
        var h = new WindowHarness();
        Show(h, null, speed: new ReadSpeed(4, 48, SlowReadReason.DriveChoosing));

        Show(h, null);

        Assert.Null(h.Window.Main.SpeedNote);
    }

    // @spec UI-585
    [Theory]
    [InlineData(18, "3.0 MB/s · 18x")]
    [InlineData(0.2, "34 KB/s · under 1x")]
    [InlineData(0, "0 KB/s · stalled on a spot")]
    public void The_current_speed_is_worded_without_padding(double current, string words)
    {
        var h = new WindowHarness();

        Show(h, Step(StepKind.FirstRead), speed: new ReadSpeed(current, 48, null));

        Assert.Equal(words, h.Window.Main.SpeedNow);
    }

    // @spec UI-585
    [Fact]
    public void There_is_no_current_speed_without_a_read_speed()
    {
        var h = new WindowHarness();
        Show(h, null, speed: new ReadSpeed(4, 48, null));

        Show(h, null);

        Assert.Null(h.Window.Main.SpeedNow);
    }
}
