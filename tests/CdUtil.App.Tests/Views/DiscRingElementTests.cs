using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Views;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>What the disc ring paints, looked at pixel by pixel.</summary>
public class DiscRingElementTests
{
    private const int Size = 64;

    /// <summary>The colour in the middle of the stroke at an angle, 0 at the top and clockwise.</summary>
    private static Color At(byte[] pixels, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        var x = (int)(Size / 2.0 + 29 * Math.Sin(radians));
        var y = (int)(Size / 2.0 - 29 * Math.Cos(radians));
        var i = (y * Size + x) * 4;
        return Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private static byte[] Render(params RingArc[] arcs)
    {
        byte[]? pixels = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var ring = new DiscRingElement { Width = Size, Height = Size, Arcs = arcs };
                ring.Measure(new Size(Size, Size));
                ring.Arrange(new Rect(0, 0, Size, Size));
                var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(ring);
                pixels = new byte[Size * Size * 4];
                bitmap.CopyPixels(pixels, Size * 4, 0);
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
        return pixels!;
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    // @spec UI-111, UI-112, UI-113, UI-114
    [Fact]
    public void Each_kind_of_arc_is_painted_in_its_colour_clockwise_from_the_top()
    {
        var pixels = Render(
            new RingArc(0, 90, RingArcKind.Track),
            new RingArc(90, 90, RingArcKind.Fill),
            new RingArc(180, 60, RingArcKind.Recovered),
            new RingArc(240, 60, RingArcKind.ToCheck),
            new RingArc(300, 40, RingArcKind.Unreadable));

        Assert.Equal(Rgb(0xD1, 0xD1, 0xD1), At(pixels, 45));
        Assert.Equal(Rgb(0x1D, 0x9E, 0x75), At(pixels, 135));
        Assert.Equal(Rgb(0xEF, 0x9F, 0x27), At(pixels, 210));
        Assert.Equal(Rgb(0xD8, 0x5A, 0x30), At(pixels, 270));
        Assert.Equal(Rgb(0xE2, 0x4B, 0x4A), At(pixels, 320));
        Assert.Equal(0, At(pixels, 350).A);
    }

    // @spec UI-111
    [Fact]
    public void A_whole_circle_is_painted_all_round()
    {
        var pixels = Render(new RingArc(0, 360, RingArcKind.Fill));

        Assert.All(new double[] { 1, 90, 180, 270, 359 }, a => Assert.Equal(Rgb(0x1D, 0x9E, 0x75), At(pixels, a)));
        Assert.Equal(0, pixels[(Size / 2 * Size + Size / 2) * 4 + 3]);
    }

    // @spec UI-144
    [Fact]
    public void A_hard_to_read_arc_is_painted_pale_blue() =>
        Assert.Equal(Rgb(0x85, 0xB7, 0xEB), At(Render(new RingArc(0, 90, RingArcKind.HardToRead)), 45));
}
