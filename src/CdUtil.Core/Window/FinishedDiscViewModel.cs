using System.Collections.ObjectModel;
using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One colour of a disc ring and what it stands for.</summary>
public sealed record LegendEntry(RingArcKind Kind, string Name);

/// <summary>One spot of a track as listed under its row: its colour, position and kind in words.</summary>
public sealed record SpotLine(RingArcKind Kind, string Text);

/// <summary>The words for the spots that needed extra checking.</summary>
internal static class SpotText
{
    /// <summary>How many of each kind, leaving out the kinds there are none of; null when there are none at all.</summary>
    public static string? Parts(SpotCounts counts)
    {
        var parts = new[]
            {
                (Count: counts.Matched, Name: "matched"),
                (Count: counts.ThreeReads, Name: "triple-matched"),
                (Count: counts.Voted, Name: "voted"),
                (Count: counts.NotChecked, Name: "not checked"),
                (Count: counts.Silence, Name: "silent"),
            }
            .Where(p => p.Count > 0)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Count} {p.Name}"))
            .ToArray();
        return parts.Length == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>The number that needed extra checking, then how many of each kind.</summary>
    // @spec UI-156, UI-158
    public static string? Line(SpotCounts counts) => Parts(counts) is { } parts
        ? string.Create(CultureInfo.InvariantCulture, $"{counts.Total} extra {(counts.Total == 1 ? "check" : "checks")} · {parts}")
        : null;
}

/// <summary>One track or file of a finished disc.</summary>
public sealed partial class FinishedTrackViewModel : ViewModelBase
{
    private ItemView _item;
    private IReadOnlyList<SpotLine> _spots;
    private bool _selected;
    private int _shownClips = ClipPage;
    private const int ClipPage = 20;
    private IReadOnlyList<ClipViewModel> _clips = Array.Empty<ClipViewModel>();
    private IReadOnlyList<ClipViewModel> _unsettled = Array.Empty<ClipViewModel>();

    public FinishedTrackViewModel(ItemView item)
    {
        _item = item;
        _spots = Lines(item);
    }

    public int? TrackNumber => _item.TrackNumber;
    public string Title => _item.Title;
    public ItemDisplayState State => new ItemViewModel(_item).State;
    public string Mark => ItemViewModel.MarkFor(State);
    public string StateText => new ItemViewModel(_item).StateText;

    public bool ShowsRepaired => new ItemViewModel(_item).ShowsRepaired;

    public RowTone Tone => new ItemViewModel(_item).Tone;

    // @spec UI-575
    public string? Hover => new ItemViewModel(_item).Hover;

    public string MarkHover => Hover ?? StateText;

    // @spec UI-220
    // @spec UI-537
    public bool ShowSoundsFine => _selected && CanSayFine;

    // @spec UI-275
    public bool ShowUndoSoundsFine => _selected && _item.SoundsFine;

    // @spec UI-185
    public string? RipText => _item.StillChecking ? null : RipWords.Row(_item);

    /// <summary>What repair changed, said while the row is selected; null otherwise.</summary>
    // @spec UI-231
    public string? RebuiltText => _selected ? RipWords.RebuiltText(_item) : null;
    // @spec UI-543
    public bool RipDiffers => RipWords.WarnsOfDifference(_item);

    // @spec UI-544
    public bool IsSlight => RipWords.IsSlight(_item);

    /// <summary>What the row says of the track's spots; null when it has none.</summary>
    // @spec UI-156
    // @spec UI-186
    public string? CountsText => !RipWords.IsVerified(_item) ? SpotText.Line(_item.Counts)
        : SpotText.Line(_item.Counts) is { } counts ? $"{RipWords.Verified} · {counts}" : RipWords.Verified;

    /// <summary>The spots listed under the row, while it is selected.</summary>
    // @spec UI-157
    public IReadOnlyList<SpotLine> SpotsUnder => _selected ? _spots : Array.Empty<SpotLine>();

    /// <summary>
    /// The play buttons under the row: of its unsettled and rebuilt spots, and of every spot while
    /// it is selected.
    /// </summary>
    // @spec UI-177, UI-178
    public IReadOnlyList<ClipViewModel> ClipsUnder =>
        AllClips.Count <= _shownClips ? AllClips : AllClips.Take(_shownClips).ToArray();

    private IReadOnlyList<ClipViewModel> AllClips => _selected ? _clips : _unsettled;

