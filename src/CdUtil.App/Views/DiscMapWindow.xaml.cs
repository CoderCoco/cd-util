using System.Windows;
using System.Windows.Threading;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The disc map of one disc, in a window of its own.</summary>
// @spec UI-165, UI-171, UI-172
public partial class DiscMapWindow : Window
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <param name="refresh">Asks Session for what it now gives.</param>
    public DiscMapWindow(DiscMapViewModel model, Action refresh)
    {
        InitializeComponent();
        AppTheme.Frame(this);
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
}
