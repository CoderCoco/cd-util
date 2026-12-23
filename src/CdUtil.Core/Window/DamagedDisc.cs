using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A finished disc with tracks that are not right, as the Problems list shows it.</summary>
public sealed record DamagedDisc(string Name, string Reason, IReadOnlyList<ListenTrack> Tracks)
{
    /// <summary>The disc's entry; null where every track is right.</summary>
    // @spec UI-255
    internal static DamagedDisc? For(FinishedEntry entry, ClipPlayback playback)
    {
        // A flagged track that matches other rips is repaired, and one the person says sounds fine is
        // settled: neither is a problem.
        var damaged = entry.Items
            .Where(i => !i.SoundsFine && i.Verdict?.Kind != TrackVerdictKind.Matches
                && (i.Verdict?.Kind == TrackVerdictKind.Differs || i.State == ItemDisplayState.Flagged))
            .ToArray();
        if (damaged.Length == 0)
        {
            return null;
        }

        var differ = damaged.Where(i => i.Verdict?.Kind == TrackVerdictKind.Differs).ToArray();
        var unchecked_ = damaged.Except(differ).ToArray();
        var reasons = new List<string>();
        if (differ.Length > 0)
        {
            reasons.Add($"{Tracked(differ)} {(differ.Length == 1 ? "does" : "do")} not match other rips");
        }

        if (unchecked_.Length > 0)
        {
            reasons.Add($"{Tracked(unchecked_)} {(unchecked_.Length == 1 ? "has" : "have")} spots to listen to");
        }

        return new DamagedDisc(entry.Name, string.Join(". ", reasons), ListenCard.TracksOf(entry, damaged, playback));
    }

    internal static bool Same(DamagedDisc a, DamagedDisc b) =>
        a.Name == b.Name && a.Reason == b.Reason && a.Tracks.Count == b.Tracks.Count
        && a.Tracks.Zip(b.Tracks).All(p => p.First.Heading == p.Second.Heading && p.First.Clips.SequenceEqual(p.Second.Clips));

    private static string Tracked(IReadOnlyList<ItemView> items)
    {
        var numbers = items.Select(i => $"{i.TrackNumber}").ToArray();
        return numbers.Length == 1
            ? $"Track {numbers[0]}"
            : $"Tracks {string.Join(", ", numbers[..^1])} and {numbers[^1]}";
    }
}
