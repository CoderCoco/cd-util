using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>Looking for a cover by words, or taking one from a file. Its view model is the disc's cover.</summary>
// @spec UI-410
public partial class CoverSearchCard : UserControl
{
    public CoverSearchCard()
    {
        InitializeComponent();
    }

    private CoverViewModel? Model => DataContext as CoverViewModel;

    private async void OnSearch(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.SearchAsync();
        }
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Model is { } model)
        {
            e.Handled = true;
            await model.SearchAsync();
        }
    }

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CoverChoiceViewModel choice })
        {
            Model?.Choose(choice);
        }
    }

    private async void OnChooseFile(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.ChooseFileAsync();
        }
    }

    private async void OnUse(object sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            await model.UseAsync();
        }
    }

    private void OnLater(object sender, RoutedEventArgs e) => Model?.Later();
}
