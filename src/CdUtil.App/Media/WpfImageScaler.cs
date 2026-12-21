using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Media;

/// <summary>
/// Cover scaling with the Windows imaging codecs. A JPEG already within the limit is returned
/// as it is; anything else is re-encoded, with transparency laid on white.
/// </summary>
// @spec NAME-073, NAME-074, NAME-075, NAME-076, NAME-084
public sealed class WpfImageScaler : IImageScaler
{
    private const int JpegQuality = 92;

    public Task<byte[]> ToJpegWithinAsync(byte[] image, int maxWidth, int maxHeight, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHeight);
        return Task.Run(() => Scale(image, maxWidth, maxHeight), cancellationToken);
    }

    private static byte[] Scale(byte[] image, int maxWidth, int maxHeight)
    {
        using var input = new MemoryStream(image, writable: false);
        // OnLoad decodes the pixels here, so a damaged image fails now.
        var decoder = BitmapDecoder.Create(
            input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];

        var fits = frame.PixelWidth <= maxWidth && frame.PixelHeight <= maxHeight;
        if (fits && decoder is JpegBitmapDecoder)
            return image;

        BitmapSource source = frame;
        if (!fits)
        {
            var ratio = Math.Min((double)maxWidth / frame.PixelWidth, (double)maxHeight / frame.PixelHeight);
            source = Resize(
                image,
                Math.Clamp((int)Math.Round(frame.PixelWidth * ratio), 1, maxWidth),
                Math.Clamp((int)Math.Round(frame.PixelHeight * ratio), 1, maxHeight));
        }

        var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
        encoder.Frames.Add(BitmapFrame.Create(OnWhite(source)));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    // Asking the codec for the smaller size gives a far better reduction than a WPF transform.
    private static BitmapSource Resize(byte[] image, int width, int height)
    {
        using var input = new MemoryStream(image, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = width;
        bitmap.DecodePixelHeight = height;
        bitmap.StreamSource = input;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    // JPEG has no transparency, and dropping the channel would turn clear areas black.
    private static BitmapSource OnWhite(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            for (var channel = 0; channel < 3; channel++)
                pixels[i + channel] = (byte)((pixels[i + channel] * alpha + 255 * (255 - alpha) + 127) / 255);
        }

        return BitmapSource.Create(
            converted.PixelWidth, converted.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
    }
}
