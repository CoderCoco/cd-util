using System.Windows;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>A bar for how far through a clip playback is, with a mark at each spot's place.</summary>
// @spec UI-180
public sealed class ClipProgressElement : FrameworkElement
{
    private const double BarHeight = 6;
    private const double NarrowestMark = 2;

    public static readonly DependencyProperty ProgressProperty = Painted<double>(nameof(Progress), 0);
    public static readonly DependencyProperty MarksProperty = Painted<IReadOnlyList<ClipMark>?>(nameof(Marks), null);
    public static readonly DependencyProperty TrackBrushProperty = Painted<Brush?>(nameof(TrackBrush), null);
    public static readonly DependencyProperty FillBrushProperty = Painted<Brush?>(nameof(FillBrush), null);
    public static readonly DependencyProperty MarkBrushProperty = Painted<Brush?>(nameof(MarkBrush), null);

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IReadOnlyList<ClipMark>? Marks
    {
        get => (IReadOnlyList<ClipMark>?)GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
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

    public Brush? MarkBrush
    {
        get => (Brush?)GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    private static DependencyProperty Painted<T>(string name, T none) => DependencyProperty.Register(
        name, typeof(T), typeof(ClipProgressElement),
        new FrameworkPropertyMetadata(none, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var top = (ActualHeight - BarHeight) / 2;
        drawingContext.DrawRoundedRectangle(TrackBrush, null, new Rect(0, top, width, BarHeight), 3, 3);
        drawingContext.DrawRoundedRectangle(FillBrush, null, new Rect(0, top, width * Math.Clamp(Progress, 0, 1), BarHeight), 3, 3);

        // The whole height, so a mark still shows where the fill has passed it.
        foreach (var mark in Marks ?? Array.Empty<ClipMark>())
        {
            var wide = Math.Max(NarrowestMark, mark.Length * width);
            var left = Math.Clamp(mark.Start * width, 0, Math.Max(0, width - wide));
            drawingContext.DrawRectangle(MarkBrush, null, new Rect(left, 0, wide, ActualHeight));
        }
    }
}
