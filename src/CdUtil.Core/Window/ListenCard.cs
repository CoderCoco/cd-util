using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One track with something to hear, and its play buttons.</summary>
/// <summary>A track with something to hear; <see cref="OffersSoundsFine"/> is set only in the Problems list.</summary>
public sealed record ListenTrack(
    string Heading,
    IReadOnlyList<ClipViewModel> Clips,
    DiscIdentity Disc = default,
    int TrackNumber = 0,
    bool OffersSoundsFine = false)
{
    /// <summary>The same clips as the Problems list shows them, each with what was said of it.</summary>
    public IReadOnlyList<ListenSection> Sections { get; init; } = Array.Empty<ListenSection>();

    /// <summary>The track's title, as its files are marked.</summary>
    public string Title { get; init; } = "";

    /// <summary>The track's sections, each to be heard and rated.</summary>
    // @spec UI-314
    public IReadOnlyList<SectionViewModel> RatedSections { get; init; } = Array.Empty<SectionViewModel>();

    /// <summary>What is left to hear, or what is wrong, in a few words.</summary>
    // @spec UI-330
    public string? SummaryText { get; init; }

    /// <summary>The same as a tag, where it is one: what is left to hear, what is guessed, or that all is rated.</summary>
    // @spec UI-468
    public CardTag? SummaryTag { get; init; }

    /// <summary>Whether the track was rebuilt.</summary>
    public bool IsRebuilt { get; init; }

    /// <summary>The track's number as the lists write it: "06".</summary>
    public string NumberText => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{TrackNumber:00}");

    /// <summary>That the files carry a damage mark; null where they carry none.</summary>
    // @spec UI-331
    public string? DamageText { get; init; }

    /// <summary>The words of the button for the track as a whole.</summary>
    // @spec UI-298
    public string FineText => Sections.Count(s => s.CanJudge) > 1 ? "All sounds fine" : "Sounds fine";
}

/// <summary>
/// One clip of a listed track, the stretch of the track its spots cover, and whether the person has
/// said it sounds fine, or not; null where nothing has been said.
/// </summary>
public sealed record ListenSection(
    ClipViewModel Clip,
    DiscIdentity Disc,
    int TrackNumber,
    int StartSector,
    int LengthSectors,
    bool CanJudge,
    bool? Fine)
{
    public bool IsFine => Fine == true;
    public bool IsNotFine => Fine == false;
    public string FineText => IsFine ? "✓ Sounds fine" : "Sounds fine";
    public string NotFineText => IsNotFine ? "✕ Not fine" : "Not fine";
}

/// <summary>A finished disc's unsettled spots, ready to play.</summary>
public sealed record ListenCard(string Name, IReadOnlyList<ListenTrack> Tracks)
{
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
                .WithSections(entry, i, playback))
            .Where(t => t.Clips.Count > 0)
            .ToArray();

    /// <summary>Whether two cards show the same thing, so the one on screen can stay.</summary>
    internal static bool Same(ListenCard? a, ListenCard? b) =>
        a is null || b is null
            ? a is null && b is null
            : a.Name == b.Name && a.Tracks.Count == b.Tracks.Count
              && a.Tracks.Zip(b.Tracks).All(p => p.First.Heading == p.Second.Heading && p.First.Clips.SequenceEqual(p.Second.Clips)
                  && ListenWords.SameSections(p.First, p.Second));
}
