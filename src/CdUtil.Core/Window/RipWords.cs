using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The words for how a rip compares with other people's.</summary>
internal static class RipWords
{
    public const string Verified = "verified against other rips";

    /// <summary>Whether a flagged track has been shown to be right after all.</summary>
    // @spec UI-186
    public static bool IsVerified(ItemView item) =>
        item is { State: ItemDisplayState.Flagged, Verdict.Kind: TrackVerdictKind.Matches };

    /// <summary>What a track's row says of its verdict; null where there is nothing to say.</summary>
    // @spec UI-185
    public static string? Row(TrackVerdict? verdict) => verdict switch
    {
        { Kind: TrackVerdictKind.Matches } => string.Create(
            CultureInfo.InvariantCulture, $"matches {verdict.Rips} other {(verdict.Rips == 1 ? "rip" : "rips")}"),
        { Kind: TrackVerdictKind.Differs } => "differs from other rips",
        _ => null,
    };

    /// <summary>The disc's one line about its lookup; null while there is no outcome.</summary>
    // @spec UI-187
    public static string? Disc(RipLookupResult? lookup, IReadOnlyList<ItemView> items)
    {
        switch (lookup)
        {
            case null:
                return null;
            case { Outcome: RipLookupOutcome.Found }:
                var tracks = items.Where(i => i.Part == PartKind.AudioTracks).ToList();
                var matching = tracks.Count(i => i.Verdict is { Kind: TrackVerdictKind.Matches });
                return string.Create(CultureInfo.InvariantCulture, $"{matching} of {tracks.Count} tracks match other rips");
            case { Outcome: RipLookupOutcome.NotInDatabase }:
                return "Not in the rip database";
            default:
                return lookup.Failure switch
                {
                    { Cause: LookupFailureCause.SiteError, HttpStatus: var status } => string.Create(
                        CultureInfo.InvariantCulture, $"The rip database is not answering (error {status})"),
                    { Cause: LookupFailureCause.TimedOut } => "The rip database took too long to answer",
                    _ => "No internet connection — not compared with other rips",
                };
        }
    }
}
