using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Views;

/// <summary>How many of a finishing disc's items are saved: "9 of 12 saved".</summary>
// @spec UI-503
public sealed class SavedCountConverter : OneWayConverter
{
    public override object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is FinishingEntry { ItemsTotal: > 0 } entry
            ? string.Create(CultureInfo.InvariantCulture, $"{entry.ItemsTotal - entry.ItemsRemaining} of {entry.ItemsTotal} saved")
            : "";
}
