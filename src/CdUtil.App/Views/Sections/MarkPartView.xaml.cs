using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>`Mark a part…` and the mark editor it opens, a <see cref="MarkEditorViewModel"/>.</summary>
// @spec UI-610, UI-611, UI-612
public partial class MarkPartView : UserControl
{
    public MarkPartView()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }

    private MarkEditorViewModel? Marker => DataContext as MarkEditorViewModel;

    private void OnOpen(object sender, RoutedEventArgs e) => Marker?.Open();

    private void OnCancel(object sender, RoutedEventArgs e) => Marker?.Close();

    private async void OnMark(object sender, RoutedEventArgs e)
    {
        if (Marker is { } marker)
        {
            await marker.MarkAsync();
        }
    }
}