    /// <summary>The words of the button that shows more play buttons; null where there is no more.</summary>
    // @spec UI-635
    public string? MoreClipsText => _selected ? TrackFold.More(_clips.Count - _shownClips) : null;

    // @spec UI-635
    public void ShowMoreClips()
    {
        _shownClips += ClipPage;
        Raise(nameof(ClipsUnder));
        Raise(nameof(MoreClipsText));
    }

    internal void Hear(FinishedEntry entry, ClipPlayback playback)
    {
        var disc = entry.Disc;
        var clips = playback.ClipsFor(disc, _item, _item.Spots.Select(s => new ClipSpot(s.StartSector, s.LengthSectors)));
        var unsettled = playback.ClipsFor(disc, _item, (_item.SoundsFine ? Array.Empty<FlaggedRegion>() : _item.FlaggedRegions).Select(r => new ClipSpot(r.StartSector, r.LengthSectors)));
        if (!_clips.SequenceEqual(clips) || !_unsettled.SequenceEqual(unsettled))
        {
            _clips = clips;
            _unsettled = unsettled;
            Raise(nameof(ClipsUnder));
            Raise(nameof(MoreClipsText));
        }

        TakeBlock(entry, playback);
    }

    internal void Select(bool selected)
    {
        if (_selected != selected)
        {
            _selected = selected;
            Raise(nameof(SpotsUnder));
            Raise(nameof(RebuiltText));
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(ShowUndoSoundsFine));
            Raise(nameof(ClipsUnder));
            Raise(nameof(MoreClipsText));
        }
    }

    internal bool IsFor(ItemView item) => _item.Part == item.Part && _item.TrackNumber == item.TrackNumber
        && (item.TrackNumber is not null || _item.Title == item.Title);

    internal void Update(ItemView item)
    {
        var old = _item;
        _item = item;
        if (old.Title != item.Title)
        {
            Raise(nameof(Title));
        }

        if (old.State != item.State || old.Verdict != item.Verdict || old.SoundsFine != item.SoundsFine)
        {
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(ShowUndoSoundsFine));
            Raise(nameof(State));
            Raise(nameof(Mark));
            Raise(nameof(StateText));
            Raise(nameof(ShowsRepaired));
            Raise(nameof(RipText));
            Raise(nameof(RipDiffers));
            Raise(nameof(CountsText));
        }

        if (old != item)
        {
            Raise(nameof(Tone));
            Raise(nameof(Hover));
            Raise(nameof(MarkHover));
        }

        // @spec UI-544
        if (RipWords.IsSlight(old) != RipWords.IsSlight(item))
        {
            Raise(nameof(IsSlight));
            Raise(nameof(StateText));
            Raise(nameof(RipText));
            Raise(nameof(RipDiffers));
        }

        if (old.Rebuilt != item.Rebuilt || old.StillChecking != item.StillChecking || old.Audio != item.Audio)
        {
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(StateText));
            Raise(nameof(ShowsRepaired));
            Raise(nameof(RipText));
            Raise(nameof(RebuiltText));
        }

        if (!old.Spots.SequenceEqual(item.Spots))
        {
            _spots = Lines(item);
            Raise(nameof(CountsText));
            Raise(nameof(SpotsUnder));
        }
    }

    // @spec UI-157, UI-534
    private static IReadOnlyList<SpotLine> Lines(ItemView item) => item.Spots
        .Select(Words)
        .Select(s => new SpotLine(s.Kind, $"{s.Position} · {s.Words}"))
        .ToArray();

    /// <summary>One line to a kind, in the order the kinds first appear: how many, then where.</summary>
    // @spec UI-157
    private static IReadOnlyList<SpotLine> Grouped(ItemView item) => item.Spots
        .Select(Words)
        .GroupBy(s => (s.Kind, s.Words))
        .Select(g => new SpotLine(
            g.Key.Kind,
            string.Create(CultureInfo.InvariantCulture, $"{g.Count()} {g.Key.Words} · {string.Join(", ", g.Select(s => s.Position))}")))
        .ToArray();

    private static (RingArcKind Kind, string Words, string Position) Words(TrackSpot spot)
    {
        var kind = spot.Rating switch
        {
            null => RingGeometry.ArcKind(spot.Kind),
            1 => RingArcKind.Fill,
            var rating => RingArcKind.Rated2 + (rating.Value - 2),
        };
        return (kind, spot.Rating == 1 ? "sounds fine to you" : RingGeometry.Name(kind), TimeText.Position(spot.StartSector));
    }
}

