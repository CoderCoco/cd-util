using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What the Finished card's row of a track shows, folded and open.</summary>
// @spec UI-510, UI-511, UI-512, UI-633, UI-513, UI-514, UI-515
public sealed partial class FinishedTrackViewModel
{
    private const string PutBack = "Put the disc back in to read it again";

    private ClipPlayback? _playback;
    private DiscIdentity _disc;
    private ListenTrack? _block;
    private IReadOnlyList<SectionViewModel> _players = Array.Empty<SectionViewModel>();
    private IReadOnlyList<ClipViewModel> _otherClips = Array.Empty<ClipViewModel>();
    private CardTag? _status;
    private string? _readAgainHint = PutBack;
    private bool _open;
    private TrackFold? _fold;
    private string? _moreText;
    private bool _showsSpots;

    /// <summary>Whether the row opens: a data file has nothing under it.</summary>
    public bool CanOpen => _item is { Part: PartKind.AudioTracks, TrackNumber: not null };

    // @spec UI-510
    public bool IsOpen => _open;

    /// <summary>The row was pressed.</summary>
    // @spec UI-510
    public void ToggleOpen()
    {
        if (CanOpen)
        {
            Open(!_open);
        }
    }

    /// <summary>What the Problems list would show of the track: its title as marked, its summary, its damage note.</summary>
    // @spec UI-513
    public ListenTrack? Block => _block;

    /// <summary>Whether an open row says at its right what is to be heard, in place of its status.</summary>
    public bool ShowsSummary => _open && !_item.SoundsFine && _block is { RatedSections.Count: > 0 };

    /// <summary>How the track stands, in a word or two.</summary>
    // @spec UI-512
    public CardTag? Status => _status;

    /// <summary>The players under the row while it is open: of its sections, or of the whole track.</summary>
    // @spec UI-314, UI-513
    public IReadOnlyList<SectionViewModel> Players => _players;

    /// <summary>The words of the button that shows more of the track's sections; null where there is no more.</summary>
    // @spec UI-633
    public string? MoreText => _moreText;

    // @spec UI-633
    public void ShowMore()
    {
        _fold?.ShowMore();
        TakeRow();
    }

    /// <summary>How the track compares with other rips, where the summary does not say it; null while folded.</summary>
    // @spec UI-514
    public string? CompareText => ShowsDetails && !(ShowsSummary && _item.Rebuilt is not null) ? RipText : null;

    /// <summary>The note of the track's damage, under Details.</summary>
    // @spec UI-514, UI-545
    public string? DamageText => ShowsDetails ? _block?.DamageText : null;

    /// <summary>Whether an open row has its words, spots and reading again unfolded.</summary>
    // @spec UI-514, UI-515
    public bool ShowsDetails => _open && _showsSpots;

    // @spec UI-156, UI-514
    public string? OpenCountsText => ShowsDetails ? CountsText : null;

    // @spec UI-231, UI-514
    public string? OpenRebuiltText => ShowsDetails ? RipWords.RebuiltText(_item) : null;

    /// <summary>The link that unfolds an open row's details; null while the row is folded.</summary>
    // @spec UI-514
    public string? SpotsLinkText => !_open || !CanOpen ? null : _showsSpots ? "Hide details" : "Details";

    public void ToggleSpots()
    {
        _showsSpots = !_showsSpots;
        TakeRow();
    }

    /// <summary>The spots listed under an open row once asked for, those of one kind together.</summary>
    // @spec UI-157, UI-514
    public IReadOnlyList<SpotLine> SpotsListed => ShowsDetails ? Grouped(_item) : Array.Empty<SpotLine>();

    /// <summary>The play buttons over the spots listed, of those that no section of the row holds.</summary>
    // @spec UI-514
    public IReadOnlyList<ClipViewModel> OtherClips => _otherClips;

    // @spec UI-220
    public bool OffersSoundsFine => _open && CanSayFine;

    // @spec UI-275
    public bool OffersUndoSoundsFine => _open && CanUndoFine;

    /// <summary>Why the track cannot be read again now; null when it can.</summary>
    // @spec UI-515
    public string? ReadAgainHint => _readAgainHint;

    public bool CanReadAgain => _readAgainHint is null;

    /// <summary>A part of the track was given up after stalling the drive, and can be asked for.</summary>
    // @spec UI-596
    public bool OffersDeepRead => _open && TrackNumber is not null && _item.CanReadDeeply;

    internal bool CanSayFine => TrackNumber is not null && RipWords.OffersSoundsFine(_item)
        && !SectionBook.HasSomethingToRate(_item);

    internal bool CanUndoFine => TrackNumber is not null && _item.SoundsFine;

    /// <summary>Takes what Session offers for the disc in the drive.</summary>
    /// <param name="items">The items of this disc, where it is the one in the drive; otherwise null.</param>
    // @spec UI-515
    internal void TakeDrive(IReadOnlyList<ItemView>? items, string busy)
    {
        if (Set(
                ref _readAgainHint,
                items is null ? PutBack : items.Any(i => IsFor(i) && i.CanReadAgain) ? null : busy,
                nameof(ReadAgainHint)))
        {
            Raise(nameof(CanReadAgain));
        }
    }

    // @spec UI-511
    private void TakeBlock(FinishedEntry entry, ClipPlayback playback)
    {
        _playback = playback;
        _disc = entry.Disc;
        var block = new ListenTrack("", Array.Empty<ClipViewModel>(), entry.Disc, TrackNumber ?? 0).WithSections(entry, _item, playback);
        if (_block is null || !ListenWords.SameSections(_block, block))
        {
            _block = block;
            Raise(nameof(Block));
        }

        _fold = block.Fold;
        TakeRow();
    }

