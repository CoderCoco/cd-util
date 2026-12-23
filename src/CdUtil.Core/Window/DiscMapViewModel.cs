using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A colour of the disc map and what it stands for.</summary>
public sealed record DiscMapLegendEntry(DiscMapStatus Status, string Name);

/// <summary>
/// The disc map of one disc: what Session gives of it, which part of it is shown, and what is
/// under the pointer. The window paints it.
/// </summary>
// @spec UI-001, UI-165
public sealed partial class DiscMapViewModel : ViewModelBase
{
    private string _title = "";
    private DiscMap? _map;
    private bool _beingProcessed;
    private IReadOnlyList<DiscMapLegendEntry> _legend = Array.Empty<DiscMapLegendEntry>();
    private DiscMapView _view = new(600, 600);
    private MapPoint? _pointer;
    private string? _hoverText;

    private readonly ClipPlayback _playback;
    private IReadOnlyList<ItemView> _items = Array.Empty<ItemView>();
    private ClipViewModel? _clip;

    /// <summary>Whether the disc is a finished one that is not being read.</summary>
    private bool _finished;

    /// <summary>The spot last clicked: its track and its start within it.</summary>
    private (int Track, int Start)? _spot;

    /// <summary>The sector the drive is at, from the start of the disc.</summary>
    private int? _marked;

    internal DiscMapViewModel(DiscIdentity disc, ClipPlayback playback)
    {
        Disc = disc;
        _playback = playback;
    }

    public DiscIdentity Disc { get; }

    /// <summary>The disc's name.</summary>
    public string Title => _title;

    public DiscMap? Map => _map;

    /// <summary>True while the disc is being processed, so the map is to be asked for again.</summary>
    // @spec UI-171
    public bool BeingProcessed => _beingProcessed;

    /// <summary>The colours the map uses, named.</summary>
    // @spec UI-172, UI-175, UI-176
    public IReadOnlyList<DiscMapLegendEntry> Legend => _legend;

    public DiscMapView View => _view;

    /// <summary>Where on screen the drive is reading or checking; null while it is not on this disc's audio.</summary>
    // @spec UI-223, UI-224
    public MapPoint? Mark => _marked is { } sector ? PointOfSector(sector) : null;

    /// <summary>How far a repair being tried on this disc has got, from 0 to 1; null while none is.</summary>
    // @spec UI-294
    public double? RepairShare => _repairShare;

    private double? _repairShare;

    /// <summary>The circle on screen out to which a repair being tried has got.</summary>
    public (MapPoint Centre, double Radius)? RepairCircle()
    {
        if (_repairShare is not { } share || _map is null) return null;
        var centre = _view.ToScreen(new MapPoint(0, 0));
        var out1 = DiscMapGeometry.PointAt(DiscSpiral.Of(_map), share);
        var edge = _view.ToScreen(new MapPoint(Math.Sqrt(out1.X * out1.X + out1.Y * out1.Y), 0));
        return (centre, edge.X - centre.X);
    }

    /// <summary>The marked sector, from the start of the disc.</summary>
    public int? MarkedSector => _marked;

    /// <summary>Where on screen a sector, or a place between two, lies.</summary>
    public MapPoint? PointOfSector(double sector)
    {
        if (_map is not { } map)
        {
            return null;
        }

        var first = map.Runs[0].StartSector;
        var share = (sector - first + 0.5) / (map.EndSector - first);
        return _view.ToScreen(DiscMapGeometry.PointAt(DiscSpiral.Of(map), Math.Clamp(share, 0, 1)));
    }

    /// <summary>The sector under the pointer in words; null while it is not over the spiral.</summary>
    // @spec UI-169
    public string? HoverText => _hoverText;

    /// <summary>The clip of the spot last clicked, whose button is shown beside the map; null before one is.</summary>
    public ClipViewModel? Clip => _clip;

    private SectionViewModel? _section;

    /// <summary>The section to rate that the spot last clicked is in; null where there is none.</summary>
    // @spec UI-315
    public SectionViewModel? Section => _section;

