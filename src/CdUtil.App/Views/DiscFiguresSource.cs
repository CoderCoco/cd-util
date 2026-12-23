using System.ComponentModel;
using System.Windows.Media;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>A colour of the small disc map and what it stands for.</summary>
public sealed record MapLegendEntry(Brush Brush, string Name);

/// <summary>
/// The disc whose figures the figures' area shows, under one set of names: the disc in the drive,
/// or the last disc while there is one.
/// </summary>
// @spec UI-417, UI-418, UI-419
public sealed class DiscFiguresSource : INotifyPropertyChanged
{
    private readonly MainViewModel _main;
    private LastDiscViewModel? _last;

    public DiscFiguresSource(MainViewModel main)
    {
        _main = main;
        _main.PropertyChanged += OnMainChanged;
        FollowLast();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Stops following the view model.</summary>
    public void Leave()
    {
        _main.PropertyChanged -= OnMainChanged;
        Unfollow();
    }

    public string Title => _last is null ? "This disc" : "Last disc";

    /// <summary>The album, then the artist.</summary>
    public string? Named => (_last is null ? _main.DiscName : _last.Disc.Name) is { } name
        ? CardName.Of(name) is { Artist: { } artist } card ? $"{card.Title} · {artist}" : name
        : null;

    /// <summary>Whether there is a disc whose figures can be shown.</summary>
    public bool HasDisc => _last is not null || _main.Dashboard.HasFigures || _main.RingPercentText is not null;

    public bool HasNone => !HasDisc;

    public DashboardViewModel Dashboard => _last?.Dashboard ?? _main.Dashboard;

    public IReadOnlyList<RingArc> RingArcs => _last?.Disc.RingArcs ?? _main.RingArcs;

    public string? RingPercentText => _last is null ? _main.RingPercentText : _last.RingPercentText;

    public string? RingCountText => _last is null ? _main.RingCountText
        : _last.Disc.Entry.Ring is { } ring
            ? $"{ring.Placed} of {ring.Total} {(_last.Disc.Entry.Items.Any(i => i.Part == PartKind.AudioTracks) ? "tracks" : "files")}"
            : null;

    /// <summary>Whether the ring's middle holds words, which need smaller type than a percentage.</summary>
    public bool RingInWords => _last is null && (_main.RingInWords || _main.Checking is not null);

    public IReadOnlyList<LegendEntry> RingLegend
    {
        get
        {
            var named = _last?.Disc.Legend ?? _main.RingLegend;
            if (named.Count > 0 || RingArcs.Count == 0)
            {
                return named;
            }

            var whole = (_last is null ? _main.RingPercentText : _last.RingPercentText) == "100%";
            var read = new LegendEntry(RingArcKind.Fill, "read");
            return whole ? new[] { read } : new[] { read, new LegendEntry(RingArcKind.Track, "still to read") };
        }
    }

    public double? RepairShare => _last is null ? _main.RepairShare : null;

    public DiscIdentity? DiscMapDisc => _last is null ? _main.DiscMapDisc : HasDiscMap ? _last.Disc.Disc : null;

    public bool HasDiscMap => _last?.Disc.HasDiscMap ?? _main.HasDiscMap;

    // The spiral is asked for with the overview, which it places.
    public DiscSpiral? DiscMapSpiral => _last is null ? _main.DiscMapSpiral : _last.DiscMapSpiral;

    public IReadOnlyList<DiscMapStroke>? DiscMapOverview => _last is null ? _main.DiscMapOverview : _last.DiscMapOverview;

    public DiscMark? DiscMark => _last is null ? _main.DiscMark : null;

    public IReadOnlyList<MapLegendEntry> MapLegend
    {
        get
        {
            var shown = (DiscMapOverview ?? Array.Empty<DiscMapStroke>()).Select(s => s.Status).Distinct().ToList();
            var unverified = shown.Contains(DiscMapStatus.ReadNotVerified);
            return shown.Order()
                .Select(s => new MapLegendEntry(DiscMapElement.BrushFor(s), DiscMapViewModel.Name(s, unverified)))
                .Append(new MapLegendEntry(AppTheme.Brush("NoAudioBrush"), "No audio"))
                .ToArray();
        }
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.LastDisc):
                FollowLast();
                RaiseAll();
                break;
            case nameof(MainViewModel.DiscName):
                Raise(nameof(Named));
                break;
            case nameof(MainViewModel.Checking):
                Raise(nameof(RingInWords));
                break;
            case nameof(MainViewModel.RingArcs) or nameof(MainViewModel.RingLegend):
                Raise(nameof(RingArcs));
                Raise(nameof(RingLegend));
                break;
            case nameof(MainViewModel.RingPercentText):
                Raise(nameof(RingPercentText));
                Raise(nameof(RingLegend));
                Raise(nameof(HasDisc));
                Raise(nameof(HasNone));
                break;
            case nameof(MainViewModel.DiscMapOverview):
                Raise(nameof(DiscMapOverview));
                Raise(nameof(MapLegend));
                break;
            case nameof(MainViewModel.RingCountText) or nameof(MainViewModel.RingInWords) or nameof(MainViewModel.RepairShare)
                or nameof(MainViewModel.DiscMapDisc) or nameof(MainViewModel.HasDiscMap) or nameof(MainViewModel.DiscMapSpiral)
                or nameof(MainViewModel.DiscMark):
                Raise(e.PropertyName);
                break;
        }
    }

    private void FollowLast()
    {
        Unfollow();
        _last = _main.LastDisc;
        if (_last is not null)
        {
            _last.PropertyChanged += OnLastChanged;
            _last.Disc.PropertyChanged += OnLastChanged;
        }

        _main.Dashboard.PropertyChanged += OnDashboardChanged;
    }

    private void Unfollow()
    {
        _main.Dashboard.PropertyChanged -= OnDashboardChanged;
        if (_last is not null)
        {
            _last.PropertyChanged -= OnLastChanged;
            _last.Disc.PropertyChanged -= OnLastChanged;
            _last = null;
        }
    }

    private void OnDashboardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.HasFigures))
        {
            Raise(nameof(HasDisc));
            Raise(nameof(HasNone));
        }
    }

    // A disc at rest seldom changes.
    private void OnLastChanged(object? sender, PropertyChangedEventArgs e) => RaiseAll();

    private void RaiseAll() => Raise("");

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
