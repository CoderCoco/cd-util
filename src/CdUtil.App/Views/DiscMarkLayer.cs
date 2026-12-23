using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The drive's mark on a disc map: a ringed dot on a layer of its own, gliding from one sector to
/// the next, so that it moves without the disc under it being painted again.
/// </summary>
// @spec UI-225, UI-226, UI-227, UI-228
internal sealed class DiscMarkLayer
{
    private readonly MarkGlide _glide = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Func<int?> _sector;
    private readonly Func<double, MapPoint?> _place;
    private readonly double _radius;
    private bool _gliding;

    /// <param name="sector">The sector to mark now, if any.</param>
    /// <param name="place">Where a sector, or a place between two, lies on the element.</param>
    /// <param name="radius">Of the ring round the dot.</param>
    public DiscMarkLayer(Func<int?> sector, Func<double, MapPoint?> place, double radius)
    {
        _sector = sector;
        _place = place;
        _radius = radius;
    }

    public DrawingVisual Visual { get; } = new();

    public void Draw()
    {
        var now = _clock.Elapsed;
        _glide.MoveTo(_sector(), now);
        Follow(_glide.Moving(now));

        using var context = Visual.RenderOpen();
        if (_glide.At(now) is not { } sector || _place(sector) is not { } mark)
        {
            return;
        }

        var at = new Point(mark.X, mark.Y);
        var text = AppTheme.Brush("TextBrush");
        context.DrawEllipse(AppTheme.Brush("SurfaceBrush"), new Pen(text, 2), at, _radius, _radius);
        context.DrawEllipse(text, null, at, _radius / 2, _radius / 2);
    }

    /// <summary>Gives up asking for frames, as the element goes.</summary>
    public void Stop() => Follow(false);

    // Frames are asked for only while the mark is on its way.
    private void Follow(bool moving)
    {
        if (moving == _gliding)
        {
            return;
        }

        _gliding = moving;
        if (moving)
        {
            CompositionTarget.Rendering += OnFrame;
        }
        else
        {
            CompositionTarget.Rendering -= OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e) => Draw();
}
