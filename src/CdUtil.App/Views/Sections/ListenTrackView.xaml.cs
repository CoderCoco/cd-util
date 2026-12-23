using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>One track with something to hear, a <see cref="ListenTrack"/>, and its sections.</summary>
// @spec UI-468
public partial class ListenTrackView : UserControl
{
    public ListenTrackView()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }
}
