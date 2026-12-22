using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>Read speeds and amounts of audio in bytes, in units as Windows writes them.</summary>
public static class ByteText
{
    private const double BytesPerSecondAtPlayback = 176_400;
    private const double Kilobyte = 1024;
    private const double Megabyte = 1024 * 1024;

    /// <summary>A read speed given as a multiple of playback.</summary>
    // @spec UI-210
    public static string Speed(double multiple)
    {
        var bytes = multiple * BytesPerSecondAtPlayback;
        return bytes >= Megabyte
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes / Megabyte:0.0} MB/s")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(bytes / Kilobyte, MidpointRounding.AwayFromZero):0} KB/s");
    }

    // @spec UI-211
    public static string AmountRead(long bytes) => Amount(bytes, Math.Floor);

    // @spec UI-211
    public static string AmountTotal(long bytes) => Amount(bytes, v => Math.Round(v, MidpointRounding.AwayFromZero));

    /// <summary>The amount read out of the total, naming the unit once where both share it.</summary>
    // @spec UI-217
    public static string Progress(long read, long total)
    {
        var whole = AmountTotal(total);
        // Rounded down and to the nearest, a disc read in full could otherwise fall one short.
        var part = read >= total ? whole : AmountRead(read);
        var unit = whole[whole.IndexOf(' ')..];
        return (part.EndsWith(unit, StringComparison.Ordinal) ? part[..^unit.Length] : part) + " of " + whole;
    }

    private static string Amount(long bytes, Func<double, double> round) =>
        bytes >= Megabyte
            ? string.Create(CultureInfo.InvariantCulture, $"{round(bytes / Megabyte):0} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{round(bytes / Kilobyte):0} KB");
}
