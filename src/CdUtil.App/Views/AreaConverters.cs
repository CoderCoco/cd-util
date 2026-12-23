using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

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
