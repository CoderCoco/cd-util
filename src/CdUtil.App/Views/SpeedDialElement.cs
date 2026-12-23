using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CdUtil.App.Views;

/// <summary>
/// Draws the read speed as a speedometer: a half circle from zero to the top, filled as far as the
/// needle, with a tick at the maximum for the loaded disc.
/// </summary>
// @spec UI-212, UI-216
public sealed class SpeedDialElement : FrameworkElement
{
    private const double ArcWidth = 10;
    private const double NeedleWidth = 3;
    private const double HubRadius = 5;

    /// <summary>How long the needle takes to reach a new speed.</summary>
    public static TimeSpan Glide { get; } = TimeSpan.FromMilliseconds(250);

    public static readonly DependencyProperty SpeedProperty = DependencyProperty.Register(
        nameof(Speed), typeof(double), typeof(SpeedDialElement), new FrameworkPropertyMetadata(0.0, OnSpeedChanged));
    private static readonly DependencyProperty NeedleSpeedProperty = Register<double>(nameof(NeedleSpeed));
    public static readonly DependencyProperty TopProperty = Register<double>(nameof(Top));
    public static readonly DependencyProperty LimitProperty = Register<double?>(nameof(Limit));
    public static readonly DependencyProperty TrackBrushProperty = Register<Brush>(nameof(TrackBrush));
    public static readonly DependencyProperty FillBrushProperty = Register<Brush>(nameof(FillBrush));
    public static readonly DependencyProperty NeedleBrushProperty = Register<Brush>(nameof(NeedleBrush));
    public static readonly DependencyProperty TickBrushProperty = Register<Brush>(nameof(TickBrush));

    /// <summary>The latest read speed, as a multiple of playback.</summary>
    public double Speed
    {
        get => (double)GetValue(SpeedProperty);
        set => SetValue(SpeedProperty, value);
    }

    /// <summary>Where the needle is at this moment, which trails <see cref="Speed"/> while it glides.</summary>
    public double NeedleSpeed => (double)GetValue(NeedleSpeedProperty);

    /// <summary>The speed the right end of the arc stands for.</summary>
    public double Top
    {
        get => (double)GetValue(TopProperty);
        set => SetValue(TopProperty, value);
    }

    public double? Limit
    {
        get => (double?)GetValue(LimitProperty);
        set => SetValue(LimitProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public Brush? NeedleBrush
    {
        get => (Brush?)GetValue(NeedleBrushProperty);
        set => SetValue(NeedleBrushProperty, value);
    }

    public Brush? TickBrush
    {
        get => (Brush?)GetValue(TickBrushProperty);
        set => SetValue(TickBrushProperty, value);
    }

    /// <summary>The point the needle turns about, at the middle of the bottom edge.</summary>
    public static Point Centre(Size size) => new(size.Width / 2, size.Height - HubRadius);

    public static double Radius(Size size) =>
        Math.Max(0, Math.Min(size.Width / 2, size.Height - HubRadius) - ArcWidth / 2);

    /// <summary>The point at a share of the way along the dial, 0 at its left end and 1 at its right.</summary>
    public static Point PointAt(Point centre, double radius, double share)
    {
        var angle = Math.PI * (1 - share);
        return new Point(centre.X + radius * Math.Cos(angle), centre.Y - radius * Math.Sin(angle));
    }

    /// <summary>As tall as a half circle of its width needs.</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        new(0, double.IsInfinity(availableSize.Width) || availableSize.Width <= 0 ? 0 : availableSize.Width / 2 + HubRadius);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var centre = Centre(RenderSize);
        var radius = Radius(RenderSize);
        if (radius <= 0)
        {
            return;
        }

        var share = Share(NeedleSpeed);
        DrawArc(drawingContext, TrackBrush, centre, radius, 1);
        DrawArc(drawingContext, FillBrush, centre, radius, share);

        if (Limit is { } limit)
        {
            drawingContext.DrawLine(
                new Pen(TickBrush, 2),
                PointAt(centre, radius - ArcWidth / 2 - 2, Share(limit)),
                PointAt(centre, radius + ArcWidth / 2, Share(limit)));
        }

        var needle = new Pen(NeedleBrush, NeedleWidth) { EndLineCap = PenLineCap.Round };
        drawingContext.DrawLine(needle, centre, PointAt(centre, radius - ArcWidth, share));
        drawingContext.DrawEllipse(NeedleBrush, null, centre, HubRadius, HubRadius);
    }

    private double Share(double speed) => Top > 0 ? Math.Clamp(speed / Top, 0, 1) : 0;

    private static void DrawArc(DrawingContext context, Brush? brush, Point centre, double radius, double share)
    {
        if (share <= 0)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(PointAt(centre, radius, 0), isFilled: false, isClosed: false);
            figure.ArcTo(
                PointAt(centre, radius, share), new Size(radius, radius), 0,
                isLargeArc: false, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        context.DrawGeometry(null, new Pen(brush, ArcWidth), geometry);
    }

    private static void OnSpeedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var dial = (SpeedDialElement)sender;
        var speed = (double)e.NewValue;
        if (!dial.IsVisible)
        {
            dial.BeginAnimation(NeedleSpeedProperty, null);
            dial.SetValue(NeedleSpeedProperty, speed);
            return;
        }

        // The base value is where it ends up; the animation starts from where the needle is now.
        var from = dial.NeedleSpeed;
        dial.SetValue(NeedleSpeedProperty, speed);
        dial.BeginAnimation(NeedleSpeedProperty, new DoubleAnimation(from, speed, Glide, FillBehavior.Stop));
    }

    private static DependencyProperty Register<T>(string name) => DependencyProperty.Register(
        name, typeof(T), typeof(SpeedDialElement),
        new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));
}
