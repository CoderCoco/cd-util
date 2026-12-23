using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>
/// An in-app notification in the screen corner. It takes no focus when shown and closes itself
/// after a while, not while the pointer is over it.
/// </summary>
// @spec UI-083, UI-496
public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Action _clicked;

    public ToastWindow(string text, Action clicked, NotificationKind kind = NotificationKind.DiscRead)
    {
        _clicked = clicked;
        InitializeComponent();
        AppTheme.Frame(this);
        Message.Text = text;
        var (about, tone) = kind switch
        {
            NotificationKind.NeedsName => ("Needs a name", "Attention"),
            NotificationKind.Problem => ("Problem", "Problem"),
            NotificationKind.UnfinishedAtClose => ("Not finished", null),
            _ => ("Finished", "Good"),
        };
        About.Text = $"CD Ripper · {about}";
        if (tone is not null)
        {
            About.SetResourceReference(TextBlock.ForegroundProperty, tone + "TextBrush");
        }

        if (tone is "Attention" or "Problem")
        {
            Edge.SetResourceReference(Border.BorderBrushProperty, tone + "Brush");
        }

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
