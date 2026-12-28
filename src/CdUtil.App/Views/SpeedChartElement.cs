using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// Draws one chart of a speed or a share against time: shading, the scale's lines, the disc's
/// limit and the line. While anything on it is still in view it redraws itself as often as its
/// width needs for the line to move left without visible steps.
/// </summary>
// @spec UI-120, UI-140, UI-149
public sealed class SpeedChartElement : FrameworkElement
{
    private const double LineWidth = 2;
    private const double MostMovedAtOnce = 0.25;

    /// <summary>
    /// The time between redraws of a chart so wide: that in which it moves a quarter of a unit,
    /// no shorter than 40 ms and no longer than 150, which leaves a late timer room over 5 a second.
    /// </summary>
    // @spec UI-149
    public static TimeSpan RedrawEvery(double width) => TimeSpan.FromMilliseconds(
        width > 0 ? Math.Clamp(1000 * MostMovedAtOnce * SpeedChart.Seconds / width, 40, 150) : 150);

    public static readonly DependencyProperty ChartProperty = DependencyProperty.Register(
        nameof(Chart), typeof(SpeedChart), typeof(SpeedChartElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnChartChanged));
    public static readonly DependencyProperty LineBrushProperty = Register<Brush>(nameof(LineBrush));
    public static readonly DependencyProperty LimitBrushProperty = Register<Brush>(nameof(LimitBrush));
    public static readonly DependencyProperty ShadeBrushProperty = Register<Brush>(nameof(ShadeBrush));
    public static readonly DependencyProperty AxisBrushProperty = Register<Brush>(nameof(AxisBrush));

    /// <summary>Tells the present moment.</summary>
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    private readonly DispatcherTimer _redraw;

    public SpeedChartElement()
    {
        _redraw = new DispatcherTimer(DispatcherPriority.Render, Dispatcher) { Interval = RedrawEvery(0) };
        _redraw.Stop();
        _redraw.Tick += (_, _) =>
        {
            InvalidateVisual();
            UpdateRedrawing();
        };
        Loaded += (_, _) => UpdateRedrawing();
        Unloaded += (_, _) => UpdateRedrawing();
        IsVisibleChanged += (_, _) => UpdateRedrawing();
        SizeChanged += (_, _) => _redraw.Interval = RedrawEvery(ActualWidth);
    }

    /// <summary>Whether the chart is being redrawn as time passes.</summary>
    public bool IsRedrawing => _redraw.IsEnabled;

    public SpeedChart? Chart
    {
        get => (SpeedChart?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    public Brush? LineBrush
    {
        get => (Brush?)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush? LimitBrush
    {
        get => (Brush?)GetValue(LimitBrushProperty);
        set => SetValue(LimitBrushProperty, value);
    }

    public Brush? ShadeBrush
    {
        get => (Brush?)GetValue(ShadeBrushProperty);
        set => SetValue(ShadeBrushProperty, value);
    }

    public Brush? AxisBrush
    {
        get => (Brush?)GetValue(AxisBrushProperty);
        set => SetValue(AxisBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = RenderSize.Width;
        var height = RenderSize.Height - LineWidth;
        if (width <= 0 || height <= 0 || Chart is not { } chart)
        {
            return;
        }

        Point At(double x, double y) => new(x * width, LineWidth / 2 + (1 - y) * height);
        var drawing = chart.At(Now());

        foreach (var span in drawing.Shaded)
        {
            drawingContext.DrawRectangle(ShadeBrush, null, new Rect(At(span.From, 1), At(span.To, 0)));
        }

        // The baseline, and above it the lines the scale's labels stand by.
        var axis = new Pen(AxisBrush, 1);
        drawingContext.DrawLine(axis, At(0, 0), At(1, 0));
        drawingContext.DrawLine(axis, At(0, 0.5), At(1, 0.5));
        drawingContext.DrawLine(axis, At(0, 1), At(1, 1));

        if (chart.LimitY is { } limit)
        {
            var dashed = new Pen(LimitBrush, 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) };
            drawingContext.DrawLine(dashed, At(0, limit), At(1, limit));
        }

        var pen = new Pen(LineBrush, LineWidth) { LineJoin = PenLineJoin.Round };
        foreach (var line in drawing.Lines)
        {
            if (line.Count == 1)
            {
                drawingContext.DrawEllipse(LineBrush, null, At(line[0].X, line[0].Y), LineWidth / 2, LineWidth / 2);
                continue;
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(At(line[0].X, line[0].Y), isFilled: false, isClosed: false);
                context.PolyLineTo(line.Skip(1).Select(p => At(p.X, p.Y)).ToArray(), isStroked: true, isSmoothJoin: true);
            }

            geometry.Freeze();
            drawingContext.DrawGeometry(null, pen, geometry);
        }
    }

    private static void OnChartChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((SpeedChartElement)sender).UpdateRedrawing();

    private void UpdateRedrawing() => _redraw.IsEnabled = IsLoaded && IsVisible && Chart?.MovesAt(Now()) == true;

    private static DependencyProperty Register<T>(string name) => DependencyProperty.Register(
        name, typeof(T), typeof(SpeedChartElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
