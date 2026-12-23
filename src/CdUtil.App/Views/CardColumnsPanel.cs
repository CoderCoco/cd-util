using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace CdUtil.App.Views;

/// <summary>
/// A list's cards in as many equal columns as fit, none wider than a card is easy to read at. A card's column follows from its place in the
/// list, so opening one moves only the cards under it. Inside a scrolling list it builds only the
/// cards in or near what is in view: at a new size those in view at once, and the rest one at a time after.
/// </summary>
// @spec UI-300, UI-301, UI-519, UI-522, UI-588
public sealed class CardColumnsPanel : VirtualizingPanel, IScrollInfo
{
    private const double MinColumn = 560;
    private const double MaxColumn = 720;
    private const double Gap = 20;
    private const double Line = 16;
    private const double Wheel = 48;
    private const double UnmeasuredHeight = 100;

    // What each card measured when last built, for placing the ones not built now.
    private readonly Dictionary<object, double> _heights = new();
    private double[] _tops = Array.Empty<double>();
    private int _columns = 1;
    private double _columnWidth;
    private Size _extent;
    private Size _viewport;
    private double _offset;

    /// <summary>How far the cards near view, but not in it, have got at the size on offer.</summary>
    private enum Near
    {
        /// <summary>All laid out.</summary>
        Done,

        /// <summary>Left alone until the size has stood still.</summary>
        Waiting,

        /// <summary>Laid out one at a time.</summary>
        Filling,
    }

    /// <summary>The column width a card was last laid out for.</summary>
    private static readonly DependencyProperty LaidWidthProperty = DependencyProperty.RegisterAttached(
        "LaidWidth", typeof(double), typeof(CardColumnsPanel), new PropertyMetadata(double.NaN));

    private readonly DispatcherTimer _settle;
    private Near _near;
    private Size _offered;
    private bool _mayFill;
    private bool _leftOver;

    /// <summary>Where the list was scrolled to when cards were last dropped.</summary>
    private double _droppedAt;

