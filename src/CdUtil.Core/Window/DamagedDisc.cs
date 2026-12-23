using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A finished disc with tracks that are not right, as the Problems list shows it.</summary>
public sealed record DamagedDisc(string Name, string Reason, IReadOnlyList<ListenTrack> Tracks)
{
    /// <summary>A saved file to take the cover from; null where there is none to read.</summary>
    public string? ArtFile { get; init; }

    public DateTimeOffset Inserted { get; init; }

    // @spec UI-284
    public CardTag Tag => new(Reason, CardTone.Attention);

    /// <summary>How the disc stands, as its Finished card says it.</summary>
    // @spec UI-540
    public CardTag? Status { get; init; }

    /// <summary>The disc's rebuilt tracks that are listed too, as a second tag; null where there is none.</summary>
    // @spec UI-451
    public CardTag? RepairedTag { get; init; }

    /// <summary>The disc's entry; null where every track is right.</summary>
    // @spec UI-255
    internal static DamagedDisc? For(FinishedEntry entry, ClipPlayback playback)
    {
        // A flagged track that matches other rips is repaired, and one the person says sounds fine is
        // settled: neither is a problem.
        var damaged = entry.Items
            .Where(i => !i.SoundsFine && i.Verdict?.Kind != TrackVerdictKind.Matches
                && (i.Verdict?.Kind == TrackVerdictKind.Differs || i.State == ItemDisplayState.Flagged)
                // Rated all through with a 2 at worst leaves nothing to do here.
                && !RipWords.IsSlight(i))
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

        // What was mended is worth hearing while the disc's other tracks are.
        // @spec UI-450
        var repaired = entry.Items
            .Where(i => i is { SoundsFine: false, Rebuilt.Places.Count: > 0, Verdict.Kind: TrackVerdictKind.Matches } && !RipWords.IsSlight(i))
            .Except(damaged)
            .ToArray();
        var tracks = entry.Items.Where(i => damaged.Contains(i) || repaired.Contains(i)).Select(i => TrackOf(entry, i, playback))
            .Where(t => t.Clips.Count > 0)
            .ToArray();
        return new DamagedDisc(entry.Name, string.Join(". ", reasons), tracks)
        {
            Status = CardTag.Finished(entry.Items),
            Inserted = entry.Inserted,
            ArtFile = CoverStore.FileOf(entry.Items),
            RepairedTag = repaired.Length == 0 ? null : new CardTag($"{Tracked(repaired)} repaired", CardTone.Good),
        };
    }

    /// <summary>A track's spots to hear, or the whole of it where there is no spot to point at.</summary>
    // @spec UI-272, UI-273
    private static ListenTrack TrackOf(FinishedEntry entry, ItemView item, ClipPlayback playback)
    {
        var clips = item.FlaggedRegions.Count > 0 || item.Rebuilt is { Places.Count: > 0 }
            ? playback.ClipsFor(entry.Disc, item, item.FlaggedRegions.Select(r => new ClipSpot(r.StartSector, r.LengthSectors)))
            : playback.WholeTrack(entry.Disc, item);
        return new ListenTrack($"{item.TrackNumber:00}  {item.Title}", clips, entry.Disc, item.TrackNumber ?? 0)
            .WithSections(entry, item, playback);
    }

    internal static bool Same(DamagedDisc a, DamagedDisc b) =>
        a.Name == b.Name && a.Reason == b.Reason && a.ArtFile == b.ArtFile && a.Inserted == b.Inserted && a.RepairedTag == b.RepairedTag && a.Status == b.Status && a.Tracks.Count == b.Tracks.Count
        && a.Tracks.Zip(b.Tracks).All(p => p.First.Heading == p.Second.Heading
            && p.First.Clips.SequenceEqual(p.Second.Clips)
            && ListenWords.SameSections(p.First, p.Second));

    private static string Tracked(IReadOnlyList<ItemView> items)
    {
        var numbers = items.Select(i => $"{i.TrackNumber}").ToArray();
        return numbers.Length == 1
            ? $"Track {numbers[0]}"
            : $"Tracks {string.Join(", ", numbers[..^1])} and {numbers[^1]}";
    }
}
