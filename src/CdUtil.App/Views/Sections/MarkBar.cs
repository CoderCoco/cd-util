using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The whole track as one bar in the mark editor: the sections already listed shaded, and the stretch
/// being marked, whose two edges are dragged.
/// </summary>
// @spec UI-611
public sealed class MarkBar : FrameworkElement
{
    private const double Grab = 8;

    public static readonly DependencyProperty MarkerProperty = DependencyProperty.Register(
        nameof(Marker), typeof(MarkEditorViewModel), typeof(MarkBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (bar, e) => ((MarkBar)bar).Follow(e)));

    private bool? _draggingStart;

    public MarkEditorViewModel? Marker
    {
        get => (MarkEditorViewModel?)GetValue(MarkerProperty);
        set => SetValue(MarkerProperty, value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Marker is not { } marker)
        {
            return;
        }

        e.Handled = true;
        var x = e.GetPosition(this).X;
        var start = marker.StartShare * ActualWidth;
        var end = marker.EndShare * ActualWidth;
        _draggingStart = Math.Abs(x - start) <= Grab ? true : Math.Abs(x - end) <= Grab ? false : Math.Abs(x - start) < Math.Abs(x - end);
        CaptureMouse();
        Drag(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        Cursor = Marker is { } marker && (Math.Abs(x - marker.StartShare * ActualWidth) <= Grab || Math.Abs(x - marker.EndShare * ActualWidth) <= Grab)
            ? Cursors.SizeWE : Cursors.Hand;
        if (IsMouseCaptured)
        {
            Drag(e);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e) => _draggingStart = null;

    private void Drag(MouseEventArgs e)
    {
        var share = e.GetPosition(this).X / Math.Max(1, ActualWidth);
        if (_draggingStart == true) Marker?.DragStart(share);
        else if (_draggingStart == false) Marker?.DragEnd(share);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        if (Marker is not { } marker)
        {
            return;
        }

        var top = (height - 10) / 2;
        drawingContext.DrawRoundedRectangle(Colour("RingTrackBrush"), null, new Rect(0, top, width, 10), 5, 5);
        drawingContext.PushOpacity(0.45);
        foreach (var shaded in marker.Shaded)
        {
            drawingContext.DrawRectangle(Colour("AttentionBrush"), null,
                new Rect(shaded.Start * width, top - 4, Math.Max(2, shaded.Length * width), 18));
        }

        drawingContext.Pop();

        var left = marker.StartShare * width;
        var wide = Math.Max(2, marker.LengthShare * width);
        var brush = Colour(marker.CanMark ? "GoodBrush" : "ProblemBrush");
        drawingContext.DrawRectangle(brush, null, new Rect(left, top - 6, wide, 22));
        foreach (var edge in new[] { left, left + wide })
        {
            drawingContext.DrawRoundedRectangle(Colour("TextBrush"), null, new Rect(edge - 2, 0, 4, height), 2, 2);
        }
    }

    private void Follow(DependencyPropertyChangedEventArgs e)
    {
        // Weakly, since the editor outlives the views it is shown in.
        if (e.OldValue is MarkEditorViewModel old)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnChanged, "");
        }

        if (e.NewValue is MarkEditorViewModel marker)
        {
            PropertyChangedEventManager.AddHandler(marker, OnChanged, "");
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private Brush? Colour(string key) => TryFindResource(key) as Brush;
}
