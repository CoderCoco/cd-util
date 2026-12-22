using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The dashboard of a wide window: the disc map, the speed chart, figures and totals.</summary>
// @spec UI-119, UI-120, UI-121, UI-122, UI-123, UI-124, UI-125, UI-126, UI-127
// @spec UI-200, UI-201, UI-202, UI-205
public partial class DashboardPanel : UserControl
{
    public DashboardPanel()
    {
        InitializeComponent();
    }

    // @spec UI-165
    private void OnDiscMap(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { DiscMapDisc: { } disc } model)
        {
            model.OpenDiscMap(disc);
        }
    }
}
