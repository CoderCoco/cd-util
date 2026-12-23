using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A point: of the disc, whose edge is 1 from its centre, or of the screen.</summary>
public readonly record struct MapPoint(double X, double Y);

/// <summary>A stretch of the line in one status, between two shares of the line's length.</summary>
public sealed record DiscMapStroke(double From, double To, DiscMapStatus Status);

/// <summary>Where a track starts: the line across the spiral and the place of its number, on screen.</summary>
public sealed record DiscMapTrackMark(int Number, MapPoint From, MapPoint To, MapPoint Label);

/// <summary>
/// Which part of the disc is shown in a view of a given size: how far it is zoomed in, and the
/// point of the disc in the middle of the view.
/// </summary>
// @spec UI-170
public sealed record DiscMapView(double Width, double Height, double Zoom = 1, double FocusX = 0, double FocusY = 0)
{
    // Room round the whole disc for the number of a track that starts near its edge.
    private const double Margin = 24;
    private const double WheelStep = 1.25;

    /// <summary>Screen units to the disc's radius.</summary>
    public double Scale => Math.Max(1, Math.Min(Width, Height) / 2 - Margin) * Zoom;

    public MapPoint ToScreen(MapPoint disc) =>
        new(Width / 2 + (disc.X - FocusX) * Scale, Height / 2 + (disc.Y - FocusY) * Scale);

    public MapPoint ToDisc(MapPoint screen) =>
        new(FocusX + (screen.X - Width / 2) / Scale, FocusY + (screen.Y - Height / 2) / Scale);

    /// <summary>Zoomed by so many notches of the wheel, what is under the pointer staying there.</summary>
    public DiscMapView ZoomedAbout(MapPoint screen, double notches)
    {
        var zoom = Math.Clamp(Zoom * Math.Pow(WheelStep, notches), 1, DiscMapGeometry.MaximumZoom);
        if (zoom <= 1)
        {
            return Whole();
        }

        var under = ToDisc(screen);
        var zoomed = this with { Zoom = zoom };
        return zoomed.FocusedOn(
            under.X - (screen.X - Width / 2) / zoomed.Scale,
            under.Y - (screen.Y - Height / 2) / zoomed.Scale);
    }

    /// <summary>Moved with the pointer by so much of the screen.</summary>
    public DiscMapView Dragged(double x, double y) => FocusedOn(FocusX - x / Scale, FocusY - y / Scale);

    public DiscMapView Whole() => this with { Zoom = 1, FocusX = 0, FocusY = 0 };

    // The middle of the view never leaves the disc, so the disc cannot be lost.
    private DiscMapView FocusedOn(double x, double y)
    {
        var beyond = Math.Max(1, Math.Sqrt(x * x + y * y));
        return this with { FocusX = x / beyond, FocusY = y / beyond };
    }
}

/// <summary>
/// Where things lie on the disc map: the audio drawn as a spiral from the centre outward, clockwise
/// from the top, each sector's place along it in proportion by length of line.
/// </summary>
public static class DiscMapGeometry
{
    public const int Turns = 150;
    public const double InnerRadius = 0.2;
    public const double MaximumZoom = 40;
    public const double TurnSpacing = (1 - InnerRadius) / Turns;

    private const double FullTurn = 2 * Math.PI;
    private const int ShortestSpot = 3;

    // Length of line to the square of the radius: the line between two radii covers the ring between
    // them, the turns being close enough together to be taken for circles.
    private const double SquareSpan = 1 - InnerRadius * InnerRadius;

    /// <summary>The length of the whole line, the disc's radius being 1.</summary>
    public static double LineLength => Math.PI * SquareSpan / TurnSpacing;

    private static double RadiusAt(double share) => Math.Sqrt(InnerRadius * InnerRadius + share * SquareSpan);

    private static double ShareOfRadius(double radius) =>
        Math.Clamp((radius * radius - InnerRadius * InnerRadius) / SquareSpan, 0, 1);

    private static double AngleAt(double radius) => (radius - InnerRadius) / TurnSpacing * FullTurn;

    private static double RadiusOfAngle(double angle) => InnerRadius + angle / FullTurn * TurnSpacing;

    private static MapPoint Polar(double radius, double angle) =>
        new(radius * Math.Sin(angle), -radius * Math.Cos(angle));

