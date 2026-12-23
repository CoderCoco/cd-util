using System.Windows;
using System.Windows.Threading;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The disc map of one disc, in a window of its own.</summary>
// @spec UI-165, UI-171, UI-172, UI-471, UI-472, UI-473, UI-474, UI-475
public partial class DiscMapWindow : Window
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <param name="refresh">Asks Session for what it now gives.</param>
    public DiscMapWindow(DiscMapViewModel model, Action refresh)
    {
        InitializeComponent();
        AppTheme.Frame(this);
        Width = Math.Min(1500, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(1040, SystemParameters.WorkArea.Height - 40);
        // The map keeps the most of a small window.
        Areas.SizeChanged += (_, e) =>
        {
            SideColumn.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.4, 380, 440));
            Side.Margin = new Thickness(e.NewSize.Width < 1100 ? 20 : 28);
        };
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

    private DiscMapViewModel? Model => DataContext as DiscMapViewModel;

    private void OnZoomOut(object sender, RoutedEventArgs e) => Model?.ZoomOut();

    private void OnZoomIn(object sender, RoutedEventArgs e) => Model?.ZoomIn();

    private void OnWhole(object sender, RoutedEventArgs e) => Model?.ShowWhole();
}
