using System.Windows;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>Draws the arcs of the disc ring, later arcs over earlier ones.</summary>
// @spec UI-111, UI-112, UI-113, UI-114, UI-152
public sealed class DiscRingElement : FrameworkElement
{
    private static readonly Brush Track = Frozen(0xD1, 0xD1, 0xD1);

    // Hues in order from certain to lost, the same in both looks.
    private static readonly Brush Fill = Frozen(0x1D, 0x9E, 0x75);
    private static readonly Brush HardToReadPending = Frozen(0x85, 0xB7, 0xEB);
    private static readonly Brush MatchedOnReread = Frozen(0x22, 0xC3, 0xD6);
    private static readonly Brush ThreeReads = Frozen(0x3F, 0x6F, 0xE0);
    private static readonly Brush Voted = Frozen(0xF5, 0xD2, 0x1F);
    private static readonly Brush NotChecked = Frozen(0xEC, 0x7A, 0x1C);
    private static readonly Brush Silence = Frozen(0xD6, 0x33, 0x3A);
    private static readonly Brush Rebuilt = Frozen(0x8E, 0x5B, 0xD9);

    private static readonly Brush Again = Frozen(0xD4, 0x54, 0x9B);

    /// <summary>The same, faint, for a track waiting to be read again.</summary>
    private static readonly Brush AgainWaiting = Faint(0xD4, 0x54, 0x9B);

    private static Brush Faint(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x55, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>The colour of a kind of arc, also used to name it in a legend.</summary>
    // @spec UI-152, UI-233
    public static Brush BrushFor(RingArcKind kind) => kind switch
    {
        RingArcKind.Fill => Fill,
        RingArcKind.HardToReadPending => HardToReadPending,
        RingArcKind.MatchedOnReread => MatchedOnReread,
        RingArcKind.ThreeReads => ThreeReads,
        RingArcKind.Voted => Voted,
        RingArcKind.NotChecked => NotChecked,
        RingArcKind.Silence or RingArcKind.Unreadable => Silence,
        RingArcKind.Rebuilt => Rebuilt,
        RingArcKind.Again => Again,
        RingArcKind.AgainWaiting => AgainWaiting,
        _ => Track,
    };

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(double), typeof(DiscRingElement),
        new FrameworkPropertyMetadata(6d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How thick the ring is.</summary>
    public double Stroke
    {
        get => (double)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public static readonly DependencyProperty ArcsProperty = DependencyProperty.Register(
        nameof(Arcs), typeof(IReadOnlyList<RingArc>), typeof(DiscRingElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<RingArc>? Arcs
    {
        get => (IReadOnlyList<RingArc>?)GetValue(ArcsProperty);
        set => SetValue(ArcsProperty, value);
    }

    /// <summary>The colour of the empty track, which follows the theme; grey when not given.</summary>
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(DiscRingElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    /// <summary>How far a repair being tried has got, shown as a light round the outside; null for none.</summary>
    public static readonly DependencyProperty RepairShareProperty = DependencyProperty.Register(
        nameof(RepairShare), typeof(double?), typeof(DiscRingElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    // @spec UI-269
    public double? RepairShare
    {
        get => (double?)GetValue(RepairShareProperty);
        set => SetValue(RepairShareProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var centre = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        var radius = (Math.Min(RenderSize.Width, RenderSize.Height) - Stroke) / 2;
        if (radius <= 0)
        {
            return;
        }

        var track = TrackBrush ?? Track;

        foreach (var arc in Arcs ?? Array.Empty<RingArc>())
        {
            var pen = new Pen(arc.Kind == RingArcKind.Track ? track : BrushFor(arc.Kind), Stroke);

            // An arc cannot end where it starts, so a whole circle is drawn as one.
            if (arc.Sweep >= 359.99)
            {
                drawingContext.DrawEllipse(null, pen, centre, radius, radius);
                continue;
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(On(arc.Start), isFilled: false, isClosed: false);
                context.ArcTo(On(arc.Start + arc.Sweep), new Size(radius, radius), 0, arc.Sweep > 180,
                    SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            geometry.Freeze();
            drawingContext.DrawGeometry(null, pen, geometry);
        }

        if (RepairShare is { } share)
        {
            var out1 = radius + Stroke / 2 + 4;
            var light = AppTheme.Brush("TextBrush");
            var end = Math.Clamp(share, 0, 0.999) * 360;
            var run = new StreamGeometry();
            using (var context = run.Open())
            {
                context.BeginFigure(At(0, out1), isFilled: false, isClosed: false);
                context.ArcTo(At(end, out1), new Size(out1, out1), 0, end > 180,
                    SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            run.Freeze();
            drawingContext.DrawGeometry(null, new Pen(light, 3), run);
            drawingContext.DrawEllipse(light, null, At(end, out1), 4.5, 4.5);
        }

        Point On(double degrees) => At(degrees, radius);

        Point At(double degrees, double from)
        {
            var radians = degrees * Math.PI / 180;
            return new Point(centre.X + from * Math.Sin(radians), centre.Y - from * Math.Cos(radians));
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
