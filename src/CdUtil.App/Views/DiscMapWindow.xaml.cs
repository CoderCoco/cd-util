using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The disc map of one disc, in a window of its own.</summary>
// @spec UI-165, UI-171, UI-172, UI-471, UI-472, UI-473, UI-474, UI-475
public partial class DiscMapWindow : Window
{
    private const double PanelBesideFrom = 860;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DiscMapViewModel _model;

    /// <param name="refresh">Asks Session for what it now gives.</param>
    public DiscMapWindow(DiscMapViewModel model, Action refresh)
    {
        _model = model;
        InitializeComponent();
        Layout.SizeChanged += (_, _) => Place();
        AppTheme.Frame(this);
        Width = Math.Min(1500, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(1040, SystemParameters.WorkArea.Height - 40);
        DataContext = model;
        SetBinding(TitleProperty, new System.Windows.Data.Binding(nameof(model.Title))
        {
            Mode = System.Windows.Data.BindingMode.OneWay,
            StringFormat = "Disc map — {0}",
        });
        _tick.Tick += (_, _) =>
        {
            if (model.BeingProcessed)
            {
                refresh();
            }
        };
        Loaded += (_, _) => _tick.Start();
        Closed += (_, _) => _tick.Stop();
    }

    /// <summary>The panel stands beside a wide map and under a narrow one.</summary>
    // @spec UI-497
    private void Place()
    {
        var beside = Layout.ActualWidth >= PanelBesideFrom;
        Grid.SetColumn(SidePanel, beside ? 1 : 0);
        Grid.SetRow(SidePanel, beside ? 0 : 1);
        SidePanel.Width = beside ? 440 : double.NaN;
        SidePanel.MaxHeight = beside ? double.PositiveInfinity : Math.Floor(Layout.ActualHeight * 0.45);
        SidePanel.BorderThickness = beside ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
    }

    private void OnZoomOut(object sender, RoutedEventArgs e) => _model.ZoomOut();

    private void OnZoomIn(object sender, RoutedEventArgs e) => _model.ZoomIn();

    private void OnWholeDisc(object sender, RoutedEventArgs e) => _model.ShowWhole();
}
