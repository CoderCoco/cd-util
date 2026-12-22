using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>Read speeds and amounts of audio in bytes, in units as Windows writes them.</summary>
public static class ByteText
{
    private const double BytesPerSecondAtPlayback = 176_400;
    private const double Kilobyte = 1024;
    private const double Megabyte = 1024 * 1024;

    /// <summary>A read speed given as a multiple of playback.</summary>
    // @spec UI-200
    public static string Speed(double multiple)
    {
        var bytes = multiple * BytesPerSecondAtPlayback;
        return bytes >= Megabyte
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes / Megabyte:0.0} MB/s")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(bytes / Kilobyte, MidpointRounding.AwayFromZero):0} KB/s");
    }

    // @spec UI-201
    public static string AmountRead(long bytes) => Amount(bytes, Math.Floor);

    // @spec UI-201
    public static string AmountTotal(long bytes) => Amount(bytes, v => Math.Round(v, MidpointRounding.AwayFromZero));

    private static string Amount(long bytes, Func<double, double> round) =>
        bytes >= Megabyte
            ? string.Create(CultureInfo.InvariantCulture, $"{round(bytes / Megabyte):0} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{round(bytes / Kilobyte):0} KB");
}
