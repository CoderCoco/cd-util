using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// One section of a finished disc's track, a <see cref="SectionViewModel"/>: its player with the
/// rating, or while it is being split the zoomed editor in its place.
/// </summary>
// @spec UI-453, UI-454, UI-456, UI-458, UI-459, UI-460, UI-461, UI-463, UI-464, UI-467
public partial class SectionPlayer : UserControl
{
    public SectionPlayer()
    {
        Resources.MergedDictionaries.Add(SectionLook.Current);
        InitializeComponent();
    }

    private SectionViewModel? Section => DataContext as SectionViewModel;

    private static T? Of<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private void OnPlay(object sender, RoutedEventArgs e) => Section?.TogglePlay();

    private void OnPlayPiece(object sender, RoutedEventArgs e) => Of<PieceViewModel>(sender)?.TogglePlay();

    private void OnClip(object sender, RoutedEventArgs e) => Of<ClipViewModel>(sender)?.Toggle();

    private async void OnRate(object sender, RoutedEventArgs e)
    {
        // The button's own context is its level; what is rated is that of the row it is in.
        if (sender is RateButton { Level: { } level } button
            && ItemsControl.ItemsControlFromItemContainer(System.Windows.Media.VisualTreeHelper.GetParent(button)) is { DataContext: RatedStretch rated })
        {
            await rated.RateAsync(level.Number);
        }
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (Of<RatedStretch>(sender) is { } rated)
        {
            await rated.UndoAsync();
        }
    }

    private async void OnUseAttempt(object sender, RoutedEventArgs e)
    {
        if (Of<AttemptChoice>(sender) is { } attempt)
        {
            await attempt.UseAsync();
        }
    }

    private async void OnGoBack(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.GoBackAsync();
        }
    }

    private async void OnUseGuess(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.UseGuessAsync();
        }
    }

    private async void OnUseAiGuess(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.UseAiGuessAsync();
        }
    }

    private async void OnStopLearning(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.StopLearningAsync();
        }
    }

    private async void OnUseAsRead(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.UseAsReadAsync();
        }
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.RemoveAsync();
        }
    }

    private void OnSplit(object sender, RoutedEventArgs e) => Section?.OpenSplit();

    private void OnDone(object sender, RoutedEventArgs e) => Section?.CloseSplit();

    private async void OnSplitHere(object sender, RoutedEventArgs e)
    {
        if (Section is { } section)
        {
            await section.SplitAtPlayheadAsync();
        }
    }

    private async void OnJoin(object sender, RoutedEventArgs e)
    {
        if (Of<PieceViewModel>(sender) is { } piece)
        {
            await piece.JoinWithNextAsync();
        }
    }
}
