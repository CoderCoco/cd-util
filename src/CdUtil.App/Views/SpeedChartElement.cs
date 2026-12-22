using System.Windows;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>Draws the read speed chart: shading, the baseline, the disc's limit and the line.</summary>
// @spec UI-120
public sealed class SpeedChartElement : FrameworkElement
{
    private const double LineWidth = 2;

    public static readonly DependencyProperty ChartProperty = Register<SpeedChart>(nameof(Chart));
    public static readonly DependencyProperty LineBrushProperty = Register<Brush>(nameof(LineBrush));
    public static readonly DependencyProperty LimitBrushProperty = Register<Brush>(nameof(LimitBrush));
    public static readonly DependencyProperty ShadeBrushProperty = Register<Brush>(nameof(ShadeBrush));
    public static readonly DependencyProperty AxisBrushProperty = Register<Brush>(nameof(AxisBrush));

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

        foreach (var span in chart.Shaded)
        {
            drawingContext.DrawRectangle(ShadeBrush, null, new Rect(At(span.From, 1), At(span.To, 0)));
        }

        drawingContext.DrawLine(new Pen(AxisBrush, 1), At(0, 0), At(1, 0));

        if (chart.LimitY is { } limit)
        {
            var dashed = new Pen(LimitBrush, 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) };
            drawingContext.DrawLine(dashed, At(0, limit), At(1, limit));
        }

        if (chart.Points.Count == 1)
        {
            drawingContext.DrawEllipse(LineBrush, null, At(chart.Points[0].X, chart.Points[0].Y), LineWidth, LineWidth);
        }

        if (chart.Points.Count < 2)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(At(chart.Points[0].X, chart.Points[0].Y), isFilled: false, isClosed: false);
            context.PolyLineTo(chart.Points.Skip(1).Select(p => At(p.X, p.Y)).ToArray(), isStroked: true, isSmoothJoin: true);
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(null, new Pen(LineBrush, LineWidth) { LineJoin = PenLineJoin.Round }, geometry);
    }

    private static DependencyProperty Register<T>(string name) => DependencyProperty.Register(
        name, typeof(T), typeof(SpeedChartElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
