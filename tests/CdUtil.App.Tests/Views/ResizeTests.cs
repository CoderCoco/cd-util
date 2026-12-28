using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

public partial class ViewRenderTests
{
    // @spec UI-520
    [Theory]
    [InlineData(1880, 1920)]
    [InlineData(1920, 1880)]
    [InlineData(1100, 1140)]
    [InlineData(1040, 980)]
    public void A_new_width_is_laid_out_once(double from, double to) => OnSta(() =>
    {
        var model = new WindowViewModel(
            Make<ISession>(("get_View", Listed() with { LastDisc = Ejected().LastDisc })), Make<ISpeechToText>(("get_IsAvailable", true)),
            Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>());
        model.ViewChanged();
        model.Main.OpenList(MainList.Finished);
        var panel = new MainPanel { DataContext = model.Main };

        void Offer(double width)
        {
            panel.Measure(new Size(width, 900));
            panel.Arrange(new Rect(0, 0, width, 900));
        }

        // Both layouts seen once, so that nothing is being built for the first time.
        foreach (var width in new[] { from, to, from })
        {
            Offer(width);
            panel.UpdateLayout();
        }

        // What is chosen only once a view has its new size changes the layout after this.
        Offer(to);
        var offered = Sizes(panel);
        panel.UpdateLayout();
        var after = Sizes(panel);

        // A scroll bar places its own parts late, whatever is in the view.
        var changed = after.Where(e => e.Key.TemplatedParent is not (ScrollBar or Thumb or RepeatButton))
            .Where(e => e.Key is not (Thumb or RepeatButton))
            .Where(e => !offered.TryGetValue(e.Key, out var size) || size != e.Value)
            .Select(e => $"{e.Key.GetType().Name} {e.Key.Name}").ToList();
        Assert.True(changed.Count == 0, "Laid out again: " + string.Join(", ", changed));
    });

    private static Dictionary<FrameworkElement, Size> Sizes(DependencyObject root) =>
        Tree(root).OfType<FrameworkElement>().Where(e => Shown(e, root)).ToDictionary(e => e, e => e.RenderSize);