/// <summary>A finished disc as the finished list shows it: its summary and its tracks.</summary>
// @spec UI-153, UI-154, UI-155, UI-158
public sealed partial class FinishedDiscViewModel : ViewModelBase
{
    private const string NotRecorded = "not recorded";

    private readonly ObservableCollection<FinishedTrackViewModel> _tracks = new();
    private readonly ClipPlayback _playback;
    private FinishedEntry _entry;
    private IReadOnlyList<RingArc> _ringArcs = Array.Empty<RingArc>();
    private IReadOnlyList<LegendEntry> _legend = Array.Empty<LegendEntry>();
    private IReadOnlyList<DashboardTile> _facts = Array.Empty<DashboardTile>();
    private string? _totalsText;
    private string? _ripLine;
    private FinishedTrackViewModel? _selectedTrack;
    private readonly Dictionary<DiscIdentity, bool> _open;
    private string? _artFile;
    private CardTag? _tag;

    /// <param name="open">Which cards are open, kept by the list so a card stays as it was left.</param>
    internal FinishedDiscViewModel(FinishedEntry entry, ClipPlayback playback, Dictionary<DiscIdentity, bool> open)
    {
        _open = open;
        _playback = playback;
        _entry = entry;
        Update(entry);
    }

    public FinishedEntry Entry => _entry;
    public DiscIdentity Disc => _entry.Disc;
    public string Name => _entry.Name;
    public DateTimeOffset Inserted => _entry.Inserted;

    // @spec UI-281
    public string Title => CardName.Of(Name).Title;
    public string? Artist => CardName.Of(Name).Artist;

    /// <summary>The saved file the card's cover is taken from; null where there is none to read.</summary>
    // @spec UI-289
    public string? ArtFile => _artFile;

    // @spec UI-284
    public CardTag? Tag => _tag;

    /// <summary>Whether the card shows more than its head.</summary>
    // @spec UI-285, UI-286
    public bool IsOpen => _open.GetValueOrDefault(Disc);

    public void ToggleOpen()
    {
        _open[Disc] = !IsOpen;
        Raise(nameof(IsOpen));
    }
    private bool _showsRipDetails;

    /// <summary>Whether the rip's counts, figures and colour key are unfolded.</summary>
    // @spec UI-620
    public bool ShowsRipDetails
    {
        get => _showsRipDetails;
        set => Set(ref _showsRipDetails, value);
    }

    public IReadOnlyList<RingArc> RingArcs => _ringArcs;
    public IReadOnlyList<LegendEntry> Legend => _legend;

    /// <summary>Whether clicking the ring opens a map of the disc.</summary>
    // @spec UI-165
    public bool HasDiscMap => _entry.Map is not null;

    // @spec UI-660
    public bool CanEditSongs => _entry.CanEditSongs;

    /// <summary>The figures of the summary, each labelled.</summary>
    public IReadOnlyList<DashboardTile> Facts => _facts;

    /// <summary>The spots of all tracks together; null when there are none.</summary>
    // @spec UI-158
    public string? TotalsText => _totalsText;

    // @spec UI-187
    public string? RipLine => _ripLine;

    /// <summary>Whether the card shows the `Try repair again` button.</summary>
    // @spec UI-592
    public bool ShowsRepairAgain => _entry.RepairAgain is { Offered: true };

    public bool CanRepairAgain => _entry.RepairAgain is { CanStart: true };

    /// <summary>How far a try has got, or what the last one came to; null when there is neither.</summary>
    // @spec UI-593, UI-594
    public string? RepairAgainText => RepairAgainWords.Of(_entry.RepairAgain);

    public string? RepairAgainDetail => RepairAgainWords.Detail(_entry.RepairAgain);

    public IReadOnlyList<FinishedTrackViewModel> Tracks => _tracks;

