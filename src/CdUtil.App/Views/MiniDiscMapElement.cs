using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The small disc map: a filled band for each entry of <see cref="Bands"/>, inmost first. It
/// repaints no more than once a second, a change arriving sooner waiting its turn.
/// </summary>
// @spec UI-203, UI-206
public sealed class MiniDiscMapElement : FrameworkElement
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static readonly DependencyProperty BandsProperty = DependencyProperty.Register(
        nameof(Bands), typeof(IReadOnlyList<DiscMapStatus>), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, _) => ((MiniDiscMapElement)element).OnBandsChanged()));

    private DispatcherTimer? _waiting;
    private long? _shownAt;

    public IReadOnlyList<DiscMapStatus>? Bands
    {
        get => (IReadOnlyList<DiscMapStatus>?)GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(DiscMark?), typeof(MiniDiscMapElement),
        new PropertyMetadata(null, (element, _) => ((MiniDiscMapElement)element)._layer.Draw()));

    private readonly DiscMarkLayer _layer;

    public MiniDiscMapElement()
    {
        _layer = new DiscMarkLayer(() => Mark?.Sector, PlaceOf, 6);
        AddVisualChild(_layer.Visual);
        SizeChanged += (_, _) => _layer.Draw();
        Loaded += (_, _) => _layer.Draw();
        Unloaded += (_, _) => _layer.Stop();
    }

    /// <summary>Where the drive is, marked over the bands at its place on the spiral.</summary>
    // @spec UI-237, UI-238
    public DiscMark? Mark
    {
        get => (DiscMark?)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _layer.Visual;

    private MapPoint? PlaceOf(double sector)
    {
        if (Mark is not { } mark || mark.End <= mark.First)
        {
            return null;
        }

        var point = DiscMapGeometry.PointAt(Math.Clamp((sector - mark.First + 0.5) / (mark.End - mark.First), 0, 1));
        var scale = Math.Min(ActualWidth, ActualHeight) / 2;
        return new MapPoint(ActualWidth / 2 + point.X * scale, ActualHeight / 2 + point.Y * scale);
    }

    /// <summary>The bands as last painted.</summary>
    public IReadOnlyList<DiscMapStatus>? Shown { get; private set; }

    private void OnBandsChanged()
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
        Shown = Bands;
        _shownAt = Shown is null ? null : Environment.TickCount64;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Shown is not { Count: > 0 } bands)
        {
            return;
        }

        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var scale = Math.Min(ActualWidth, ActualHeight) / 2;
        for (var from = 0; from < bands.Count;)
        {
            var to = from + 1;
            while (to < bands.Count && bands[to] == bands[from])
            {
                to++;
            }

            var inner = DiscMapGeometry.BandRadius(from, bands.Count) * scale;
            var outer = DiscMapGeometry.BandRadius(to, bands.Count) * scale;
            var middle = (inner + outer) / 2;
            // A little wider than the band, so no seam shows between neighbours.
            var pen = new Pen(DiscMapElement.BrushFor(bands[from]), outer - inner + 0.3);
            drawingContext.DrawEllipse(null, pen, centre, middle, middle);
            from = to;
        }
    }
}
