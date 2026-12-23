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
public sealed class FinishedTrackViewModel : ViewModelBase
{
    private ItemView _item;
    private IReadOnlyList<SpotLine> _spots;
    private bool _selected;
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

    // @spec UI-220
    public bool ShowSoundsFine => _selected && RipWords.OffersSoundsFine(_item);

    // @spec UI-275
    public bool ShowUndoSoundsFine => _selected && _item.SoundsFine;

    // @spec UI-185
    public string? RipText => RipWords.Row(_item);

    /// <summary>What repair changed, said while the row is selected; null otherwise.</summary>
    // @spec UI-231
    public string? RebuiltText => _selected ? RipWords.RebuiltText(_item) : null;
    public bool RipDiffers => _item.Verdict is { Kind: TrackVerdictKind.Differs };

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
    // @spec UI-177, UI-178, UI-267
    public IReadOnlyList<ClipViewModel> ClipsUnder => _selected ? _clips : _unsettled;

    private IReadOnlyList<SectionViewModel> _sections = Array.Empty<SectionViewModel>();

    /// <summary>
    /// The sections to hear and rate under the row: of its unsettled and rebuilt spots, and every
    /// section while it is selected.
    /// </summary>
    // @spec UI-314
    public IReadOnlyList<SectionViewModel> SectionsUnder =>
        _selected || _item.Rebuilt is not null || _item is { SoundsFine: false, FlaggedRegions.Count: > 0 }
            ? _sections
            : Array.Empty<SectionViewModel>();

    /// <summary>That the track's files carry a damage mark; null where they carry none.</summary>
    // @spec UI-331
    public string? DamageText => ListenWords.DamageNote(_item.Mark);

    internal void Hear(DiscIdentity disc, string name, ClipPlayback playback)
    {
        var sections = playback.Sections.SectionsFor(disc, name, _item);
        if (!_sections.SequenceEqual(sections))
        {
            _sections = sections;
            Raise(nameof(SectionsUnder));
        }

        var clips = playback.ClipsFor(disc, _item, _item.Spots.Select(s => new ClipSpot(s.StartSector, s.LengthSectors)));
        var unsettled = playback.ClipsFor(disc, _item, (_item.SoundsFine ? Array.Empty<FlaggedRegion>() : _item.FlaggedRegions).Select(r => new ClipSpot(r.StartSector, r.LengthSectors)));
        if (!_clips.SequenceEqual(clips) || !_unsettled.SequenceEqual(unsettled))
        {
            _clips = clips;
            _unsettled = unsettled;
            Raise(nameof(ClipsUnder));
        }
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
            Raise(nameof(SectionsUnder));
        }
    }

    internal bool IsFor(ItemView item) => _item.Part == item.Part && _item.TrackNumber == item.TrackNumber && _item.Title == item.Title;

    internal void Update(ItemView item)
    {
        var old = _item;
        _item = item;
        if (old.State != item.State || old.Verdict != item.Verdict || old.SoundsFine != item.SoundsFine)
        {
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(ShowUndoSoundsFine));
            Raise(nameof(SectionsUnder));
            Raise(nameof(State));
            Raise(nameof(Mark));
            Raise(nameof(StateText));
            Raise(nameof(ShowsRepaired));
            Raise(nameof(RipText));
            Raise(nameof(RipDiffers));
            Raise(nameof(CountsText));
        }

        if (old.Rebuilt != item.Rebuilt || old.StillChecking != item.StillChecking)
        {
            Raise(nameof(StateText));
            Raise(nameof(ShowsRepaired));
            Raise(nameof(RipText));
            Raise(nameof(RebuiltText));
        }

        if (old.Mark != item.Mark)
        {
            Raise(nameof(DamageText));
        }

        if (!old.Spots.SequenceEqual(item.Spots))
        {
            _spots = Lines(item);
            Raise(nameof(CountsText));
            Raise(nameof(SpotsUnder));
        }
    }

    // @spec UI-157
    private static IReadOnlyList<SpotLine> Lines(ItemView item) => item.Spots
        .Select(s =>
        {
            var kind = RingGeometry.ArcKind(s.Kind);
            return new SpotLine(kind, $"{TimeText.Position(s.StartSector)} · {RingGeometry.Name(kind)}");
        })
        .ToArray();
}

/// <summary>A finished disc as the finished list shows it: its summary and its tracks.</summary>
// @spec UI-153, UI-154, UI-155, UI-158
public sealed class FinishedDiscViewModel : ViewModelBase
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
    public IReadOnlyList<RingArc> RingArcs => _ringArcs;
    public IReadOnlyList<LegendEntry> Legend => _legend;

    /// <summary>Whether clicking the ring opens a map of the disc.</summary>
    // @spec UI-165
    public bool HasDiscMap => _entry.Map is not null;

    /// <summary>The figures of the summary, each labelled.</summary>
    public IReadOnlyList<DashboardTile> Facts => _facts;

    /// <summary>The spots of all tracks together; null when there are none.</summary>
    // @spec UI-158
    public string? TotalsText => _totalsText;

    // @spec UI-187
    public string? RipLine => _ripLine;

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
            track.Hear(entry.Disc, entry.Name, _playback);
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
