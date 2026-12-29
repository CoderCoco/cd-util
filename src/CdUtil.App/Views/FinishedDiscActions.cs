using System.IO;
using System.Windows;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>What a person can ask of a finished disc, from its card or while it is the last disc.</summary>
internal static class FinishedDiscActions
{
    private static EditSongsWindow? _songs;

    /// <summary>Opens the list of a disc's songs; one list at a time.</summary>
    // @spec UI-660, UI-661
    public static async Task EditSongs(MainViewModel model, FinishedDiscViewModel disc, DependencyObject from)
    {
        if (_songs is { } open && open.Model.Disc == disc.Disc)
        {
            open.Activate();
            return;
        }

        if (await model.OpenSongEditorAsync(disc.Disc) is not { } editor)
        {
            return;
        }

        _songs?.Close();
        var window = new EditSongsWindow(editor);
        if (Window.GetWindow(from) is { IsVisible: true } owner)
        {
            window.Owner = owner;
        }

        window.Closed += (_, _) =>
        {
            if (_songs == window)
            {
                _songs = null;
            }
        };
        _songs = window;
        window.Show();
        window.Activate();
    }

    public static async Task MakeReport(MainViewModel model, FinishedDiscViewModel disc)
    {
        try
        {
            await model.MakeReportAsync(disc.Entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The report could not be made. {ex.Message}", "CD Ripper",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static async Task RepairAgain(MainViewModel model, FinishedDiscViewModel disc) =>
        await model.RepairAgainAsync(disc);

    public static async Task SoundsFine(MainViewModel model, object sender, bool fine)
    {
        if (sender is not FrameworkElement { DataContext: FinishedTrackViewModel row, Tag: FinishedDiscViewModel disc })
        {
            return;
        }

        if (fine)
        {
            await model.SoundsFineAsync(disc, row);
        }
        else
        {
            await model.UndoSoundsFineAsync(disc, row);
        }
    }
}
