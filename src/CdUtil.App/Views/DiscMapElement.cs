using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private readonly DiscMarkLayer _mark;
    private readonly DrawingVisual _repair = new();
    private int[] _pixels = Array.Empty<int>();
    private WriteableBitmap? _picture;

    private DiscMapViewModel? _model;
    private Point? _dragged;
    private Point? _pressed;

    /// <summary>How many times the disc itself has been painted.</summary>
    public int DiscPaints { get; private set; }

    public DiscMapElement()
    {
        Cursor = Cursors.Hand;
        ClipToBounds = true;
        _mark = new DiscMarkLayer(() => _model?.MarkedSector, sector => _model?.PointOfSector(sector), 8);
        AddVisualChild(_repair);
        AddVisualChild(_mark.Visual);
        DataContextChanged += (_, _) => Follow(DataContext as DiscMapViewModel);
        SizeChanged += (_, _) => _model?.Resize(ActualWidth, ActualHeight);
        Loaded += (_, _) => _mark.Draw();
        Unloaded += (_, _) => _mark.Stop();
    }

    /// <summary>The colour of a status, also used to name it in the legend.</summary>
    // @spec UI-152, UI-166, UI-172, UI-175, UI-176, UI-277
    public static Brush BrushFor(DiscMapStatus status) => status switch
    {
        DiscMapStatus.NotRead => AppTheme.Brush("NotReadBrush"),
        DiscMapStatus.ReadOnce or DiscMapStatus.ReadNotVerified => AppTheme.Brush("ReadOnceBrush"),
        DiscMapStatus.Agreed => DiscRingElement.BrushFor(RingArcKind.Fill),
        DiscMapStatus.Unsettled => AppTheme.Brush("UnsettledBrush"),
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
        DrawRepair();
        _mark.Draw();
    }

    // @spec UI-294
    private void DrawRepair()
    {
        using var context = _repair.RenderOpen();
        if (_model?.RepairCircle() is not { } circle || circle.Radius <= 0) return;
        context.DrawEllipse(null, new Pen(AppTheme.Brush("TextBrush"), 3),
            new Point(circle.Centre.X, circle.Centre.Y), circle.Radius, circle.Radius);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiscMapViewModel.Map) or nameof(DiscMapViewModel.View))
        {
            InvalidateVisual();
            DrawRepair();
        }
        else if (e.PropertyName is nameof(DiscMapViewModel.RepairShare))
        {
            DrawRepair();
        }
        else if (e.PropertyName is nameof(DiscMapViewModel.Mark))
        {
            _mark.Draw();
        }
    }

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _repair : _mark.Visual;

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
        DrawNoAudio(drawingContext, DiscSpiral.Of(map), view);
        DrawDisc(drawingContext, map, view);
        DrawTracks(drawingContext, map, view);
    }

    // @spec UI-166, UI-222
    private void DrawDisc(DrawingContext drawingContext, DiscMap map, DiscMapView view)
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = (int)Math.Ceiling(view.Width * dpi);
        var height = (int)Math.Ceiling(view.Height * dpi);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (_picture is null || _picture.PixelWidth != width || _picture.PixelHeight != height)
        {
            _picture = new WriteableBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32, null);
            _pixels = new int[width * height];
        }

        var colours = Enum.GetValues<DiscMapStatus>().Select(Argb).ToArray();
        DiscMapRaster.Paint(map, view, dpi, width, height, colours, _pixels);
        _picture.WritePixels(new Int32Rect(0, 0, width, height), _pixels, width * 4, 0);
        drawingContext.DrawImage(_picture, new Rect(0, 0, width / dpi, height / dpi));

        static int Argb(DiscMapStatus status)
        {
            var colour = ((SolidColorBrush)BrushFor(status)).Color;
            return (colour.A << 24) | (colour.R << 16) | (colour.G << 8) | colour.B;
        }
    }

    // The part of a full disc past the end of this one's audio.
    // @spec UI-303
    private static void DrawNoAudio(DrawingContext drawingContext, DiscSpiral spiral, DiscMapView view)
    {
        var from = (spiral.Outer + DiscMapGeometry.TurnSpacing / 2) * view.Scale;
        var thick = view.Scale - from;
        if (thick <= 0)
        {
            return;
        }

        var centre = view.ToScreen(new MapPoint(0, 0));
        var middle = from + thick / 2;
        drawingContext.DrawEllipse(null, new Pen(AppTheme.Brush("NoAudioBrush"), thick), new Point(centre.X, centre.Y), middle, middle);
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
