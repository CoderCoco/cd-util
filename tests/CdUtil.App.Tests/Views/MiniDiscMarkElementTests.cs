using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>The drive's mark on the small disc map, looked at pixel by pixel.</summary>
public class MiniDiscMarkElementTests
{
    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, 300_000);

    private const int Size = 180;

    // @spec UI-237, UI-238
    [Fact]
    public void The_mark_is_painted_at_its_place_on_the_spiral_and_goes_with_it()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var element = new MiniDiscMapElement
                {
                    Width = Size,
                    Height = Size,
                    Overview = new DiscMapStroke[] { new(0, 1, DiscMapStatus.Agreed) },
                };
                element.Measure(new Size(Size, Size));
                element.Arrange(new Rect(0, 0, Size, Size));
                element.UpdateLayout();
                var without = Pixels(element);

                element.Mark = new DiscMark(150_000, 0, 300_000);
                var with = Pixels(element);

                var point = DiscMapGeometry.PointAt(Spiral, 150_000.5 / 300_000);
                var (x, y) = ((int)(Size / 2 + point.X * Size / 2), (int)(Size / 2 + point.Y * Size / 2));
                var changed = Enumerable.Range(-12, 25)
                    .Where(d => x + d is >= 0 and < Size && Differs(with, without, x + d, y))
                    .ToList();
                Assert.True(changed.Count > 0 && changed.Max() - changed.Min() + 1 >= 10, "No mark was painted.");

                element.Mark = null;
                Assert.Equal(without, Pixels(element));
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static bool Differs(byte[] a, byte[] b, int x, int y) =>
        !a.AsSpan((y * Size + x) * 4, 4).SequenceEqual(b.AsSpan((y * Size + x) * 4, 4));

    private static byte[] Pixels(Visual element)
    {
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[Size * Size * 4];
        bitmap.CopyPixels(pixels, Size * 4, 0);
        return pixels;
    }
}
