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

/// <summary>A song typed over and not saved: what its boxes held when the list opened, and then.</summary>
internal sealed record SongDraft(SongEdit Opened, SongEdit Typed);

/// <summary>The list `Edit songs` opens: every song of a disc, saved all at once.</summary>
// @spec UI-661, UI-662, UI-663, UI-681, UI-682
public sealed class EditSongsViewModel : ViewModelBase
{
    private readonly ISession _session;
    private readonly IDictionary<DiscIdentity, IReadOnlyList<SongDraft>> _drafts;
    private readonly IReadOnlyList<SongEdit> _opened;
    private bool _discarded;

    public EditSongsViewModel(ISession session, DiscIdentity disc, NamingResult result)
        : this(session, disc, result, new Dictionary<DiscIdentity, IReadOnlyList<SongDraft>>())
    {
    }

    internal EditSongsViewModel(
        ISession session, DiscIdentity disc, NamingResult result, IDictionary<DiscIdentity, IReadOnlyList<SongDraft>> drafts)
    {
        _session = session;
        _drafts = drafts;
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

        _opened = Now();
        PutBack();
        OfferGenres();
    }

    public DiscIdentity Disc { get; }
    public string Heading { get; }
    public IReadOnlyList<SongRow> Songs { get; }

    /// <summary>The genres in the boxes, for each box to offer.</summary>
    public ObservableCollection<string> Genres { get; } = new();

    /// <summary>Whether boxes hold what was typed before the list was last closed.</summary>
    public bool Restored { get; private set; }

    public async Task SaveAsync()
    {
        await _session.EditSongsAsync(Disc, Now(), CancellationToken.None);
        _drafts.Remove(Disc);
    }

    /// <summary>The list is closing: what was typed is held for when it opens again.</summary>
    public void Keep()
    {
        if (_discarded)
        {
            return;
        }

        var typed = Now().Zip(_opened)
            .Where(p => p.First != p.Second)
            .Select(p => new SongDraft(p.Second, p.First))
            .ToList();
        if (typed.Count > 0)
        {
            _drafts[Disc] = typed;
        }
        else
        {
            _drafts.Remove(Disc);
        }
    }

    /// <summary>Cancel: what was typed is not wanted.</summary>
    public void Discard()
    {
        _discarded = true;
        _drafts.Remove(Disc);
    }

    private List<SongEdit> Now() => Songs.Select(s => new SongEdit(s.Number, s.Title, s.Artist, s.Genre)).ToList();

    // A box whose song has changed some other way since keeps the new value.
    private void PutBack()
    {
        if (!_drafts.TryGetValue(Disc, out var drafts))
        {
            return;
        }

        foreach (var (opened, typed) in drafts)
        {
            if (Songs.FirstOrDefault(s => s.Number == typed.Number) is not { } song)
            {
                continue;
            }

            if (typed.Title != opened.Title && song.Title == opened.Title)
            {
                song.Title = typed.Title;
                Restored = true;
            }

            if (typed.Artist != opened.Artist && song.Artist == opened.Artist)
            {
                song.Artist = typed.Artist ?? "";
                Restored = true;
            }

            if (typed.Genre != opened.Genre && song.Genre == opened.Genre)
            {
                song.Genre = typed.Genre ?? "";
                Restored = true;
            }
        }
    }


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