    private void Open(bool open)
    {
        Set(ref _open, open, nameof(IsOpen));
        TakeRow();
    }

    /// <summary>Works out what the row shows from its track and from whether it is open.</summary>
    private void TakeRow()
    {
        var sections = _block?.RatedSections ?? Array.Empty<SectionViewModel>();
        var players = !_open ? Array.Empty<SectionViewModel>()
            : sections.Count > 0 ? _fold?.First(sections) ?? sections
            : _playback?.Sections.PlayerFor(_disc, _item) is { } whole ? new[] { whole }
            : Array.Empty<SectionViewModel>();
        if (!_players.SequenceEqual(players))
        {
            _players = players;
            Raise(nameof(Players));
        }

        Set(ref _moreText, _open && sections.Count > 0 ? _fold?.MoreOf(sections) : null, nameof(MoreText));

        // A section already plays what lies inside it, so buttons are cut from the other spots alone.
        var others = ShowsDetails && _playback is { } playback
            ? playback.ClipsFor(_disc, _item, _item.Spots
                    .Where(spot => !sections.Any(s => s.Clip.Heard.StartSector <= spot.StartSector
                        && spot.StartSector + spot.LengthSectors <= s.Clip.Heard.StartSector + s.Clip.Heard.LengthSectors))
                    .Select(spot => new ClipSpot(spot.StartSector, spot.LengthSectors)))
                .Where(c => !sections.Any(s => s.Clip == c || s.AsRead == c))
                .ToArray()
            : Array.Empty<ClipViewModel>();
        if (!_otherClips.SequenceEqual(others))
        {
            _otherClips = others;
            Raise(nameof(OtherClips));
        }

        Set(ref _status, StatusOf(), nameof(Status));
        var row = (ShowsSummary, CompareText, OpenCountsText, OpenRebuiltText, SpotsLinkText, DamageText, Spots: _open && _showsSpots ? _spots : null, OffersSoundsFine, OffersUndoSoundsFine, OffersDeepRead);
        if (!row.Equals(_row))
        {
            _row = row;
            foreach (var name in RowNames)
            {
                Raise(name);
            }
        }
    }

    private (bool, string?, string?, string?, string?, string?, IReadOnlyList<SpotLine>?, bool, bool, bool) _row;

    private static readonly string[] RowNames =
    {
        nameof(ShowsSummary), nameof(CompareText), nameof(OpenCountsText), nameof(OpenRebuiltText),
        nameof(SpotsLinkText), nameof(DamageText), nameof(ShowsDetails), nameof(SpotsListed), nameof(OffersSoundsFine), nameof(OffersUndoSoundsFine), nameof(OffersDeepRead),
    };

    // @spec UI-512, UI-542
    private CardTag StatusOf()
    {
        if (_item.StillChecking)
        {
            return new CardTag("Still checking", CardTone.Plain);
        }

        var standing = Standings.Of(_item);
        if (standing is Standing.BarelyThere or Standing.Scratched or Standing.Flawed or Standing.Damaged or Standing.Ruined)
        {
            return Standings.Tag(standing)!;
        }

        // @spec UI-605
        if (_block?.RatedSections.Any(s => s.Kind == SectionKind.ToConfirm && s.Rating is null) == true)
        {
            return new CardTag("To confirm", CardTone.Attention);
        }

        // What the person checked by ear counts as much as a match with other rips.
        if (ShowsRepaired || State == ItemDisplayState.Repaired)
        {
            return new CardTag("Repaired", CardTone.Good);
        }

        if (standing == Standing.Verified)
        {
            return new CardTag("Verified", CardTone.Good);
        }

        return State switch
        {
            ItemDisplayState.PlacedChecked => new CardTag("Checked", CardTone.Good),
            ItemDisplayState.PlacedNotChecked => new CardTag("Not checked", CardTone.Plain),
            ItemDisplayState.Flagged => new CardTag("Flagged", CardTone.Attention),
            ItemDisplayState.Unreadable => new CardTag("Unreadable", CardTone.Problem),
            ItemDisplayState.Failed => new CardTag("Failed", CardTone.Problem),
            _ => new CardTag(char.ToUpperInvariant(StateText[0]) + StateText[1..], CardTone.Plain),
        };
    }
}

/// <summary>The Finished card's list of tracks and what is asked of the disc in the drive.</summary>
// @spec UI-516, UI-517
public sealed partial class FinishedDiscViewModel
{
    /// <summary>What a disc that is out of the drive says of ripping it again.</summary>
    // @spec UI-376, UI-516
    internal const string PutBack = "Put it back in to rip it again";

    private string? _ripAgainHint = PutBack;
    private bool _showsTracks = true;

    /// <summary>Whether Tracks and files is unfolded.</summary>
    // @spec UI-517
    public bool ShowsTracks
    {
        get => _showsTracks;
        set => Set(ref _showsTracks, value);
    }

    /// <summary>Why the disc cannot be ripped again now; null when it can.</summary>
    // @spec UI-516
    public string? RipAgainHint => _ripAgainHint;

    public bool CanRipAgain => _ripAgainHint is null;

    /// <summary>Takes what Session offers for the disc in the drive.</summary>
    // @spec UI-515, UI-516
    internal void TakeDrive(NowView? now, bool beingRead)
    {
        var here = now?.Disc == Disc ? now : null;
        var busy = beingRead || here?.Step is not null ? "Wait until the disc has been read" : "This cannot be done just now";
        if (Set(
                ref _ripAgainHint,
                here is null ? PutBack : here.Actions.Contains(DiscAction.RipAgain) ? null : busy,
                nameof(RipAgainHint)))
        {
            Raise(nameof(CanRipAgain));
        }

        foreach (var track in _tracks)
        {
            track.TakeDrive(here?.Items, busy);
        }
    }
}
