using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>What the speed chart paints, and when it keeps repainting.</summary>
public class SpeedChartElementTests
{
    private const int Width = 300;
    private const int Height = 102;
    private static readonly DateTimeOffset TakenAt = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

    private static SpeedChart Chart(params SpeedEntry[] entries) => new(entries, TakenAt, 8, null);

    private static void OnUiThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    // @spec UI-140, UI-149
    [Fact]
    public void Paints_where_the_latest_entry_falls_and_no_line_on_to_the_edge() => OnUiThread(() =>
    {
        var element = new SpeedChartElement
        {
            Width = Width,
            Height = Height,
            LineBrush = Brushes.Red,
            Now = () => TakenAt,
            Chart = Chart(new SpeedEntry(158, 4, false), new SpeedEntry(150, 4, false)),
        };
        element.Measure(new Size(Width, Height));
        element.Arrange(new Rect(0, 0, Width, Height));
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[Width * Height * 4];
        bitmap.CopyPixels(pixels, Width * 4, 0);
        bool Red(int x, int y) => pixels[(y * Width + x) * 4 + 2] > 200;

        // Half of the five minutes ago and half of the way up: the middle of the chart.
        Assert.True(Red(146, 51));
        Assert.False(Red(200, 51));
    });

    // @spec UI-149
    [Fact]
    public void Showing_the_same_history_again_later_does_not_move_the_line_back() => OnUiThread(() =>
    {
        var now = TakenAt;
        var element = new SpeedChartElement { Width = Width, Height = Height, LineBrush = Brushes.Red, Now = () => now };
        element.Measure(new Size(Width, Height));
        element.Arrange(new Rect(0, 0, Width, Height));
        element.Chart = Chart(new SpeedEntry(58, 4, false), new SpeedEntry(50, 4, false));

        now = TakenAt.AddSeconds(100);
        element.Chart = Chart(new SpeedEntry(58, 4, false), new SpeedEntry(50, 4, false));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[Width * Height * 4];
        bitmap.CopyPixels(pixels, Width * 4, 0);
        bool Red(int x, int y) => pixels[(y * Width + x) * 4 + 2] > 200;

        // The entry is 150 seconds old by now, whenever the chart was given.
        Assert.True(Red(146, 51));
        Assert.False(Red(249, 51));
    });

    // @spec UI-149
    [Fact]
    public void Repaints_at_least_15_times_a_second_only_while_shown_and_something_on_it_moves() => OnUiThread(() =>
    {
        // Wider charts move further in the same time, so are redrawn more often.
        Assert.Equal(TimeSpan.FromMilliseconds(125), SpeedChartElement.RedrawEvery(600));
        Assert.Equal(TimeSpan.FromMilliseconds(150), SpeedChartElement.RedrawEvery(100));
        Assert.Equal(TimeSpan.FromMilliseconds(40), SpeedChartElement.RedrawEvery(4000));
        var element = new SpeedChartElement
        {
            Width = Width, Height = Height, Now = () => TakenAt, Chart = Chart(new SpeedEntry(1, 4, false)),
        };
        Assert.False(element.IsRedrawing);

        // A window source that is never shown on screen.
        using var source = new HwndSource(new HwndSourceParameters("chart test") { WindowStyle = 0, Width = Width, Height = Height });
        source.RootVisual = element;
        Settle();
        Assert.True(element.IsRedrawing);

        element.Visibility = Visibility.Collapsed;
        Settle();
        Assert.False(element.IsRedrawing);

        element.Visibility = Visibility.Visible;
        Settle();
        Assert.True(element.IsRedrawing);

        // Everything on it has scrolled off.
        element.Chart = Chart(new SpeedEntry(301, 4, false));
        Assert.False(element.IsRedrawing);

        element.Chart = Chart(new SpeedEntry(1, 4, false));
        source.RootVisual = null;
        Settle();
        Assert.False(element.IsRedrawing);
    });
}
