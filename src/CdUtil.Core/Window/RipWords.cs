using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The words for how a rip compares with other people's.</summary>
internal static class RipWords
{
    public const string Verified = "verified against other rips";

    /// <summary>Whether other rips show a flagged track to be right, and it is still to be listened to.</summary>
    // @spec UI-186
    public static bool IsRepaired(ItemView item) => Matching(item) && !item.SoundsFine;

    /// <summary>
    /// Whether the person can say the track sounds fine: it is repaired, or it is saved with spots
    /// to check or audio that differs from other rips.
    /// </summary>
    // @spec UI-186, UI-258
    public static bool OffersSoundsFine(ItemView item) =>
        IsRepaired(item)
        || item is { StillChecking: false, SoundsFine: false, Verdict: not { Kind: TrackVerdictKind.Matches } }
            && (item.State == ItemDisplayState.Flagged
                || IsPlaced(item.State) && item.Verdict is { Kind: TrackVerdictKind.Differs });

    /// <summary>Whether a track that is not shown to be right has been listened to and taken as sounding fine.</summary>
    // @spec UI-269
    public static bool IsTakenAsFine(ItemView item) =>
        item.SoundsFine && !Matching(item) && (item.State == ItemDisplayState.Flagged || IsPlaced(item.State));

    /// <summary>Whether a repaired track has been listened to and taken as sounding fine.</summary>
    // @spec UI-221
    public static bool IsVerified(ItemView item) => Matching(item) && item.SoundsFine;

    /// <summary>A flagged track that matches other rips, listened to or not.</summary>
    public static bool Matching(ItemView item) =>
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

    /// <summary>A rebuilt track is shown to be right by the rips its database entry counts.</summary>
    // @spec UI-231
    public static string? Row(ItemView item) =>
        item.Rebuilt is { } rebuilt ? Row(new TrackVerdict(TrackVerdictKind.Matches, rebuilt.Rips))
        // @spec UI-543
        : item.Verdict?.Kind == TrackVerdictKind.Differs && (item.SoundsFine || IsSlight(item)) ? "checked by ear · " + Row(item.Verdict)
        : Row(item.Verdict);

    /// <summary>Whether a track has been rated all through and has a 2 at worst.</summary>
    // @spec UI-544
    public static bool IsSlight(ItemView item) =>
        item is { SoundsFine: false, StillChecking: false }
        && item.Heard?.Max(h => h.Rating) == 2
        && SectionRatings.NothingMajor(SectionRatings.Spots(item.FlaggedRegions, item.Rebuilt), item.Heard, item.Splits);

    /// <summary>Whether a track's difference from other rips is still something to look at.</summary>
    // @spec UI-185, UI-543
    public static bool WarnsOfDifference(ItemView item) =>
        item is { SoundsFine: false, Verdict.Kind: TrackVerdictKind.Differs } && !IsSlight(item);

    public static bool IsPlaced(ItemDisplayState state) =>
        state is ItemDisplayState.PlacedChecked or ItemDisplayState.PlacedNotChecked;

    /// <summary>What was changed in a rebuilt track; null for any other.</summary>
    // @spec UI-231
    public static string? RebuiltText(ItemView item)
    {
        if (item.Rebuilt is not { } rebuilt)
        {
            return null;
        }

        var places = rebuilt.Places.Count;
        // Rounded down, so that a track with anything changed never reads as all left as read.
        var share = Math.Floor(rebuilt.ShareAsRead * 1000) / 10;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{rebuilt.SamplesChanged:#,0} samples changed in {places} {(places == 1 ? "place" : "places")} · {share:0.#}% left as read");
    }

    /// <summary>The line above the rows: while the disc is read in stages, how far its tracks have got.</summary>
    // @spec UI-576
    public static string? Disc(RipLookupResult? lookup, IReadOnlyList<ItemView> items, RowContext context)
    {
        if (context.Stage is not { } stage || Disc(lookup, items) is not { } disc)
        {
            return Disc(lookup, items);
        }

        var tracks = items.Where(i => i.Part == PartKind.AudioTracks).ToList();
        var read = tracks.Count(i => i.StillChecking
            || i.State is not (ItemDisplayState.NotStarted or ItemDisplayState.Reading));
        var matched = tracks.Count(i => !i.StillChecking
            && (i.Rebuilt is not null || i.Verdict is { Kind: TrackVerdictKind.Matches }));
        var again = tracks.Count(i => RowStatus.Of(i, context) is RowStanding.WillReadAgain or RowStanding.ReadingAgain);

        var parts = new List<string>();
        if (lookup!.Outcome != RipLookupOutcome.Found) parts.Add(disc);
        parts.Add(string.Create(CultureInfo.InvariantCulture, $"{read} of {tracks.Count} read"));
        if (matched > 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{matched} matched"));
        if (again > 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{again} to read again"));
        if (stage.Repairing) parts.Add("trying a repair");
        else if (context.Stopped || stage.Stage == ReadStage.Finish) parts.Add("finishing up");
        return string.Join(" · ", parts);
    }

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
