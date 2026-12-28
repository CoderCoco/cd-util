using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What a listed track says of itself beside its sections.</summary>
internal static class ListenWords
{
    /// <summary>The track with its sections, and what is said of them.</summary>
    // @spec UI-314
    public static ListenTrack WithSections(this ListenTrack track, FinishedEntry entry, ItemView item, ClipPlayback playback)
    {
        var sections = playback.Sections.SectionsFor(entry.Disc, entry.Name, item);
        return track with
        {
            Title = item.Title + Damage.SuffixOf(item.Mark),
            RatedSections = sections,
            Fold = playback.Sections.FoldFor(entry.Disc, track.TrackNumber, sections),
            Marker = playback.Sections.MarkerFor(entry.Disc, item, sections),
            SummaryText = Summary(item, sections),
            SummaryTag = TagOf(item, sections),
            IsRebuilt = item.Rebuilt is not null,
            DamageText = DamageNote(item.Mark),
        };
    }

    // @spec UI-330
    public static string? Summary(ItemView item, IReadOnlyList<SectionViewModel> sections)
    {
        if (item.Rebuilt is { } rebuilt)
        {
            var places = rebuilt.Places.Count;
            return string.Create(
                CultureInfo.InvariantCulture, $"repaired: {places} {(places == 1 ? "place" : "places")} · {RipWords.Row(item)}");
        }

        if (sections.Count == 0)
        {
            return null;
        }

        if (sections[0].Kind == SectionKind.WholeTrack)
        {
            return "does not match other rips · no spot to point at";
        }

        var left = LeftOf(sections);
        var guessed = GuessedOf(item);
        return sections.Count == 1 && guessed > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Ceiling(guessed / 75.0)} s of guessed audio")
            : left == 0 ? (sections.Count == 1 ? "rated" : "all sections rated")
            : string.Create(CultureInfo.InvariantCulture, $"{left} {(left == 1 ? "section" : "sections")} to hear");
    }

    /// <summary>The summary as a tag; null where it is words of their own colour.</summary>
    // @spec UI-468, UI-547
    private static CardTag? TagOf(ItemView item, IReadOnlyList<SectionViewModel> sections)
    {
        if (sections.Count > 0 && RipWords.IsSlight(item))
        {
            return Standings.Tag(Standing.BarelyThere);
        }

        if (item.Rebuilt is not null || sections.Count == 0 || sections[0].Kind == SectionKind.WholeTrack)
        {
            return null;
        }

        var summary = Summary(item, sections)!;
        if (sections.Count == 1 && GuessedOf(item) > 0)
        {
            return new CardTag(summary, CardTone.Problem);
        }

        if (LeftOf(sections) > 0)
        {
            return new CardTag(summary, CardTone.Attention);
        }

        // The colour of the worst rating.
        var worst = sections.SelectMany(s => s.Rated).MaxBy(r => r.Rating)!;
        return new CardTag(summary, worst.Tone) { Rating = worst.Rating };
    }

    // @spec UI-470
    private static int LeftOf(IReadOnlyList<SectionViewModel> sections) => sections.Count(s => s.Rated.Any(r => r.Rating is null));

    private static int GuessedOf(ItemView item) => Damage.Sectors(
        SectionRatings.Unsettled(item.FlaggedRegions, item.Heard, item.Splits), item.Verdict, item.SoundsFine);

    // @spec UI-331
    public static string? DamageNote(DamageMark? mark) => Damage.NoteOf(mark) is null ? null
        // @spec UI-545
        : mark is { Slight: true }
            ? "A note of slight defects, nothing major, is on this song's files, and its name is unchanged. Rating every section 1 takes it off."
        : Damage.SuffixOf(mark) is { Length: > 0 } suffix
            ? $"A damage note and \"{suffix.Trim()}\" are on this song's files. Rating every section 1 takes them off."
            : "A damage note is on this song's files. Rating every section 1 takes it off.";

    /// <summary>Whether two listed tracks say the same of their sections.</summary>
    public static bool SameSections(ListenTrack a, ListenTrack b) =>
        a.Title == b.Title && a.SummaryText == b.SummaryText && a.SummaryTag == b.SummaryTag && a.DamageText == b.DamageText
        && a.RatedSections.SequenceEqual(b.RatedSections) && a.Marker == b.Marker;
}
