namespace CdUtil.Core.Contracts;

/// <summary>
/// A stretch of a track the person has listened to, by its start and length in sectors within the
/// track, and what they said of it: a rating from 1 to 5, where 1 is <see cref="Fine"/>, or not fine
/// without a rating. Serves REC-060..062, SES-283, SES-290.
/// </summary>
// @spec REC-060, REC-061, REC-062
public sealed record HeardSection(int StartSector, int LengthSectors, bool Fine, int? Rating = null) : Kept
{
    /// <summary>1 exactly where the stretch is fine; null where it is not fine and no rating was given.</summary>
    public int? Rating { get; } = Fine ? 1 : Rating is >= 2 and <= 5 ? Rating : null;

    public static HeardSection Rated(int startSector, int lengthSectors, int rating) =>
        new(startSector, lengthSectors, rating == 1, rating);

    public bool Holds(int startSector, int lengthSectors) =>
        startSector >= StartSector && startSector + lengthSectors <= StartSector + LengthSectors;

    public bool Overlaps(int startSector, int lengthSectors) =>
        startSector < StartSector + LengthSectors && StartSector < startSector + lengthSectors;
}

/// <summary>A stretch of a track, by its start and length in sectors within the track.</summary>
public readonly record struct TrackStretch(int StartSector, int LengthSectors)
{
    public int EndSector => StartSector + LengthSectors;

    public bool Holds(TrackStretch other) => other.StartSector >= StartSector && other.EndSector <= EndSector;

    public bool Overlaps(TrackStretch other) => other.StartSector < EndSector && StartSector < other.EndSector;
}

/// <summary>
/// A section of a track split into pieces that are rated separately: where it starts, its length, and
/// the sectors its dividers are at, all within the track. Each divider is the first sector of a piece.
/// Serves REC-063, SES-293..295.
/// </summary>
public sealed record SectionSplit(int StartSector, int LengthSectors, IReadOnlyList<int> Dividers) : Kept
{
    public IReadOnlyList<int> Dividers { get; } = Dividers ?? Array.Empty<int>();

    internal TrackStretch Stretch => new(StartSector, LengthSectors);

    /// <summary>The pieces, in the order they are in the track.</summary>
    public IReadOnlyList<TrackStretch> Pieces()
    {
        var from = Dividers.Prepend(StartSector).ToArray();
        return from
            .Select((start, i) => new TrackStretch(start, (i + 1 < from.Length ? from[i + 1] : StartSector + LengthSectors) - start))
            .ToArray();
    }

    public bool Equals(SectionSplit? other) =>
        other is not null && StartSector == other.StartSector && LengthSectors == other.LengthSectors
        && Dividers.SequenceEqual(other.Dividers);

    public override int GetHashCode() => HashCode.Combine(StartSector, LengthSectors, Dividers.Count);
}

/// <summary>What the ratings of a track's sections come to.</summary>
public static class SectionRatings
{
    /// <summary>Those of a track's regions that are in no section rated 1.</summary>
    // @spec NAME-140, NAME-141
    public static IReadOnlyList<FlaggedRegion> Unsettled(
        IReadOnlyList<FlaggedRegion> regions, IReadOnlyList<HeardSection>? heard, IReadOnlyList<SectionSplit>? splits) =>
        heard is null
            ? regions
            : regions.Where(r => !IsFine(new TrackStretch(r.StartSector, r.LengthSectors), heard, splits)).ToArray();

    /// <summary>Whether a spot is in a section rated 1; one split into pieces is so only while each piece is.</summary>
    // @spec SES-293
    public static bool IsFine(TrackStretch spot, IReadOnlyList<HeardSection>? heard, IReadOnlyList<SectionSplit>? splits)
    {
        var over = splits?.Where(s => s.Stretch.Overlaps(spot)).ToArray() ?? Array.Empty<SectionSplit>();
        return over.Length > 0 ? over.All(s => s.Pieces().All(Fine)) : Fine(spot);

        bool Fine(TrackStretch stretch) => heard?.Any(h => h.Fine && h.Holds(stretch.StartSector, stretch.LengthSectors)) == true;
    }

    /// <summary>Where a track is to be listened to: its flagged regions and its rebuilt places.</summary>
    public static IReadOnlyList<TrackStretch> Spots(IReadOnlyList<FlaggedRegion> regions, RebuiltInfo? rebuilt) =>
        regions.Select(r => new TrackStretch(r.StartSector, r.LengthSectors))
            .Concat((rebuilt?.Places ?? Array.Empty<RecoveredRegion>()).Select(p => new TrackStretch(p.StartSector, p.LengthSectors)))
            .ToArray();

