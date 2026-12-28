using System.Windows;
using System.Windows.Controls;
using CdUtil.App.Views;
using CdUtil.Core.Window;
using Xunit;

namespace CdUtil.App.Tests.Views;

/// <summary>What stays whole and on one line in the disc's area of a normal window.</summary>
public partial class ViewRenderTests
{
    // @spec UI-413
    [Fact]
    public void The_last_discs_title_takes_a_second_line_before_it_is_cut()
    {
        OnSta(() =>
        {
            var card = Tree(Panel("ejected", 1280, 860)).OfType<LastDiscCard>().Single(Shows);
            var title = (TextBlock)card.FindName("Album");
            Assert.Equal(TextWrapping.Wrap, title.TextWrapping);
            Assert.True(title.ActualHeight > title.FontSize * 2, $"one line, {title.ActualHeight}");
        });
    }

    // @spec UI-518
    [Fact]
    public void The_row_being_read_keeps_its_progress_on_one_line_in_a_normal_window()
    {
        OnSta(() =>
        {
            var area = Part<DiscArea>(Panel("ripping", 1280, 860), "Disc");
            var bar = Tree(area).OfType<ProgressBar>().Single(b => Shows(b) && b.Value == 43);
            var word = Tree(area).OfType<TextBlock>().Single(t => Shows(t) && t.Text == "reading");
            double Middle(FrameworkElement e) => e.TranslatePoint(new Point(0, e.ActualHeight / 2), area).Y;
            Assert.InRange(Middle(word) - Middle(bar), -4, 4);
        });
    }

    // @spec UI-465
    [Fact]
    public void Split_stays_beside_the_ratings_in_the_discs_column_of_a_normal_window()
    {
        OnSta(() =>
        {
            var panel = Panel("ejected", 1280, 1300);
            foreach (var track in ((MainViewModel)panel.DataContext).LastDisc!.HardSpots) track.Fold.Toggle();
            Paint("split-open", panel, 1280, 1300);
            var area = Part<DiscArea>(panel, "Disc");
            var split = Tree(area).OfType<Button>().First(b => Shows(b) && Equals(b.Content, "Split…"));
            var rate = Tree(area).OfType<CdUtil.App.Views.RateButton>().First(Shows);
            double Middle(FrameworkElement e) => e.TranslatePoint(new Point(0, e.ActualHeight / 2), area).Y;
            Assert.InRange(Middle(split) - Middle(rate), -6, 6);
        });
    }

    // @spec UI-465
    [Theory]
    [InlineData(400, 54)]
    [InlineData(320, 0)]
    public void A_row_gives_up_its_indent_before_it_wraps(double width, double left)
    {
        OnSta(() =>
        {
            var first = new Border { Width = 200, Height = 10 };
            var last = new Border { Width = 90, Height = 10 };
            var row = new RowPanel { Gap = 6, Indent = 54, Children = { first, last } };
            row.Measure(new Size(width, double.PositiveInfinity));
            row.Arrange(new Rect(0, 0, width, row.DesiredSize.Height));

            Assert.Equal(10, row.DesiredSize.Height);
            Assert.Equal(left, first.TranslatePoint(default, row).X);
            Assert.Equal(width - 90, last.TranslatePoint(default, row).X);
        });
    }

    // @spec UI-079
    [Fact]
    public void The_finished_filter_keeps_its_access_key()
    {
        OnSta(() =>
        {
            var panel = Panel("ripping", 1280, 860, MainList.Finished);
            var box = Part<TextBox>(panel, "FilterBox");
            var label = Tree(Part<FrameworkElement>(panel, "Filter")).OfType<Label>().Single();
            Assert.Same(box, label.Target);
            Assert.Equal("_Filter", label.Content);
            Assert.True(Shows(label));
        });
    }
}
