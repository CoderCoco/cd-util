using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The main view: the top bar, settings, the disc's area, the five lists and the disc's figures,
/// placed by the window's width. Forwards the person's actions.
/// </summary>
// @spec UI-001, UI-020, UI-021, UI-022, UI-023, UI-024, UI-025, UI-026, UI-027, UI-028, UI-029
// @spec UI-030, UI-031, UI-032, UI-076, UI-077, UI-078, UI-079
// @spec UI-092, UI-097, UI-098, UI-118, UI-128
// @spec UI-400, UI-401, UI-402, UI-403, UI-404, UI-405, UI-406, UI-407
public partial class MainPanel : UserControl
{
    /// <summary>Times shown move on with nothing else happening, and so does a read that is stuck.</summary>
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    private DashboardViewModel? _dashboard;
    private MainViewModel? _model;

    /// <summary>The width last laid out for.</summary>
    private double _width;
    private WindowAreas? _areas;

    public MainPanel()
    {
        InitializeComponent();
        Settings.Left += (_, _) => SettingsButton.IsChecked = false;
        DataContextChanged += (_, _) => FollowModel();
        _tick.Tick += (_, _) => Root?.ViewChanged();
        Loaded += (_, _) => ApplyLayout();
        Unloaded += (_, _) => _tick.Stop();
    }

    /// <summary>Places everything for the width on offer first, so that a width is laid out once and not a second time for its layout.</summary>
    // @spec UI-520
    protected override Size MeasureOverride(Size constraint)
    {
        _width = constraint.Width;
        if (DashboardLayout.For(_width) != _areas)
        {
            ApplyLayout();
            Steady.Reach(this, Dashboard.Heading, DiscSide, Filter, ThisDiscTab, AppName);
        }

        return base.MeasureOverride(constraint);
    }

    private void FollowModel()
    {
        if (_dashboard is not null)
        {
            _dashboard.PropertyChanged -= OnDashboardChanged;
        }

        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = Model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }

        _dashboard = Model?.Dashboard;
        if (_dashboard is not null)
        {
            _dashboard.PropertyChanged += OnDashboardChanged;
        }

