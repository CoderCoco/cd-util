using System.ComponentModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A track with something to hear.</summary>
public sealed record ListenTrack(
    string Heading,
    IReadOnlyList<ClipViewModel> Clips,
    DiscIdentity Disc = default,
    int TrackNumber = 0) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The track's title, as its files are marked.</summary>
    public string Title { get; set; } = "";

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
    public string? SummaryText { get; set; }

    /// <summary>The same as a tag, where it is one: what is left to hear, what is guessed, or that all is rated.</summary>
    // @spec UI-468
    public CardTag? SummaryTag { get; set; }

    /// <summary>Whether the track was repaired and matches other rips, so there is nothing left to judge.</summary>
    public bool IsProven { get; init; }

    /// <summary>Whether the track was rebuilt.</summary>
    public bool IsRebuilt { get; init; }

    /// <summary>The track's number as the lists write it: "06".</summary>
    public string NumberText => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{TrackNumber:00}");

    /// <summary>That the files carry a damage mark; null where they carry none.</summary>
    // @spec UI-331
    public string? DamageText { get; set; }

    /// <summary>
    /// The tracks to show for <paramref name="now"/>, keeping each one already shown that has the same
    /// players, with its words brought up to date: building a track's players anew is slow.
    /// </summary>
    // @spec UI-683
    internal static IReadOnlyList<ListenTrack> Keeping(IReadOnlyList<ListenTrack> shown, IReadOnlyList<ListenTrack> now) =>
        now.Select(n =>
        {
            if (shown.FirstOrDefault(s => s.HasSamePlayers(n)) is not { } kept)
            {
                return n;
            }

            kept.TakeWords(n);
            return kept;
        }).ToArray();

    private bool HasSamePlayers(ListenTrack other) =>
        Disc == other.Disc && TrackNumber == other.TrackNumber && Heading == other.Heading
        && IsProven == other.IsProven && IsRebuilt == other.IsRebuilt
        && ReferenceEquals(Fold, other.Fold) && Marker == other.Marker
        && Clips.SequenceEqual(other.Clips) && RatedSections.SequenceEqual(other.RatedSections);

    private void TakeWords(ListenTrack newer)
    {
        if (Title != newer.Title)
        {
            Title = newer.Title;
            Raise(nameof(Title));
        }

        // The tag goes first: which of the two is shown hangs on whether there is one.
        if (SummaryTag != newer.SummaryTag)
        {
            SummaryTag = newer.SummaryTag;
            Raise(nameof(SummaryTag));
        }

        if (SummaryText != newer.SummaryText)
        {
            SummaryText = newer.SummaryText;
            Raise(nameof(SummaryText));
        }

        if (DamageText != newer.DamageText)
        {
            DamageText = newer.DamageText;
            Raise(nameof(DamageText));
        }
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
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

    /// <summary>
    /// The card to show for <paramref name="now"/>: the one already shown where its tracks all stay.
    /// </summary>
    // @spec UI-683
    internal static ListenCard? Keeping(ListenCard? shown, ListenCard? now)
    {
        if (shown is null || now is null)
        {
            return now;
        }

        var tracks = ListenTrack.Keeping(shown.Tracks, now.Tracks);
        return shown.Name == now.Name && tracks.SequenceEqual(shown.Tracks, ReferenceEqualityComparer.Instance)
            ? shown
            : now with { Tracks = tracks };
    }
}
