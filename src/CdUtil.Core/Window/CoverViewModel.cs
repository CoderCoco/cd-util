using System.Collections.ObjectModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One picture offered for the cover.</summary>
public sealed class CoverChoiceViewModel : ViewModelBase
{
    private bool _selected;

    internal CoverChoiceViewModel(byte[] image, int number)
    {
        Image = image;
        Label = $"Cover choice {number}";
    }

    public byte[] Image { get; }

    public string Label { get; }

    public bool IsSelected => _selected;

    internal void Select(bool selected) => Set(ref _selected, selected, nameof(IsSelected));
}

/// <summary>
/// A disc's cover and the search for one where none was found: of the disc in the drive, in its
/// header, or of a disc on a list card.
/// </summary>
public sealed class CoverViewModel : ViewModelBase
{
    private readonly ICoverRequests? _requests;
    private readonly IPictureChooser? _pictures;
    private readonly Action<DiscIdentity> _used;
    private readonly bool _ofAlbum;
    private bool _filesAway;
    private readonly ObservableCollection<CoverChoiceViewModel> _choices = new();

    private DiscIdentity? _disc;
    private DiscCover? _cover;
    private CoverChoiceViewModel? _selected;
    private CancellationTokenSource? _search;
    private bool _open;
    private bool _searched;
    private bool _picked;
    private bool _using;
    private string _text = "";
    private string? _searchStatus;
    private string? _problem;

    internal CoverViewModel(ICoverRequests? requests, IPictureChooser? pictures, Action<DiscIdentity> used, bool ofAlbum = false)
    {
        _ofAlbum = ofAlbum;
        _requests = requests;
        _pictures = pictures;
        _used = used;
    }

    /// <summary>Null where the header shows no cover at all.</summary>
    public CoverState? State => _cover?.State;

    public bool IsShown => _cover is not null;
    public bool IsLooking => State == CoverState.Looking;
    public bool IsDownloading => State == CoverState.Downloading;
    public bool IsFound => State == CoverState.Found;

    // @spec UI-352
    public bool IsNotFound => State == CoverState.NotFound;

    /// <summary>The picture, as its file's bytes; null until found.</summary>
    // @spec UI-351
    public byte[]? Image => _cover?.Image;

    /// <summary>How much has arrived, 0 to 100; null where not known.</summary>
    public int? Percent => IsDownloading ? _cover!.Percent : null;

    /// <summary>"60%" in the cover's place; null where not known.</summary>
    // @spec UI-350
    public string? PercentText => Percent is { } percent ? $"{percent}%" : null;

    // @spec UI-350
    public string? DownloadLine => !IsDownloading ? null
        : "Cover: downloading from MusicBrainz" + (PercentText is { } percent ? $" · {percent}" : "");

    // @spec UI-352
    public string? NotFoundLine => IsNotFound ? "No cover found online" : null;

    /// <summary>What the cover's place says to a screen reader.</summary>
    public string Description => State switch
    {
        CoverState.Downloading => Percent is { } percent ? $"Cover loading, {percent} percent" : "Cover loading",
        CoverState.Found => string.IsNullOrEmpty(_cover!.Album) ? "Cover" : $"Cover of {_cover.Album}",
        CoverState.NotFound => "No cover found",
        _ => "Looking for a cover",
    };

    // @spec UI-352
    public bool CanOfferSearch => IsNotFound && _requests is not null && !_open;

    public bool IsSearchOpen => _open;

    /// <summary>What the search says of where the chosen cover goes.</summary>
    // @spec UI-552
    public string Note => !_ofAlbum ? "Reading carries on while you look. The cover is added to the files when they are saved."
        : _filesAway ? "The album's files can't be reached just now. The cover you choose is kept and added to them when the save drive is back."
        : "The cover is added to the album's saved files.";

    public string SearchText
    {
        get => _text;
        set => Set(ref _text, value ?? "");
    }

    public bool IsSearching => _search is not null;

    public IReadOnlyList<CoverChoiceViewModel> Choices => _choices;

    /// <summary>How the search stands; null before one.</summary>
    // @spec UI-354
    public string? SearchStatus => _searchStatus;

    /// <summary>Why a picture was not taken; null where nothing went wrong.</summary>
    // @spec UI-355, UI-356
    public string? Problem => _problem;

    public bool CanChooseFile => _pictures is not null;

    public bool CanUse => _selected is not null && !_using;

    /// <summary>"Search for a cover…" was pressed.</summary>
    // @spec UI-353
    public Task OpenSearchAsync()
    {
        if (!CanOfferSearch)
        {
            return Task.CompletedTask;
        }

        _open = true;
        Raise(nameof(IsSearchOpen));
        Raise(nameof(CanOfferSearch));
        return _searched ? Task.CompletedTask : SearchAsync();
    }

