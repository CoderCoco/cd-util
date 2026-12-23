using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What stands beside the map: which disc it is, what is under the pointer, and the zoom.</summary>
// @spec UI-471, UI-472, UI-474, UI-475
public sealed partial class DiscMapViewModel
{
    private const int SectorsPerSecond = 75;

    private string? _artFile;
    private CardTag? _tag;
    private DateTimeOffset? _inserted;
    private string _tracksText = "";
    private string? _hoverPlace;
    private DiscMapLegendEntry? _hoverStatus;

    /// <summary>Where the window's cover comes from; null where none is to be shown.</summary>
    public CoverStore? Covers { get; init; }

    public string Album => CardName.Of(_title).Title;
    public string? Artist => CardName.Of(_title).Artist;

    /// <summary>The saved file the cover is taken from; null where there is none to read.</summary>
    public string? ArtFile => _artFile;

    /// <summary>How the disc stands; null while it is being read.</summary>
    public CardTag? Tag => _tag;

    /// <summary>When a finished disc was inserted; null for the disc in the drive.</summary>
    public DateTimeOffset? Inserted => _inserted;

    /// <summary>How many tracks and how long: "10 tracks · 43:18".</summary>
    public string TracksText => _tracksText;

    /// <summary>The place under the pointer: "Track 6 · 2:54.3 · sector 131204".</summary>
    // @spec UI-472
    public string? HoverPlace => _hoverPlace;

    /// <summary>The status there, for its colour, and in words.</summary>
    // @spec UI-472
    public DiscMapLegendEntry? HoverStatus => _hoverStatus;

    // @spec UI-474
    public string ZoomText => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(_view.Zoom * 100):0}%");

    // @spec UI-474
    public void ZoomIn() => Wheel(Middle, 2);

    // @spec UI-474
    public void ZoomOut() => Wheel(Middle, -2);

    private MapPoint Middle => new(_view.Width / 2, _view.Height / 2);

    // @spec UI-475
    public string? EndText => _map is not { } map ? null : string.Create(
        CultureInfo.InvariantCulture,
        $"Drawn to the disc's real size: this album ends {DiscSpiral.Of(map).Outer * DiscMapGeometry.DiscRadiusMm:0} mm from the center, and the rest of the disc holds no audio. Place along the spiral is true; the angle is not.");

    // @spec UI-471
    private void TakeDisc(NowView? now, FinishedEntry? finished, DiscMap map)
    {
        var seconds = (map.EndSector - map.Runs[0].StartSector) / SectorsPerSecond;
        Set(ref _artFile, CoverStore.FileOf(_items), nameof(ArtFile));
        Set(ref _inserted, now is null ? finished?.Inserted : null, nameof(Inserted));
        Set(
            ref _tag,
            now is null && finished is not null ? DamagedDisc.For(finished, _playback)?.Tag ?? CardTag.Finished(finished.Items) : null,
            nameof(Tag));
        Set(
            ref _tracksText,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{map.Tracks.Count} {(map.Tracks.Count == 1 ? "track" : "tracks")} · {TimeText.Length(TimeSpan.FromSeconds(seconds))}"),
            nameof(TracksText));
    }
}
