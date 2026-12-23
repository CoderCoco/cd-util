using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The disc in the drive: its cover, its name, how far it has got and what can be done.</summary>
// @spec UI-022, UI-076, UI-115, UI-165, UI-200, UI-235, UI-236, UI-271, UI-408, UI-409
public partial class DiscHeader : UserControl
{
    /// <summary>Below this the cover and the ring are smaller and the buttons go under the cover.</summary>
    internal const double RoomyFrom = 500;

    public DiscHeader()
    {
        InitializeComponent();
    }

    private bool? _roomy;

    private MainViewModel? Model => DataContext as MainViewModel;

    // @spec UI-520
    protected override Size MeasureOverride(Size constraint)
    {
        var roomy = constraint.Width >= RoomyFrom;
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
        Cover.Width = Cover.Height = roomy ? 104 : 76;
        Ring.Width = Ring.Height = roomy ? 96 : 80;
        Album.FontSize = roomy ? 26 : 20;
        Album.LineHeight = roomy ? 32 : 25;
        Album.MaxHeight = 2 * Album.LineHeight;
        Grid.SetRowSpan(Cover, roomy ? 2 : 1);
        Grid.SetColumn(Actions, roomy ? 1 : 0);
        Grid.SetColumnSpan(Actions, roomy ? 1 : 3);
        Actions.Margin = roomy ? new Thickness(18, 0, 14, 0) : new Thickness(0, 4, 0, 0);
    }

    private void OnDiscMap(object sender, RoutedEventArgs e)
    {
        if (Model is { DiscMapDisc: { } disc } model)
        {
            model.OpenDiscMap(disc);
        }
    }

    private async void OnSearchCover(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.DiscCover.OpenSearchAsync();
        }
    }

    private async void OnRipAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.RipAgainAsync();
        }
    }

    private async void OnTryAllAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.TryAllAgainAsync();
        }
    }

    private void OnStartOver(object sender, RoutedEventArgs e) => Model?.AskStartOver();
}