    /// <summary>The map was clicked: a spot there has its clip played.</summary>
    // @spec UI-182
    public void Click(MapPoint pointer)
    {
        if (_map is not { } map || DiscMapGeometry.SpotAt(map, _view, pointer) is not { } sector)
        {
            return;
        }

        var track = map.Tracks.LastOrDefault(t => t.StartSector <= sector) ?? map.Tracks[0];
        if (ItemOf(track.Number) is not { Spots.Count: > 0 } item)
        {
            return;
        }

        // The spot there, else the nearest: a painted stretch can be a little wider than its spot.
        var at = sector - track.StartSector;
        var spot = item.Spots.MinBy(s => Math.Max(0, Math.Max(s.StartSector - at, at - (s.StartSector + s.LengthSectors - 1))))!;
        _spot = (track.Number, spot.StartSector);
        FollowSpot(clicked: true);
        if (_clip is { } clip)
        {
            _playback.Play(clip);
        }
    }

    private ItemView? ItemOf(int track) =>
        _items.FirstOrDefault(i => i.Part == PartKind.AudioTracks && i.TrackNumber == track);

    // @spec UI-315
    private void FollowSection() => Set(
        ref _section,
        _spot is { } spot && _finished && ItemOf(spot.Track) is { } item
            ? _playback.Sections.SectionsFor(Disc, _title, item).FirstOrDefault(s => s.HasSpot(spot.Start))
            : null,
        nameof(Section));

    private void FollowSpot(bool clicked = false)
    {
        FollowSection();
        // A clip still playing keeps its button, though the spots have since changed.
        if (_spot is not { } spot || (!clicked && _clip is { IsPlaying: true }))
        {
            return;
        }

        var clips = ItemOf(spot.Track) is { } item
            ? _playback.ClipsFor(Disc, item, item.Spots.Select(s => new ClipSpot(s.StartSector, s.LengthSectors)))
            : Array.Empty<ClipViewModel>();
        Set(ref _clip, _section?.Clip ?? clips.FirstOrDefault(c => c.Spots.Any(s => s.StartSector == spot.Start)), nameof(Clip));
    }

    public void Resize(double width, double height) => Show(_view with { Width = width, Height = height });

    // @spec UI-170
    public void Wheel(MapPoint pointer, double notches) => Show(_view.ZoomedAbout(pointer, notches));

    // @spec UI-170
    public void Drag(double x, double y) => Show(_view.Dragged(x, y));

    // @spec UI-170
    public void ShowWhole() => Show(_view.Whole());

    public void Hover(MapPoint? pointer)
    {
        _pointer = pointer;
        Describe();
    }

    /// <summary>
    /// Takes what Session now gives of this disc: that of the disc in the drive, else that of the
    /// finished one. A disc in neither keeps the map it had.
    /// </summary>
    // @spec UI-171
    internal void Update(SessionView view)
    {
        var now = view.Now is { Map: not null } shown && shown.Disc == Disc ? shown : null;
        Set(ref _beingProcessed, now is not null && (view.DiscBeingRead || now.Step is not null), nameof(BeingProcessed));

        Set(ref _repairShare, MainViewModel.ShareOfRepair(now), nameof(RepairShare));
        // @spec UI-378
        var finished = now is null
            ? view.Finished.FirstOrDefault(e => e.Disc == Disc)
              ?? (view.LastDisc is { } last && last.Entry.Disc == Disc ? last.Entry : null)
            : null;
        if ((now?.Map ?? finished?.Map) is not { } map)
        {
            return;
        }

        if (Set(ref _title, now?.Name ?? finished!.Name, nameof(Title)))
        {
            Raise(nameof(Album));
            Raise(nameof(Artist));
        }

        _items = now?.Items ?? finished!.Items;
        TakeDisc(now, finished, map);
        _finished = !_beingProcessed && view.Finished.Any(e => e.Disc == Disc);
        FollowSpot();
        MarkAt(now, map);
        if (_map is { } old && old.EndSector == map.EndSector
            && old.Runs.SequenceEqual(map.Runs) && old.Tracks.SequenceEqual(map.Tracks))
        {
            return;
        }

        _map = map;
        var legend = Listed(map.Runs.Select(r => r.Status))
            .Select(s => new DiscMapLegendEntry(s, Name(s, RingGeometry.Unverified(map))))
            .ToArray();
        if (!_legend.SequenceEqual(legend))
        {
            _legend = legend;
            Raise(nameof(Legend));
        }

        Raise(nameof(Map));
        Raise(nameof(EndText));
        Raise(nameof(Mark));
        Describe();
    }

