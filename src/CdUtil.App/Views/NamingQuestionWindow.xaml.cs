using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// The naming question, one instance per question. The host closes it when the question goes;
/// closing it by hand is Later.
/// </summary>
// @spec UI-040, UI-041, UI-042, UI-043, UI-044, UI-045, UI-046, UI-047, UI-048, UI-049
// @spec UI-050, UI-051, UI-052, UI-053, UI-054, UI-087, UI-088
// @spec UI-159, UI-160, UI-161, UI-162, UI-163, UI-164
public partial class NamingQuestionWindow : Window
{
    private readonly NamingQuestionViewModel _model;
    private bool _closingFromHost;

    public NamingQuestionWindow(NamingQuestionViewModel model)
    {
        _model = model;
        InitializeComponent();
        AppTheme.Frame(this);
        DataContext = model;
        model.SelectTextRequested += OnSelectText;
        Closed += (_, _) => model.SelectTextRequested -= OnSelectText;
    }

    /// <summary>
    /// Shows the window: in front without taking keyboard focus when the question asks for
    /// that, otherwise as a window the person has just asked for.
    /// </summary>
    // @spec UI-052
    public void Open()
    {
        if (_model.ShowInFrontWithoutFocus)
        {
            ShowActivated = false;
            Show();
            Topmost = true;
            Topmost = false;
        }
        else
        {
            Show();
            Activate();
            AlbumBox.Focus();
        }
    }

    /// <summary>Closes the window because the question has gone.</summary>
    public void CloseFromHost()
    {
        _closingFromHost = true;
        Close();
    }

    // Session answers Later by closing the question, which cannot happen while already closing.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_closingFromHost)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(_model.Later);
        }
    }

    // @spec UI-049
    private void OnSelectText(NamingBox box)
    {
        var textBox = box == NamingBox.Album ? AlbumBox : ArtistBox;

        // After the binding has put the heard text in the box.
        Dispatcher.BeginInvoke(() =>
        {
            if (IsActive)
            {
                textBox.Focus();
            }
            else
            {
                FocusManager.SetFocusedElement(this, textBox);
            }

            textBox.SelectAll();
        });
    }

    private async void OnSpeak(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is SpeakButtonViewModel speak)
        {
            await speak.ClickAsync();
        }
    }

    private async void OnConfirm(object sender, RoutedEventArgs e) => await _model.ConfirmAsync();

    private async void OnMatchDoubleClick(object sender, MouseButtonEventArgs e) => await _model.ConfirmAsync();

    private async void OnMatchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await _model.ConfirmAsync();
        }
    }

    private async void OnSearch(object sender, RoutedEventArgs e) => await _model.SearchAsync();

    private async void OnUseThisName(object sender, RoutedEventArgs e) => await _model.UseThisNameAnywayAsync();

    private void OnLater(object sender, RoutedEventArgs e) => _model.Later();

    // @spec UI-493
    private void OnNoneOfThese(object sender, RoutedEventArgs e)
    {
        _model.SelectedMatch = null;
        NoneOfThese.IsChecked = true;
    }

    private void OnMatchSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (MatchList.SelectedItem is not null)
        {
            NoneOfThese.IsChecked = false;
        }
    }
}
