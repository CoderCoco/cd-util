using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// A section's bar with its spots marked, which places the playhead where it is pressed or dragged.
/// Zoomed, for the split editor, it is tall, shows the pieces, and is double-clicked to divide it.
/// The playhead is a <see cref="PlayheadMark"/> laid over it.
/// </summary>
// @spec UI-452, UI-455, UI-461, UI-462, UI-467
public sealed class SectionBar : FrameworkElement
{
    private const double NarrowestMark = 2;

    public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(
        nameof(Section), typeof(SectionViewModel), typeof(SectionBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (bar, e) => ((SectionBar)bar).Follow(e)));

    public static readonly DependencyProperty IsZoomedProperty = DependencyProperty.Register(
        nameof(IsZoomed), typeof(bool), typeof(SectionBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private IReadOnlyList<PieceViewModel> _pieces = Array.Empty<PieceViewModel>();

    public SectionViewModel? Section
    {
        get => (SectionViewModel?)GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    public bool IsZoomed
    {
        get => (bool)GetValue(IsZoomedProperty);
        set => SetValue(IsZoomedProperty, value);
    }

    /// <summary>The pointer was pressed on this share of the bar.</summary>
    public async Task PressAsync(double share, int clicks)
    {
        if (Section is not { } section)
        {
            return;
        }

        if (IsZoomed && clicks == 2)
        {
            await section.SplitAtAsync(share);
        }
        else
        {
            section.DragPlayhead(share);
        }
    }

    protected override async void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        var dividing = IsZoomed && e.ClickCount == 2;
        if (!dividing)
        {
            CaptureMouse();
        }

        await PressAsync(ShareAt(e), e.ClickCount);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured)
        {
            Section?.DragPlayhead(ShareAt(e));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e) => Section?.DropPlayhead();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            Section?.StepPlayhead(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
        }
    }

    // Held down, a key moves the playhead many times; playing follows it once.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            Section?.DropPlayhead();
            e.Handled = true;
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => Section?.DropPlayhead();

    private double ShareAt(MouseEventArgs e) => e.GetPosition(this).X / Math.Max(1, ActualWidth);

    private void Follow(DependencyPropertyChangedEventArgs e)
    {
        // Weakly, since a section outlives the views it is shown in.
        if (e.OldValue is SectionViewModel old)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnSectionChanged, "");
        }

        if (e.NewValue is SectionViewModel section)
        {
            PropertyChangedEventManager.AddHandler(section, OnSectionChanged, "");
        }

        FollowPieces();
    }

    private void FollowPieces()
    {
        foreach (var piece in _pieces)
        {
            PropertyChangedEventManager.RemoveHandler(piece, OnPieceChanged, "");
        }

        _pieces = Section?.Pieces ?? Array.Empty<PieceViewModel>();
        foreach (var piece in _pieces)
        {
            PropertyChangedEventManager.AddHandler(piece, OnPieceChanged, "");
        }
    }

    private void OnSectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SectionViewModel.Pieces))
        {
            FollowPieces();
            InvalidateVisual();
        }
        else if (e.PropertyName is nameof(SectionViewModel.Marks) or nameof(SectionViewModel.SectionStart) or nameof(SectionViewModel.SectionEnd) || e.PropertyName is nameof(SectionViewModel.Playhead) && !IsZoomed)
        {
            InvalidateVisual();
        }
    }

    private void OnPieceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsZoomed && e.PropertyName is nameof(PieceViewModel.Start) or nameof(PieceViewModel.Length) or nameof(PieceViewModel.Tone) or nameof(PieceViewModel.Rating))
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        // Pressed anywhere in its height, not on the bar alone.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        if (Section is not { } section || width <= 0)
        {
            return;
        }

        if (IsZoomed)
        {
            var bar = new Rect(0, 0, width, height);
            drawingContext.PushClip(new RectangleGeometry(bar, 6, 6));
            drawingContext.DrawRectangle(Colour("RaisedBrush"), null, bar);
            foreach (var piece in _pieces)
            {
                var (tint, edge) = piece.Rating switch
                {
                    1 => ("GoodChipBrush", "GoodBrush"),
                    { } rating => ($"Rating{rating}TintBrush", $"Rating{rating}Brush"),
                    null when piece.IsNotFine => ("AttentionTintBrush", "AttentionBrush"),
                    null => ("RaisedBrush", "MutedBrush"),
                };
                var (left, wide) = (piece.Start * width, piece.Length * width);
                drawingContext.DrawRectangle(Colour(tint), null, new Rect(left, 0, wide, height));
                drawingContext.DrawRectangle(Colour(edge), null, new Rect(left, 0, wide, 3));
            }

            DrawMarks(22, 14, 2);
            drawingContext.Pop();

            // What is only heard, either side of the section, is veiled. @spec UI-637
            drawingContext.PushOpacity(0.6);
            var (start, end) = (section.SectionStart * width, section.SectionEnd * width);
            drawingContext.DrawRectangle(Colour("SurfaceBrush"), null, new Rect(0, 0, Math.Max(0, start), height));
            drawingContext.DrawRectangle(Colour("SurfaceBrush"), null, new Rect(end, 0, Math.Max(0, width - end), height));
            drawingContext.Pop();
        }
        else
        {
            var top = (height - 8) / 2;
            // What is only heard, either side of the section, is dimmer. @spec UI-637
            drawingContext.PushOpacity(0.4);
            DrawTrack();
            drawingContext.Pop();
            var (start, end) = (section.SectionStart * width, section.SectionEnd * width);
            drawingContext.PushClip(new RectangleGeometry(new Rect(start, 0, Math.Max(0, end - start), height)));
            DrawTrack();
            drawingContext.Pop();
            DrawMarks(top, 8, 1);
        }

        void DrawTrack()
        {
            var top = (height - 8) / 2;
            drawingContext.DrawRoundedRectangle(Colour("RingTrackBrush"), null, new Rect(0, top, width, 8), 4, 4);
            drawingContext.DrawRoundedRectangle(
                Colour("GoodBrush"), null, new Rect(0, top, width * Math.Clamp(section.Playhead ?? 0, 0, 1), 8), 4, 4);
        }

        void DrawMarks(double top, double high, double radius)
        {
            // @spec UI-532
            foreach (var mark in section.Marks)
            {
                var colour = Colour(mark.Rating switch
                {
                    null => "AttentionBrush",
                    1 => "GoodBrush",
                    { } rating => $"Rating{rating}Brush",
                });
                var wide = Math.Max(NarrowestMark, mark.Length * width);
                var left = Math.Clamp(mark.Start * width, 0, Math.Max(0, width - wide));
                drawingContext.DrawRoundedRectangle(colour, null, new Rect(left, top, wide, high), radius, radius);
            }
        }
    }

    private Brush? Colour(string key) => TryFindResource(key) as Brush;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>The bar as a slider from 0 to 100.</summary>
    // @spec UI-467
    private sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        private readonly SectionBar _bar;

        public Peer(SectionBar bar)
            : base(bar) => _bar = bar;

        public bool IsReadOnly => _bar.Section is null;
        public double LargeChange => 10;
        public double SmallChange => 1;
        public double Minimum => 0;
        public double Maximum => 100;
        public double Value => Math.Round(100 * (_bar.Section?.Playhead ?? 0));

        public void SetValue(double value)
        {
            _bar.Section?.DragPlayhead(value / 100);
            _bar.Section?.DropPlayhead();
        }

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(SectionBar);

        protected override bool IsKeyboardFocusableCore() => _bar.Focusable;
    }
}
