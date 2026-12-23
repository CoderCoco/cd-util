using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

public class CardColumnsPanelTests
{
    // @spec UI-519
    [Fact]
    public void Cards_built_are_kept_while_the_width_changes_and_dropped_on_scrolling_away()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var card = new FrameworkElementFactory(typeof(Border));
                card.SetValue(FrameworkElement.HeightProperty, 100.0);
                var list = new ListBox
                {
                    ItemsSource = Enumerable.Range(0, 100).ToList(),
                    ItemTemplate = new DataTemplate { VisualTree = card },
                    ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(CardColumnsPanel))),
                };
                ScrollViewer.SetCanContentScroll(list, true);
                list.BeginInit();
                list.EndInit();

                int Built(double width)
                {
                    list.Measure(new Size(width, 400));
                    list.Arrange(new Rect(0, 0, width, 400));
                    list.UpdateLayout();
                    return VisualTreeHelper.GetChildrenCount(Panel(list)!);
                }

                var two = Built(1300);
                var one = Built(700);
                Assert.Equal(two, one);

                var panel = Panel(list)!;
                panel.SetVerticalOffset(5000);
                list.UpdateLayout();
                Assert.InRange(VisualTreeHelper.GetChildrenCount(panel), 1, one);
                Assert.DoesNotContain(panel.Children.Cast<ListBoxItem>(), c => Equals(c.Content, 0));
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(failure is null, failure?.ToString());
    }

    private static CardColumnsPanel? Panel(DependencyObject from) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(from))
        .Select(i => VisualTreeHelper.GetChild(from, i))
        .Select(c => c as CardColumnsPanel ?? Panel(c))
        .FirstOrDefault(p => p is not null);
}
