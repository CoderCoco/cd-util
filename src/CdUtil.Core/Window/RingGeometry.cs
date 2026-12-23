using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What an arc of the disc ring stands for, which gives its colour.</summary>
public enum RingArcKind
{
    Track,
    Fill,
    HardToReadPending,
    MatchedOnReread,
    ThreeReads,
    Voted,
    NotChecked,
    Silence,
    Rebuilt,
    Unreadable,
    AgainWaiting,
    Again,
    Rated2,
    Rated3,
    Rated4,
    Rated5,
}

/// <summary>One arc to draw: angles in degrees, 0 at the top, clockwise.</summary>
public sealed record RingArc(double Start, double Sweep, RingArcKind Kind);

/// <summary>Where the arcs of the disc ring lie.</summary>
public static class RingGeometry
{
    private const double Full = 360;
    private const double Gap = 1.5;
    private const double NarrowestMark = 3;

    /// <summary>
    /// The arcs in drawing order: for each segment its track, its fill and its marks, a mark of a
    /// later kind over one of an earlier kind.
    /// </summary>
    // @spec UI-111, UI-112, UI-113, UI-114, UI-117, UI-152
    public static IReadOnlyList<RingArc> Arcs(DiscRing? ring)
    {
        var arcs = new List<RingArc>();
        var total = ring?.Segments.Sum(s => (double)s.Weight) ?? 0;
        if (ring is null || total <= 0)
        {
            return arcs;
        }

        double before = 0;
        foreach (var segment in ring.Segments)
        {
            var start = Full * before / total;
            var share = Full * segment.Weight / total;
            before += segment.Weight;

            // A share too small to give up the whole gap gives up half of itself, so it still shows.
            var sweep = ring.Segments.Count == 1 ? share : share - Math.Min(Gap, share / 2);
            if (sweep <= 0)
            {
                continue;
            }

            // Marks would hide the problem colour of a track that could not be read.
            if (segment.Unreadable)
            {
                arcs.Add(new RingArc(start, sweep, RingArcKind.Unreadable));
                continue;
            }

            // @spec UI-259
            if (segment.Again is { } again)
            {
                arcs.Add(new RingArc(start, sweep, RingArcKind.AgainWaiting));
                if (again > 0)
                {
                    arcs.Add(new RingArc(start, sweep * Math.Min(again, 1), RingArcKind.Again));
                }
            }
            else
            {
                arcs.Add(new RingArc(start, sweep, RingArcKind.Track));
                if (segment.Filled > 0)
                {
                    arcs.Add(new RingArc(start, sweep * Math.Min(segment.Filled, 1), RingArcKind.Fill));
                }
            }

            foreach (var mark in segment.Marks.OrderBy(m => m.Kind))
            {
                var width = Math.Min(sweep, Math.Max(NarrowestMark, mark.Length * sweep));
                // Not Math.Clamp: rounding can put the upper bound a hair below the lower one.
                var from = Math.Max(start, Math.Min(start + mark.Start * sweep, start + sweep - width));
                arcs.Add(new RingArc(from, width, ArcKind(mark.Kind)));
            }
        }

        return arcs;
    }

    public static RingArcKind ArcKind(RingMarkKind kind) => kind switch
    {
        RingMarkKind.HardToReadPending => RingArcKind.HardToReadPending,
        RingMarkKind.MatchedOnReread => RingArcKind.MatchedOnReread,
        RingMarkKind.ThreeReads => RingArcKind.ThreeReads,
        RingMarkKind.Voted => RingArcKind.Voted,
        RingMarkKind.NotChecked => RingArcKind.NotChecked,
        RingMarkKind.Rebuilt => RingArcKind.Rebuilt,
        >= RingMarkKind.Rated2 => RingArcKind.Rated2 + (kind - RingMarkKind.Rated2),
        _ => RingArcKind.Silence,
    };

    /// <summary>What a colour of the ring stands for, in words.</summary>
    public static string Name(RingArcKind kind) => kind switch
    {
        RingArcKind.HardToReadPending => "hard to read, check pending",
        RingArcKind.MatchedOnReread => "matched on re-read",
        RingArcKind.ThreeReads => "three reads matched",
        RingArcKind.Voted => "pieced together by vote",
        RingArcKind.NotChecked => "not checked",
        RingArcKind.Rebuilt => "repaired",
        RingArcKind.Silence or RingArcKind.Unreadable => "silence",
        RingArcKind.Again or RingArcKind.AgainWaiting => "being read again",
        >= RingArcKind.Rated2 => RatingLevel.All[kind - RingArcKind.Rated2 + 1].Name,
        _ => "both reads agreed",
    };

    /// <summary>The names for a disc read with Verify off, where no check is to come.</summary>
    // @spec UI-175, UI-189
    internal static string UnverifiedName(RingArcKind kind) => kind switch
    {
        RingArcKind.Fill => "read, not verified",
        RingArcKind.HardToReadPending => "hard to read, not verified",
        _ => Name(kind),
    };

    /// <summary>Whether the disc of this map was read with Verify off.</summary>
    internal static bool Unverified(DiscMap? map) =>
        map?.Runs.Any(r => r.Status == DiscMapStatus.ReadNotVerified) == true;

    /// <summary>
    /// Names each colour on a ring that has at least one spot; empty otherwise. A track that could
    /// not be read is drawn in the colour of silence.
    /// </summary>
    // @spec UI-153, UI-175, UI-189
    public static IReadOnlyList<LegendEntry> Legend(IReadOnlyList<RingArc> arcs, bool unverified = false)
    {
        var present = arcs.Select(a => a.Kind switch
        {
            RingArcKind.Unreadable => RingArcKind.Silence,
            RingArcKind.AgainWaiting => RingArcKind.Again,
            var kind => kind,
        }).ToHashSet();
        var spots = new[]
        {
            RingArcKind.HardToReadPending, RingArcKind.MatchedOnReread, RingArcKind.ThreeReads, RingArcKind.Voted,
            RingArcKind.NotChecked, RingArcKind.Silence, RingArcKind.Rebuilt, RingArcKind.Rated2, RingArcKind.Rated3,
            RingArcKind.Rated4, RingArcKind.Rated5,
        };
        return spots.Any(present.Contains)
            ? spots.Prepend(RingArcKind.Again).Prepend(RingArcKind.Fill).Where(present.Contains)
                .Select(k => new LegendEntry(k, unverified ? UnverifiedName(k) : Name(k)))
                .ToArray()
            : Array.Empty<LegendEntry>();
    }
}
