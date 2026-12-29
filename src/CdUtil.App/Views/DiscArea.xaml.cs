using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The disc's area: the disc in the drive, what it asks of the person, its tracks and what is
/// happening right now; or, with the drive empty, the last disc.
/// </summary>
// @spec UI-022, UI-023, UI-024, UI-025, UI-031, UI-097, UI-128, UI-408, UI-411, UI-412, UI-413, UI-415, UI-416, UI-583, UI-584, UI-585, UI-586
public partial class DiscArea : UserControl
{
    /// <summary>The least and the most a track row is tall, unless its contents need more.</summary>
    public const double LeastRow = 24, MostRow = 38;

    /// <summary>Under these heights the Right now card gives its room to the tracks.</summary>
    private const double RightNowFrom = 640, RightNowBesideQuestionFrom = 780;

    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(
        nameof(RowHeight), typeof(double), typeof(DiscArea), new PropertyMetadata(MostRow));

    public static readonly DependencyProperty WordsWidthProperty = DependencyProperty.Register(
        nameof(WordsWidth), typeof(double), typeof(DiscArea), new PropertyMetadata(MostWords));

    /// <summary>The most a track row's words take beside its title, and what they and the row's edges leave the title.</summary>
    private const double MostWords = 345, LeastWords = 165, BesideWords = 255;

    public static readonly DependencyProperty SpeedHereProperty = DependencyProperty.Register(
        nameof(SpeedHere), typeof(string), typeof(DiscArea), new PropertyMetadata(null));

    private MainViewModel? _model;
    private bool _speedometerShown;

    /// <summary>The room last laid out for.</summary>
    private Size _size;

    public DiscArea()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow();
        LayoutUpdated += (_, _) => FitRows();
    }

    /// <summary>How tall each track row is.</summary>
    public double RowHeight
    {
        get => (double)GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>How wide a track row's words may be before they go onto a further line, so that the title keeps its room.</summary>
    // @spec UI-518
    public double WordsWidth
    {
        get => (double)GetValue(WordsWidthProperty);
        set => SetValue(WordsWidthProperty, value);
    }

    /// <summary>Whether the window shows a speedometer beside this area.</summary>
    public bool SpeedometerShown
    {
        get => _speedometerShown;
        set
        {
            _speedometerShown = value;
            Place();
        }
    }

    /// <summary>The current speed where no speedometer states it; null where one does.</summary>
    // @spec UI-585
    public string? SpeedHere
    {
        get => (string?)GetValue(SpeedHereProperty);
        private set => SetValue(SpeedHereProperty, value);
    }

    // @spec UI-520
    protected override Size MeasureOverride(Size constraint)
    {
        _size = constraint;
        WordsWidth = Math.Clamp(constraint.Width - BesideWords, LeastWords, MostWords);
        Place();
        return base.MeasureOverride(constraint);
    }

    private void Follow()
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = DataContext as MainViewModel;
        Last.Main = _model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }

        Place();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Step) or nameof(MainViewModel.SpeedNow))
        {
            Place();
        }
        else if (e.PropertyName is nameof(MainViewModel.Naming) or nameof(MainViewModel.Cleaning))
        {
            // A question has to be seen, however far down the tracks the person was.
            Scroller.ScrollToTop();
            Place();
        }
    }

    private void Place()
    {
        var roomy = _size.Width >= DiscHeader.RoomyFrom + 48;
        NextDiscNote.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
        NextDiscText.FontSize = roomy ? 18 : 15;
        SpeedHere = _speedometerShown ? null : _model?.SpeedNow;
        // While there is a step the card stands under the heading, above what scrolls. @spec UI-584
        Grid.SetRow(RightNow, _model?.Step is null ? 3 : 1);
        var asking = _model is { Naming: not null } or { Cleaning: not null };
        RightNow.Visibility = _size.Height < (asking ? RightNowBesideQuestionFrom : RightNowFrom) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Shares the height left among the rows, in whole pixels of the screen: layout rounds a part of
    /// one either way, and the rows would never settle.
    /// </summary>
    // @spec UI-411
    private void FitRows()
    {
        var rows = _model is null ? 0 : _model.LastDisc?.Disc.Tracks.Count ?? _model.Items.Count;
        if (rows == 0 || Scroller.ViewportHeight <= 0 || Scroller.Content is not Grid content)
        {
            return;
        }

        var needed = content.Children.OfType<FrameworkElement>().Sum(c => c.DesiredSize.Height);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var height = Math.Clamp(RowHeight + (Scroller.ViewportHeight - needed) / rows, LeastRow, MostRow);
        // The hair's breadth keeps a height already in whole pixels from losing one to a rounding error.
        height = Math.Floor(height * scale + 0.001) / scale;
        if (Math.Abs(height - RowHeight) > 0.001)
        {
            RowHeight = height;
        }
    }

    private static T? Entry<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private async void OnReadTrackAgain(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && Entry<ItemViewModel>(sender) is { } row)
        {
            await model.ReadTrackAgainAsync(row);
        }
    }

    private async void OnSoundsFine(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && Entry<ItemViewModel>(sender) is { } row)
        {
            await model.SoundsFineAsync(row);
        }
    }

    private async void OnUndoSoundsFine(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && Entry<ItemViewModel>(sender) is { } row)
        {
            await model.UndoSoundsFineAsync(row);
        }
    }

    private async void OnLastSoundsFine(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await FinishedDiscActions.SoundsFine(model, sender, true);
        }
    }

    private async void OnLastUndoSoundsFine(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await FinishedDiscActions.SoundsFine(model, sender, false);
        }
    }

    private async void OnPickName(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && Entry<NameChoice>(sender) is { } choice)
        {
            await model.PickNameAsync(choice);
        }
    }

    private void OnNoneOfThese(object sender, RoutedEventArgs e) => _model?.NoneOfThese();

    // @spec UI-635
    private void OnShowMoreClips(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as FinishedTrackViewModel)?.ShowMoreClips();

    private async void OnEjectToClean(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.EjectToCleanAsync();
        }
    }

    private async void OnCarryOnWithoutCleaning(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.CarryOnWithoutCleaningAsync();
        }
    }

    private async void OnJumpAhead(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.JumpAheadAsync();
        }
    }

    private async void OnSkipTrack(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.SkipTrackAsync();
        }
    }

    private void OnStopHere(object sender, RoutedEventArgs e) => _model?.AskStopHere();

    private void OnCancelStopHere(object sender, RoutedEventArgs e) => _model?.CancelStopHere();

    private async void OnConfirmStopHere(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.ConfirmStopHereAsync();
        }
    }

    // @spec UI-583
    private void OnOpenLog(object sender, RoutedEventArgs e) => _model?.OpenCurrentLog();

    private void OnCancelStartOver(object sender, RoutedEventArgs e) => _model?.CancelStartOver();

    private async void OnConfirmStartOver(object sender, RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            await model.ConfirmStartOverAsync();
        }
    }
}
