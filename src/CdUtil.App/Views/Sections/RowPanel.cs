using System.Windows;
using System.Windows.Controls;

namespace CdUtil.App.Views;

/// <summary>
/// Lays its children side by side, each in the middle of the line's height, the last one at the
/// right-hand end. What does not fit goes onto a further line.
/// </summary>
// @spec UI-465
public sealed class RowPanel : Panel
{
    public double Gap { get; set; } = 10;
    public double LineGap { get; set; } = 4;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        var lines = Lines(availableSize.Width);
        return new Size(
            lines.Select(WidthOf).DefaultIfEmpty(0).Max(),
            lines.Sum(HeightOf) + LineGap * Math.Max(0, lines.Count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var last = Shown().LastOrDefault();
        var top = 0d;
        foreach (var line in Lines(finalSize.Width))
        {
            var height = HeightOf(line);
            var left = 0d;
            foreach (var child in line)
            {
                var size = child.DesiredSize;
                var at = child == last ? Math.Max(left, finalSize.Width - size.Width) : left;
                child.Arrange(new Rect(at, top + (height - size.Height) / 2, size.Width, size.Height));
                left = at + size.Width + Gap;
            }

            top += height + LineGap;
        }

        return finalSize;
    }

    private IEnumerable<UIElement> Shown() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);

    private List<List<UIElement>> Lines(double width)
    {
        var lines = new List<List<UIElement>>();
        var used = 0d;
        foreach (var child in Shown())
        {
            // Half a unit more, for widths that were rounded to whole pixels.
            if (lines.Count == 0 || used + Gap + child.DesiredSize.Width > width + 0.5)
            {
                lines.Add(new List<UIElement>());
                used = -Gap;
            }

            lines[^1].Add(child);
            used += Gap + child.DesiredSize.Width;
        }

        return lines;
    }

    private double WidthOf(List<UIElement> line) => line.Sum(c => c.DesiredSize.Width) + Gap * (line.Count - 1);

    private static double HeightOf(List<UIElement> line) => line.Max(c => c.DesiredSize.Height);
}
