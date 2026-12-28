using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A track with something to hear.</summary>
public sealed record ListenTrack(
    string Heading,
    IReadOnlyList<ClipViewModel> Clips,
    DiscIdentity Disc = default,
    int TrackNumber = 0)
{
    /// <summary>The track's title, as its files are marked.</summary>
    public string Title { get; init; } = "";

    /// <summary>The track's sections, each to be heard and rated.</summary>
    // @spec UI-314
    public IReadOnlyList<SectionViewModel> RatedSections { get; init; } = Array.Empty<SectionViewModel>();

    /// <summary>Whether the block is open, and how far its sections are shown.</summary>
    // @spec UI-632
    public TrackFold Fold { get; init; } = new();

    /// <summary>Where a part of the track is marked to be heard; null where none may be. Serves UI-610.</summary>
    public MarkEditorViewModel? Marker { get; init; }

    /// <summary>What is left to hear, or what is wrong, in a few words.</summary>
    // @spec UI-330
    public string? SummaryText { get; init; }

    /// <summary>The same as a tag, where it is one: what is left to hear, what is guessed, or that all is rated.</summary>
    // @spec UI-468
    public CardTag? SummaryTag { get; init; }

    /// <summary>Whether the track was repaired and matches other rips, so there is nothing left to judge.</summary>
    public bool IsProven { get; init; }

    /// <summary>Whether the track was rebuilt.</summary>
    public bool IsRebuilt { get; init; }

    /// <summary>The track's number as the lists write it: "06".</summary>
    public string NumberText => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{TrackNumber:00}");

    /// <summary>That the files carry a damage mark; null where they carry none.</summary>
    // @spec UI-331
    public string? DamageText { get; init; }
}

/// <summary>A finished disc's unsettled spots, ready to play.</summary>
public sealed record ListenCard(string Name, IReadOnlyList<ListenTrack> Tracks)
{
    /// <summary>What heads the card.</summary>
    public string Title => TitleOf(Tracks);

    // @spec UI-416
    internal static string TitleOf(IReadOnlyList<ListenTrack> tracks) =>
        tracks.All(t => t.IsProven) ? "Repaired spots" : "Spots to check";

    /// <summary>The card of a disc; null where it has no unsettled spot that can be offered.</summary>
    internal static ListenCard? For(FinishedEntry? entry, ClipPlayback playback)
    {
        if (entry is null)
        {
            return null;
        }

        var tracks = TracksOf(entry, entry.Items, playback);
        return tracks.Count == 0 ? null : new ListenCard(entry.Name, tracks);
    }

    /// <summary>The play buttons of those of these tracks that have an unsettled or rebuilt spot.</summary>
    internal static IReadOnlyList<ListenTrack> TracksOf(FinishedEntry entry, IEnumerable<ItemView> items, ClipPlayback playback) =>
        items
            .Where(i => i.FlaggedRegions.Count > 0 && !i.SoundsFine || i.Rebuilt is not null)
            .Select(i => new ListenTrack(
                $"{i.TrackNumber:00}  {i.Title}",
                playback.ClipsFor(entry.Disc, i, i.FlaggedRegions.Select(r => new ClipSpot(r.StartSector, r.LengthSectors))),
                entry.Disc,
                i.TrackNumber ?? 0)
            {
                IsProven = i.Rebuilt is not null && i.Verdict?.Kind == TrackVerdictKind.Matches,
            }
                .WithSections(entry, i, playback))
            .Where(t => t.Clips.Count > 0)
            .ToArray();

    /// <summary>Whether two cards show the same thing, so the one on screen can stay.</summary>
    internal static bool Same(ListenCard? a, ListenCard? b) =>
        a is null || b is null
            ? a is null && b is null
            : a.Name == b.Name && a.Tracks.Count == b.Tracks.Count
              && a.Tracks.Zip(b.Tracks).All(p => p.First.Heading == p.Second.Heading && p.First.IsProven == p.Second.IsProven && p.First.Clips.SequenceEqual(p.Second.Clips)
                  && ListenWords.SameSections(p.First, p.Second));
}
