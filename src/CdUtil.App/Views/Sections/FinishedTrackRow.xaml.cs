using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// One track or file of a Finished card, a <see cref="FinishedTrackViewModel"/>: a line that opens
/// to what can be heard of the track and done to it.
/// </summary>
// @spec UI-510, UI-512, UI-513, UI-514, UI-515
public partial class FinishedTrackRow : UserControl
{
    public static readonly DependencyProperty MainProperty = DependencyProperty.Register(
        nameof(Main), typeof(MainViewModel), typeof(FinishedTrackRow));

    public static readonly DependencyProperty DiscProperty = DependencyProperty.Register(
        nameof(Disc), typeof(FinishedDiscViewModel), typeof(FinishedTrackRow));

    public FinishedTrackRow()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }

    /// <summary>Asked for what the row's buttons do.</summary>
    public MainViewModel? Main
    {
        get => (MainViewModel?)GetValue(MainProperty);
        set => SetValue(MainProperty, value);
    }

    /// <summary>The disc whose track it is.</summary>
    public FinishedDiscViewModel? Disc
    {
        get => (FinishedDiscViewModel?)GetValue(DiscProperty);
        set => SetValue(DiscProperty, value);
    }

    private FinishedTrackViewModel? Row => DataContext as FinishedTrackViewModel;

    private void OnToggle(object sender, RoutedEventArgs e) => Row?.ToggleOpen();

    private void OnToggleSpots(object sender, RoutedEventArgs e) => Row?.ToggleSpots();

    private void OnShowMore(object sender, RoutedEventArgs e) => Row?.ShowMore();

    private async void OnSoundsFine(object sender, RoutedEventArgs e) => await Ask((main, disc, row) => main.SoundsFineAsync(disc, row));

    private async void OnUndoSoundsFine(object sender, RoutedEventArgs e) => await Ask((main, disc, row) => main.UndoSoundsFineAsync(disc, row));

    private async void OnReadAgain(object sender, RoutedEventArgs e) => await Ask((main, disc, row) => main.ReadTrackAgainAsync(disc, row));

    private async void OnDeepRead(object sender, RoutedEventArgs e) => await Ask((main, disc, row) => main.DeepReadTrackAsync(disc, row));

    private Task Ask(Func<MainViewModel, FinishedDiscViewModel, FinishedTrackViewModel, Task> what) =>
        Main is { } main && Disc is { } disc && Row is { } row ? what(main, disc, row) : Task.CompletedTask;
}
