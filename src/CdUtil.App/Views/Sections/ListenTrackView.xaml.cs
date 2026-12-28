using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>One track with something to hear, a <see cref="ListenTrack"/>, folded until pressed.</summary>
// @spec UI-468, UI-632, UI-633
public partial class ListenTrackView : UserControl
{
    public ListenTrackView()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }

    private TrackFold? Fold => (DataContext as ListenTrack)?.Fold;

    private void OnToggle(object sender, RoutedEventArgs e) => Fold?.Toggle();

    private void OnShowMore(object sender, RoutedEventArgs e) => Fold?.ShowMore();
}
