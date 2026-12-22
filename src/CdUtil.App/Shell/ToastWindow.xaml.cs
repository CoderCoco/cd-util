using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using CdUtil.App.Views;

namespace CdUtil.App.Shell;

/// <summary>
/// An in-app notification in the screen corner. It takes no focus when shown and closes itself
/// after a while, not while the pointer is over it.
/// </summary>
// @spec UI-083
public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Action _clicked;

    public ToastWindow(string text, Action clicked)
    {
        _clicked = clicked;
        InitializeComponent();
        AppTheme.Frame(this);
        Message.Text = text;
        AutomationProperties.SetName(Body, text);
        _timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void OnClicked(object sender, RoutedEventArgs e)
    {
        // Act first: while this window is active the app may still bring another forward.
        _clicked();
        Close();
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => Close();
}
