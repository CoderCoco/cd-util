using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CdUtil.App.Views;

/// <summary>
/// A list's cards in as many equal columns as fit, none wider than a card is easy to read at. A card's column follows from its place in the
/// list, so opening one moves only the cards under it. Inside a scrolling list it builds only the
/// cards in or near what is in view.
/// </summary>
// @spec UI-300, UI-301, UI-519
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

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinColumn : availableSize.Width;
        _columns = Math.Max(1, (int)((width + Gap) / (MinColumn + Gap)));
        _columnWidth = Math.Clamp((width - (_columns - 1) * Gap) / _columns, 0, MaxColumn);
        var virtualizing = ScrollOwner is not null && !double.IsInfinity(availableSize.Height);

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

        // A card out of view at this width is often back in it at the next step of the same drag, and
        // building it again is what stalls a resize.
        if (width == _viewport.Width)
        {
            DropAllBut(built);
        }

        var height = virtualizing ? Math.Min(_extent.Height, availableSize.Height) : _extent.Height;
        _viewport = new Size(width, height);
        _extent.Width = width;
        ScrollOwner?.InvalidateScrollInfo();
        return new Size(width, height);
    }

    /// <summary>Stacks every card in its column, building those in view; says which were built.</summary>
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
            var near = !virtualizing || (top + height >= _offset - viewport && top <= _offset + 2 * viewport);
            if (near && Build(i) is { } card)
            {
                card.Measure(new Size(_columnWidth, double.PositiveInfinity));
                height = card.DesiredSize.Height;
                _heights[item] = height;
                built.Add(i);
            }

            _tops[i] = top;
            bottoms[column] = top + height;
        }

        _extent.Height = bottoms.Max();
        return built;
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
                card.Arrange(new Rect(
                    index % _columns * (_columnWidth + Gap), _tops[index] - _offset, _columnWidth, card.DesiredSize.Height));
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
