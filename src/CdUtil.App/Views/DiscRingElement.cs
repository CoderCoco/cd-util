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

    // The ratings, from mild to severe; the themes carry the same fills. @spec UI-530, UI-531
    private static readonly Brush Rated2 = Solid(0xA8, 0xD6, 0x3A);
    private static readonly Brush Rated3 = Solid(0xC9, 0xA5, 0x7B);
    private static readonly Brush Rated4 = Solid(0x9C, 0x5A, 0x2C);
    private static readonly Brush Rated5 = Solid(0xA8, 0x18, 0x5F);

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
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
        RingArcKind.Rated2 => Rated2,
        RingArcKind.Rated3 => Rated3,
        RingArcKind.Rated4 => Rated4,
        RingArcKind.Rated5 => Rated5,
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

    private readonly RepairLight _light;

    public DiscRingElement()
    {
        _light = new RepairLight(this, DrawLights);
        AddVisualChild(_light.Visual);
    }

    /// <summary>The lights that go round while a repair is being tried.</summary>
    public RepairLight Light => _light;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _light.Visual;

    /// <summary>How far a repair being tried has got, for which lights go round the ring; null for none.</summary>
    public static readonly DependencyProperty RepairShareProperty = DependencyProperty.Register(
        nameof(RepairShare), typeof(double?), typeof(DiscRingElement),
        new PropertyMetadata(null, (ring, e) => ((DiscRingElement)ring)._light.IsOn = e.NewValue is not null));

    // @spec UI-293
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

        Point On(double degrees) => At(centre, radius, degrees);
    }

    /// <summary>The point at an angle clockwise from the top.</summary>
    private static Point At(Point centre, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Point(centre.X + radius * Math.Sin(radians), centre.Y - radius * Math.Cos(radians));
    }

    /// <summary>A bright light and, opposite it, a faint one.</summary>
    // @spec UI-293
    private void DrawLights(DrawingContext context, Point centre)
    {
        const double Sweep = 46;
        var radius = (Math.Min(ActualWidth, ActualHeight) - Stroke) / 2;
        if (radius <= 0)
        {
            return;
        }

        foreach (var (start, opacity) in new[] { (0d, 0.75), (180d, 0.35) })
        {
            var pen = new Pen(new SolidColorBrush(Colors.White) { Opacity = opacity }, Stroke)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
            };
            var arc = new StreamGeometry();
            using (var figure = arc.Open())
            {
                figure.BeginFigure(At(centre, radius, start), isFilled: false, isClosed: false);
                figure.ArcTo(At(centre, radius, start + Sweep), new Size(radius, radius), 0, isLargeArc: false,
                    SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            arc.Freeze();
            context.DrawGeometry(null, pen, arc);
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
