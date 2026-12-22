using System.Windows;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>Draws the arcs of the disc ring, later arcs over earlier ones.</summary>
// @spec UI-111, UI-112, UI-113, UI-114, UI-144
public sealed class DiscRingElement : FrameworkElement
{
    private static readonly Brush Track = Frozen(0xD1, 0xD1, 0xD1);
    private static readonly Brush Fill = Frozen(0x1D, 0x9E, 0x75);
    private static readonly Brush Recovered = Frozen(0xEF, 0x9F, 0x27);
    private static readonly Brush ToCheck = Frozen(0xD8, 0x5A, 0x30);
    private static readonly Brush HardToRead = Frozen(0x85, 0xB7, 0xEB);
    private static readonly Brush Unreadable = Frozen(0xE2, 0x4B, 0x4A);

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
            var pen = new Pen(arc.Kind switch
            {
                RingArcKind.Fill => Fill,
                RingArcKind.Recovered => Recovered,
                RingArcKind.ToCheck => ToCheck,
                RingArcKind.Unreadable => Unreadable,
                RingArcKind.HardToRead => HardToRead,
                _ => track,
            }, Stroke);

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

        Point On(double degrees)
        {
            var radians = degrees * Math.PI / 180;
            return new Point(centre.X + radius * Math.Sin(radians), centre.Y - radius * Math.Cos(radians));
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
