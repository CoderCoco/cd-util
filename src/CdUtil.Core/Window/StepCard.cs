using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>Which try it is out of how many.</summary>
public sealed record StepTry(int Number, int Limit)
{
    public string Text => string.Create(CultureInfo.InvariantCulture, $"{Number} of {Limit}");

    /// <summary>One mark for each try allowed, filled for those reached.</summary>
    public IReadOnlyList<bool> Marks => Enumerable.Range(1, Limit).Select(i => i <= Number).ToArray();
}

/// <summary>
/// The current step in pieces: what the app is doing, where on the disc, which try, for how long,
/// and what it does next. A piece is null where there is nothing true to say in it.
/// </summary>
public sealed record StepCard(string Headline, string? Where, StepTry? Try, string? TimeSoFar, string? Note, string? Next)
{
    /// <summary>The one line under the headline, which every step has so that the card keeps its size.</summary>
    public string Line { get; init; } = "";
    private const int TimeSaidFrom = 3;

    /// <summary>Seconds with nothing from a re-read before the drive is said to be hanging.</summary>
    private const int HangingFrom = 15;
    private const int AttentionFrom = 10;

    private const string Resumes = "Carries on by itself once there is room.";

    /// <summary>Whole seconds the step has been going.</summary>
    private static long Elapsed(CurrentStep step) => (long)(step.AsOf - step.Since).TotalSeconds;

    // @spec UI-266
    private static bool Hanging(CurrentStep step) =>
        step is { LeftIfStuck: true, Kind: StepKind.ReReading or StepKind.Retrying } && Elapsed(step) >= HangingFrom;

    // @spec UI-134
    internal static bool NeedsAttention(CurrentStep step) =>
        Hanging(step) || (step.Kind == StepKind.Retrying && Elapsed(step) >= AttentionFrom);

    // @spec UI-130, UI-131, UI-132, UI-133, UI-143, UI-148, UI-266, UI-578, UI-579, UI-580, UI-581
    internal static StepCard Of(CurrentStep step, string? slowed = null)
    {
        var (headline, note, next) = step.Kind switch
        {
            _ when Hanging(step) => (
                "Stuck on a damaged spot", (string?)null,
                (string?)"Moves on if it can't get through, and comes back later if it has a try left."),
            StepKind.StartingOver => (
                "Starting this disc over", "Waiting for the drive to finish what it is doing.",
                "Reads the disc again from the beginning."),
            StepKind.Repairing => ("Working out a repair", "The drive is not needed for this.", null),
            StepKind.FirstRead => ("Reading for the first time", null, null),
            StepKind.Checking => ("Checking against the first read", null, "Anything that differs is read again later."),
            StepKind.Retrying => ("Waiting for the drive to read a spot", null, null),
            StepKind.ReReading => (
                "Re-reading a damaged spot", null, "Stops once reads agree. If they never do, the spot is marked for you to check."),
            StepKind.ReadingBySector => (
                "Reading a spot one small piece at a time", null,
                "A piece it still can't get is left silent and marked for you to check."),
            StepKind.TryingSilenceAgain => (
                "Trying again for missing audio", null, "Keeps the audio only if two reads agree; otherwise the silence stays."),
            StepKind.WaitingForDrive => ("Waiting for the drive to come back", null, "Carries on when the drive answers again."),
            StepKind.WaitingForSaveDrive => ("Waiting for room on the save drive", null, "Goes ahead once there is room on it."),
            StepKind.WaitingForLocalDisk => ("Waiting for room on this computer's disk", null, Resumes),
            StepKind.WaitingForConversion => ("Waiting for conversion to catch up", null, Resumes),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step.Kind, "No wording for this step"),
        };

        // A wait, and a disc being started over, are about no place on it.
        var reading = step.Kind is StepKind.FirstRead or StepKind.Checking or StepKind.Retrying or StepKind.ReReading
            or StepKind.ReadingBySector or StepKind.TryingSilenceAgain;
        // The track alone is marked in the list of tracks, so only a position in it is worth saying. A read
        // moves too fast for tenths of a second to be read.
        var where = reading && step is { TrackNumber: { } track, PositionSectors: { } sectors }
            ? string.Create(CultureInfo.InvariantCulture, $"Track {track}, at {(step.Kind is StepKind.FirstRead or StepKind.Checking ? TimeText.WholeSeconds(sectors) : TimeText.Position(sectors))}")
            : null;

        var made = step is { Kind: StepKind.Retrying or StepKind.ReReading, Attempt: { } attempt, AttemptLimit: { } limit }
            ? new StepTry(attempt, limit)
            : null;

        var seconds = Elapsed(step);
        var time = seconds >= 60 ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min {seconds % 60} s")
            : seconds >= TimeSaidFrom ? string.Create(CultureInfo.InvariantCulture, $"{seconds} s")
            : null;

        // @spec UI-582, UI-604
        var said = step.Kind switch
        {
            StepKind.FirstRead => string.Join(" · ", new[] { where ?? "Copying the audio from the disc", slowed }.OfType<string>()),
            StepKind.Checking => string.Join(" · ", new[] { where ?? "Reading it again to compare", slowed }.OfType<string>()),
            StepKind.Retrying or StepKind.ReReading or StepKind.ReadingBySector or StepKind.TryingSilenceAgain =>
                string.Join(" · ", new[] { where, made is null ? null : "try " + made.Text }.OfType<string>()),
            StepKind.StartingOver => "Waiting for the drive to finish",
            StepKind.Repairing => "The drive is not needed for this",
            StepKind.WaitingForDrive => "Carries on when the drive answers",
            StepKind.WaitingForSaveDrive => "Goes ahead once there is room",
            _ => "Carries on once there is room",
        };
        var line = string.Join(" · ", new[] { said, time }.Where(p => !string.IsNullOrEmpty(p)));

        return new StepCard(headline, where, made, time, note, next) { Line = line };
    }
}
