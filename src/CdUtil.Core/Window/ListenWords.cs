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
            Title = item.Mark is { } mark ? Damage.Marked(item.Title, Damage.Renames(mark.Sectors)) : item.Title,
            RatedSections = sections,
            SummaryText = Summary(item, sections),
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

        var left = sections.Count(s => s.Rated.Any(r => r.Said is null));
        var guessed = Damage.Sectors(item.FlaggedRegions, item.Verdict, item.SoundsFine);
        return left == 0 ? (sections.Count == 1 ? "rated" : "all sections rated")
            : sections.Count == 1 && guessed > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Ceiling(guessed / 75.0)} s of guessed audio")
            : string.Create(CultureInfo.InvariantCulture, $"{left} {(left == 1 ? "section" : "sections")} to hear");
    }

    // @spec UI-331
    public static string? DamageNote(DamageMark? mark) => mark is not { Sectors: > 0 } ? null
        : Damage.Renames(mark.Sectors)
            ? $"A damage note and \"{Damage.Suffix.Trim()}\" are on this song's files. Rating every section 1 takes them off."
            : "A damage note is on this song's files. Rating every section 1 takes it off.";

    /// <summary>Whether two listed tracks say the same of their sections.</summary>
    public static bool SameSections(ListenTrack a, ListenTrack b) =>
        a.Title == b.Title && a.SummaryText == b.SummaryText && a.DamageText == b.DamageText
        && a.RatedSections.SequenceEqual(b.RatedSections);
}
