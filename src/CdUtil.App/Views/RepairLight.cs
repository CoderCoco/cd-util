using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CdUtil.App.Views;

/// <summary>
/// What turns over a disc ring or the small disc map while a repair is being tried. It turns only
/// while its element is in sight and Windows is set to show animations; otherwise it stands still.
/// </summary>
// @spec UI-293, UI-294, UI-420, UI-421
public sealed class RepairLight
{
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(2.4);

    /// <summary>Slow enough a turn that more frames would only cost power.</summary>
    private const int FramesASecond = 30;

    private readonly FrameworkElement _over;
    private readonly Action<DrawingContext, Point> _draw;
    private readonly RotateTransform _turned = new();
    private bool _on;

    /// <param name="over">The element it is drawn over, which holds <see cref="Visual"/>.</param>
    /// <param name="draw">Draws it unturned, about the point given.</param>
    public RepairLight(FrameworkElement over, Action<DrawingContext, Point> draw)
    {
        _over = over;
        _draw = draw;
        Visual.Transform = _turned;
        over.SizeChanged += (_, _) => Draw();
        over.IsVisibleChanged += (_, _) => Follow();
    }

    public DrawingVisual Visual { get; } = new();

    /// <summary>Whether it is moving.</summary>
    public bool IsTurning { get; private set; }

    /// <summary>Whether Windows is set to show animations. Setting it is for tests.</summary>
    public bool Animated { get; set; } = SystemParameters.ClientAreaAnimation;

    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on != value)
            {
                _on = value;
                Draw();
                Follow();
            }
        }
    }

    public void Draw()
    {
        var centre = new Point(_over.ActualWidth / 2, _over.ActualHeight / 2);
        _turned.CenterX = centre.X;
        _turned.CenterY = centre.Y;
        using var context = Visual.RenderOpen();
        if (_on && centre is { X: > 0, Y: > 0 })
        {
            _draw(context, centre);
        }
    }

    private void Follow()
    {
        var turning = _on && Animated && _over.IsVisible;
        if (turning == IsTurning)
        {
            return;
        }

        IsTurning = turning;
        DoubleAnimation? round = null;
        if (turning)
        {
            round = new DoubleAnimation(0, 360, Turn) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(round, FramesASecond);
        }

        _turned.BeginAnimation(RotateTransform.AngleProperty, round);
    }
}