    /// <summary>
    /// Where a track not proven by other rips was agreed on only after re-reading, outside its flagged
    /// regions and rebuilt places: stretches offered to be confirmed by ear.
    /// </summary>
    // @spec SES-343
    public static IReadOnlyList<TrackStretch> ToConfirm(
        IReadOnlyList<FlaggedRegion> regions, RebuiltInfo? rebuilt, TrackVerdict? verdict, IReadOnlyList<RecoveredRegion> recovered)
    {
        if (verdict is { Kind: TrackVerdictKind.Matches } || recovered.Count == 0)
        {
            return Array.Empty<TrackStretch>();
        }

        var spots = Spots(regions, rebuilt);
        return recovered.Select(r => new TrackStretch(r.StartSector, r.LengthSectors))
            .Where(r => !spots.Any(r.Overlaps))
            .Distinct()
            .OrderBy(r => r.StartSector)
            .ToArray();
    }

    /// <summary>
    /// The spots that settle a track: its flagged regions and rebuilt places, or, for a track that differs
    /// with neither, its stretches to confirm.
    /// </summary>
    // @spec SES-344, SES-345
    public static IReadOnlyList<TrackStretch> Spots(
        IReadOnlyList<FlaggedRegion> regions, RebuiltInfo? rebuilt, TrackVerdict? verdict, IReadOnlyList<TrackStretch> toConfirm)
    {
        var spots = Spots(regions, rebuilt);
        return spots.Count == 0 && verdict is { Kind: TrackVerdictKind.Differs } ? toConfirm : spots;
    }

    /// <summary>A recorded track's stretches to confirm (SES-343).</summary>
    public static IReadOnlyList<TrackStretch> ToConfirm(DiscItem item) =>
        ToConfirm(item.FlaggedRegions, item.Rebuilt, item.Verdict, item.RecoveredRegions);

    /// <summary>A recorded track's spots that settle it (SES-344, SES-345).</summary>
    public static IReadOnlyList<TrackStretch> Spots(DiscItem item) =>
        Spots(item.FlaggedRegions, item.Rebuilt, item.Verdict, ToConfirm(item));

    /// <summary>A shown track's spots that settle it (SES-344, SES-345).</summary>
    public static IReadOnlyList<TrackStretch> Spots(ItemView item) =>
        Spots(item.FlaggedRegions, item.Rebuilt, item.Verdict, item.ToConfirm);

    /// <summary>Whether every section of a track is rated 1, the whole track being one where it has no spot.</summary>
    // @spec SES-292
    // @spec SES-347
    public static bool AllFine(
        IReadOnlyList<TrackStretch> spots, IReadOnlyList<HeardSection>? heard, IReadOnlyList<SectionSplit>? splits,
        IReadOnlyList<TrackStretch>? marked = null) =>
        spots.Count > 0 ? spots.All(s => IsFine(s, heard, splits))
        : Whole(splits, marked) is { Count: > 0 } whole ? whole.All(s => IsFine(s.Stretch, heard, splits))
        : Whole(heard, marked)?.Any(h => h.Fine) == true;

    /// <summary>What was said or split of a track as a whole: none of it inside a part the person marked.</summary>
    private static IReadOnlyList<T>? Whole<T>(IReadOnlyList<T>? said, IReadOnlyList<TrackStretch>? marked) where T : class =>
        said is null || marked is not { Count: > 0 } ? said
        : said.Where(s => !marked.Any(m => m.Holds(StretchOf(s)))).ToArray();

    private static TrackStretch StretchOf(object said) => said switch
    {
        HeardSection h => new TrackStretch(h.StartSector, h.LengthSectors),
        SectionSplit s => s.Stretch,
        _ => default,
    };

    /// <summary>Whether every section of a track has a rating, the sections being those of <see cref="AllFine"/>.</summary>
    // @spec NAME-141
    public static bool AllRated(
        IReadOnlyList<TrackStretch> spots, IReadOnlyList<HeardSection>? heard, IReadOnlyList<SectionSplit>? splits,
        IReadOnlyList<TrackStretch>? marked = null)
    {
        return spots.Count > 0 ? spots.All(Spot)
            : Whole(splits, marked) is { Count: > 0 } whole ? whole.All(s => Spot(s.Stretch))
            : Whole(heard, marked)?.Any(h => h.Rating is not null) == true;

        bool Spot(TrackStretch spot)
        {
            var over = splits?.Where(s => s.Stretch.Overlaps(spot)).ToArray() ?? Array.Empty<SectionSplit>();
            return over.Length > 0 ? over.All(s => s.Pieces().All(Has)) : Has(spot);
        }

        bool Has(TrackStretch stretch) =>
            heard?.Any(h => h.Rating is not null && h.Holds(stretch.StartSector, stretch.LengthSectors)) == true;
    }

