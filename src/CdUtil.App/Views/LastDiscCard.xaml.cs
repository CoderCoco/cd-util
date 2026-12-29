using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The disc that left the drive last: what it is, how it stands, its figures and what can be asked of it.</summary>
// @spec UI-413, UI-414
public partial class LastDiscCard : UserControl
{
    public LastDiscCard()
    {
        InitializeComponent();
    }

    private bool? _roomy;

    /// <summary>The main view's model, which carries out what is asked.</summary>
    public MainViewModel? Main { get; set; }

    private FinishedDiscViewModel? Disc => (DataContext as LastDiscViewModel)?.Disc;

    // @spec UI-520
    protected override Size MeasureOverride(Size constraint)
    {
        var roomy = constraint.Width >= DiscHeader.RoomyFrom;
        if (roomy != _roomy)
        {
            _roomy = roomy;
            Place(roomy);
            Steady.Reach(this, Ring, Album);
        }

        return base.MeasureOverride(constraint);
    }

    private void Place(bool roomy)
    {
        Surface.Padding = roomy ? new Thickness(18, 16, 18, 16) : new Thickness(14);
        Cover.Width = Cover.Height = roomy ? 104 : 76;
        Ring.Width = Ring.Height = roomy ? 96 : 80;
        Album.FontSize = roomy ? 26 : 20;
        Album.LineHeight = roomy ? 32 : 25;
        Album.MaxHeight = 2 * Album.LineHeight;
        Grid.SetRowSpan(Cover, roomy ? 2 : 1);
        Grid.SetColumn(Actions, roomy ? 1 : 0);
        Grid.SetColumnSpan(Actions, roomy ? 1 : 3);
        Actions.Margin = roomy ? new Thickness(16, 0, 12, 0) : new Thickness(0, 2, 0, 0);
        Tiles.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
        TilesLine.Visibility = roomy ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnDiscMap(object sender, RoutedEventArgs e)
    {
        if (Disc is { } disc)
        {
            Main?.OpenDiscMap(disc.Disc);
        }
    }

    private void OnWrongAlbum(object sender, RoutedEventArgs e)
    {
        if (Disc is { } disc)
        {
            Main?.WrongAlbum(disc.Entry);
        }
    }

    private async void OnEditSongs(object sender, RoutedEventArgs e)
    {
        if (Main is { } model && Disc is { } disc)
        {
            await FinishedDiscActions.EditSongs(model, disc, this);
        }
    }

    // @spec UI-592
    private async void OnRepairAgain(object sender, RoutedEventArgs e)
    {
        if (Main is { } model && Disc is { } disc)
        {
            await FinishedDiscActions.RepairAgain(model, disc);
        }
    }

    private async void OnMakeReport(object sender, RoutedEventArgs e)
    {
        if (Main is { } model && Disc is { } disc)
        {
            await FinishedDiscActions.MakeReport(model, disc);
        }
    }
}
