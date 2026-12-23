using System.Windows;
using System.Windows.Media;

namespace CdUtil.App.Views;

/// <summary>
/// The playhead at a share of its width: a line over the whole height with a knob, both with a rim
/// of the card's colour. It is laid over everything else on a bar and lets the pointer through.
/// </summary>
// @spec UI-457
public sealed class PlayheadMark : FrameworkElement
{
    private const double Rim = 2;

    public static readonly DependencyProperty AtProperty = Painted<double?>(nameof(At), null);
    public static readonly DependencyProperty BrushProperty = Painted<Brush?>(nameof(Brush), null);
    public static readonly DependencyProperty RimBrushProperty = Painted<Brush?>(nameof(RimBrush), null);
    public static readonly DependencyProperty KnobAtTopProperty = Painted(nameof(KnobAtTop), false);

    public PlayheadMark() => IsHitTestVisible = false;

    /// <summary>Where it is; at the start where the section has not been played.</summary>
    public double? At
    {
        get => (double?)GetValue(AtProperty);
        set => SetValue(AtProperty, value);
    }

    public Brush? Brush
    {
        get => (Brush?)GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    public Brush? RimBrush
    {
        get => (Brush?)GetValue(RimBrushProperty);
        set => SetValue(RimBrushProperty, value);
    }

    /// <summary>Whether the knob is at the head of the line, clear of what is under it, or in its middle.</summary>
    public bool KnobAtTop
    {
        get => (bool)GetValue(KnobAtTopProperty);
        set => SetValue(KnobAtTopProperty, value);
    }

    private static DependencyProperty Painted<T>(string name, T none) => DependencyProperty.Register(
        name, typeof(T), typeof(PlayheadMark),
        new FrameworkPropertyMetadata(none, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext drawingContext)
    {
        var x = ActualWidth * Math.Clamp(At ?? 0, 0, 1);
        var line = new Rect(x - 2, 0, 4, ActualHeight);
        var knob = new Point(x, KnobAtTop ? 4 : ActualHeight / 2);
        drawingContext.DrawRoundedRectangle(RimBrush, null, Rect.Inflate(line, Rim, Rim), 4, 4);
        drawingContext.DrawEllipse(RimBrush, null, knob, 8 + Rim, 8 + Rim);
        drawingContext.DrawRoundedRectangle(Brush, null, line, 2, 2);
        drawingContext.DrawEllipse(Brush, null, knob, 8, 8);
    }
}
