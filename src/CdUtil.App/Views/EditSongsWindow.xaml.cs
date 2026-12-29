using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    // Tabbed into, a box is there to be typed over; pressed with the mouse, the caret goes where it was pressed.
    // @spec UI-680
    private void OnBoxFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        // No old focus means the person has come back to the window, not moved to the box.
        if (e.OriginalSource is TextBox box && e.OldFocus is not null and not System.Windows.Controls.ContextMenu and not MenuItem
            && Mouse.LeftButton == MouseButtonState.Released && Mouse.RightButton == MouseButtonState.Released)
        {
            box.SelectAll();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _model.Discard();
        Close();
    }

    // Esc only closes, so that a slip of the finger loses nothing. A genre box takes it first while open.
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    // @spec UI-681
    protected override void OnClosing(CancelEventArgs e)
    {
        // A genre box hands over its word when focus leaves it.
        SaveButton.Focus();
        _model.Keep();
        base.OnClosing(e);
    }
}
