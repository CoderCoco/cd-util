using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>How a track stands, from nothing to say up to the worst.</summary>
internal enum Standing
{
    None,
    Verified,
    BarelyThere,
    Scratched,
    Flawed,
    Damaged,
    Ruined,
    Unreadable,
    Failed,
}

/// <summary>
/// The standing of a track and of a disc, worked out each time from what reading found and what the
/// person said of it.
/// </summary>
internal static class Standings
{
    // @spec UI-541
    public static Standing Of(ItemView item)
    {
        switch (item.State)
        {
            case ItemDisplayState.Failed:
                return Standing.Failed;
            case ItemDisplayState.Unreadable:
                return Standing.Unreadable;
        }

        if (item.StillChecking || item.State != ItemDisplayState.Flagged && !RipWords.IsPlaced(item.State))
        {
            return Standing.None;
        }

        if (item.SoundsFine)
        {
            return Standing.Verified;
        }

        var worst = item.Heard?.Max(h => h.Rating);
        if (worst >= 3)
        {
            return worst switch { 3 => Standing.Flawed, 4 => Standing.Damaged, _ => Standing.Ruined };
        }

        var rated = worst == 2 ? Standing.BarelyThere : Standing.Verified;
        if (item.Rebuilt is not null || item.Verdict?.Kind == TrackVerdictKind.Matches)
        {
            return rated;
        }

        if (item.State != ItemDisplayState.Flagged && item.Verdict?.Kind != TrackVerdictKind.Differs)
        {
            return worst == 2 ? Standing.BarelyThere : Standing.None;
        }

        var spots = SectionRatings.Spots(item.FlaggedRegions, item.Rebuilt);
        return worst is not null && SectionRatings.AllRated(spots, item.Heard, item.Splits) ? rated : Standing.Scratched;
    }

    /// <summary>The tag of a standing that is said by name; null for one that is not.</summary>
    // @spec UI-530, UI-540
    public static CardTag? Tag(Standing standing) => standing switch
    {
        Standing.BarelyThere => new CardTag(RatingLevel.NameOf(2), CardTone.Good) { Rating = 2 },
        Standing.Scratched => new CardTag("Scratched", CardTone.Attention),
        Standing.Flawed => new CardTag("Flawed", CardTone.Attention) { Rating = 3 },
        Standing.Damaged => new CardTag("Damaged", CardTone.Attention) { Rating = 4 },
        Standing.Ruined => new CardTag("Ruined", CardTone.Problem) { Rating = 5 },
        Standing.Unreadable => new CardTag("Unreadable", CardTone.Problem),
        Standing.Failed => new CardTag("Failed", CardTone.Problem),
        _ => null,
    };

    /// <summary>A disc stands as its worst audio track does.</summary>
    // @spec UI-540
    public static CardTag? Disc(IEnumerable<ItemView> items)
    {
        var tracks = items.Where(i => i.Part == PartKind.AudioTracks).Select(Of).ToArray();
        if (tracks.Length == 0)
        {
            return null;
        }

        return Tag(tracks.Max())
            ?? (tracks.All(t => t == Standing.Verified) ? new CardTag("Verified", CardTone.Good) : null);
    }
}
