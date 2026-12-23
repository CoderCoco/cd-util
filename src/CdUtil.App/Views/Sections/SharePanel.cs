using System.Windows;
using System.Windows.Controls;

namespace CdUtil.App.Views;

/// <summary>Lays each child with its middle at a share of the panel's width, over the whole height.</summary>
public sealed class SharePanel : Panel
{
    public static readonly DependencyProperty AtProperty = DependencyProperty.RegisterAttached(
        "At", typeof(double), typeof(SharePanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static double GetAt(DependencyObject child) => (double)child.GetValue(AtProperty);

    public static void SetAt(DependencyObject child, double share) => child.SetValue(AtProperty, share);

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(0, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            var width = child.DesiredSize.Width;
            child.Arrange(new Rect(GetAt(child) * finalSize.Width - width / 2, 0, width, finalSize.Height));
        }

        return finalSize;
    }
}