    /// <summary>The share of the line so many turns from its start.</summary>
    internal static double ShareOfTurn(double turns) => ShareOfRadius(InnerRadius + turns * TurnSpacing);

    /// <summary>The point of the disc at a share of the line.</summary>
    // @spec UI-166
    public static MapPoint PointAt(double share)
    {
        var radius = RadiusAt(share);
        return Polar(radius, AngleAt(radius));
    }

    /// <summary>The share of the line at a point of the disc; null off the spiral.</summary>
    // @spec UI-169
    public static double? ShareAt(MapPoint disc)
    {
        var radius = Math.Sqrt(disc.X * disc.X + disc.Y * disc.Y);
        var turned = Math.Atan2(disc.X, -disc.Y) / FullTurn;
        if (turned < 0)
        {
            turned += 1;
        }

        // The turn of the spiral nearest the point at its angle.
        var turn = Math.Round((radius - InnerRadius) / TurnSpacing - turned);
        var angle = (turn + turned) * FullTurn;
        const double Slack = 1e-6;
        if (angle < -Slack || angle > Turns * FullTurn + Slack
            || Math.Abs(radius - RadiusOfAngle(angle)) > TurnSpacing / 2 + Slack)
        {
            return null;
        }

        return ShareOfRadius(RadiusOfAngle(angle));
    }

    /// <summary>
    /// The runs as stretches that do not overlap, for a line so many pixels long: a spot at least
    /// three pixels, and a pixel of several statuses in the one latest in the order of precedence.
    /// </summary>
    // @spec UI-166, UI-167
    public static IReadOnlyList<DiscMapStroke> Strokes(DiscMap map, double linePixels)
    {
        var first = map.Runs[0].StartSector;
        var total = map.EndSector - first;
        if (total <= 0 || linePixels <= 0)
        {
            return Array.Empty<DiscMapStroke>();
        }

        var pixels = Math.Max(1, (int)Math.Ceiling(linePixels));
        var perPixel = total / linePixels;
        var edges = new List<(int At, int Change, DiscMapStatus Status)>(map.Runs.Count * 2);
        for (var i = 0; i < map.Runs.Count; i++)
        {
            var run = map.Runs[i];
            var end = i + 1 < map.Runs.Count ? map.Runs[i + 1].StartSector : map.EndSector;
            var from = Math.Clamp((int)Math.Floor((run.StartSector - first) / perPixel + 1e-6), 0, pixels - 1);
            var to = Math.Clamp((int)Math.Ceiling((end - first) / perPixel - 1e-6), from + 1, pixels);
            if (run.Status >= DiscMapStatus.Unsettled && to - from < ShortestSpot)
            {
                to = Math.Min(pixels, from + ShortestSpot);
                from = Math.Max(0, to - ShortestSpot);
            }

            edges.Add((from, 1, run.Status));
            edges.Add((to, -1, run.Status));
        }

        edges.Sort((a, b) => a.At.CompareTo(b.At));

        var covering = new int[(int)DiscMapStatus.Rebuilt + 1];
        var strokes = new List<DiscMapStroke>();
        for (var i = 0; i < edges.Count;)
        {
            var at = edges[i].At;
            for (; i < edges.Count && edges[i].At == at; i++)
            {
                covering[Precedence(edges[i].Status)] += edges[i].Change;
            }

            var rank = Array.FindLastIndex(covering, c => c > 0);
            if (rank < 0 || i >= edges.Count)
            {
                continue;
            }

            var status = OfPrecedence(rank);
            var stroke = new DiscMapStroke(Math.Min(1, at / linePixels), Math.Min(1, edges[i].At / linePixels), status);
            if (strokes.Count > 0 && strokes[^1].Status == status && strokes[^1].To == stroke.From)
            {
                strokes[^1] = strokes[^1] with { To = stroke.To };
            }
            else
            {
                strokes.Add(stroke);
            }
        }

        return strokes;
    }

    /// <summary>How finely the small disc map places things: parts of one turn of the spiral.</summary>
    private const int OverviewSteps = 36;

    /// <summary>How many turns of the spiral lie before a share of the line.</summary>
    public static double TurnsAt(double share) => (RadiusAt(share) - InnerRadius) / TurnSpacing;

