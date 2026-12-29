using System.Collections.ObjectModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One song of the list being edited: its number and what the boxes hold.</summary>
public sealed class SongRow : ViewModelBase
{
    private string _title;
    private string _artist;
    private string _genre;

    internal SongRow(int number, string title, string artist, string genre)
    {
        Number = number;
        _title = title;
        _artist = artist;
        _genre = genre;
    }

    public int Number { get; }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value ?? "");
    }

    public string Artist
    {
        get => _artist;
        set => Set(ref _artist, value ?? "");
    }

    public string Genre
    {
        get => _genre;
        set => Set(ref _genre, value ?? "");
    }
}

/// <summary>The list `Edit songs` opens: every song of a disc, saved all at once.</summary>
// @spec UI-661, UI-662, UI-663
public sealed class EditSongsViewModel : ViewModelBase
{
    private readonly ISession _session;

    public EditSongsViewModel(ISession session, DiscIdentity disc, NamingResult result)
    {
        _session = session;
        Disc = disc;
        Heading = "Edit songs · " + result.AlbumTitle;
        // "Unknown Artist" names a typed album's folder only; no song carries it.
        var albumArtist = result is { Source: NamingSource.ByPerson, ReleaseId: null, AlbumArtist: "Unknown Artist" }
            ? ""
            : result.AlbumArtist;
        Songs = result.Tracks
            .OrderBy(t => t.Number)
            .Select(t => new SongRow(t.Number, t.Title, t.Artist ?? albumArtist, t.Genre ?? ""))
            .ToList();
        foreach (var song in Songs)
        {
            song.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SongRow.Genre))
                {
                    OfferGenres();
                }
            };
        }

        OfferGenres();
    }

    public DiscIdentity Disc { get; }
    public string Heading { get; }
    public IReadOnlyList<SongRow> Songs { get; }

    /// <summary>The genres in the boxes, for each box to offer.</summary>
    public ObservableCollection<string> Genres { get; } = new();

    public Task SaveAsync() => _session.EditSongsAsync(
        Disc,
        Songs.Select(s => new SongEdit(s.Number, s.Title, s.Artist, s.Genre)).ToList(),
        CancellationToken.None);

    // Added to and taken from one by one: clearing the list would empty the box being typed in.
    private void OfferGenres()
    {
        var used = Songs.Select(s => s.Genre.Trim()).Where(g => g.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        for (var i = Genres.Count - 1; i >= 0; i--)
        {
            if (!used.Contains(Genres[i]))
            {
                Genres.RemoveAt(i);
            }
        }

        for (var i = 0; i < used.Count; i++)
        {
            if (!Genres.Contains(used[i]))
            {
                Genres.Insert(Math.Min(i, Genres.Count), used[i]);
            }
        }
    }
}
