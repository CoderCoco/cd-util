using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The settings, over the main view. Forwards the person's choices.</summary>
public partial class SettingsPanel : UserControl
{
    public SettingsPanel() => InitializeComponent();

    /// <summary>Raised when what was asked for takes the person away from the settings.</summary>
    public event EventHandler? Left;

    private MainViewModel? Model => DataContext as MainViewModel;

    private void OnChangeDriveAndSaveFolder(object sender, RoutedEventArgs e)
    {
        Left?.Invoke(this, EventArgs.Empty);
        Model?.ChangeDriveAndSaveFolder();
    }

    // A control shows what Session gives, not what was clicked.
    private async Task Set(object sender, Func<MainViewModel, bool, Task> set)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await set(model, box.IsChecked == true);
            box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
        }
    }

    private async void OnVerify(object sender, RoutedEventArgs e) => await Set(sender, (m, on) => m.SetVerifyAsync(on));

    private async void OnMp3(object sender, RoutedEventArgs e) => await Set(sender, (m, on) => m.SetMp3Async(on));

    private async void OnFlac(object sender, RoutedEventArgs e) => await Set(sender, (m, on) => m.SetFlacAsync(on));

    private async void OnEjectWhenRead(object sender, RoutedEventArgs e) =>
        await Set(sender, (m, on) => m.SetEjectWhenReadAsync(on));

    private async void OnCompareWithOtherRips(object sender, RoutedEventArgs e) =>
        await Set(sender, (m, on) => m.SetCompareWithOtherRipsAsync(on));

    private async void OnRepair(object sender, RoutedEventArgs e) => await Set(sender, (m, on) => m.SetRepairAsync(on));

    private async void OnRepairOnCard(object sender, RoutedEventArgs e) => await Set(sender, (m, on) => m.SetRepairOnCardAsync(on));

    private void OnOpenReports(object sender, RoutedEventArgs e) => Model?.OpenReportsFolder();

    private void OnOpenLogs(object sender, RoutedEventArgs e) => Model?.OpenLogFolder();
}