    /// <summary>
    /// What the small disc map draws: first the audio as stretches of one status that together cover
    /// the disc, a spot taking on the status around it, then each spot and each stretch not agreed
    /// yet, a later one in the order of precedence after the ones it is to lie over. Places are
    /// rounded to 10 degrees of a turn, so the result changes only when the picture would.
    /// </summary>
    // @spec UI-203, UI-204
    public static IReadOnlyList<DiscMapStroke> Overview(DiscMap map)
    {
        var first = map.Runs[0].StartSector;
        double total = map.EndSector - first;
        if (total <= 0)
        {
            return Array.Empty<DiscMapStroke>();
        }

        var ground = new List<DiscMapStroke>();
        var marks = new List<DiscMapStroke>();
        var under = map.Runs.Select(r => r.Status).FirstOrDefault(s => s < DiscMapStatus.Unsettled);
        for (var i = 0; i < map.Runs.Count; i++)
        {
            var status = map.Runs[i].Status;
            var end = i + 1 < map.Runs.Count ? map.Runs[i + 1].StartSector : map.EndSector;
            var from = (map.Runs[i].StartSector - first) / total;
            var to = (end - first) / total;
            if (status >= DiscMapStatus.Unsettled)
            {
                var low = Step(from, Math.Floor);
                var high = Math.Max(Step(to, Math.Ceiling), low + 1);
                marks.Add(new DiscMapStroke(Share(low), Share(high), status));
            }
            else
            {
                under = status;
            }

            var (begins, ends) = (Share(Step(from, Math.Round)), Share(Step(to, Math.Round)));
            if (ends <= begins)
            {
                continue;
            }

            if (ground.Count > 0 && ground[^1].Status == under)
            {
                ground[^1] = ground[^1] with { To = ends };
            }
            else
            {
                ground.Add(new DiscMapStroke(begins, ends, under));
            }
        }

        foreach (var sameStatus in marks.GroupBy(m => m.Status).OrderBy(g => Precedence(g.Key)))
        {
            DiscMapStroke? held = null;
            foreach (var mark in sameStatus)
            {
                if (held is { } open && mark.From <= open.To)
                {
                    held = open with { To = Math.Max(open.To, mark.To) };
                    continue;
                }

                if (held is { } done)
                {
                    ground.Add(done);
                }

                held = mark;
            }

            ground.Add(held!);
        }

        return ground;

        static int Step(double share, Func<double, double> round) =>
            (int)round(TurnsAt(share) * OverviewSteps + (round == Math.Floor ? 1e-6 : round == Math.Ceiling ? -1e-6 : 0));

        static double Share(int step) => Math.Min(1, ShareOfTurn((double)step / OverviewSteps));
    }

    // Both reads agreed ranks below the statuses of audio no check has passed, against their order.
    private static int Precedence(DiscMapStatus status) => status switch
    {
        DiscMapStatus.Agreed => 1,
        DiscMapStatus.ReadOnce => 2,
        DiscMapStatus.ReadNotVerified => 3,
        _ => (int)status,
    };

    private static DiscMapStatus OfPrecedence(int rank) => rank switch
    {
        1 => DiscMapStatus.Agreed,
        2 => DiscMapStatus.ReadOnce,
        3 => DiscMapStatus.ReadNotVerified,
        _ => (DiscMapStatus)rank,
    };