    private static bool Shown(DependencyObject? at, DependencyObject root)
    {
        // Nothing has a window here, so IsVisible says no throughout.
        for (; at is not null && at != root; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: Visibility.Collapsed })
            {
                return false;
            }
        }

        return true;
    }

    // @spec UI-521
    [Fact]
    public void A_line_of_words_that_fits_is_not_laid_out_again_at_another_width() => OnSta(() =>
    {
        var words = new TextBlock { Text = "The Dark Side of the Moon", TextWrapping = TextWrapping.Wrap };
        var stack = new SteadyStack { Children = { words } };
        double Height(double width)
        {
            stack.Measure(new Size(width, 400));
            stack.Arrange(new Rect(0, 0, width, 400));
            return words.RenderSize.Height;
        }

        var line = Height(500);
        var size = words.RenderSize;
        Height(700);
        Assert.Equal(size, words.RenderSize);

        // What does not fit wraps, and is one line again when it does.
        Assert.True(Height(size.Width / 2) > line * 1.5);
        Assert.Equal(line, Height(500));

        words.Text = "The Dark Side of the Moon, remastered";
        Height(700);
        Assert.True(words.RenderSize.Width > size.Width);
    });

    // @spec UI-521
    [Fact]
    public void A_fact_that_fits_is_measured_once_for_every_width() => OnSta(() =>
    {
        var facts = Enumerable.Range(0, 3).Select(_ => new Counted { Wants = 100 }).ToArray();
        var wrap = new SteadyWrap();
        foreach (var fact in facts)
        {
            wrap.Children.Add(fact);
        }

        foreach (var width in new[] { 400.0, 350, 250, 150 })
        {
            wrap.Measure(new Size(width, 400));
            wrap.Arrange(new Rect(0, 0, width, 400));
        }

        Assert.All(facts, f => Assert.Equal(1, f.Measured));

        // One to a line by now.
        Assert.Equal(new[] { 0.0, 20, 40 }, facts.Select(f => f.TranslatePoint(new Point(), wrap).Y));
    });

    // @spec UI-522
    [Fact]
    public void Cards_out_of_view_wait_until_the_width_stands_still() => OnSta(() =>
    {
        var list = new ListBox
        {
            ItemsSource = Enumerable.Range(0, 100).ToList(),
            ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Counted)) },
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(CardColumnsPanel))),
        };
        ScrollViewer.SetCanContentScroll(list, true);
        list.BeginInit();
        list.EndInit();
        void Offer(double width)
        {
            list.Measure(new Size(width, 100));
            list.Arrange(new Rect(0, 0, width, 100));
            list.UpdateLayout();
        }

        Offer(700);
        Pump(CardColumnsPanel.SettledAfter * 3);
        list.UpdateLayout();
        var cards = Tree(list).OfType<Counted>().ToList();
        double Top(Counted card) => card.TranslatePoint(new Point(), list).Y;
        var inView = cards.Where(c => Top(c) < 100).ToList();
        var below = cards.Where(c => Top(c) > 130).ToList();
        Assert.NotEmpty(inView);
        Assert.NotEmpty(below);
        cards.ForEach(c => c.Measured = 0);

        Offer(690);
        Assert.All(inView, c => Assert.NotEqual(0, c.Measured));
        Assert.All(below, c => Assert.Equal(0, c.Measured));

        Pump(CardColumnsPanel.SettledAfter * 3);
        list.UpdateLayout();
        Assert.All(below, c => Assert.NotEqual(0, c.Measured));
    });

    // @spec UI-519
    [Fact]
    public void Cards_built_for_a_large_size_are_still_there_after_a_restore() => OnSta(() =>
    {
        var (list, offer) = CountedList();
        offer(new Size(1300, 400));
        Pump(CardColumnsPanel.SettledAfter * 3);
        var large = Tree(list).OfType<Counted>().ToList();

        offer(new Size(700, 100));
        Pump(CardColumnsPanel.SettledAfter * 3);
        Assert.All(large, c => Assert.Contains(c, Tree(list).OfType<Counted>()));

        var panel = Tree(list).OfType<CardColumnsPanel>().Single();
        panel.SetVerticalOffset(4000);
        list.UpdateLayout();
        Assert.All(large, c => Assert.DoesNotContain(c, Tree(list).OfType<Counted>()));
    });

    // @spec UI-522, UI-588
    [Theory]
    [InlineData(690, 100)]
    [InlineData(1300, 400)]
    [InlineData(700, 400)]
    public void Cards_near_view_are_laid_out_one_at_a_time(double width, double height) => OnSta(() =>
    {
        var (list, offer) = CountedList();
        offer(new Size(700, 100));
        Pump(CardColumnsPanel.SettledAfter * 3);
        offer(new Size(width, height));

        int Total() => Tree(list).OfType<Counted>().Sum(c => c.Measured);
        var atOnce = Total();
        var (most, seen) = (0, atOnce);
        list.LayoutUpdated += (_, _) =>
        {
            most = Math.Max(most, Total() - seen);
            seen = Total();
        };
        Pump(CardColumnsPanel.SettledAfter * 4);
        Assert.True(Total() > atOnce, "Nothing near view was laid out.");
        Assert.Equal(1, most);

        // A view's height below what is in view is there in the end.
        var bottom = Tree(list).OfType<Counted>().Max(c => c.TranslatePoint(new Point(0, 20), list).Y);
        Assert.True(bottom >= 2 * height - 20, $"Built down to {bottom}");
    });

    private static (ListBox List, Action<Size> Offer) CountedList()
    {
        var list = new ListBox
        {
            ItemsSource = Enumerable.Range(0, 300).ToList(),
            ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Counted)) },
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(CardColumnsPanel))),
        };
        ScrollViewer.SetCanContentScroll(list, true);
        list.BeginInit();
        list.EndInit();
        return (list, size =>
        {
            list.Measure(size);
            list.Arrange(new Rect(size));
            list.UpdateLayout();
        });
    }

    // @spec UI-587
    [Fact]
    public void A_cover_in_use_is_shown_at_once_on_a_further_card() => OnSta(() =>
    {
        var store = new CoverStore(new Art());
        CoverView Card()
        {
            var card = new CoverView { File = "made-up.flac" };
            CoverView.SetStore(card, store);
            card.Measure(new Size(64, 64));
            return card;
        }

        var first = Card();
        Assert.False(first.HasPicture);
        for (var i = 0; i < 100 && !first.HasPicture; i++)
        {
            Pump(TimeSpan.FromMilliseconds(20));
        }

        Assert.True(first.HasPicture);
        var second = Card();
        Assert.True(second.HasPicture);
        Assert.Same(((ImageBrush)first.Background).ImageSource, ((ImageBrush)second.Background).ImageSource);
    });

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = time };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Twenty units tall, counting how often it is measured.</summary>
    private sealed class Counted : FrameworkElement
    {
        public double Wants { get; init; }

        public int Measured { get; set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            Measured++;
            return new Size(Wants, 20);
        }
    }
}