    // @spec UI-354
    public async Task SearchAsync()
    {
        if (!_open || _requests is null || _disc is not { } disc || string.IsNullOrWhiteSpace(_text))
        {
            return;
        }

        StopSearch();
        var search = _search = new CancellationTokenSource();
        _searched = true;
        _picked = false;
        _choices.Clear();
        Select(null);
        SetProblem(null);
        SetSearchStatus("Searching…");
        Raise(nameof(IsSearching));

        string? outcome;
        try
        {
            var result = await _requests.SearchCoversAsync(disc, _text, new Found(this, search), search.Token);
            outcome = !result.Answered ? "The search got no answer"
                : _choices.Count == 0 ? "No pictures of 600 × 600 or larger found"
                : CountText();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            outcome = "The search got no answer";
        }

        if (_search != search)
        {
            return;
        }

        _search = null;
        SetSearchStatus(outcome);
        Raise(nameof(IsSearching));
    }

    /// <summary>A picture was pressed.</summary>
    public void Choose(CoverChoiceViewModel choice)
    {
        _picked = true;
        Select(choice);
    }

    // @spec UI-355
    public async Task ChooseFileAsync()
    {
        if (_pictures is null || _disc is not { } disc)
        {
            return;
        }

        SetProblem(null);
        byte[]? picture;
        try
        {
            picture = await _pictures.ChooseAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            SetProblem("That picture could not be read");
            return;
        }

        if (picture is not null && _disc == disc)
        {
            var choice = new CoverChoiceViewModel(picture, _choices.Count + 1);
            _choices.Add(choice);
            Choose(choice);
        }
    }

    // @spec UI-356
    public async Task UseAsync()
    {
        if (!CanUse || _requests is null || _disc is not { } disc)
        {
            return;
        }

        SetProblem(null);
        SetUsing(true);
        var used = false;
        try
        {
            used = await _requests.UseCoverAsync(disc, _selected!.Image, CancellationToken.None);
        }
        catch (Exception)
        {
        }

        SetUsing(false);
        if (used)
        {
            _used(disc);
        }
        else if (_disc == disc)
        {
            SetProblem("That picture could not be used");
        }
    }

    // @spec UI-357
    public void Later()
    {
        if (IsSearching)
        {
            StopSearch();
            // Cut short, so it is made again when the panel is next opened.
            _searched = false;
            SetSearchStatus(null);
            Raise(nameof(IsSearching));
        }

        Close();
    }

    // @spec UI-358
    internal void Update(NowView? now) => Update(now?.Disc, now?.Cover);

    internal void Update(DiscIdentity? disc, DiscCover? cover, bool filesAway = false)
    {
        Set(ref _filesAway, filesAway, nameof(Note));
        var changedDisc = disc != _disc;
        var old = _cover;
        if (changedDisc)
        {
            _disc = disc;
            Forget();
        }

        _cover = cover;
        if (changedDisc || old?.Album != cover?.Album || old?.Artist != cover?.Artist)
        {
            if (!_open && cover is not null)
            {
                SearchText = $"{cover.Album} {cover.Artist}".Trim();
            }
        }

        if (cover?.State == CoverState.Found)
        {
            Later();
        }

        if (changedDisc || old?.State != cover?.State || old?.Percent != cover?.Percent || !ReferenceEquals(old?.Image, cover?.Image))
        {
            Raise(nameof(State));
            Raise(nameof(IsShown));
            Raise(nameof(IsLooking));
            Raise(nameof(IsDownloading));
            Raise(nameof(IsFound));
            Raise(nameof(IsNotFound));
            Raise(nameof(Image));
            Raise(nameof(Percent));
            Raise(nameof(PercentText));
            Raise(nameof(DownloadLine));
            Raise(nameof(NotFoundLine));
            Raise(nameof(Description));
            Raise(nameof(CanOfferSearch));
        }
    }

    private void Forget()
    {
        StopSearch();
        _searched = false;
        _picked = false;
        _choices.Clear();
        Select(null);
        SetSearchStatus(null);
        SetProblem(null);
        SearchText = "";
        Raise(nameof(IsSearching));
        Close();
    }

    private void Close()
    {
        if (Set(ref _open, false, nameof(IsSearchOpen)))
        {
            Raise(nameof(CanOfferSearch));
        }
    }

    private void StopSearch()
    {
        var search = _search;
        _search = null;
        search?.Cancel();
    }

    private string CountText() =>
        $"{_choices.Count} {(_choices.Count == 1 ? "picture" : "pictures")} found · 600 × 600 or larger";

    private void Select(CoverChoiceViewModel? choice)
    {
        _selected?.Select(false);
        _selected = choice;
        choice?.Select(true);
        Raise(nameof(CanUse));
    }

    private void SetUsing(bool value)
    {
        _using = value;
        Raise(nameof(CanUse));
    }

    private void SetSearchStatus(string? status) => Set(ref _searchStatus, status, nameof(SearchStatus));

    private void SetProblem(string? problem) => Set(ref _problem, problem, nameof(Problem));

    // Told on the window's thread. A picture of a search since replaced is dropped.
    private sealed class Found(CoverViewModel model, CancellationTokenSource search) : IProgress<CoverChoice>
    {
        public void Report(CoverChoice value)
        {
            if (model._search != search)
            {
                return;
            }

            var choice = new CoverChoiceViewModel(value.Image, model._choices.Count + 1);
            model._choices.Add(choice);
            if (!model._picked && model._selected is null)
            {
                model.Select(choice);
            }
        }
    }
}
