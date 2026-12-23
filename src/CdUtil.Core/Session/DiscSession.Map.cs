using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    /// <summary>
    /// The disc's audio as runs of one status, or null where it has no audio tracks. Audio between
    /// tracks that no item covers is not read.
    /// </summary>
    /// <param name="live">Whether how far a reading under way has got is to show in it.</param>
    // @spec SES-190, SES-191, SES-192
    private DiscMap? MapOf(DiscRecordEntry entry, bool live = true)
    {
        var part = entry.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks);
        var tracks = entry.Description.TableOfContents.Value?.Tracks
            .Where(t => t.Type == TrackType.Audio && t.LengthSectors > 0)
            .OrderBy(t => t.StartSector)
            .ToList();
        if (part is null || tracks is not { Count: > 0 })
        {
            return null;
        }

        var runs = new List<DiscMapRun>();
        var next = tracks[0].StartSector;
        foreach (var track in tracks)
        {
            if (track.StartSector > next)
            {
                Add(next, DiscMapStatus.NotRead);
            }

            var item = part.Items.FirstOrDefault(i => i.TrackNumber == track.Number);
            if (item is null)
            {
                Add(track.StartSector, DiscMapStatus.NotRead);
            }
            else
            {
                var reference = new ItemRef(entry.Identity, part.Kind, item.TrackNumber, item.DiscPath);
                var progress = live ? LiveProgress(reference, item) : null;
                AddTrack(
                    entry, item, track.StartSector, track.LengthSectors, progress, SecondReadOf(entry, item, live),
                    ShownSpots(entry, item, track.LengthSectors, live), Add);
            }

            next = track.StartSector + track.LengthSectors;
        }

        return new DiscMap(tracks.Select(t => new DiscMapTrack(t.Number, t.StartSector)).ToArray(), runs, next);

        void Add(int start, DiscMapStatus status)
        {
            if (runs.Count == 0 || runs[^1].Status != status)
            {
                runs.Add(new DiscMapRun(start, status));
            }
        }
    }

    /// <summary>
    /// How far the track's second read has got, while the track is not yet known to have passed a
    /// check: as the reading under way last said, or else as the record holds it.
    /// </summary>
    // @spec SES-246
    private SecondReadSoFar? SecondReadOf(DiscRecordEntry entry, DiscItem item, bool live)
    {
        if (!entry.VerifyOn || item.State == ItemState.Unreadable || (!item.StillChecking && Checked(entry, item)))
        {
            return null;
        }

        return live && _reading is { Stage.SecondReads: { } reads } run && run.Identity == entry.Identity
            && item.TrackNumber is { } track && reads.TryGetValue(track, out var soFar)
                ? soFar
                : item.SecondRead;
    }

    /// <summary>One track's stretches, the spots that needed extra checking over what the passes have done.</summary>
    // @spec SES-188, SES-190
    private static void AddTrack(
        DiscRecordEntry entry,
        DiscItem item,
        int start,
        int length,
        (ReadPass Pass, double Percent)? progress,
        SecondReadSoFar? second,
        IReadOnlyList<TrackSpot> spots,
        Action<int, DiscMapStatus> add)
    {
        // Sectors below the mark have one status and those from it on another.
        int mark;
        DiscMapStatus below, above;
        IReadOnlyList<UnsettledRange> unsettled = Array.Empty<UnsettledRange>();
        if (second is not null)
        {
            mark = Math.Clamp(second.Sectors, 0, length);
            (below, above) = (DiscMapStatus.Agreed, DiscMapStatus.ReadOnce);
            unsettled = second.Unsettled;
        }
        else if (progress is { } reading)
        {
            mark = (int)(length * Math.Clamp(reading.Percent / 100, 0, 1));
            (below, above) = reading.Pass == ReadPass.First
                ? (DiscMapStatus.ReadOnce, DiscMapStatus.NotRead)
                : (DiscMapStatus.Agreed, DiscMapStatus.ReadOnce);
        }
        else
        {
            mark = length;
            below = above = item.State switch
            {
                ItemState.Unreadable => DiscMapStatus.Silence,
                ItemState.Read or ItemState.Placed or ItemState.Failed =>
                    Checked(entry, item) ? DiscMapStatus.Agreed : DiscMapStatus.ReadOnce,
                _ => DiscMapStatus.NotRead,
            };
            if (item.State == ItemState.Unreadable)
            {
                spots = Array.Empty<TrackSpot>();
            }
        }

        // With Verify off nothing is taken to have passed a check.
        // @spec SES-192
        if (!entry.VerifyOn)
        {
            (below, above) = (NotVerified(below), NotVerified(above));
        }

        var edges = spots
            .SelectMany(s => new[] { s.StartSector, s.StartSector + s.LengthSectors })
            .Concat(unsettled.SelectMany(r => new[] { r.StartSector, r.StartSector + r.LengthSectors }))
            .Append(0)
            .Append(mark)
            .Select(edge => Math.Clamp(edge, 0, length))
            .Where(edge => edge < length)
            .Distinct()
            .Order();
        foreach (var edge in edges)
        {
            var status = unsettled.Any(r => r.StartSector <= edge && edge < r.StartSector + r.LengthSectors)
                ? DiscMapStatus.Unsettled
                : edge < mark ? below : above;
            foreach (var spot in spots)
            {
                if (spot.StartSector <= edge && edge < spot.StartSector + spot.LengthSectors)
                {
                    // @spec SES-327
                    var kind = spot.Rating switch
                    {
                        null => DiscMapStatus.HardToReadPending + (int)spot.Kind,
                        1 => DiscMapStatus.SoundsFine,
                        var rating => DiscMapStatus.Rated2 + (rating.Value - 2),
                    };
                    // A spot that reading has something against is not hidden by one said to sound fine.
                    status = status >= DiscMapStatus.HardToReadPending && (Worse(status) >= Worse(kind)) ? status : kind;
                }
            }

            add(start + edge, status);
        }
    }

    private static int Worse(DiscMapStatus status) => status == DiscMapStatus.SoundsFine ? 0 : (int)status;

    private static DiscMapStatus NotVerified(DiscMapStatus status) =>
        status is DiscMapStatus.ReadOnce or DiscMapStatus.Agreed ? DiscMapStatus.ReadNotVerified : status;

    /// <summary>
    /// Whether the audio outside the item's flagged regions passed a check. An item with a flagged
    /// region is not recorded as checked, though the rest of it was where the disc was verified.
    /// </summary>
    private static bool Checked(DiscRecordEntry entry, DiscItem item) =>
        item.Checked
        || (item.FlaggedRegions.Count > 0
            && (entry.VerifyOn || item.FlaggedRegions.Any(r => r.Kind == FlaggedRegionKind.Disagreement)));
}
