using System.Globalization;

namespace CdUtil.Core.Window;

// The disc map window's zoom buttons and the facts of its panel.
public sealed partial class DiscMapViewModel
{
    private const int SectorsPerSecond = 75;

    private DateTimeOffset? _inserted;

    /// <summary>Where the panel's cover comes from; null shows the plain disc.</summary>
    public CoverStore? Covers { get; internal set; }

    /// <summary>The saved file the disc's cover is taken from; null while there is none.</summary>
    // @spec UI-499
    public string? ArtFile => CoverStore.FileOf(_items);

    /// <summary>The count of tracks and their length.</summary>
    // @spec UI-499
    public string Summary => _map is not { } map
        ? ""
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{map.Tracks.Count} track{(map.Tracks.Count == 1 ? "" : "s")} · {Length(map.EndSector - map.Tracks[0].StartSector)}");

    /// <summary>When a finished disc was inserted; null for the disc in the drive.</summary>
    public DateTimeOffset? Inserted => _inserted;

    /// <summary>How far from the centre the audio ends, and what the drawing is true to.</summary>
    // @spec UI-497
    public string ScaleNote
    {
        get
        {
            if (_map is not { } map)
            {
                return "";
            }

            var end = DiscMapGeometry.PointAt(DiscSpiral.Of(map), 1);
            var millimetres = Math.Sqrt(end.X * end.X + end.Y * end.Y) * DiscMapGeometry.DiscRadiusMm;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Drawn to the disc's real size: the audio ends {millimetres:0} mm from the centre. Distance from the centre is as on the disc; the angle round it is not.");
        }
    }

    public string ZoomText => string.Create(CultureInfo.InvariantCulture, $"{_view.Zoom * 100:0}%");

    // @spec UI-498
    public void ZoomIn() => Wheel(Middle, 1);

    // @spec UI-498
    public void ZoomOut() => Wheel(Middle, -1);

    private MapPoint Middle => new(_view.Width / 2, _view.Height / 2);

    private static string Length(int sectors)
    {
        var seconds = sectors / SectorsPerSecond;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }
}
