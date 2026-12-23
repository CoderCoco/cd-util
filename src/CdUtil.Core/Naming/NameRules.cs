using System.Globalization;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>The pure rules of naming: comparing names, ordering files, choosing releases.</summary>
internal static class NameRules
{
    public const string VariousArtists = "Various Artists";
    public const string UnknownArtist = "Unknown Artist";
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloseTolerance = TimeSpan.FromSeconds(2);

    private const int FewestToName = 3;

    // @spec NAME-025
    public static string Normalise(string? name)
    {
        var folded = new StringBuilder();
        foreach (var c in (name ?? string.Empty).ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                folded.Append(c);
            }
        }

        var text = folded.ToString().Replace("&", " and ").TrimStart();
        if (text.StartsWith("the", StringComparison.Ordinal) && (text.Length == 3 || !char.IsLetterOrDigit(text[3])))
        {
            text = text[3..];
        }

        return new string(text.Where(char.IsLetterOrDigit).ToArray()).Normalize(NormalizationForm.FormC);
    }

    public static bool Same(string? one, string? other) => Normalise(one) == Normalise(other);

    public static string AlbumArtist(MbRelease release) => release.IsVariousArtists ? VariousArtists : release.Artist;

    public static int? Year(MbRelease release)
        => release.Date is { Length: >= 4 } date && int.TryParse(date[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            ? year
            : null;

    /// <summary>Earliest dated with cover art, else earliest dated; undated count as latest.</summary>
    // @spec NAME-026
    public static MbRelease Preferred(IEnumerable<MbRelease> releases)
        => releases
            .OrderBy(r => r.HasCoverArt ? 0 : 1)
            .ThenBy(r => r.Date is null ? 1 : 0)
            .ThenBy(r => r.Date, StringComparer.Ordinal)
            .First();

    /// <summary>True when the medium has these tracks: same count, each length within 5 seconds.</summary>
    // @spec NAME-030, NAME-055
    public static bool Fits(MbMedium medium, IReadOnlyList<TimeSpan?> lengths)
        => Fits(medium, lengths, Tolerance);

    /// <summary>
    /// The disc of a release whose every track is within 2 seconds of these, close enough to
    /// name a disc with nothing else to go on; null when none is, a length is unknown, or the
    /// disc has too few tracks for their lengths to tell one album from another.
    /// </summary>
    // @spec NAME-120
    public static MbMedium? CloseMedium(MbRelease release, IReadOnlyList<TimeSpan?> lengths)
        => lengths.Count < FewestToName || lengths.Any(l => l is null)
            ? null
            : release.Media.FirstOrDefault(m => Fits(m, lengths, CloseTolerance));

    private static bool Fits(MbMedium medium, IReadOnlyList<TimeSpan?> lengths, TimeSpan tolerance)
        => medium.Tracks.Count == lengths.Count
           && medium.Tracks.Zip(lengths).All(pair =>
               pair.Second is not { } ours
               || (pair.First.Length is { } theirs && (theirs - ours).Duration() <= tolerance));

    /// <summary>The medium of a release that is this disc, as nearly as can be told.</summary>
    public static MbMedium? MediumFor(MbRelease release, IReadOnlyList<TimeSpan?> lengths)
    {
        // A medium carrying the looked-up disc ID wins among equals.
        var media = release.Media.OrderBy(m => m.HasLookedUpDiscId ? 0 : 1).ToList();
        return media.FirstOrDefault(m => Fits(m, lengths))
               ?? media.FirstOrDefault(m => m.Tracks.Count == lengths.Count)
               ?? media.FirstOrDefault();
    }

    /// <summary>
    /// True when the two releases have the same album artist and, on the medium carrying the
    /// looked-up disc ID, the same track titles in the same order as the one-disc release.
    /// </summary>
    // @spec NAME-093, NAME-094
    public static bool SameDisc(MbRelease set, MbRelease single)
    {
        var titles = single.Media[0].Tracks.Select(t => Normalise(t.Title)).ToList();
        return titles.Count > 0
               && Same(AlbumArtist(set), AlbumArtist(single))
               && set.Media.Any(m => m.HasLookedUpDiscId && m.Tracks.Select(t => Normalise(t.Title)).SequenceEqual(titles));
    }

    public static IReadOnlyList<TocTrack> AudioTracks(DiscDescription description)
        => description.TableOfContents.Value?.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList()
           ?? new List<TocTrack>();

    public static string FileTitle(string discPath)
        => Path.GetFileNameWithoutExtension(discPath[(discPath.LastIndexOf('\\') + 1)..]);

    /// <summary>Full relative path, ignoring case, runs of digits compared by value.</summary>
    // @spec NAME-048
    public static int CompareFileOrder(string one, string other)
    {
        int i = 0, j = 0;
        while (i < one.Length && j < other.Length)
        {
            if (char.IsAsciiDigit(one[i]) && char.IsAsciiDigit(other[j]))
            {
                var a = Digits(one, ref i);
                var b = Digits(other, ref j);
                var byValue = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (byValue != 0)
                {
                    return byValue;
                }

                continue;
            }

            var byChar = char.ToUpperInvariant(one[i]).CompareTo(char.ToUpperInvariant(other[j]));
            if (byChar != 0)
            {
                return byChar;
            }

            i++;
            j++;
        }

        var byRest = (one.Length - i).CompareTo(other.Length - j);
        return byRest != 0 ? byRest : string.CompareOrdinal(one, other);
    }

    // A run of digits without its leading zeros.
    private static string Digits(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && char.IsAsciiDigit(text[at]))
        {
            at++;
        }

        return text[start..at].TrimStart('0');
    }
}
