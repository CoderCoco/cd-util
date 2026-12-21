using CdUtil.Core.Contracts;

namespace CdUtil.Core.DriveAccess;

/// <summary>Decodes a full table of contents response (READ TOC format 2).</summary>
internal static class FullToc
{
    private const int HeaderLength = 4;
    private const int DescriptorLength = 11;
    private const byte FirstTrackPoint = 0xA0;
    private const byte LastTrackPoint = 0xA1;
    private const byte LeadOutPoint = 0xA2;
    private const byte DataControlBit = 0x04;

    /// <summary>Null when the response is not a usable table of contents.</summary>
    public static TableOfContents? Parse(byte[] raw)
    {
        if (raw.Length < HeaderLength)
        {
            return null;
        }

        // The leading length does not count its own two bytes.
        var end = Math.Min(raw.Length, ((raw[0] << 8) | raw[1]) + 2);
        var firstTracks = new Dictionary<int, int>();
        var lastTracks = new Dictionary<int, int>();
        var leadOuts = new Dictionary<int, int>();
        var starts = new SortedDictionary<int, (int Session, TrackType Type, int Start)>();

        for (var at = HeaderLength; at + DescriptorLength <= end; at += DescriptorLength)
        {
            int session = raw[at];
            var adr = raw[at + 1] >> 4;
            if (adr != 1)
            {
                continue; // Multi-session pointers and the like describe no track.
            }

            var point = raw[at + 3];
            int minute = raw[at + 8];
            int second = raw[at + 9];
            int frame = raw[at + 10];
            var sector = (((minute * 60) + second) * 75) + frame - 150;
            switch (point)
            {
                case FirstTrackPoint:
                    firstTracks[session] = minute;
                    break;
                case LastTrackPoint:
                    lastTracks[session] = minute;
                    break;
                case LeadOutPoint:
                    leadOuts[session] = sector;
                    break;
                case >= 1 and <= 99:
                    var type = (raw[at + 1] & DataControlBit) != 0 ? TrackType.Data : TrackType.Audio;
                    starts[point] = (session, type, sector);
                    break;
            }
        }

        var sessionNumbers = starts.Values.Select(t => t.Session).Distinct().Order().ToArray();
        if (sessionNumbers.Length == 0
            || !sessionNumbers.All(n => firstTracks.ContainsKey(n) && lastTracks.ContainsKey(n) && leadOuts.ContainsKey(n)))
        {
            return null;
        }

        var sessions = sessionNumbers
            .Select(n => new TocSession(n, firstTracks[n], lastTracks[n], leadOuts[n]))
            .ToArray();
        var ordered = starts.ToArray();
        var tracks = ordered
            .Select((entry, index) =>
            {
                var (session, type, start) = entry.Value;
                var next = index + 1 < ordered.Length && ordered[index + 1].Value.Session == session
                    ? ordered[index + 1].Value.Start
                    : leadOuts[session];
                return new TocTrack(entry.Key, session, type, start, next - start);
            })
            .ToArray();
        return new TableOfContents(sessions, tracks, raw);
    }
}
