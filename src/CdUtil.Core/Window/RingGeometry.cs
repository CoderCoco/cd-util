using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What an arc of the disc ring stands for, which gives its colour.</summary>
public enum RingArcKind
{
    Track,
    Fill,
    Recovered,
    ToCheck,
    Unreadable,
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
    /// The arcs in drawing order: for each segment its track, its fill and its marks, the
    /// recovered ones first so one to check is drawn over them.
    /// </summary>
    // @spec UI-111, UI-112, UI-113, UI-114, UI-117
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

            arcs.Add(new RingArc(start, sweep, RingArcKind.Track));
            if (segment.Filled > 0)
            {
                arcs.Add(new RingArc(start, sweep * Math.Min(segment.Filled, 1), RingArcKind.Fill));
            }

            foreach (var mark in segment.Marks.OrderBy(m => m.Kind))
            {
                var width = Math.Min(sweep, Math.Max(NarrowestMark, mark.Length * sweep));
                // Not Math.Clamp: rounding can put the upper bound a hair below the lower one.
                var from = Math.Max(start, Math.Min(start + mark.Start * sweep, start + sweep - width));
                arcs.Add(new RingArc(from, width, mark.Kind == RingMarkKind.Recovered ? RingArcKind.Recovered : RingArcKind.ToCheck));
            }
        }

        return arcs;
    }
}
