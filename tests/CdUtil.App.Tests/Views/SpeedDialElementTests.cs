using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

/// <summary>Where the speedometer's needle and tick fall, and when the needle glides.</summary>
public class SpeedDialElementTests
{
    private const int Width = 160;
    private const int Height = 90;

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

    /// <summary>Whether a pixel is painted by the brush that is red in it, looked at a given way along the dial.</summary>
    private static Func<double, double, bool> Painted(SpeedDialElement element)
    {
        element.Width = Width;
        element.Height = Height;
        element.Measure(new Size(Width, Height));
        element.Arrange(new Rect(0, 0, Width, Height));
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[Width * Height * 4];
        bitmap.CopyPixels(pixels, Width * 4, 0);

        // Share 0 is the left end of the arc and 1 the right; reach is a part of the radius.
        return (share, reach) =>
        {
            var centre = SpeedDialElement.Centre(new Size(Width, Height));
            var at = SpeedDialElement.PointAt(centre, SpeedDialElement.Radius(new Size(Width, Height)) * reach, share);
            var i = ((int)at.Y * Width + (int)at.X) * 4;
            return pixels[i + 2] > 150 && pixels[i + 1] < 100;
        };
    }

    // @spec UI-212
    [Theory]
    [InlineData(0, 0)]
    [InlineData(25, 0.5)]
    [InlineData(50, 1)]
    [InlineData(80, 1)]
    public void The_needle_stands_at_the_speed_between_zero_and_the_top(double speed, double share) => OnUiThread(() =>
    {
        var painted = Painted(new SpeedDialElement { Top = 50, Speed = speed, NeedleBrush = Brushes.Red });
        Assert.True(painted(share, 0.5));
        Assert.False(painted(share == 0.5 ? 0 : 0.5, 0.5));
    });

    // @spec UI-212
    [Fact]
    public void A_tick_marks_the_discs_maximum_only_where_it_is_known() => OnUiThread(() =>
    {
        Assert.True(Painted(new SpeedDialElement { Top = 50, Limit = 40, TickBrush = Brushes.Red })(0.8, 1));
        Assert.False(Painted(new SpeedDialElement { Top = 50, TickBrush = Brushes.Red })(0.8, 1));
    });

    // @spec UI-216
    [Fact]
    public void The_needle_glides_to_a_new_speed_while_shown_and_jumps_while_not() => OnUiThread(() =>
    {
        Assert.Equal(TimeSpan.FromMilliseconds(250), SpeedDialElement.Glide);

        var element = new SpeedDialElement { Top = 50, Width = Width, Height = Height };
        element.Speed = 10;
        Assert.Equal(10, element.NeedleSpeed);
        Assert.False(element.HasAnimatedProperties);

        // A window source that is never shown on screen.
        using var source = new HwndSource(new HwndSourceParameters("dial test") { WindowStyle = 0, Width = Width, Height = Height });
        source.RootVisual = element;
        Settle();
        element.Speed = 30;
        Assert.True(element.HasAnimatedProperties);
    });
}