    /// <summary>
    /// Whether every section of a track is rated and none worse than 2: there is a slight defect at
    /// most, and nothing left to do about it.
    /// </summary>
    // @spec SES-292, UI-255
    public static bool NothingMajor(
        IReadOnlyList<TrackStretch> spots, IReadOnlyList<HeardSection>? heard, IReadOnlyList<SectionSplit>? splits,
        IReadOnlyList<TrackStretch>? marked = null) =>
        heard?.Max(h => h.Rating) <= 2 && AllRated(spots, heard, splits, marked);

    /// <summary>The parts a recorded track's person marked.</summary>
    public static IReadOnlyList<TrackStretch> Marked(DiscItem item) =>
        item.MarkedParts?.Select(m => m.Stretch).ToArray() ?? Array.Empty<TrackStretch>();

    /// <summary>Whether a spot of this kind is one the person judges: audio not shown right by reading.</summary>
    public static bool IsJudged(RingMarkKind kind) =>
        kind is RingMarkKind.Voted or RingMarkKind.NotChecked or RingMarkKind.Silence or RingMarkKind.Rebuilt;

    /// <summary>
    /// A stretch cut where what is said of it changes, each part with its rating: 1 throughout a
    /// track said to sound fine, and null where nothing, or "not fine" without a number, was said.
    /// </summary>
    // @spec SES-327
    public static IReadOnlyList<(TrackStretch Stretch, int? Rating)> Cut(
        TrackStretch stretch, IReadOnlyList<HeardSection>? heard, bool soundsFine)
    {
        if (soundsFine)
        {
            return new[] { (stretch, (int?)1) };
        }

        var edges = (heard ?? Array.Empty<HeardSection>())
            .SelectMany(h => new[] { h.StartSector, h.StartSector + h.LengthSectors })
            .Where(e => e > stretch.StartSector && e < stretch.EndSector)
            .Prepend(stretch.StartSector)
            .Append(stretch.EndSector)
            .Distinct()
            .Order()
            .ToArray();
        var parts = new List<(TrackStretch Stretch, int? Rating)>();
        for (var i = 0; i + 1 < edges.Length; i++)
        {
            var (from, to) = (edges[i], edges[i + 1]);
            var rating = heard?.FirstOrDefault(h => h.Holds(from, to - from))?.Rating;
            if (parts.Count > 0 && parts[^1].Rating == rating)
            {
                parts[^1] = (new TrackStretch(parts[^1].Stretch.StartSector, to - parts[^1].Stretch.StartSector), rating);
            }
            else
            {
                parts.Add((new TrackStretch(from, to - from), rating));
            }
        }

        return parts;
    }

    /// <summary>The rating of a whole spot: its worst from 2 to 5, else 1 where all of it is.</summary>
    // @spec SES-329
    public static int? RatingOf(TrackStretch spot, IReadOnlyList<HeardSection>? heard, bool soundsFine)
    {
        var parts = Cut(spot, heard, soundsFine);
        var worst = parts.Max(p => p.Rating);
        return worst > 1 || parts.All(p => p.Rating == 1) ? worst : null;
    }

    /// <summary>What was said of a section that is not split; null where nothing was.</summary>
    public static HeardSection? Of(TrackStretch section, IReadOnlyList<TrackStretch> spots, IReadOnlyList<HeardSection>? heard)
    {
        var within = spots.Where(section.Overlaps).DefaultIfEmpty(section).ToArray();
        return within.All(s => IsFine(s, heard, null))
            ? new HeardSection(section.StartSector, section.LengthSectors, true)
            : heard?.Where(h => !h.Fine && h.Overlaps(section.StartSector, section.LengthSectors)).MaxBy(h => h.Rating ?? 0);
    }

    /// <summary>
    /// The ratings of a section once its dividers are changed: each piece keeps its own while their
    /// number stays the same, and otherwise has the one shared by all the pieces it is made from.
    /// </summary>
    // @spec SES-295
    public static IReadOnlyList<HeardSection> Carried(
        IReadOnlyList<(TrackStretch Stretch, HeardSection? Said)> before, IReadOnlyList<TrackStretch> after)
    {
        var carried = new List<HeardSection>();
        for (var i = 0; i < after.Count; i++)
        {
            var from = before.Count == after.Count
                ? new[] { before[i].Said }
                : before.Where(b => b.Stretch.Overlaps(after[i])).Select(b => b.Said).ToArray();
            if (from.Length > 0 && from[0] is { } said && from.All(f => f is not null && f.Fine == said.Fine && f.Rating == said.Rating))
            {
                carried.Add(new HeardSection(after[i].StartSector, after[i].LengthSectors, said.Fine, said.Rating));
            }
        }

        return carried;
    }
}
