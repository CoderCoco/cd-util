using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>The help card "What to listen for", a <see cref="RatingGuideViewModel"/>.</summary>
// @spec UI-466
public partial class RatingGuideCard : UserControl
{
    public RatingGuideCard()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }

    private void OnFold(object sender, RoutedEventArgs e) => (DataContext as RatingGuideViewModel)?.ToggleOpen();
}
