using System.ComponentModel;
using System.IO;
using System.Windows;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The details of one problem. The host closes it when the view model's details go.</summary>
// @spec UI-060, UI-061, UI-081
public partial class ProblemDetailsWindow : Window
{
    private readonly ProblemDetailsViewModel _model;
    private readonly Action _dismiss;
    private bool _closingFromHost;

    public ProblemDetailsWindow(ProblemDetailsViewModel model, Action dismiss)
    {
        _model = model;
        _dismiss = dismiss;
        InitializeComponent();
        AppTheme.Frame(this);
        DataContext = model;
    }

    /// <summary>Closes the window because the details have gone.</summary>
    public void CloseFromHost()
    {
        _closingFromHost = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_closingFromHost)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(_dismiss);
        }
    }

    private void OnOpenReport(object sender, RoutedEventArgs e) => _model.OpenReport();

    private async void OnCopyReport(object sender, RoutedEventArgs e)
    {
        try
        {
            await _model.CopyReportAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The report could not be read. {ex.Message}", "CD Ripper",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => _dismiss();
}
