using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Views;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

public class ClipPlayheadTests
{
    // @spec UI-180
    [Theory]
    [InlineData(0.0, 6)]
    [InlineData(0.5, 80)]
    [InlineData(1.0, 153)]
    public void The_playhead_shows_over_spot_marks_that_cover_the_whole_bar(double progress, int x)
    {
        Color seen = default;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var bar = new ClipProgressElement
                {
                    Marks = new[] { new ClipMark(0, 1) },
                    Progress = progress,
                    TrackBrush = Brushes.Gray,
                    FillBrush = Brushes.Lime,
                    MarkBrush = Brushes.Orange,
                    PlayheadBrush = Brushes.White,
                };
                bar.Measure(new Size(160, 14));
                bar.Arrange(new Rect(0, 0, 160, 14));
                var picture = new RenderTargetBitmap(160, 14, 96, 96, PixelFormats.Pbgra32);
                picture.Render(bar);
                var pixel = new byte[4];
                picture.CopyPixels(new Int32Rect(x, 7, 1, 1), pixel, 4, 0);
                seen = Color.FromRgb(pixel[2], pixel[1], pixel[0]);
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
        Assert.Equal(Colors.White, seen);
    }
}
