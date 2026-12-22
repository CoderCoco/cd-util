using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The line saying what the app is doing this moment.</summary>
public class CurrentStepTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

    private static CurrentStep Step(StepKind kind, double seconds = 0, int? attempt = null, int? limit = null) =>
        new(kind, 3, attempt is null ? null : 13050, attempt, limit, Since, Since.AddSeconds(seconds));

    private static void Show(WindowHarness h, CurrentStep? step, bool beingRead = true) => h.Show(Views.MainView() with
    {
        DiscBeingRead = beingRead,
        Now = Views.Now("Album", Views.Track(3, "Third", ItemDisplayState.Reading, 10)) with { Step = step },
    });

    private static WindowHarness Showing(CurrentStep? step)
    {
        var h = new WindowHarness();
        Show(h, step);
        return h;
    }

    // @spec UI-131
    [Theory]
    [InlineData(StepKind.FirstRead, "Right now: reading track 3 for the first time")]
    [InlineData(StepKind.Checking, "Right now: checking track 3 against the first read")]
    [InlineData(StepKind.WaitingForDrive, "Right now: waiting for the drive to come back")]
    [InlineData(StepKind.WaitingForSaveDrive, "Right now: waiting for the save drive")]
    [InlineData(StepKind.WaitingForLocalDisk, "Right now: waiting for room on this computer's disk")]
    public void Each_step_is_worded(StepKind kind, string line) =>
        Assert.Equal(line, Showing(Step(kind)).Window.Main.CurrentStepLine);

    // @spec UI-148
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void Starting_over_is_worded_as_waiting_for_the_drive(double seconds) =>
        Assert.Equal(
            "Right now: starting over — waiting for the drive to finish what it is doing",
            Showing(Step(StepKind.StartingOver, seconds)).Window.Main.CurrentStepLine);

    // @spec UI-131, UI-132
    [Theory]
    [InlineData(StepKind.Retrying, "Right now: waiting for the drive to read the spot at 2:54.0 on track 3, try 2 of 9")]
    [InlineData(StepKind.ReReading, "Right now: re-reading the spot at 2:54.0 on track 3, try 2 of 9")]
    public void A_retry_or_re_read_says_the_spot_and_the_try(StepKind kind, string line) =>
        Assert.Equal(line, Showing(Step(kind, 0, 2, 9)).Window.Main.CurrentStepLine);

    // @spec UI-133
    [Theory]
    [InlineData(2.9, "")]
    [InlineData(3, " — 3 s so far")]
    [InlineData(59.9, " — 59 s so far")]
    [InlineData(60, " — 1 min 0 s so far")]
    [InlineData(125.5, " — 2 min 5 s so far")]
    public void The_time_so_far_is_said_from_three_seconds(double seconds, string words) =>
        Assert.Equal(
            $"Right now: re-reading the spot at 2:54.0 on track 3{words}, try 4 of 8",
            Showing(Step(StepKind.ReReading, seconds, 4, 8)).Window.Main.CurrentStepLine);

    // @spec UI-134
    [Theory]
    [InlineData(StepKind.Retrying, 9.9, false)]
    [InlineData(StepKind.Retrying, 10, true)]
    [InlineData(StepKind.ReReading, 30, false)]
    [InlineData(StepKind.FirstRead, 30, false)]
    public void A_retry_of_ten_seconds_needs_attention(StepKind kind, double seconds, bool attention) =>
        Assert.Equal(attention, Showing(Step(kind, seconds, 2, 9)).Window.Main.CurrentStepNeedsAttention);

    // @spec UI-131, UI-135
    [Fact]
    public void There_is_no_line_without_a_current_step_and_changes_are_announced()
    {
        var h = Showing(Step(StepKind.Retrying, 12, 2, 9));
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Show(h, null);

        Assert.Null(h.Window.Main.CurrentStepLine);
        Assert.False(h.Window.Main.CurrentStepNeedsAttention);
        Assert.Contains(nameof(h.Window.Main.CurrentStepLine), changed);
        Assert.Contains(nameof(h.Window.Main.CurrentStepNeedsAttention), changed);
    }

    // @spec UI-131
    [Fact]
    public void The_line_is_written_the_same_in_every_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        try
        {
            Assert.Equal(
                "Right now: re-reading the spot at 2:54.0 on track 3 — 12 s so far, try 2 of 8",
                Showing(Step(StepKind.ReReading, 12, 2, 8)).Window.Main.CurrentStepLine);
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

    // @spec UI-143
    [Theory]
    [InlineData(StepKind.WaitingForConversion, "Right now: waiting for conversion to catch up")]
    [InlineData(StepKind.ReadingBySector, "Right now: reading the spot at 2:54.0 on track 3 one small piece at a time")]
    [InlineData(StepKind.TryingSilenceAgain, "Right now: trying again for audio the first read could not get at 2:54.0 on track 3")]
    public void The_longer_silent_steps_are_worded(StepKind kind, string line) =>
        Assert.Equal(line, Showing(new CurrentStep(kind, 3, 13050, null, null, Since, Since)).Window.Main.CurrentStepLine);
}
