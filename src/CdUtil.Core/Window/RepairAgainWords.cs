using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The words under the `Try repair again` button, and their full detail for hovering.</summary>
internal static class RepairAgainWords
{
    // @spec UI-593, UI-594
    public static string? Of(RepairAgainView? view) => view switch
    {
        { Share: { } share } => string.Create(CultureInfo.InvariantCulture, $"{Step(view)}… {Math.Floor(share * 100):0}%"),
        { Result: { } result } => Short(result),
        _ => null,
    };

    // @spec UI-604
    public static string? Detail(RepairAgainView? view) => view switch
    {
        { Share: not null } => $"Repairing on {Where(view.OnCard)}: {StepInFull(view)}",
        { Result: { } result } => Full(result),
        _ => null,
    };

    private static string Short(RetryResult result) => result.Outcome switch
    {
        RetryOutcome.Repaired => "Repaired.",
        RetryOutcome.AlreadyMatches => "Nothing to repair.",
        RetryOutcome.TooDamaged => result.AttemptTracks.Count == 0
            ? "Couldn't repair: too damaged."
            : $"Couldn't repair. Attempts on {Tracks(result)}.",
        RetryOutcome.NoRepairData => "No repair data for this disc.",
        RetryOutcome.NoAnswer => "The database didn't answer. Try later.",
        RetryOutcome.NoFlac => "Can't try: no FLAC files.",
        RetryOutcome.FlacUnread => $"Can't try: track {result.Track}'s FLAC can't be read.",
        RetryOutcome.NoAudio => $"Can't try: track {result.Track} wasn't read.",
        RetryOutcome.FilesStillSaving => "Can't try yet: files still saving.",
        _ => "Couldn't try. See the log.",
    };

    private static string Full(RetryResult result) => result.Outcome switch
    {
        RetryOutcome.Repaired => string.Create(CultureInfo.InvariantCulture, $"Repaired on {Where(result.OnCard)}. The disc now matches {result.Rips} rips."),
        RetryOutcome.AlreadyMatches => "Nothing to repair: the audio already matches.",
        RetryOutcome.TooDamaged => TooDamaged(result),
        RetryOutcome.NoRepairData => "There is no repair data for this disc.",
        RetryOutcome.NoAnswer => "The disc database did not answer. Try again later.",
        RetryOutcome.NoFlac => "Can't try: this disc was saved without FLAC files, which repair needs.",
        RetryOutcome.FlacUnread => $"Can't try: track {result.Track}'s FLAC file could not be read.",
        RetryOutcome.NoAudio => $"Can't try: track {result.Track} could not be read, so there is no audio for it.",
        RetryOutcome.FilesStillSaving => "Can't try yet: this disc's files are still being saved.",
        _ => "The repair could not be tried. The log says why.",
    };

    private static string Tracks(RetryResult result) =>
        $"{(result.AttemptTracks.Count == 1 ? "track" : "tracks")} {string.Join(", ", result.AttemptTracks)}";

    private static string Where(bool onCard) => onCard ? "the graphics card" : "the processor";

    private static string Step(RepairAgainView view) => view.Step switch
    {
        RetryStep.Checking => "Checking repair data",
        RetryStep.Searching => "Searching unsure spots",
        _ => "Reading back files",
    };

    private static string StepInFull(RepairAgainView view) => view.Step switch
    {
        RetryStep.Checking => string.Create(CultureInfo.InvariantCulture, $"checking against {view.Rips:N0} rips' repair data"),
        RetryStep.Searching => "searching the unsure spots",
        _ => "reading back the saved files",
    };

    private static string TooDamaged(RetryResult result)
    {
        if (result.Columns == 0) return "Not proven: too damaged for the repair data there is.";
        if (result.Mended == 0)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"Not proven: the damage is spread over the whole disc. 0 of {result.Columns:N0} parts could be mended. Reading it again may help.");
        }

        var close = string.Create(CultureInfo.InvariantCulture,
            $"Not proven: {result.Mended:N0} of {result.Columns:N0} parts mended, {result.Columns - result.Mended:N0} left.");
        return result.AttemptTracks.Count == 0
            ? close + " Reading it again may help."
            : $"{close} Attempts to listen to on {Tracks(result)}.";
    }
}
