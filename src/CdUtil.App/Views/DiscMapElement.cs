using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// Paints the disc map its data context holds and passes the pointer on to it. Where everything
/// lies is decided by <see cref="DiscMapGeometry"/>.
/// </summary>
// @spec UI-166, UI-167, UI-168, UI-169, UI-170, UI-182
public sealed class DiscMapElement : FrameworkElement
{
    // Turns closer than this are painted solid, or the gaps between them make patterns of their own.
    private const double SeparateTurns = 4;
    private const double NarrowestSpot = 3;

    private DiscMapViewModel? _model;
    private Point? _dragged;
    private Point? _pressed;

    /// <summary>How many times the disc itself has been painted.</summary>
    public int DiscPaints { get; private set; }

    public DiscMapElement()
    {
        Cursor = Cursors.Hand;
        ClipToBounds = true;
        DataContextChanged += (_, _) => Follow(DataContext as DiscMapViewModel);
        SizeChanged += (_, _) => _model?.Resize(ActualWidth, ActualHeight);
    }

    /// <summary>The colour of a status, also used to name it in the legend.</summary>
    // @spec UI-152, UI-166, UI-172, UI-175, UI-176
    public static Brush BrushFor(DiscMapStatus status) => status switch
    {
        DiscMapStatus.NotRead => AppTheme.Brush("NotReadBrush"),
        DiscMapStatus.ReadOnce or DiscMapStatus.ReadNotVerified => AppTheme.Brush("ReadOnceBrush"),
        DiscMapStatus.Agreed => DiscRingElement.BrushFor(RingArcKind.Fill),
        _ => DiscRingElement.BrushFor(RingGeometry.ArcKind((RingMarkKind)(status - DiscMapStatus.HardToReadPending))),
    };

    private void Follow(DiscMapViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
            if (ActualWidth > 0)
            {
                _model.Resize(ActualWidth, ActualHeight);
            }
        }

        InvalidateVisual();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiscMapViewModel.Map) or nameof(DiscMapViewModel.View))
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        DiscPaints++;

        // Painted over its whole area so the wheel and a drag work between the turns too.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_model is not { Map: { } map } model)
        {
            return;
        }

        var view = model.View;
        var spacing = DiscMapGeometry.TurnSpacing * view.Scale;
        var width = spacing < SeparateTurns ? spacing + 0.5 : spacing * 0.85;
        var strokes = DiscMapGeometry.Strokes(map, DiscMapGeometry.LineLength * view.Scale);

        // In the order of the statuses, which paints every spot over the audio around it.
        foreach (var status in strokes.GroupBy(s => s.Status).OrderBy(g => g.Key))
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                foreach (var stroke in status)
                {
                    foreach (var line in DiscMapGeometry.Path(view, stroke.From, stroke.To))
                    {
                        context.BeginFigure(On(line[0]), isFilled: false, isClosed: false);
                        context.PolyLineTo(line.Skip(1).Select(On).ToList(), isStroked: true, isSmoothJoin: true);
                    }
                }
            }

            geometry.Freeze();

            // A spot is wider than a turn where turns are fine, so it can be seen on the whole disc.
            var thickness = status.Key >= DiscMapStatus.HardToReadPending ? Math.Max(NarrowestSpot, width) : width;
            var pen = new Pen(BrushFor(status.Key), thickness) { LineJoin = PenLineJoin.Round };
            drawingContext.DrawGeometry(null, pen, geometry);
        }

        DrawTracks(drawingContext, map, view);

        static Point On(MapPoint point) => new(point.X, point.Y);
    }

    // @spec UI-168
    private void DrawTracks(DrawingContext drawingContext, DiscMap map, DiscMapView view)
    {
        var text = AppTheme.Brush("TextBrush");
        var surface = AppTheme.Brush("SurfaceBrush");
        var line = new Pen(text, 1.5);
        var font = new Typeface("Segoe UI");
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var mark in DiscMapGeometry.TrackMarks(map, view))
        {
            drawingContext.DrawLine(line, new Point(mark.From.X, mark.From.Y), new Point(mark.To.X, mark.To.Y));
            var number = new FormattedText(
                mark.Number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, font, 11, text, pixelsPerDip);
            var box = new Rect(
                mark.Label.X - number.Width / 2 - 3, mark.Label.Y - number.Height / 2,
                number.Width + 6, number.Height);
            drawingContext.DrawRoundedRectangle(surface, null, box, 4, 4);
            drawingContext.DrawText(number, new Point(box.X + 3, box.Y));
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _model?.Wheel(At(e), e.Delta / (double)Mouse.MouseWheelDeltaForOneLine);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2)
        {
            _model?.ShowWhole();
            return;
        }

        _dragged = e.GetPosition(this);
        _pressed = _dragged;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragged is { } from)
        {
            var to = e.GetPosition(this);
            _dragged = to;
            if (_pressed is { } pressed && Moved(pressed, to))
            {
                _pressed = null;
            }

            _model?.Drag(to.X - from.X, to.Y - from.Y);
        }

        _model?.Hover(At(e));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        // A press that did not go on to drag the disc is a click.
        // @spec UI-182
        var clicked = _pressed is not null;
        _pressed = null;
        ReleaseMouseCapture();
        if (clicked)
        {
            _model?.Click(At(e));
        }
    }

    private static bool Moved(Point from, Point to) =>
        Math.Abs(to.X - from.X) > SystemParameters.MinimumHorizontalDragDistance
        || Math.Abs(to.Y - from.Y) > SystemParameters.MinimumVerticalDragDistance;

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragged = null;
        _pressed = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _model?.Hover(null);
    }

    private MapPoint At(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        return new MapPoint(point.X, point.Y);
    }
}

/// <summary>The colour of a legend entry of the disc map.</summary>
public sealed class DiscMapBrushConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DiscMapStatus status ? DiscMapElement.BrushFor(status) : null;
}
