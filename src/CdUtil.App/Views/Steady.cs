using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CdUtil.App.Views;

/// <summary>
/// Measures what fits on its line without regard to the room there is. Most words fit at every
/// width, and offered the same room each time they are not laid out or drawn anew as the window is resized.
/// </summary>
// @spec UI-521
internal static class Steady
{
    /// <summary>How wide an element is with all the room it wants, as last measured so.</summary>
    private static readonly DependencyProperty NaturalWidthProperty = DependencyProperty.RegisterAttached(
        "NaturalWidth", typeof(double), typeof(Steady), new PropertyMetadata(double.NaN));

    /// <summary>
    /// Has a view that is being measured reach the elements it has just changed. One under a parent offered the
    /// same room as before is otherwise passed over, and measured after the rest, which is then measured again.
    /// </summary>
    public static void Reach(UIElement view, params UIElement[] changed)
    {
        foreach (var element in changed)
        {
            for (var at = VisualTreeHelper.GetParent(element) as UIElement; at is not null && at != view; at = VisualTreeHelper.GetParent(at) as UIElement)
            {
                at.InvalidateMeasure();
            }
        }
    }

    /// <summary>Measures an element for a width; says whether it fits there as it is.</summary>
    public static bool Measure(UIElement element, double width)
    {
        // Changed content makes the width it was known by worthless.
        var natural = element.IsMeasureValid ? (double)element.GetValue(NaturalWidthProperty) : double.NaN;
        if (double.IsNaN(natural) || natural <= width)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            natural = element.DesiredSize.Width;
            element.SetValue(NaturalWidthProperty, natural);
        }

        if (natural <= width)
        {
            return true;
        }

        element.Measure(new Size(width, double.PositiveInfinity));
        return false;
    }
}

/// <summary>A stack of lines, those of words that fit laid out once for every width.</summary>
// @spec UI-521
public sealed class SteadyStack : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size();
        foreach (UIElement child in InternalChildren)
        {
            if (child is TextBlock)
            {
                Steady.Measure(child, availableSize.Width);
            }
            else
            {
                child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            }

            size.Width = Math.Max(size.Width, child.DesiredSize.Width);
            size.Height += child.DesiredSize.Height;
        }

        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0d;
        foreach (UIElement child in InternalChildren)
        {
            // As wide as its words, so that a wider line is not a new size to draw them at.
            var width = child is TextBlock { HorizontalAlignment: HorizontalAlignment.Stretch, TextAlignment: TextAlignment.Left }
                ? Math.Min(child.DesiredSize.Width, finalSize.Width)
                : finalSize.Width;
            child.Arrange(new Rect(0, top, width, child.DesiredSize.Height));
            top += child.DesiredSize.Height;
        }

        return finalSize;
    }
}

/// <summary>Lays its children in lines from the left, what does not fit going onto a further line, each child laid out once for every width it fits.</summary>
// @spec UI-521
public sealed class SteadyWrap : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            Steady.Measure(child, availableSize.Width);
        }

        return Lay(availableSize.Width, null);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Lay(finalSize.Width, (child, place) => child.Arrange(place));
        return finalSize;
    }

    private Size Lay(double width, Action<UIElement, Rect>? place)
    {
        var size = new Size();
        var children = InternalChildren;
        for (var first = 0; first < children.Count;)
        {
            var end = first;
            var line = new Size();

            // A hair more, for sums of rounded widths.
            while (end < children.Count && (end == first || line.Width + children[end].DesiredSize.Width <= width + 0.01))
            {
                line.Width += children[end].DesiredSize.Width;
                line.Height = Math.Max(line.Height, children[end].DesiredSize.Height);
                end++;
            }

            var left = 0d;
            for (; first < end; first++)
            {
                place?.Invoke(children[first], new Rect(left, size.Height, children[first].DesiredSize.Width, line.Height));
                left += children[first].DesiredSize.Width;
            }

            size.Width = Math.Max(size.Width, line.Width);
            size.Height += line.Height;
        }

        return size;
    }
}
