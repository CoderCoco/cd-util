using System.ComponentModel;
using System.Windows;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The app's window. Hosts the setup view while there is one, otherwise the main view, and
/// opens and closes the naming question and problem details as the view model says.
/// </summary>
// @spec UI-001, UI-052, UI-060, UI-073, UI-074, UI-075, UI-080
public partial class MainWindow : Window
{
    private WindowViewModel? _model;
    private NamingQuestionWindow? _naming;
    private ProblemDetailsWindow? _problem;
    private readonly Dictionary<DiscMapViewModel, DiscMapWindow> _discMaps = new();
    private Point? _namingPosition;

    public MainWindow()
    {
        InitializeComponent();
        AppTheme.Frame(this);
        Closed += OnClosed;
    }

    /// <summary>Binds the window to its view model. Call once, on the UI thread.</summary>
    public void Attach(WindowViewModel model)
    {
        _model = model;
        DataContext = model;
        Main.Root = model;
        Main.DataContext = model.Main;
        model.PropertyChanged += OnModelChanged;
        model.DiscMapRequested += ShowDiscMap;
        ShowSetup();
        ShowNamingQuestion();
        ShowProblemDetails();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WindowViewModel.Setup):
                ShowSetup();
                break;
            case nameof(WindowViewModel.NamingQuestion):
                ShowNamingQuestion();
                break;
            case nameof(WindowViewModel.ProblemDetails):
                ShowProblemDetails();
                break;
        }
    }

    private void ShowSetup()
    {
        var setup = _model?.Setup;
        Setup.DataContext = setup;
        Setup.Visibility = setup is null ? Visibility.Collapsed : Visibility.Visible;
        Main.Visibility = setup is null ? Visibility.Visible : Visibility.Collapsed;
        Title = setup is null ? "CD Ripper" : "CD Ripper — setup";
    }

    private void ShowNamingQuestion()
    {
        if (_naming is { } old)
        {
            _naming = null;
            _namingPosition = new Point(old.Left, old.Top);
            old.CloseFromHost();
        }

        if (_model?.NamingQuestion is not { } question)
        {
            return;
        }

        _naming = new NamingQuestionWindow(question);
        if (_namingPosition is { } position && !double.IsNaN(position.X))
        {
            _naming.WindowStartupLocation = WindowStartupLocation.Manual;
            _naming.Left = position.X;
            _naming.Top = position.Y;
        }

        _naming.Open();
    }

    private void ShowProblemDetails()
    {
        if (_problem is { } old)
        {
            _problem = null;
            old.CloseFromHost();
        }

        if (_model is not { ProblemDetails: { } details } model)
        {
            return;
        }

        _problem = new ProblemDetailsWindow(details, model.CloseProblemDetails);
        if (IsVisible)
        {
            _problem.Owner = this;
        }

        _problem.Show();
        _problem.Activate();
    }

    // @spec UI-165
    private void ShowDiscMap(DiscMapViewModel map)
    {
        if (!_discMaps.TryGetValue(map, out var window))
        {
            var model = _model!;
            window = new DiscMapWindow(map, model.ViewChanged);
            window.Closed += (_, _) =>
            {
                _discMaps.Remove(map);
                model.CloseDiscMap(map);
            };
            _discMaps[map] = window;
        }

        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.DiscMapRequested -= ShowDiscMap;
        }

        _naming?.CloseFromHost();
        _problem?.CloseFromHost();
        foreach (var map in _discMaps.Values.ToList())
        {
            map.Close();
        }
    }
}
