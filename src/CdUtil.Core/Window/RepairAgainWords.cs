using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The words under the `Try repair again` button.</summary>
internal static class RepairAgainWords
{
    // @spec UI-582, UI-583
    public static string? Of(RepairAgainView? view) => view switch
    {
        { Share: { } share } => string.Create(CultureInfo.InvariantCulture, $"Trying a repair… {Math.Floor(share * 100):0}%"),
        { Result: { } result } => Of(result),
        _ => null,
    };

    private static string Of(RetryResult result) => result.Outcome switch
    {
        RetryOutcome.Repaired => string.Create(CultureInfo.InvariantCulture, $"Repaired. The disc now matches {result.Rips} rips."),
        RetryOutcome.AlreadyMatches => "Nothing to repair: the audio already matches.",
        RetryOutcome.TooDamaged => result.AttemptTracks.Count == 0
            ? "Not proven: too damaged for the repair data there is."
            : $"Not proven. Attempts to listen to on {(result.AttemptTracks.Count == 1 ? "track" : "tracks")} {string.Join(", ", result.AttemptTracks)}.",
        RetryOutcome.NoRepairData => "There is no repair data for this disc.",
        RetryOutcome.NoAnswer => "The disc database did not answer. Try again later.",
        RetryOutcome.NoFlac => "Can't try: this disc was saved without FLAC files, which repair needs.",
        RetryOutcome.FlacUnread => $"Can't try: track {result.Track}'s FLAC file could not be read.",
        RetryOutcome.NoAudio => $"Can't try: track {result.Track} could not be read, so there is no audio for it.",
        RetryOutcome.FilesStillSaving => "Can't try yet: this disc's files are still being saved.",
        _ => "The repair could not be tried. The log says why.",
    };
}