    /// <summary>
    /// A sector of the spot painted at a point of the view; null where none is. A spot is found
    /// within a few pixels of its line, as it is painted wider than a turn where turns are fine.
    /// </summary>
    // @spec UI-182
    public static int? SpotAt(DiscMap map, DiscMapView view, MapPoint pointer)
    {
        const double Reach = 4;

        var first = map.Runs[0].StartSector;
        double total = map.EndSector - first;
        var under = ShareAt(view.ToDisc(pointer));
        var nearest = Math.Max(Reach, TurnSpacing * view.Scale / 2);
        int? found = null;
        foreach (var stroke in Strokes(map, LineLength * view.Scale).Where(s => s.Status >= DiscMapStatus.HardToReadPending))
        {
            foreach (var line in Path(view, stroke.From, stroke.To))
            {
                for (var i = 1; i < line.Count; i++)
                {
                    var away = Distance(pointer, line[i - 1], line[i]);
                    if (away <= nearest)
                    {
                        nearest = away;
                        var share = under is { } on ? Math.Clamp(on, stroke.From, stroke.To) : (stroke.From + stroke.To) / 2;
                        found = first + (int)(share * total);
                    }
                }
            }
        }

        return found;

        static double Distance(MapPoint point, MapPoint from, MapPoint to)
        {
            var (x, y) = (to.X - from.X, to.Y - from.Y);
            var length = x * x + y * y;
            var along = length > 0 ? Math.Clamp(((point.X - from.X) * x + (point.Y - from.Y) * y) / length, 0, 1) : 0;
            var (dx, dy) = (point.X - from.X - along * x, point.Y - from.Y - along * y);
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>The sector of the disc at a share of the line.</summary>
    public static int SectorAt(DiscMap map, double share)
    {
        var first = map.Runs[0].StartSector;
        var total = map.EndSector - first;
        return first + Math.Clamp((int)(share * total), 0, total - 1);
    }

    /// <summary>
    /// The lines, in screen units, that draw a stretch of the spiral where it is in view. Turns out
    /// of view are left out, so zooming in costs no more than the whole disc.
    /// </summary>
    // @spec UI-166, UI-170
    public static IReadOnlyList<IReadOnlyList<MapPoint>> Path(DiscMapView view, double from, double to)
    {
        const double Spare = 20;
        const double LongestChord = 4;
        const double WidestStep = Math.PI / 60;

        var lines = new List<IReadOnlyList<MapPoint>>();
        var low = view.ToDisc(new MapPoint(-Spare, -Spare));
        var high = view.ToDisc(new MapPoint(view.Width + Spare, view.Height + Spare));
        var nearest = Length(Math.Clamp(0, low.X, high.X), Math.Clamp(0, low.Y, high.Y));
        var farthest = Length(Math.Max(Math.Abs(low.X), Math.Abs(high.X)), Math.Max(Math.Abs(low.Y), Math.Abs(high.Y)));
        from = Math.Max(from, ShareOfRadius(Math.Max(InnerRadius, nearest - TurnSpacing)));
        to = Math.Min(to, ShareOfRadius(Math.Max(InnerRadius, farthest + TurnSpacing)));
        if (from >= to)
        {
            return lines;
        }

        var angle = AngleAt(RadiusAt(from));
        var last = AngleAt(RadiusAt(to));
        var before = view.ToScreen(Polar(RadiusOfAngle(angle), angle));
        var line = new List<MapPoint>();
        while (angle < last)
        {
            angle = Math.Min(last, angle + Math.Min(WidestStep, LongestChord / (RadiusOfAngle(angle) * view.Scale)));
            var point = view.ToScreen(Polar(RadiusOfAngle(angle), angle));
            if (InView(before) || InView(point))
            {
                if (line.Count == 0)
                {
                    line.Add(before);
                }

                line.Add(point);
            }
            else if (line.Count > 0)
            {
                lines.Add(line);
                line = new List<MapPoint>();
            }

            before = point;
        }

        if (line.Count > 0)
        {
            lines.Add(line);
        }

        return lines;

        bool InView(MapPoint p) =>
            p.X >= -Spare && p.Y >= -Spare && p.X <= view.Width + Spare && p.Y <= view.Height + Spare;

        static double Length(double x, double y) => Math.Sqrt(x * x + y * y);
    }

    /// <summary>A thin line across the spiral at each track's start, with where its number goes.</summary>
    // @spec UI-168
    public static IReadOnlyList<DiscMapTrackMark> TrackMarks(DiscMap map, DiscMapView view)
    {
        const double Half = 7;
        const double Beside = 10;

        var first = map.Runs[0].StartSector;
        double total = map.EndSector - first;
        return map.Tracks.Select(track =>
        {
            var disc = PointAt(Math.Clamp((track.StartSector - first) / total, 0, 1));
            var length = Math.Sqrt(disc.X * disc.X + disc.Y * disc.Y);
            var (x, y) = (disc.X / length, disc.Y / length);
            var at = view.ToScreen(disc);
            return new DiscMapTrackMark(
                track.Number,
                new MapPoint(at.X - x * Half, at.Y - y * Half),
                new MapPoint(at.X + x * Half, at.Y + y * Half),
                new MapPoint(at.X - y * Beside, at.Y + x * Beside));
        }).ToArray();
    }
}