        ApplyLayout();
    }

    private void OnDashboardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.HasFigures))
        {
            ApplyLayout();
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.DiscBeingProcessed) or nameof(MainViewModel.OpenedList)
            or nameof(MainViewModel.Naming) or nameof(MainViewModel.Cleaning))
        {
            ApplyLayout();
        }
    }

    /// <summary>Whether what is shown is to be asked for again once a second.</summary>
    // @spec UI-136
    public static bool RefreshesEverySecond(bool wide, bool discBeingProcessed) => wide || discBeingProcessed;

    public static readonly DependencyProperty AsksAboutDiscProperty = DependencyProperty.Register(
        nameof(AsksAboutDisc), typeof(bool), typeof(MainPanel), new PropertyMetadata(false));

    /// <summary>Whether the disc asks the person something while its area is out of sight.</summary>
    // @spec UI-407
    public bool AsksAboutDisc
    {
        get => (bool)GetValue(AsksAboutDiscProperty);
        private set => SetValue(AsksAboutDiscProperty, value);
    }

    /// <summary>Places the disc, the lists and the figures for the window's width and the open list.</summary>
    // @spec UI-118, UI-401, UI-402, UI-403, UI-404, UI-405, UI-407
    private void ApplyLayout()
    {
        if (_width <= 0)
        {
            return;
        }

        var areas = DashboardLayout.For(_width);
        if (areas == WindowAreas.Wide && _model is { OpenedList: null })
        {
            // Comes back here with the list open.
            _model.OpenList(MainList.Finished);
            return;
        }

        _areas = areas;
        var listOpen = _model?.OpenedList is not null;
        var wide = areas == WindowAreas.Wide;
        var narrow = areas == WindowAreas.Narrow;
        DiscColumn.Width = new GridLength(areas switch
        {
            WindowAreas.Wide => DashboardLayout.WideDiscWidth,
            WindowAreas.Normal => DashboardLayout.NormalDiscWidth,
            _ => 0,
        });
        FiguresColumn.Width = new GridLength(wide ? DashboardLayout.FiguresWidth : 0);

        Show(DiscSide, !narrow || !listOpen);
        Put(DiscSide, narrow ? 1 : 0, narrow ? 1 : 0, narrow ? 1 : 2);
        DiscSide.BorderThickness = narrow ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 1, 0);

        var figures = wide || (areas == WindowAreas.Normal && !listOpen);
        Show(FiguresSide, figures);
        Put(FiguresSide, wide ? 0 : 1, wide ? 2 : 1, wide ? 2 : 1);
        FiguresSide.BorderThickness = new Thickness(wide ? 1 : 0, 0, 0, 0);
        FiguresSide.Padding = wide ? new Thickness(24, 20, 24, 24) : new Thickness(28, 0, 28, 24);
        FiguresSide.SetResourceReference(Border.BackgroundProperty, wide ? "SideBrush" : "WindowBrush");
        Dashboard.Titled = wide;
        Disc.SpeedometerShown = figures;

        Show(ThisDiscTab, !wide);
        ThisDisc.IsChecked = !listOpen;
        AsksAboutDisc = narrow && listOpen && _model is { Naming: not null } or { Cleaning: not null };

        // Beside the tabs where they leave it room, otherwise under them.
        DockPanel.SetDock(Filter, wide ? Dock.Right : Dock.Bottom);
        Filter.Margin = new Thickness(0, wide ? 1 : 0, 0, 8);
        Tabs.Margin = narrow ? new Thickness(20, 14, 10, 4) : new Thickness(28, 20, wide ? 20 : 18, 10);
        Lists.Margin = narrow ? new Thickness(20, 0, 12, 0) : new Thickness(28, 0, 20, 0);

        AppName.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        PlacesUnderBar.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        var (home, other) = narrow ? (PlacesUnderBar, PlacesInBar) : (PlacesInBar, PlacesUnderBar);
        if (home.Content is null)
        {
            other.Content = null;
            home.Content = Places;
        }

        _tick.IsEnabled = RefreshesEverySecond(figures && _dashboard?.HasFigures == true, _model?.DiscBeingProcessed == true);
    }

    private static void Show(UIElement element, bool shown) =>
        element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;

    private static void Put(UIElement area, int row, int column, int rows)
    {
        Grid.SetRow(area, row);
        Grid.SetColumn(area, column);
        Grid.SetRowSpan(area, rows);
    }

    /// <summary>The root view model, which opens problem details.</summary>
    public WindowViewModel? Root { get; set; }

    private MainViewModel? Model => DataContext as MainViewModel;

    private static T? Entry<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    // @spec UI-286
    private void OnToggleCard(object sender, RoutedEventArgs e) => Entry<FinishedDiscViewModel>(sender)?.ToggleOpen();

    // Pressing the open list's tab leaves it open. @spec UI-406
    private void OnCount(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        if (Model is not { } model || !Enum.TryParse<MainList>((string)button.Tag, out var list))
        {
            return;
        }

        model.OpenList(list);
        Refresh(button, ToggleButton.IsCheckedProperty);
    }

    // @spec UI-404
    private void OnThisDisc(object sender, RoutedEventArgs e)
    {
        Model?.CloseList();
        ApplyLayout();
    }

    // A control shows what Session gives, not what was clicked.
    private static void Refresh(FrameworkElement element, DependencyProperty property) =>
        element.GetBindingExpression(property)?.UpdateTarget();

    private void OnFinishedDiscMap(object sender, RoutedEventArgs e)
    {
        if (Entry<FinishedDiscViewModel>(sender) is { } entry)
        {
            Model?.OpenDiscMap(entry.Disc);
        }
    }

    private async void OnUndoCleared(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.UndoClearedAsync();
        }
    }

    private void OnAskForName(object sender, RoutedEventArgs e)
    {
        if (Entry<NeedsNameEntry>(sender) is { } entry)
        {
            Model?.AskForName(entry);
        }
    }

    private async void OnTryAgainProblem(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<ProblemView>(sender) is { } entry)
        {
            await model.TryAgainProblemAsync(entry);
        }
    }

    private void OnProblemDetails(object sender, RoutedEventArgs e)
    {
        if (Entry<ProblemView>(sender) is { } entry)
        {
            Root?.OpenProblemDetails(entry);
        }
    }

    private async void OnForget(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<UnfinishedEntry>(sender) is { } entry)
        {
            await model.ForgetDiscAsync(entry);
        }
    }

    private void OnWrongAlbum(object sender, RoutedEventArgs e)
    {
        if (Entry<FinishedDiscViewModel>(sender) is { Entry: var entry })
        {
            Model?.WrongAlbum(entry);
        }
    }

    // @spec UI-660
    private async void OnEditSongs(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<FinishedDiscViewModel>(sender) is { } disc)
        {
            await FinishedDiscActions.EditSongs(model, disc, this);
        }
    }

    // @spec UI-516
    private async void OnFinishedRipAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<FinishedDiscViewModel>(sender) is { } disc)
        {
            await model.RipAgainAsync(disc);
        }
    }

    // @spec UI-592
    private async void OnRepairAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<FinishedDiscViewModel>(sender) is { } disc)
        {
            await FinishedDiscActions.RepairAgain(model, disc);
        }
    }

    private async void OnMakeReport(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<FinishedDiscViewModel>(sender) is { } disc)
        {
            await FinishedDiscActions.MakeReport(model, disc);
        }
    }
}
