using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The disc details under a Needs a name card's head. Its data context is the card's entry; it shows
/// itself while the view model's <see cref="MainViewModel.DiscDetails"/> are that disc's.
/// </summary>
// @spec UI-501, UI-502
public partial class DiscDetailsPanel : UserControl
{
    /// <summary>The view model whose disc details are shown.</summary>
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(MainViewModel), typeof(DiscDetailsPanel),
        new PropertyMetadata(null, (d, e) => ((DiscDetailsPanel)d).Watch(e.OldValue as MainViewModel, e.NewValue as MainViewModel)));

    private DiscDetailsViewModel? _details;

    public DiscDetailsPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Choose();
    }

    public MainViewModel? Model
    {
        get => (MainViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    // Weak, so a card the list has dropped is not kept alive by the view model.
    private void Watch(MainViewModel? old, MainViewModel? model)
    {
        if (old is not null)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnModelChanged, nameof(MainViewModel.DiscDetails));
        }

        if (model is not null)
        {
            PropertyChangedEventManager.AddHandler(model, OnModelChanged, nameof(MainViewModel.DiscDetails));
        }

        Choose();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Choose();

    private void Choose() => Take(
        DataContext is NeedsNameEntry { Part: PartKind.AudioTracks } entry && Model?.DiscDetails is { } open && open.Disc == entry.Disc
            ? open
            : null);

    private void Take(DiscDetailsViewModel? details)
    {
        if (_details is not null)
        {
            PropertyChangedEventManager.RemoveHandler(_details, OnDetailsChanged, nameof(DiscDetailsViewModel.IsLookingAgain));
        }

        _details = details;
        if (details is not null)
        {
            PropertyChangedEventManager.AddHandler(details, OnDetailsChanged, nameof(DiscDetailsViewModel.IsLookingAgain));
        }

        Body.DataContext = details;
        Body.Visibility = details is null ? Visibility.Collapsed : Visibility.Visible;
        ShowLooking();
    }

    private void OnDetailsChanged(object? sender, PropertyChangedEventArgs e) => ShowLooking();

    // @spec UI-502
    private void ShowLooking()
    {
        var looking = _details?.IsLookingAgain == true;
        Again.Content = looking ? "Looking…" : "Look again";
        Again.IsEnabled = !looking;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DiscDetailRow row)
        {
            _details?.Copy(row);
        }
    }

    private void OnCopyAll(object sender, RoutedEventArgs e) => _details?.CopyAll();

    private void OnSearch(object sender, RoutedEventArgs e) => _details?.OpenMusicBrainzSearch();

    private async void OnLookAgain(object sender, RoutedEventArgs e)
    {
        if (_details is { } details)
        {
            await details.LookAgainAsync();
        }
    }
}
