using System.Windows;
using System.Windows.Controls;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// What a disc's card says and offers about a cover it lacks. Given the disc and the main view;
/// <see cref="Album"/> is then there for the card's cover to take its picture from.
/// </summary>
// @spec UI-550, UI-551, UI-553
public partial class CoverOffer : UserControl
{
    public static readonly DependencyProperty DiscProperty = DependencyProperty.Register(
        nameof(Disc), typeof(object), typeof(CoverOffer), new PropertyMetadata(null, (d, _) => ((CoverOffer)d).Find()));

    public static readonly DependencyProperty MainProperty = DependencyProperty.Register(
        nameof(Main), typeof(object), typeof(CoverOffer), new PropertyMetadata(null, (d, _) => ((CoverOffer)d).Find()));

    public static readonly DependencyProperty AlbumProperty = DependencyProperty.Register(
        nameof(Album), typeof(AlbumCoverViewModel), typeof(CoverOffer));

    public CoverOffer()
    {
        InitializeComponent();
        Body.DataContext = null;
    }

    public object? Disc
    {
        get => GetValue(DiscProperty);
        set => SetValue(DiscProperty, value);
    }

    public object? Main
    {
        get => GetValue(MainProperty);
        set => SetValue(MainProperty, value);
    }

    public AlbumCoverViewModel? Album => (AlbumCoverViewModel?)GetValue(AlbumProperty);

    // A recycled card is given another disc, so this is asked at every change.
    private void Find()
    {
        var album = Main is MainViewModel main && Disc is DiscIdentity disc ? main.AlbumCoverOf(disc) : null;
        SetValue(AlbumProperty, album);
        Body.DataContext = album;
    }

    private async void OnSearch(object sender, RoutedEventArgs e)
    {
        if (Album is { } album)
        {
            await album.Search.OpenSearchAsync();
        }
    }
}
