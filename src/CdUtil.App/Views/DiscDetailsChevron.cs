using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// Opens and closes the disc details of a Needs a name card. Shown only on a card of audio tracks;
/// its data context is the card's entry.
/// </summary>
// @spec UI-500
public sealed class DiscDetailsChevron : Button
{
    /// <summary>The view model whose disc details the card opens.</summary>
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(MainViewModel), typeof(DiscDetailsChevron),
        new PropertyMetadata(null, (d, e) => ((DiscDetailsChevron)d).Watch(e.OldValue as MainViewModel, e.NewValue as MainViewModel)));

    public DiscDetailsChevron()
    {
        SetResourceReference(StyleProperty, "QuietButton");
        SetResourceReference(FontFamilyProperty, "IconFont");
        FontSize = 11;
        VerticalAlignment = VerticalAlignment.Top;
        DataContextChanged += (_, _) => Show();
        Click += async (_, _) =>
        {
            if (Model is { } model && DataContext is NeedsNameEntry entry)
            {
                await model.ToggleDiscDetailsAsync(entry);
            }
        };
    }

    public MainViewModel? Model
    {
        get => (MainViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    private void Watch(MainViewModel? old, MainViewModel? model)
    {
        if (old is not null)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnModelChanged, nameof(MainViewModel.DiscDetails));
        }

        if (model is not null)
        {
            PropertyChangedEventManager.AddHandler(model, OnModelChanged, nameof(MainViewModel.DiscDetails));
        }

        Show();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        var entry = DataContext as NeedsNameEntry;
        Visibility = entry?.Part == PartKind.AudioTracks ? Visibility.Visible : Visibility.Collapsed;
        var open = entry is not null && Model?.DiscDetails?.Disc == entry.Disc;
        Content = open ? "\uE70D" : "\uE76C";
        AutomationProperties.SetName(this, open ? "Hide disc details" : "Show disc details");
    }
}
