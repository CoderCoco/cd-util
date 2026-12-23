using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The height a half-circle dial needs at a width.</summary>
public sealed class DialHeightConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double width and > 0 ? width / 2 + 5 : 0d;
}

/// <summary>The current step under a heading that already says "Right now".</summary>
// @spec UI-412
public sealed class StepWordsConverter : OneWayConverter
{
    private const string Opening = "Right now: ";

    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string line)
        {
            return null;
        }

        var words = line.StartsWith(Opening, StringComparison.Ordinal) ? line[Opening.Length..] : line;
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }
}

/// <summary>The lines given that there are, joined into one, their numbers given steady widths.</summary>
public sealed class JoinedConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        string.Join(" · ", values.OfType<string>().Where(v => v.Length > 0).Select(SteadyNumbers.Pad));

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Whether any of the values is there.</summary>
public sealed class AnyPresentConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Any(v => v is not null && v != DependencyProperty.UnsetValue && v is not "" and not 0 and not false)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A disc's figures as one line, for where there is no room for tiles.</summary>
// @spec UI-413
public sealed class TilesLineConverter : IMultiValueConverter
{
    /// <summary>The tiles, and then how many there are, which changes when they do.</summary>
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values[0] is IEnumerable<DashboardTile> tiles
            ? string.Join(" · ", tiles.Select(t => t.Label switch
            {
                "Time on disc" => With($"{t.Value} on disc", t.Detail),
                "Trouble spots" => With($"{t.Value} trouble spots", t.Detail?.Replace(" · ", ", ", StringComparison.Ordinal)),
                "Average read speed" => $"{t.Value} average",
                _ => $"{t.Value} {t.Label.ToLowerInvariant()}",
            }))
            : "";

    private static string With(string words, string? detail) => string.IsNullOrEmpty(detail) ? words : $"{words}, {detail}";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
