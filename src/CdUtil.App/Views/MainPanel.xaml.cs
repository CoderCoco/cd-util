using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The main view: status, banner, settings, the disc in the drive and the five lists.
/// Forwards the person's actions.
/// </summary>
// @spec UI-001, UI-020, UI-021, UI-022, UI-023, UI-024, UI-025, UI-026, UI-027, UI-028, UI-029
// @spec UI-030, UI-031, UI-032, UI-076, UI-077, UI-078, UI-079
// @spec UI-089, UI-090, UI-091, UI-092, UI-093, UI-097, UI-098, UI-118, UI-128
public partial class MainPanel : UserControl
{
    /// <summary>Times shown move on with nothing else happening, and so does a read that is stuck.</summary>
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    private DashboardViewModel? _dashboard;
    private MainViewModel? _model;

    public MainPanel()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        DataContextChanged += (_, _) => FollowModel();
        _tick.Tick += (_, _) => Root?.ViewChanged();
        Loaded += (_, _) => ApplyLayout();
        Unloaded += (_, _) => _tick.Stop();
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
        if (e.PropertyName == nameof(MainViewModel.DiscBeingProcessed))
        {
            ApplyLayout();
        }
    }

    /// <summary>Whether what is shown is to be asked for again once a second.</summary>
    // @spec UI-136
    public static bool RefreshesEverySecond(bool wide, bool discBeingProcessed) => wide || discBeingProcessed;

    /// <summary>One column, or the list with the dashboard beside it.</summary>
    // @spec UI-118
    private void ApplyLayout()
    {
        var wide = DashboardLayout.Shows(ActualWidth, _dashboard?.HasFigures == true);
        ListColumn.Width = new GridLength(wide ? DashboardLayout.ListShare : 1, GridUnitType.Star);
        DashboardColumn.Width = wide ? new GridLength(1 - DashboardLayout.ListShare, GridUnitType.Star) : new GridLength(0);
        Dashboard.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        _tick.IsEnabled = RefreshesEverySecond(wide, _model?.DiscBeingProcessed == true);
    }

    /// <summary>The root view model, which opens problem details.</summary>
    public WindowViewModel? Root { get; set; }

    private MainViewModel? Model => DataContext as MainViewModel;

    private static T? Entry<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    // @spec UI-286
    private void OnToggleCard(object sender, RoutedEventArgs e) => Entry<FinishedDiscViewModel>(sender)?.ToggleOpen();

    private void OnCount(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        if (Model is not { } model || !Enum.TryParse<MainList>((string)button.Tag, out var list))
        {
            return;
        }

        if (model.OpenedList == list)
        {
            model.CloseList();
        }
        else
        {
            model.OpenList(list);
        }

        Refresh(button, ToggleButton.IsCheckedProperty);
    }

    // A control shows what Session gives, not what was clicked.
    private static void Refresh(FrameworkElement element, DependencyProperty property) =>
        element.GetBindingExpression(property)?.UpdateTarget();

    private void OnChangeDriveAndSaveFolder(object sender, RoutedEventArgs e)
    {
        SettingsButton.IsChecked = false;
        Model?.ChangeDriveAndSaveFolder();
    }

    private async void OnVerify(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetVerifyAsync(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    private async void OnMp3(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetMp3Async(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    private async void OnFlac(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetFlacAsync(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    private async void OnCompareWithOtherRips(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetCompareWithOtherRipsAsync(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    private async void OnEjectWhenRead(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetEjectWhenReadAsync(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    // @spec UI-165, UI-200
    private void OnDiscMap(object sender, RoutedEventArgs e)
    {
        if (Model is { DiscMapDisc: { } disc } model)
        {
            model.OpenDiscMap(disc);
        }
    }

    private void OnFinishedDiscMap(object sender, RoutedEventArgs e)
    {
        if (Entry<FinishedDiscViewModel>(sender) is { } entry)
        {
            Model?.OpenDiscMap(entry.Disc);
        }
    }

    private void OnOpenReports(object sender, RoutedEventArgs e) => Model?.OpenReportsFolder();

    private void OnOpenLogs(object sender, RoutedEventArgs e) => Model?.OpenLogFolder();

    private async void OnRipAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.RipAgainAsync();
        }
    }

    private async void OnReadTrackAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as FrameworkElement)?.DataContext is ItemViewModel row)
        {
            await model.ReadTrackAgainAsync(row);
        }
    }

    private async void OnSoundsFine(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as FrameworkElement)?.DataContext is ItemViewModel row)
        {
            await model.SoundsFineAsync(row);
        }
    }

    private async void OnSectionFine(object sender, RoutedEventArgs e) => await Hear(sender, true);

    private async void OnSectionNotFine(object sender, RoutedEventArgs e) => await Hear(sender, false);

    private async Task Hear(object sender, bool fine)
    {
        if (Model is { } model && (sender as FrameworkElement)?.DataContext is ListenSection section)
        {
            await model.HearAsync(section, fine);
        }
    }

    private async void OnProblemSoundsFine(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as FrameworkElement)?.DataContext is ListenTrack track)
        {
            await model.SoundsFineAsync(track);
        }
    }

    private async void OnUndoCleared(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.UndoClearedAsync();
        }
    }

    private async void OnUndoSoundsFine(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as FrameworkElement)?.DataContext is ItemViewModel row)
        {
            await model.UndoSoundsFineAsync(row);
        }
    }

    private async void OnFinishedUndoSoundsFine(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && sender is FrameworkElement { DataContext: FinishedTrackViewModel row, Tag: FinishedDiscViewModel disc })
        {
            await model.UndoSoundsFineAsync(disc, row);
        }
    }

    private async void OnFinishedSoundsFine(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && sender is FrameworkElement { DataContext: FinishedTrackViewModel row, Tag: FinishedDiscViewModel disc })
        {
            await model.SoundsFineAsync(disc, row);
        }
    }

    private async void OnEjectToClean(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.EjectToCleanAsync();
        }
    }

    private async void OnPickName(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && sender is FrameworkElement { DataContext: NameChoice choice })
        {
            await model.PickNameAsync(choice);
        }
    }

    private void OnNoneOfThese(object sender, RoutedEventArgs e) => Model?.NoneOfThese();

    private async void OnCarryOnWithoutCleaning(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.CarryOnWithoutCleaningAsync();
        }
    }

    private void OnStopHere(object sender, RoutedEventArgs e) => Model?.AskStopHere();

    private void OnCancelStopHere(object sender, RoutedEventArgs e) => Model?.CancelStopHere();

    private async void OnConfirmStopHere(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.ConfirmStopHereAsync();
        }
    }

    private async void OnRepair(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (Model is { } model)
        {
            await model.SetRepairAsync(box.IsChecked == true);
            Refresh(box, ToggleButton.IsCheckedProperty);
        }
    }

    private void OnStartOver(object sender, RoutedEventArgs e) => Model?.AskStartOver();

    private void OnCancelStartOver(object sender, RoutedEventArgs e) => Model?.CancelStartOver();

    private async void OnConfirmStartOver(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.ConfirmStartOverAsync();
        }
    }

    private async void OnTryAllAgain(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.TryAllAgainAsync();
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

    private async void OnMakeReport(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && Entry<FinishedDiscViewModel>(sender) is { Entry: var entry })
        {
            try
            {
                await model.MakeReportAsync(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"The report could not be made. {ex.Message}", "CD Ripper",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