    public FinishedTrackViewModel? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            var old = _selectedTrack;
            if (Set(ref _selectedTrack, value))
            {
                old?.Select(false);
                value?.Select(true);
            }
        }
    }

    /// <summary>Takes what Session now gives of this disc, keeping the rows and the selection.</summary>
    internal void Update(FinishedEntry entry)
    {
        var old = _entry;
        _entry = entry;
        if (old.Name != entry.Name)
        {
            Raise(nameof(Name));
            Raise(nameof(Title));
            Raise(nameof(Artist));
        }

        if (old.CanEditSongs != entry.CanEditSongs)
        {
            Raise(nameof(CanEditSongs));
        }

        Set(ref _artFile, CoverStore.FileOf(entry.Items), nameof(ArtFile));
        Set(ref _tag, CardTag.Finished(entry.Items), nameof(Tag));

        if (old.Map is null != entry.Map is null)
        {
            Raise(nameof(HasDiscMap));
        }

        for (var i = 0; i < entry.Items.Count; i++)
        {
            if (i >= _tracks.Count)
            {
                _tracks.Add(new FinishedTrackViewModel(entry.Items[i]));
            }
            else if (_tracks[i].IsFor(entry.Items[i]))
            {
                _tracks[i].Update(entry.Items[i]);
            }
            else
            {
                _tracks[i] = new FinishedTrackViewModel(entry.Items[i]);
            }
        }

        while (_tracks.Count > entry.Items.Count)
        {
            _tracks.RemoveAt(_tracks.Count - 1);
        }

        foreach (var track in _tracks)
        {
            track.Hear(entry, _playback);
        }

        if (_selectedTrack is not null && !_tracks.Contains(_selectedTrack))
        {
            SelectedTrack = null;
        }

        var arcs = RingGeometry.Arcs(entry.Ring);
        if (!_ringArcs.SequenceEqual(arcs))
        {
            _ringArcs = arcs;
            Raise(nameof(RingArcs));
        }

        var legend = RingGeometry.Legend(_ringArcs, RingGeometry.Unverified(entry.Map));
        if (!_legend.SequenceEqual(legend))
        {
            _legend = legend;
            Raise(nameof(Legend));
        }

        var facts = FactsOf(entry);
        if (!_facts.SequenceEqual(facts))
        {
            _facts = facts;
            Raise(nameof(Facts));
        }

        var totals = SpotText.Line(SpotCounts.Of(entry.Items.SelectMany(i => i.Spots)));
        Set(ref _totalsText, totals, nameof(TotalsText));
        Set(ref _ripLine, RipWords.Disc(entry.RipLookup, entry.Items), nameof(RipLine));
        if (old.RepairAgain != entry.RepairAgain)
        {
            Raise(nameof(ShowsRepairAgain));
            Raise(nameof(CanRepairAgain));
            Raise(nameof(RepairAgainText));
            Raise(nameof(RepairAgainDetail));
        }
    }

    // @spec UI-154, UI-155
    private static IReadOnlyList<DashboardTile> FactsOf(FinishedEntry entry)
    {
        var figures = entry.Figures;
        var facts = new List<DashboardTile>
        {
            figures is null
                ? new DashboardTile("Time on disc", NotRecorded, null)
                : new DashboardTile(
                    "Time on disc",
                    DashboardViewModel.Clock(figures.TimeSpent),
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Math.Round(figures.ReReading.TotalMinutes, MidpointRounding.AwayFromZero):0} min re-reading")),
            new(
                "Average read speed",
                figures?.AverageSpeed is { } speed ? string.Create(CultureInfo.InvariantCulture, $"{speed:0.0}x") : NotRecorded,
                null),
            new("Extra reads", figures?.ExtraReads.ToString(CultureInfo.InvariantCulture) ?? NotRecorded, null),
        };

        if (figures is { DropOuts: > 0 })
        {
            facts.Add(new DashboardTile("Drive drop-outs", figures.DropOuts.ToString(CultureInfo.InvariantCulture), null));
        }

        var saved = new[]
            {
                (Format: AudioFormat.Mp3, Name: "MP3", Bytes: entry.Mp3Bytes),
                (Format: AudioFormat.Flac, Name: "FLAC", Bytes: entry.FlacBytes),
            }
            // Nothing is said of sizes that cannot be asked for, the save drive being away.
            .Where(f => entry.Formats.Includes(f.Format) && f.Bytes > 0)
            .Select(f => $"{f.Name} {DashboardViewModel.Size(f.Bytes)}")
            .ToArray();
        if (saved.Length > 0)
        {
            facts.Add(new DashboardTile("Saved", string.Join(" · ", saved), null));
        }

        return facts;
    }
}
