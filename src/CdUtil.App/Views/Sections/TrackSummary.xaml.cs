using System.Windows.Controls;

namespace CdUtil.App.Views;

/// <summary>What is left to hear of a <see cref="CdUtil.Core.Window.ListenTrack"/>, or how it was put right.</summary>
// @spec UI-330, UI-468
public partial class TrackSummary : UserControl
{
    public TrackSummary()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }
}
