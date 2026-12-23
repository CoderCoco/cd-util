using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Views;

/// <summary>A track's state as a small drawing, said in words to a screen reader and on hover.</summary>
// @spec UI-025, UI-031, UI-186
public sealed class TrackMarkElement : FrameworkElement
{
    private const double Drawn = 18;

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(ItemDisplayState), typeof(TrackMarkElement),
        new FrameworkPropertyMetadata(ItemDisplayState.NotStarted, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether the track is saved and being checked further, drawn in the colour of audio not agreed yet.</summary>
    public static readonly DependencyProperty IsUnsettledProperty = DependencyProperty.Register(
        nameof(IsUnsettled), typeof(bool), typeof(TrackMarkElement),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether the track was rated all through with a 2 at worst, drawn as a dot in that rating's colour.</summary>
    public static readonly DependencyProperty IsSlightProperty = DependencyProperty.Register(
        nameof(IsSlight), typeof(bool), typeof(TrackMarkElement),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsSlight
    {
        get => (bool)GetValue(IsSlightProperty);
        set => SetValue(IsSlightProperty, value);
    }

    public ItemDisplayState State
    {
        get => (ItemDisplayState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public bool IsUnsettled
    {
        get => (bool)GetValue(IsUnsettledProperty);
        set => SetValue(IsUnsettledProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Drawn, Drawn);

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        // Takes the pointer over all of itself, for its words.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (IsUnsettled)
        {
            Turning("UnsettledTextBrush");
            return;
        }

        // @spec UI-544
        if (IsSlight)
        {
            drawingContext.DrawEllipse(AppTheme.Brush("Rating2TextBrush"), null, new Point(9, 9), 5, 5);
            return;
        }

        switch (State)
        {
            case ItemDisplayState.NotStarted:
                break;
            case ItemDisplayState.Reading:
            case ItemDisplayState.Checking:
                Turning("GoodTextBrush");
                break;
            case ItemDisplayState.Read:
            case ItemDisplayState.Encoding:
                drawingContext.DrawEllipse(AppTheme.Brush("GoodTextBrush"), null, new Point(9, 9), 3, 3);
                break;
            case ItemDisplayState.PlacedChecked:
                Lines("GoodTextBrush", "M 4,9.5 L 7.5,13 L 14,5.5");
                break;
            case ItemDisplayState.PlacedNotChecked:
                drawingContext.DrawEllipse(null, Line("SecondaryBrush"), new Point(9, 9), 5, 5);
                break;
            case ItemDisplayState.Repaired:
                Lines("GoodTextBrush", "M 9,4 L 9,14 M 4,9 L 14,9", 3);
                break;
            case ItemDisplayState.Flagged:
                Lines("AttentionTextBrush", "M 9,3 L 15.8,15 L 2.2,15 Z M 9,7.4 L 9,10.6 M 9,12.7 L 9,12.8");
                break;
            case ItemDisplayState.Unreadable:
                drawingContext.DrawEllipse(null, Line("ProblemTextBrush"), new Point(9, 9), 6, 6);
                Lines("ProblemTextBrush", "M 4.8,13.2 L 13.2,4.8");
                break;
            default:
                Lines("ProblemTextBrush", "M 5,5 L 13,13 M 13,5 L 5,13");
                break;
        }

        void Turning(string brush) => Lines(brush, "M 13.6,5.2 A 6,6 0 1 0 13.6,12.8", 2);

        void Lines(string brush, string path, double thickness = 1.6) =>
            drawingContext.DrawGeometry(null, Line(brush, thickness), Geometry.Parse(path));
    }

    private static Pen Line(string brush, double thickness = 1.6) => new(AppTheme.Brush(brush), thickness)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
    };
}
