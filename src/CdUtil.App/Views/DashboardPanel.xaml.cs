using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The figures of the disc in the drive, or of the last disc: its ring and map, the read speed,
/// tiles and what is saved. Narrow, the ring and the map stand over the read speed; with more
/// width the three stand side by side.
/// </summary>
// @spec UI-119, UI-120, UI-121, UI-122, UI-123, UI-124, UI-125, UI-126, UI-127
// @spec UI-200, UI-201, UI-202, UI-205, UI-417
public partial class DashboardPanel : UserControl
{
    private const double ThreeAcrossFrom = 720;

    private DiscFiguresSource? _source;
    private bool _across;

    public DashboardPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow();
        MapCard.IsVisibleChanged += (_, _) => Place();
        Place();
    }

    /// <summary>Whether the title over the cards is shown; a tab names them otherwise.</summary>
    public bool Titled
    {
        get => Heading.Visibility == Visibility.Visible;
        set => Heading.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Follow()
    {
        _source?.Leave();
        _source = DataContext is MainViewModel model ? new DiscFiguresSource(model) : null;
        Body.DataContext = _source;
    }

    // @spec UI-520
    protected override Size MeasureOverride(Size constraint)
    {
        var across = constraint.Width >= ThreeAcrossFrom;
        if (across != _across)
        {
            _across = across;
            Place();
            Steady.Reach(this, Ring, Map, AudioRead, Percent, SpeedCard);
        }

        return base.MeasureOverride(constraint);
    }

    private void Place()
    {
        var across = _across;
        Third.Width = across ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        First.Width = new GridLength(across ? 1.2 : 1, GridUnitType.Star);
        Upper.Height = across ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Lower.Height = across ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Put(SpeedCard, across ? 0 : 1, 0, across ? 1 : 2, new Thickness(0, across ? 0 : 16, 0, 0));
        Put(RingCard, 0, across ? 1 : 0, MapCard.Visibility == Visibility.Visible ? 1 : 2, new Thickness(across ? 16 : 0, 0, 0, 0));
        Put(MapCard, 0, across ? 2 : 1, 1, new Thickness(16, 0, 0, 0));
        Ring.MaxWidth = Ring.MaxHeight = across ? 180 : 230;
        Map.MaxWidth = Map.MaxHeight = across ? 180 : 226;
        AudioRead.FontSize = across ? 17 : 22;
        Percent.LayoutTransform = across ? new ScaleTransform(0.7, 0.7) : Transform.Identity;
    }

    private static void Put(FrameworkElement card, int row, int column, int span, Thickness margin)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        Grid.SetColumnSpan(card, span);
        card.Margin = margin;
    }

    // @spec UI-165
    private void OnDiscMap(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model && _source?.DiscMapDisc is { } disc)
        {
            model.OpenDiscMap(disc);
        }
    }
}
