using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>What goes into the tags of one file under a naming result.</summary>
internal static class TagPlan
{
    public static string PlaceholderTitle(int number) => "Track " + number.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>
    /// The number and title a result gives the file of the audio-file part at
    /// <paramref name="position"/> (from 0) in file order; its own name where the result has none.
    /// </summary>
    // @spec NAME-085
    public static GivenName Given(NamingResult result, int position, string discPath)
        => position < result.Tracks.Count
            ? new GivenName(result.Tracks[position].Number, result.Tracks[position].Title)
            : new GivenName(position + 1, NameRules.FileTitle(discPath));

    /// <summary>
    /// A result typed by the person with no artist: "Unknown Artist" names the folder only.
    /// </summary>
    // @spec NAME-087
    private static string? TagArtist(NamingResult result)
        => result is { Source: NamingSource.ByPerson, ReleaseId: null, AlbumArtist: NameRules.UnknownArtist }
            ? null
            : result.AlbumArtist;

    /// <summary>Tags of a ripped track; a null result means the placeholder names.</summary>
    // @spec NAME-072, NAME-077
    public static TagFields Ripped(NamingResult? result, int number, int trackCount, DateTimeOffset firstInserted)
    {
        if (result is null)
        {
            var album = "Unknown Album (" + firstInserted.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")";
            return new TagFields(PlaceholderTitle(number), null, null, album, number, trackCount, null, null, null, false);
        }

        var track = result.Tracks.FirstOrDefault(t => t.Number == number);
        var albumArtist = TagArtist(result);
        return new TagFields(
            track?.Title ?? PlaceholderTitle(number),
            track?.Artist ?? albumArtist,
            albumArtist,
            result.AlbumTitle,
            number,
            result.Tracks.Count,
            result.DiscNumber,
            result.DiscCount,
            result.Year,
            albumArtist == NameRules.VariousArtists)
        {
            Genre = track?.Genre,
        };
    }

    /// <summary>
    /// What is offered to the copied file at <paramref name="position"/> (from 0) in file order.
    /// With no release ("Use this name anyway") no title is offered.
    /// </summary>
    // @spec NAME-056, NAME-058, NAME-072
    public static TagFields Copied(NamingResult result, int position)
    {
        var track = position < result.Tracks.Count ? result.Tracks[position] : null;
        var albumArtist = TagArtist(result);
        var fromRelease = result.ReleaseId is not null;
        return new TagFields(
            fromRelease ? track?.Title : null,
            (fromRelease ? track?.Artist : null) ?? albumArtist,
            albumArtist,
            result.AlbumTitle,
            track?.Number,
            result.Tracks.Count,
            result.DiscNumber,
            result.DiscCount,
            result.Year,
            albumArtist == NameRules.VariousArtists)
        {
            Genre = fromRelease ? track?.Genre : null,
        };
    }

    // @spec NAME-073, NAME-074
    public static int CoverLimit(string path)
        => path.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) ? 1200 : 600;
}
