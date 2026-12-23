using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The cover of a disc on its list cards and as the last disc: the search for one where none was
/// found, and a picture to show ahead of the one in the disc's files. Cards of one disc share it.
/// </summary>
// @spec UI-550, UI-551
public sealed class AlbumCoverViewModel : ViewModelBase
{
    private const string NotInFiles = "The cover is not in the files yet.";

    private ListCover? _cover;
    private bool _chosen;

    internal AlbumCoverViewModel(CoverViewModel search) => Search = search;

    public CoverViewModel Search { get; }

    /// <summary>The cover as the disc record has it; null where the card's file is to be shown.</summary>
    // @spec UI-553, UI-554
    public byte[]? Picture => _chosen || _cover?.Waiting == true ? _cover?.Cover.Image : null;

    /// <summary>Said while a cover is still to be written into the files; null otherwise.</summary>
    // @spec UI-553
    public string? Line => _cover switch
    {
        { Waiting: true, FilesAway: true } => NotInFiles + " It will be added when the save drive is connected again.",
        { Waiting: true } => NotInFiles,
        _ => null,
    };

    internal void Update(DiscIdentity disc, ListCover? cover)
    {
        var picture = Picture;
        var line = Line;
        _cover = cover;
        Search.Update(disc, cover?.Cover, cover?.FilesAway == true);
        if (cover is null)
        {
            Search.Later();
        }

        if (!ReferenceEquals(picture, Picture))
        {
            Raise(nameof(Picture));
        }

        if (line != Line)
        {
            Raise(nameof(Line));
        }
    }

    /// <summary>The person's picture was used for the disc.</summary>
    internal void Chosen()
    {
        _chosen = true;
        Raise(nameof(Picture));
    }
}

public sealed partial class MainViewModel
{
    private readonly Dictionary<DiscIdentity, AlbumCoverViewModel> _albumCovers = new();

    public AlbumCoverViewModel AlbumCoverOf(DiscIdentity disc)
    {
        if (!_albumCovers.TryGetValue(disc, out var album))
        {
            var search = new CoverViewModel(_session as ICoverRequests, _pictures, CoverUsed, ofAlbum: true);
            _albumCovers[disc] = album = new AlbumCoverViewModel(search);
        }

        return album;
    }

    private void CoverUsed(DiscIdentity disc)
    {
        Covers.ForgetMissing();
        AlbumCoverOf(disc).Chosen();
    }

    private void UpdateAlbumCovers(SessionView view)
    {
        var covers = new Dictionary<DiscIdentity, ListCover?>();
        foreach (var entry in view.Finished)
        {
            covers[entry.Disc] = entry.Cover;
        }

        foreach (var problem in view.Problems)
        {
            if (problem.Disc is { } disc)
            {
                covers[disc] = problem.Cover;
            }
        }

        if (view.LastDisc?.Entry is { } last)
        {
            covers[last.Disc] = last.Cover;
        }

        foreach (var disc in _albumCovers.Keys.Except(covers.Keys).ToList())
        {
            covers[disc] = null;
        }

        foreach (var (disc, cover) in covers)
        {
            AlbumCoverOf(disc).Update(disc, cover);
        }
    }
}