    private void Show(DiscMapView view)
    {
        if (Set(ref _view, view, nameof(View)))
        {
            Raise(nameof(ZoomText));
            Raise(nameof(Mark));
            Describe();
        }
    }

    // The spot being tried again where the step gives one, else how far the pass has got.
    internal static int? SectorMarked(NowView? now, DiscMap map)
    {
        var spot = now?.Step is { PositionSectors: { } within, TrackNumber: { } number }
            && map.Tracks.FirstOrDefault(t => t.Number == number) is { } track
                ? track.StartSector + within
                : (int?)null;
        return spot ?? now?.Figures?.PositionSectors;
    }

    private void MarkAt(NowView? now, DiscMap map)
    {
        var sector = SectorMarked(now, map);
        if (sector != _marked)
        {
            _marked = sector;
            Raise(nameof(Mark));
        }
    }

    // @spec UI-169, UI-472
    private void Describe()
    {
        var (place, status) = At(_pointer);
        Set(ref _hoverPlace, place, nameof(HoverPlace));
        Set(ref _hoverStatus, status, nameof(HoverStatus));
        Set(ref _hoverText, status is null ? null : $"{place} · {status.Name}", nameof(HoverText));
    }

    private (string? Place, DiscMapLegendEntry? Status) At(MapPoint? pointer)
    {
        if (pointer is not { } at || _map is not { } map || DiscMapGeometry.ShareAt(DiscSpiral.Of(map), _view.ToDisc(at)) is not { } share)
        {
            return (null, null);
        }

        var sector = DiscMapGeometry.SectorAt(map, share);
        var track = map.Tracks.LastOrDefault(t => t.StartSector <= sector) ?? map.Tracks[0];
        var status = map.Runs.Last(r => r.StartSector <= sector).Status;
        var words = status switch
        {
            DiscMapStatus.NotRead => "not read yet",
            DiscMapStatus.ReadOnce => "read once, not yet checked",
            DiscMapStatus.SoundsFine => "sounds fine to you",
            _ => Name(status, RingGeometry.Unverified(map)),
        };
        return (
            string.Create(
                CultureInfo.InvariantCulture,
                $"Track {track.Number} · {TimeText.Position(sector - track.StartSector)} · sector {sector}"),
            new DiscMapLegendEntry(status, words));
    }

    /// <summary>The statuses a legend lists: each colour once, in the order of the statuses.</summary>
    // @spec UI-531
    public static IReadOnlyList<DiscMapStatus> Listed(IEnumerable<DiscMapStatus> used)
    {
        var listed = used.Distinct().Order().ToList();
        if (listed.Contains(DiscMapStatus.Agreed))
        {
            listed.Remove(DiscMapStatus.SoundsFine);
        }

        return listed;
    }

    /// <summary>A status as a legend names it.</summary>
    public static string Name(DiscMapStatus status, bool unverified) => status switch
    {
        DiscMapStatus.NotRead => "not read",
        DiscMapStatus.ReadOnce => "read once",
        DiscMapStatus.ReadNotVerified => "read, not verified",
        DiscMapStatus.Unsettled => "read again, not agreed yet",
        DiscMapStatus.Agreed => RingGeometry.Name(RingArcKind.Fill),
        DiscMapStatus.HardToReadPending when unverified => RingGeometry.UnverifiedName(RingArcKind.HardToReadPending),
        DiscMapStatus.SoundsFine => RatingLevel.All[0].Name,
        _ => RingGeometry.Name(ArcKindOf(status)),
    };

    /// <summary>The ring's kind of the same colour as a spot's status or a rating's.</summary>
    public static RingArcKind ArcKindOf(DiscMapStatus status) => status switch
    {
        DiscMapStatus.SoundsFine => RingArcKind.Fill,
        >= DiscMapStatus.Rated2 => RingArcKind.Rated2 + (status - DiscMapStatus.Rated2),
        _ => RingGeometry.ArcKind((RingMarkKind)(status - DiscMapStatus.HardToReadPending)),
    };
}

/// <summary>The sector the drive is at, on a disc whose audio runs from First to End.</summary>
public readonly record struct DiscMark(int Sector, int First, int End);
