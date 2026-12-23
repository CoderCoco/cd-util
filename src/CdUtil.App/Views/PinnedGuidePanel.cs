using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// A scrolling list and a help card that stays in place beside it. Its first child is the list and
/// its second holds the card: in a column of its own at the right where the list has room for two
/// columns of cards, and otherwise above the list, which takes what height is left.
/// </summary>
// @spec UI-469, UI-538, UI-539
public sealed class PinnedGuidePanel : Panel
{
    // The column widths of the cards, so that the help card stands where a card would.
    private const double MinColumn = 560;
    private const double MaxColumn = 720;
    private const double Gap = 20;

    /// <summary>The most of the height the card takes above the list, however long it is open.</summary>
    private const double PinnedShare = 0.6;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (list, guide) = (InternalChildren[0], InternalChildren[1]);
        var width = double.IsInfinity(availableSize.Width) ? MinColumn : availableSize.Width;
        if (guide.Visibility == Visibility.Collapsed)
        {
            list.Measure(availableSize);
            return list.DesiredSize;
        }

        var columns = Columns(width);
        if (Card(guide) is { } card)
        {
            card.IsPinned = columns < 2;
        }

        if (columns >= 2)
        {
            var side = ColumnWidth(width, columns);
            guide.Measure(new Size(side, availableSize.Height));
            list.Measure(new Size(Math.Max(0, width - side - Gap), availableSize.Height));
            return new Size(width, Math.Max(list.DesiredSize.Height, guide.DesiredSize.Height));
        }

        guide.Measure(new Size(width, availableSize.Height * PinnedShare));
        var taken = guide.DesiredSize.Height + Gap / 2;
        list.Measure(new Size(width, Math.Max(0, availableSize.Height - taken)));
        return new Size(width, taken + list.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (list, guide) = (InternalChildren[0], InternalChildren[1]);
        var (width, height) = (finalSize.Width, finalSize.Height);
        if (guide.Visibility == Visibility.Collapsed)
        {
            list.Arrange(new Rect(finalSize));
            return finalSize;
        }

        var columns = Columns(width);
        if (columns >= 2)
        {
            var side = ColumnWidth(width, columns);
            var left = Math.Max(0, width - side - Gap);
            list.Arrange(new Rect(0, 0, left, height));
            // Against the last column of cards, not the far edge of a very wide window.
            var cards = columns - 1;
            var at = Math.Min(left, cards * ColumnWidth(left, cards) + (cards - 1) * Gap) + Gap;
            guide.Arrange(new Rect(at, 0, side, height));
        }
        else
        {
            var top = Math.Min(height, guide.DesiredSize.Height);
            guide.Arrange(new Rect(0, 0, width, top));
            var from = Math.Min(height, top + Gap / 2);
            list.Arrange(new Rect(0, from, width, height - from));
        }

        return finalSize;
    }

    private static int Columns(double width) => Math.Max(1, (int)((width + Gap) / (MinColumn + Gap)));

    private static double ColumnWidth(double width, int columns) =>
        Math.Clamp((width - (columns - 1) * Gap) / columns, 0, MaxColumn);

    private static RatingGuideViewModel? Card(UIElement guide) =>
        (guide as ContentControl)?.Content is FrameworkElement { DataContext: RatingGuideViewModel card } ? card : null;
}
