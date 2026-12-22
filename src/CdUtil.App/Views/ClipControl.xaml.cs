using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>One clip's button, with its progress while it plays and why it cannot.</summary>
// @spec UI-178, UI-180, UI-181, UI-183
public partial class ClipControl : UserControl
{
    public ClipControl() => InitializeComponent();

    private void OnPress(object sender, RoutedEventArgs e) => (DataContext as ClipViewModel)?.Toggle();
}
