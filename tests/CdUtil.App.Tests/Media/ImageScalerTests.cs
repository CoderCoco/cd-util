using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Media;

namespace CdUtil.App.Tests.Media;

// @spec NAME-073, NAME-074, NAME-075, NAME-076, NAME-084
public class ImageScalerTests
{
    private readonly WpfImageScaler _scaler = new();

    private static byte[] Image(BitmapEncoder encoder, int width, int height, byte alpha = 255)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 2] = 200; // red
            pixels[i + 3] = alpha;
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static (int Width, int Height, byte Blue, byte Green, byte Red) Look(byte[] jpeg)
    {
        var decoder = BitmapDecoder.Create(
            new MemoryStream(jpeg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.IsType<JpegBitmapDecoder>(decoder);
        var frame = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        frame.CopyPixels(new System.Windows.Int32Rect(frame.PixelWidth / 2, frame.PixelHeight / 2, 1, 1), pixel, 4, 0);
        return (frame.PixelWidth, frame.PixelHeight, pixel[0], pixel[1], pixel[2]);
    }

    [Theory]
    [InlineData(1400, 1400, 600, 600, 600)]
    [InlineData(1600, 800, 600, 600, 300)]
    [InlineData(500, 2000, 1200, 300, 1200)]
    [InlineData(1001, 999, 600, 600, 599)]
    [InlineData(3000, 1, 600, 600, 1)]
    public async Task Larger_images_are_scaled_within_the_limit(int width, int height, int limit, int toWidth, int toHeight)
    {
        foreach (var format in new[] { "jpeg", "png" })
        {
            BitmapEncoder encoder = format == "png" ? new PngBitmapEncoder() : new JpegBitmapEncoder();
            var result = Look(await _scaler.ToJpegWithinAsync(Image(encoder, width, height), limit, limit, default));

            Assert.Equal((toWidth, toHeight), (result.Width, result.Height));
            Assert.InRange(result.Red, 190, 210);
        }
    }

    [Fact]
    public async Task A_jpeg_within_the_limit_is_returned_unchanged()
    {
        var jpeg = Image(new JpegBitmapEncoder(), 600, 400);

        Assert.Equal(jpeg, await _scaler.ToJpegWithinAsync(jpeg, 600, 600, default));
    }

    [Theory]
    [InlineData("png")]
    [InlineData("bmp")]
    [InlineData("gif")]
    public async Task Other_formats_are_converted_without_being_enlarged(string kind)
    {
        BitmapEncoder encoder = kind switch
        {
            "png" => new PngBitmapEncoder(),
            "bmp" => new BmpBitmapEncoder(),
            _ => new GifBitmapEncoder(),
        };

        var result = Look(await _scaler.ToJpegWithinAsync(Image(encoder, 40, 30), 600, 600, default));

        Assert.Equal((40, 30), (result.Width, result.Height));
    }

    [Fact]
    public async Task Transparency_becomes_white()
    {
        var png = Image(new PngBitmapEncoder(), 900, 900, alpha: 0);

        var result = Look(await _scaler.ToJpegWithinAsync(png, 600, 600, default));

        Assert.True(result is { Blue: > 250, Green: > 250, Red: > 250 }, result.ToString());
    }

    [Fact]
    public async Task Something_that_is_not_an_image_throws() =>
        await Assert.ThrowsAnyAsync<Exception>(() => _scaler.ToJpegWithinAsync([1, 2, 3, 4, 5], 600, 600, default));
}
