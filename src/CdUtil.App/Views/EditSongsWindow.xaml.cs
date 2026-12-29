using System.IO;
using System.Windows;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>Every song of a disc, to be given its title, artist and genre and saved at once.</summary>
// @spec UI-661, UI-662, UI-663
public partial class EditSongsWindow : Window
{
    private readonly EditSongsViewModel _model;

    public EditSongsWindow(EditSongsViewModel model)
    {
        _model = model;
        InitializeComponent();
        AppTheme.Frame(this);
        DataContext = model;
    }

    public EditSongsViewModel Model => _model;

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        // A genre box hands over its word when focus leaves it, which the Save key alone would not do.
        ((UIElement)sender).Focus();

        // Closed first: files on the save drive can take a while to rewrite.
        var owner = Owner;
        Close();
        try
        {
            await _model.SaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            const string Title = "CD Ripper";
            var message = $"The songs could not be saved. {ex.Message}";
            _ = owner is null
                ? MessageBox.Show(message, Title, MessageBoxButton.OK, MessageBoxImage.Warning)
                : MessageBox.Show(owner, message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
