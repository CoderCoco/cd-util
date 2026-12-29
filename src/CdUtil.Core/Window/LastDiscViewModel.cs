using System.Collections.ObjectModel;
using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The disc that left the drive last, kept on screen until another goes in. Its tracks, ring and
/// actions are those of a finished disc's card; <see cref="Dashboard"/> is the dashboard of the
/// disc being read, at rest. The person's actions are those the main view has for a finished
/// disc: Wrong album?, Make report, the disc map, Sounds fine and Undo.
/// </summary>
// @spec UI-370
public sealed class LastDiscViewModel : ViewModelBase
{
    private readonly ClipPlayback _playback;
    private readonly ObservableCollection<ListenTrack> _hardSpots = new();
    private readonly ObservableCollection<DashboardTile> _tiles = new();

    private string _cameOutLine = "";
    private CardTag? _tag;
    private string? _ringPercentText;
    private IReadOnlyList<DiscMapStroke>? _discMapOverview;
    private DiscSpiral? _discMapSpiral;

    internal LastDiscViewModel(LastDiscView last, RunTotals? run, ClipPlayback playback)
    {
        _playback = playback;
        Disc = new FinishedDiscViewModel(last.Entry, playback, new Dictionary<DiscIdentity, bool> { [last.Entry.Disc] = true });
        Update(last, run);
    }

    /// <summary>The disc's card: name, cover file, ring, legend, figures and track rows.</summary>
    public FinishedDiscViewModel Disc { get; }

    // @spec UI-371
    public string CameOutLine => _cameOutLine;

    // @spec UI-372
    public CardTag? Tag => _tag;

    public string? RingPercentText => _ringPercentText;

    // @spec UI-373
    public IReadOnlyList<DashboardTile> Tiles => _tiles;

    /// <summary>The tracks with a spot to listen to, each with its play buttons.</summary>
    // @spec UI-374
    public IReadOnlyList<ListenTrack> HardSpots => _hardSpots;

    /// <summary>What heads them, and as the small heading writes it.</summary>
    public string HardSpotsTitle => ListenCard.TitleOf(_hardSpots);

    public string HardSpotsLabel => HardSpotsTitle.ToUpperInvariant();

    /// <summary>Why Rip again cannot be pressed: the disc is out of the drive.</summary>
    // @spec UI-376
    public string RipAgainHint => FinishedDiscViewModel.PutBack;

    public DashboardViewModel Dashboard { get; } = new() { AtRest = true };

    /// <summary>What the small disc map draws; null where there is no map.</summary>
    public IReadOnlyList<DiscMapStroke>? DiscMapOverview => _discMapOverview;

    public DiscSpiral? DiscMapSpiral => _discMapSpiral;

    internal void Update(LastDiscView last, RunTotals? run)
    {
        var entry = last.Entry;
        Disc.Update(entry);

        var saved = entry.Ring is { } ring
            ? string.Create(CultureInfo.InvariantCulture, $"{ring.Placed} of {ring.Total} saved")
            : "";
        Set(
            ref _cameOutLine,
            last.CameOut is { } at ? $"Came out at {TimeText.TimeOfDay(at.ToLocalTime())} · {saved}" : saved,
            nameof(CameOutLine));
        // @spec UI-372
        Set(ref _tag, Disc.Tag, nameof(Tag));
        Set(
            ref _ringPercentText,
            entry.Ring is { } whole ? string.Create(CultureInfo.InvariantCulture, $"{whole.Percent}%") : null,
            nameof(RingPercentText));

        Sync(_tiles, TilesOf(Disc.Facts, last.Figures));

        // @spec UI-683
        var hard = ListenTrack.Keeping(_hardSpots, ListenCard.TracksOf(entry, entry.Items, _playback));
        if (!hard.SequenceEqual(_hardSpots, ReferenceEqualityComparer.Instance))
        {
            Sync(_hardSpots, hard);
            Raise(nameof(HardSpotsTitle));
            Raise(nameof(HardSpotsLabel));
        }

        // Given before what it places.
        Set(ref _discMapSpiral, entry.Map is { } placed ? DiscSpiral.Of(placed) : (DiscSpiral?)null, nameof(DiscMapSpiral));
        var overview = entry.Map is { } map ? DiscMapGeometry.Overview(map).ToArray() : null;
        if (overview is null
            ? _discMapOverview is not null
            : _discMapOverview is null || !_discMapOverview.SequenceEqual(overview))
        {
            _discMapOverview = overview;
            Raise(nameof(DiscMapOverview));
        }

        Dashboard.Update(AsShown(last), run);
    }

    /// <summary>The disc as the dashboard takes one, with nothing being read.</summary>
    private static NowView AsShown(LastDiscView last) => new(
        last.Entry.Disc,
        last.Entry.Name,
        last.Entry.Items,
        Array.Empty<string>(),
        Array.Empty<DiscAction>(),
        Ring: last.Entry.Ring,
        Figures: last.Figures,
        Speeds: last.Speeds,
        Map: last.Entry.Map,
        RipLookup: last.Entry.RipLookup);

    // @spec UI-373
    private static IReadOnlyList<DashboardTile> TilesOf(IReadOnlyList<DashboardTile> facts, DiscFigures figures)
    {
        var spots = figures.Spots ?? SpotCounts.Of(Array.Empty<TrackSpot>());
        var settled = spots.Matched + spots.ThreeReads;
        // The average speed follows the extra reads, as the screen lays the four out.
        var tiles = facts.Where(f => f.Label != "Saved")
            .OrderBy(f => f.Label switch { "Time on disc" => 0, "Extra reads" => 1, "Average read speed" => 2, _ => 3 })
            .ToList();
        tiles.Insert(1, new DashboardTile(
            "Trouble spots",
            string.Create(CultureInfo.InvariantCulture, $"{spots.Total}"),
            string.Create(CultureInfo.InvariantCulture, $"{settled} settled · {spots.Total - settled} left")));
        return tiles;
    }
}
