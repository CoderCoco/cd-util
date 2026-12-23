using System.Globalization;
using System.Text.RegularExpressions;

namespace CdUtil.App.Views;

/// <summary>
/// Gives each changing number in a line of the window the width it can grow to, so that the words
/// after it stay where they are. A figure space is as wide as a digit.
/// </summary>
// @spec UI-276
public sealed partial class SteadyNumbers : OneWayConverter
{
    private const char FigureSpace = '\u2007';

    public static string Pad(string line)
    {
        line = Speed().Replace(line, m => Widen(m.Value, 2));
        line = Bytes().Replace(line, m => Widen(m.Value, 3));
        line = OutOf().Replace(line, m => Widen(m.Value, m.Groups["total"].Length));
        line = ReadAgain().Replace(line, m => Widen(m.Value, 3));
        line = Count().Replace(line, m => Widen(m.Value, 2));
        // At the head of its line, so the room is left behind it rather than indenting the line.
        return Saved().Replace(line, m => m.Value + new string(FigureSpace, Math.Max(0, 2 - m.Groups["count"].Length)));
    }

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string line ? Pad(line) : value;

    private static string Widen(string number, int width) => number.PadLeft(width, FigureSpace);

    /// <summary>The multiple the drive is reading at.</summary>
    [GeneratedRegex(@"(?<=Reading at )\d+(?=x)")]
    private static partial Regex Speed();

    /// <summary>The same speed in bytes.</summary>
    [GeneratedRegex(@"(?<=\()[\d.]+(?= [KM]B/s\))")]
    private static partial Regex Bytes();

    /// <summary>A number counting towards a total.</summary>
    [GeneratedRegex(@"\d+(?= of (?<total>\d+))")]
    private static partial Regex OutOf();

    [GeneratedRegex(@"\d+(?= [KM]B read again)")]
    private static partial Regex ReadAgain();

    /// <summary>Minutes and spots.</summary>
    [GeneratedRegex(@"\d+(?= min\b| spots?\b)")]
    private static partial Regex Count();

    /// <summary>The tracks saved.</summary>
    [GeneratedRegex(@"(?<count>\d+) saved")]
    private static partial Regex Saved();
}
