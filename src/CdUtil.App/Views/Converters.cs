using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>A converter that only goes from the view model to the view.</summary>
public abstract class OneWayConverter : IValueConverter
{
    public abstract object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>Collapsed for null or an empty string, otherwise visible.</summary>
public sealed class PresentToVisibilityConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null || value is string { Length: 0 } ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>Bytes as Windows writes them: "233 GB".</summary>
public sealed class FileSizeConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes)
        {
            return "";
        }

        const double Gigabyte = 1024d * 1024 * 1024;
        return bytes >= Gigabyte
            ? $"{(bytes / Gigabyte).ToString(bytes >= 10 * Gigabyte ? "0" : "0.0", CultureInfo.CurrentCulture)} GB"
            : $"{(bytes / (1024d * 1024)).ToString("0", CultureInfo.CurrentCulture)} MB";
    }
}

/// <summary>The status line's colour: going well, needs attention or problem.</summary>
// @spec UI-020
public sealed class StatusToneBrushConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        AppTheme.Brush(value switch
        {
            StatusTone.WaitingOnPerson => "AttentionBrush",
            StatusTone.Problem => "ProblemBrush",
            _ => "GoodBrush",
        });
}

/// <summary>True when the value's name is the parameter; used to show which list is open.</summary>
public sealed class EqualsNameConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() == parameter as string;
}

/// <summary>An item state as its mark.</summary>
// @spec UI-025, UI-031
public sealed class ItemMarkConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ItemDisplayState state ? ItemViewModel.MarkFor(state) : "";
}

/// <summary>The flagged regions of a raw item, in words.</summary>
// @spec UI-024
public sealed class FlaggedRegionsConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is IReadOnlyList<FlaggedRegion> regions
            ? string.Join(", ", regions.Select(r => new FlaggedRegionViewModel(r).Text))
            : "";
}

/// <summary>A moment as a time of day, with the date when it is not today.</summary>
public sealed class MomentConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTimeOffset moment)
        {
            return "";
        }

        var local = moment.ToLocalTime();
        var time = local.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
        return local.Date == DateTime.Today
            ? time
            : $"{local.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}, {time}";
    }
}

/// <summary>A length as minutes and seconds.</summary>
public sealed class LengthConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is TimeSpan length ? $"{(long)length.TotalMinutes}:{length.Seconds:00}" : "";
}

/// <summary>The state of a raw item, in words.</summary>
// @spec UI-022
public sealed class ItemTextConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ItemView item ? new ItemViewModel(item).StateText : "";
}

/// <summary>
/// The time or the words of an activity strip line, so they can stand in two columns. The read
/// speed line has no time.
/// </summary>
public sealed class ActivityPartConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var line = value as string ?? "";
        var timed = line.Length > 10 && line[2] == ':' && line[5] == ':' && line[8] == ' ' && line[9] == ' ';
        return parameter as string == "Time"
            ? timed ? line[..8] : ""
            : timed ? line[10..] : line;
    }
}