    public CardColumnsPanel()
    {
        _settle = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = SettledAfter };
        _settle.Stop();
        _settle.Tick += (_, _) => Settle();
        Unloaded += (_, _) => _settle.Stop();
        Loaded += (_, _) =>
        {
            if (_near != Near.Done)
            {
                Settle();
            }
        };
    }

    /// <summary>How long a size stands before the cards near view are laid out at it.</summary>
    public static TimeSpan SettledAfter { get; } = TimeSpan.FromMilliseconds(200);

    private void Settle()
    {
        _settle.Stop();
        _near = Near.Filling;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinColumn : availableSize.Width;
        _columns = Math.Max(1, (int)((width + Gap) / (MinColumn + Gap)));
        _columnWidth = Math.Clamp((width - (_columns - 1) * Gap) / _columns, 0, MaxColumn);
        var virtualizing = ScrollOwner is not null && !double.IsInfinity(availableSize.Height);

        if (!virtualizing)
        {
            _settle.Stop();
            _near = Near.Done;
        }
        else if (availableSize != _offered)
        {
            _near = Near.Waiting;
            _settle.Stop();
            _settle.Start();
        }

        _offered = availableSize;
        _mayFill = _near == Near.Filling;
        _leftOver = false;

        // One guess for every card not yet built, held while placing again. Most cards are folded,
        // so the middle height is a better guess than the average.
        var estimate = _heights.Count > 0 ? _heights.Values.Order().ElementAt(_heights.Count / 2) : UnmeasuredHeight;
        var built = Place(virtualizing, availableSize.Height, estimate);

        // Building can find the list shorter than was thought, leaving the view past its end.
        for (var again = 0; again < 4 && virtualizing && _offset > Math.Max(0, _extent.Height - availableSize.Height); again++)
        {
            _offset = Math.Max(0, _extent.Height - availableSize.Height);
            built = Place(virtualizing, availableSize.Height, estimate);
        }

        // A card out of view at this size is often back in it at the next, in a drag or on maximizing
        // again, and building it again is what stalls a resize.
        if (_offset != _droppedAt)
        {
            _droppedAt = _offset;
            DropAllBut(built);
        }

        if (_near == Near.Filling)
        {
            if (_leftOver)
            {
                // Behind drawing and input, so that the window goes on between one card and the next.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, InvalidateMeasure);
            }
            else
            {
                _near = Near.Done;
            }
        }

        var height = virtualizing ? Math.Min(_extent.Height, availableSize.Height) : _extent.Height;
        _viewport = new Size(width, height);
        _extent.Width = width;
        ScrollOwner?.InvalidateScrollInfo();
        return new Size(width, height);
    }

    /// <summary>Stacks every card in its column, building those in view and, as far as they have got, those near it; says which are wanted.</summary>
    private HashSet<int> Place(bool virtualizing, double viewport, double estimate)
    {
        var items = ItemsControl.GetItemsOwner(this)?.Items;
        var count = items?.Count ?? 0;
        var built = new HashSet<int>();
        var bottoms = new double[_columns];
        _tops = new double[count];

        for (var i = 0; i < count; i++)
        {
            var item = items![i];
            var column = i % _columns;
            var top = bottoms[column];
            var height = _heights.TryGetValue(item, out var known) ? known : estimate;

            // A view's height to either side is built too, so the keyboard can move on to it.
            // At a new size that waits, or the jump would lay out three views of cards.
            var inView = !virtualizing || (top + height >= _offset && top <= _offset + viewport);
            var near = inView || (top + height >= _offset - viewport && top <= _offset + 2 * viewport);
            if (near)
            {
                built.Add(i);
            }

            if ((inView || (near && MayLayOut(i))) && Build(i) is { } card)
            {
                card.Measure(new Size(_columnWidth, double.PositiveInfinity));
                card.SetValue(LaidWidthProperty, _columnWidth);
                height = card.DesiredSize.Height;
                _heights[item] = height;
            }

            _tops[i] = top;
            bottoms[column] = top + height;
        }

        _extent.Height = bottoms.Max();
        return built;
    }

    /// <summary>Whether a card near view may be laid out now: one that has yet to be for this width takes the turn of this pass.</summary>
    // @spec UI-588
    private bool MayLayOut(int index)
    {
        if (_near == Near.Done || (Realized(index) is { } card && (double)card.GetValue(LaidWidthProperty) == _columnWidth))
        {
            return true;
        }

        if (_mayFill)
        {
            _mayFill = false;
            return true;
        }

        _leftOver = true;
        return false;
    }

    private UIElement? Realized(int index)
    {
        // The children must be asked for before the generator exists.
        var children = InternalChildren;
        var position = ItemContainerGenerator.GeneratorPositionFromIndex(index);
        return position.Offset == 0 && position.Index >= 0 && position.Index < children.Count ? children[position.Index] : null;
    }

    private UIElement? Build(int index)
    {
        // The children must be asked for before the generator exists.
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        var position = generator.GeneratorPositionFromIndex(index);
        var child = position.Offset == 0 ? position.Index : position.Index + 1;
        using (generator.StartAt(position, GeneratorDirection.Forward, true))
        {
            var card = generator.GenerateNext(out var isNew) as UIElement;
            if (card is not null && isNew)
            {
                if (child >= children.Count)
                {
                    AddInternalChild(card);
                }
                else
                {
                    InsertInternalChild(child, card);
                }

                generator.PrepareItemContainer(card);
            }

            return card;
        }
    }

    private void DropAllBut(HashSet<int> wanted)
    {
        var generator = ItemContainerGenerator;
        for (var child = InternalChildren.Count - 1; child >= 0; child--)
        {
            var position = new GeneratorPosition(child, 0);
            var index = generator.IndexFromGeneratorPosition(position);

            // The card with the keyboard stays, wherever it has been scrolled to.
            if (!wanted.Contains(index) && !InternalChildren[child].IsKeyboardFocusWithin)
            {
                generator.Remove(position, 1);
                RemoveInternalChildRange(child, 1);
            }
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        for (var child = 0; child < InternalChildren.Count; child++)
        {
            var index = generator.IndexFromGeneratorPosition(new GeneratorPosition(child, 0));
            if (index >= 0 && index < _tops.Length)
            {
                var card = InternalChildren[child];
                var top = _tops[index] - _offset;

                // Not laid out for this width, a card out of view only moves: at a new size it would be laid out after all.
                var size = (double)card.GetValue(LaidWidthProperty) != _columnWidth && card.RenderSize.Height > 0
                    ? card.RenderSize
                    : new Size(_columnWidth, card.DesiredSize.Height);
                card.Arrange(new Rect(new Point(index % _columns * (_columnWidth + Gap), top), size));
            }
        }

        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
                Drop(args.Position.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Move:
                Drop(args.OldPosition.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                Drop(0, InternalChildren.Count);
                break;
        }

        base.OnItemsChanged(sender, args);
    }

    private void Drop(int from, int count)
    {
        if (count > 0 && from >= 0)
        {
            RemoveInternalChildRange(from, count);
        }
    }

    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset;
    public ScrollViewer? ScrollOwner { get; set; }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Max(0, Math.Min(offset, _extent.Height - _viewport.Height));
        if (offset != _offset)
        {
            _offset = offset;
            InvalidateMeasure();
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    public void SetHorizontalOffset(double offset)
    {
    }

    public void LineUp() => SetVerticalOffset(_offset - Line);
    public void LineDown() => SetVerticalOffset(_offset + Line);
    public void MouseWheelUp() => SetVerticalOffset(_offset - Wheel);
    public void MouseWheelDown() => SetVerticalOffset(_offset + Wheel);
    public void PageUp() => SetVerticalOffset(_offset - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset + _viewport.Height);
    public void LineLeft() { }
    public void LineRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void PageLeft() { }
    public void PageRight() { }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (rectangle.IsEmpty || visual == this || !IsAncestorOf(visual))
        {
            return Rect.Empty;
        }

        var shown = visual.TransformToAncestor(this).TransformBounds(rectangle);
        var by = shown.Top < 0 ? shown.Top
            : shown.Bottom > _viewport.Height ? Math.Min(shown.Top, shown.Bottom - _viewport.Height)
            : 0;
        var before = _offset;
        SetVerticalOffset(_offset + by);
        shown.Offset(0, before - _offset);
        return shown;
    }
}
