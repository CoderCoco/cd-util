using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The small disc map: the rings and arcs of <see cref="Overview"/>, placed where the full map's
/// spiral puts them. It repaints no more than once a second, a change arriving sooner waiting its turn.
/// </summary>
// @spec UI-203, UI-204, UI-206
public sealed class MiniDiscMapElement : FrameworkElement
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>The least thickness and length an arc is drawn with.</summary>
    private const double ArcWidth = 3, ArcLength = 4;

    public static readonly DependencyProperty OverviewProperty = DependencyProperty.Register(
        nameof(Overview), typeof(IReadOnlyList<DiscMapStroke>), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, _) => ((MiniDiscMapElement)element).OnOverviewChanged()));

    public static readonly DependencyProperty SpiralProperty = DependencyProperty.Register(
        nameof(Spiral), typeof(DiscSpiral?), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, _) => ((MiniDiscMapElement)element).OnOverviewChanged()));

    /// <summary>Where the audio lies on the disc; a full disc's where not said.</summary>
    // @spec UI-302
    public DiscSpiral? Spiral
    {
        get => (DiscSpiral?)GetValue(SpiralProperty);
        set => SetValue(SpiralProperty, value);
    }

    private DiscSpiral Placed => Spiral ?? new DiscSpiral(DiscMapGeometry.InnerRadius, 1);

    private DispatcherTimer? _waiting;
    private long? _shownAt;

    public IReadOnlyList<DiscMapStroke>? Overview
    {
        get => (IReadOnlyList<DiscMapStroke>?)GetValue(OverviewProperty);
        set => SetValue(OverviewProperty, value);
    }

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(DiscMark?), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, _) => ((MiniDiscMapElement)element)._layer.Draw()));

    public static readonly DependencyProperty RepairShareProperty = DependencyProperty.Register(
        nameof(RepairShare), typeof(double?), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, e) => ((MiniDiscMapElement)element)._light.IsOn = e.NewValue is not null));

    /// <summary>How far a repair being tried has got, for which a beam goes round the map; null for none.</summary>
    // @spec UI-294
    public double? RepairShare
    {
        get => (double?)GetValue(RepairShareProperty);
        set => SetValue(RepairShareProperty, value);
    }

    private readonly RepairLight _light;
    private readonly DiscMarkLayer _layer;

    public MiniDiscMapElement()
    {
        _layer = new DiscMarkLayer(() => Mark?.Sector, PlaceOf, 6);
        _light = new RepairLight(this, DrawBeam);
        AddVisualChild(_light.Visual);
        AddVisualChild(_layer.Visual);
        SizeChanged += (_, _) => _layer.Draw();
        Loaded += (_, _) => _layer.Draw();
        Unloaded += (_, _) => _layer.Stop();
    }

    /// <summary>Where the drive is, marked over the map at its place on the spiral.</summary>
    // @spec UI-237, UI-238
    public DiscMark? Mark
    {
        get => (DiscMark?)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _light.Visual : _layer.Visual;

    /// <summary>The beam that goes round while a repair is being tried.</summary>
    public RepairLight Light => _light;

    // @spec UI-294
    private void DrawBeam(DrawingContext context, Point centre)
    {
        const double Sweep = 55;
        var edge = Placed.Outer * Math.Min(ActualWidth, ActualHeight) / 2;
        var beam = new StreamGeometry();
        using (var figure = beam.Open())
        {
            const double Angle = Sweep * Math.PI / 180;
            figure.BeginFigure(centre, isFilled: true, isClosed: true);
            figure.LineTo(new Point(centre.X, centre.Y - edge), isStroked: false, isSmoothJoin: false);
            figure.ArcTo(new Point(centre.X + edge * Math.Sin(Angle), centre.Y - edge * Math.Cos(Angle)), new Size(edge, edge), 0,
                isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
        }

        beam.Freeze();
        context.DrawGeometry(new SolidColorBrush(Colors.White) { Opacity = 0.28 }, null, beam);
    }

    private MapPoint? PlaceOf(double sector)
    {
        if (Mark is not { } mark || mark.End <= mark.First)
        {
            return null;
        }

        var point = DiscMapGeometry.PointAt(
            DiscSpiral.Of(mark.First, mark.End), Math.Clamp((sector - mark.First + 0.5) / (mark.End - mark.First), 0, 1));
        var scale = Math.Min(ActualWidth, ActualHeight) / 2;
        return new MapPoint(ActualWidth / 2 + point.X * scale, ActualHeight / 2 + point.Y * scale);
    }

    /// <summary>What was last painted.</summary>
    public IReadOnlyList<DiscMapStroke>? Shown { get; private set; }

    private void OnOverviewChanged()
    {
        // Already waiting: what is latest when the wait ends is what gets painted.
        if (_waiting is not null)
        {
            return;
        }

        var since = _shownAt is { } at ? TimeSpan.FromMilliseconds(Environment.TickCount64 - at) : Interval;
        if (since >= Interval)
        {
            Show();
            return;
        }

        _waiting = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = Interval - since };
        _waiting.Tick += (_, _) =>
        {
            _waiting!.Stop();
            _waiting = null;
            Show();
        };
        _waiting.Start();
    }

    private void Show()
    {
        Shown = Overview;
        _shownAt = Shown is null ? null : Environment.TickCount64;
        InvalidateVisual();
    }

    /// <summary>As tall as it is wide.</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        new(0, double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width);

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Shown is not { } strokes)
        {
            return;
        }

        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var scale = Math.Min(ActualWidth, ActualHeight) / 2;
        var spiral = Placed;
        var line = new Pen(AppTheme.Brush("HairlineBrush"), 1);
        drawingContext.DrawEllipse(AppTheme.Brush("PlatterBrush"), line, centre, scale - 0.5, scale - 0.5);
        // The part of a full disc past the end of this one's audio.
        // @spec UI-303
        var empty = (1 - spiral.Outer) * scale;
        if (empty > 1)
        {
            // Inside the disc's rim.
            empty -= 1;
            drawingContext.DrawEllipse(null, new Pen(AppTheme.Brush("NoAudioBrush"), empty), centre, scale - 1 - empty / 2, scale - 1 - empty / 2);
        }

        // The clamping ring and the hole.
        drawingContext.DrawEllipse(null, line, centre, spiral.Inner * scale * 0.68, spiral.Inner * scale * 0.68);
        drawingContext.DrawEllipse(AppTheme.Brush("WindowBrush"), line, centre, spiral.Inner * scale * 0.3, spiral.Inner * scale * 0.3);

        foreach (var stroke in strokes)
        {
            var from = DiscMapGeometry.TurnsAt(spiral, stroke.From);
            var to = DiscMapGeometry.TurnsAt(spiral, stroke.To);
            var inner = (spiral.Inner + from * DiscMapGeometry.TurnSpacing) * scale;
            var outer = (spiral.Inner + to * DiscMapGeometry.TurnSpacing) * scale;
            var middle = (inner + outer) / 2;
            var spot = stroke.Status >= DiscMapStatus.Unsettled;
            var brush = DiscMapElement.BrushFor(stroke.Status);
            if (!spot || to - from >= 1)
            {
                // A little wider than the ring, so no seam shows between neighbours.
                var width = spot ? Math.Max(ArcWidth, outer - inner) : outer - inner + 0.3;
                drawingContext.DrawEllipse(null, new Pen(brush, width), centre, middle, middle);
                continue;
            }

            var sweep = Math.Max(to - from, ArcLength / (2 * Math.PI * middle));
            var start = (from + to - sweep) / 2;
            var arc = new StreamGeometry();
            using (var context = arc.Open())
            {
                context.BeginFigure(At(start), isFilled: false, isClosed: false);
                context.ArcTo(At(start + sweep), new Size(middle, middle), 0, sweep > 0.5,
                    SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            drawingContext.DrawGeometry(null, new Pen(brush, ArcWidth), arc);

            // Clockwise from the top, as the spiral runs.
            Point At(double turns) => new(
                centre.X + middle * Math.Sin(turns * 2 * Math.PI), centre.Y - middle * Math.Cos(turns * 2 * Math.PI));
        }
    }
}
