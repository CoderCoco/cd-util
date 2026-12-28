using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The words under the `Try repair again` button.</summary>
internal static class RepairAgainWords
{
    // @spec UI-593, UI-594
    public static string? Of(RepairAgainView? view) => view switch
    {
        { Share: { } share } => string.Create(
            CultureInfo.InvariantCulture, $"Repairing on {Where(view.OnCard)}: {Step(view)}… {Math.Floor(share * 100):0}%"),
        { Result: { } result } => Of(result),
        _ => null,
    };

    private static string Of(RetryResult result) => result.Outcome switch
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

    private static string Where(bool onCard) => onCard ? "the graphics card" : "the processor";

    private static string Step(RepairAgainView view) => view.Step switch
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
            : $"{close} Attempts to listen to on {(result.AttemptTracks.Count == 1 ? "track" : "tracks")} {string.Join(", ", result.AttemptTracks)}.";
    }
}
