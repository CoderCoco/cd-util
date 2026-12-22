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
public sealed class DiscMapViewModel : ViewModelBase
{
    private string _title = "";
    private DiscMap? _map;
    private bool _beingProcessed;
    private IReadOnlyList<DiscMapLegendEntry> _legend = Array.Empty<DiscMapLegendEntry>();
    private DiscMapView _view = new(600, 600);
    private MapPoint? _pointer;
    private string? _hoverText;

    public DiscMapViewModel(DiscIdentity disc) => Disc = disc;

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

    /// <summary>The sector under the pointer in words; null while it is not over the spiral.</summary>
    // @spec UI-169
    public string? HoverText => _hoverText;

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

        var finished = now is null ? view.Finished.FirstOrDefault(e => e.Disc == Disc) : null;
        if ((now?.Map ?? finished?.Map) is not { } map)
        {
            return;
        }

        Set(ref _title, now?.Name ?? finished!.Name, nameof(Title));
        if (_map is { } old && old.EndSector == map.EndSector
            && old.Runs.SequenceEqual(map.Runs) && old.Tracks.SequenceEqual(map.Tracks))
        {
            return;
        }

        _map = map;
        var legend = map.Runs.Select(r => r.Status).Distinct().Order()
            .Select(s => new DiscMapLegendEntry(s, Name(s)))
            .ToArray();
        if (!_legend.SequenceEqual(legend))
        {
            _legend = legend;
            Raise(nameof(Legend));
        }

        Raise(nameof(Map));
        Describe();
    }

    private void Show(DiscMapView view)
    {
        if (Set(ref _view, view, nameof(View)))
        {
            Describe();
        }
    }

    private void Describe() => Set(ref _hoverText, TextAt(_pointer), nameof(HoverText));

    // @spec UI-169
    private string? TextAt(MapPoint? pointer)
    {
        if (pointer is not { } at || _map is not { } map || DiscMapGeometry.ShareAt(_view.ToDisc(at)) is not { } share)
        {
            return null;
        }

        var sector = DiscMapGeometry.SectorAt(map, share);
        var track = map.Tracks.LastOrDefault(t => t.StartSector <= sector) ?? map.Tracks[0];
        var status = map.Runs.Last(r => r.StartSector <= sector).Status;
        var words = status switch
        {
            DiscMapStatus.NotRead => "not read yet",
            DiscMapStatus.ReadOnce => "read once, not yet checked",
            _ => Name(status),
        };
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Track {track.Number} · {TimeText.Position(sector - track.StartSector)} · sector {sector} · {words}");
    }

    private static string Name(DiscMapStatus status) => status switch
    {
        DiscMapStatus.NotRead => "not read",
        DiscMapStatus.ReadOnce => "read once",
        DiscMapStatus.ReadNotVerified => "read, not verified",
        DiscMapStatus.Agreed => RingGeometry.Name(RingArcKind.Fill),
        _ => RingGeometry.Name(RingGeometry.ArcKind((RingMarkKind)(status - DiscMapStatus.HardToReadPending))),
    };
}
