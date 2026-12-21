using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CdUtil.Core.Window;
using Microsoft.Win32;

namespace CdUtil.App.Views;

/// <summary>The setup view: which drive, where to save, Start. Forwards the person's actions.</summary>
// @spec UI-001, UI-010, UI-011, UI-012, UI-013, UI-080
public partial class SetupPanel : UserControl
{
    // The path request still in flight, so Start acts on what was typed.
    private Task _pathRequest = Task.CompletedTask;
    private string? _sentPath;

    public SetupPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => _sentPath = null;
    }

    private SetupViewModel? Model => DataContext as SetupViewModel;

    private async void OnDriveSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Model is { } model && DriveList.SelectedItem is DriveChoiceViewModel drive && drive.Key != model.SelectedDrive)
        {
            await model.SelectDriveAsync(drive.Key);
        }
    }

    // A half-typed path is not sent: Session may create the folder it is given.
    private Task CommitPath()
    {
        if (Model is { } model && PathBox.Text != (model.SaveFolderPath ?? "") && PathBox.Text != _sentPath)
        {
            _sentPath = PathBox.Text;
            _pathRequest = model.SetSaveFolderPathAsync(PathBox.Text);
        }

        return _pathRequest;
    }

    private async void OnPathLostFocus(object sender, KeyboardFocusChangedEventArgs e) => await CommitPath();

    private async void OnPathKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CommitPath();
        }
    }

    // A click on the background or a disabled Start moves no focus, so it is committed here.
    private async void OnPreviewMouseDownAnywhere(object sender, MouseButtonEventArgs e)
    {
        if (PathBox.IsKeyboardFocusWithin && !PathBox.IsMouseOver)
        {
            await CommitPath();
        }
    }

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model)
        {
            return;
        }

        var dialog = new OpenFolderDialog { Title = "Where should the music be saved?" };
        if (!string.IsNullOrWhiteSpace(model.SaveFolderPath))
        {
            dialog.InitialDirectory = model.SaveFolderPath;
        }

        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            PathBox.Text = dialog.FolderName;
            _sentPath = null;
            await CommitPath();
        }
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        var model = Model;
        await CommitPath();
        if (model is not null)
        {
            await model.StartAsync();
        }
    }

    private async void OnCancel(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.CancelAsync();
        }
    }
}
