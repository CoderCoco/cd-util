using System.IO;
using CdUtil.Core.Contracts;
using TagLib;

namespace CdUtil.App.Media;

/// <summary>Reads tags, cover presence and duration without changing the file. Throws if unreadable.</summary>
// @spec COPY-030, NAME-051, NAME-055
public sealed class TagLibTagReader : ITagReader
{
    public Task<EmbeddedInfo> ReadAsync(string filePath, CancellationToken cancellationToken) =>
        Task.Run(() => Read(filePath), cancellationToken);

    private static EmbeddedInfo Read(string filePath)
    {
        try
        {
            using var file = AudioFileTags.Open(filePath);
            var tag = file.Tag;
            var id3v2 = file.GetTag(TagTypes.Id3v2, false) as TagLib.Id3v2.Tag;

            // Before ID3v2.4 "/" separates several names, and TagLib splits on it, which would
            // break a name such as AC/DC. Joining with it again gives the text in the file.
            var separator = id3v2 is { Version: < 4 } ? "/" : "; ";

            var fields = new TagFields(
                Text(tag.Title),
                Text(string.Join(separator, tag.Performers)),
                Text(string.Join(separator, tag.AlbumArtists)),
                Text(tag.Album),
                Number(tag.Track),
                Number(tag.TrackCount),
                Number(tag.Disc),
                Number(tag.DiscCount),
                Number(tag.Year),
                IsCompilation(file))
            {
                Genre = Text(tag.FirstGenre),
            };

            var duration = file.Properties?.Duration;
            return new EmbeddedInfo(
                fields,
                HasPicture(tag),
                duration > TimeSpan.Zero ? duration : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw AudioFileTags.Failure(filePath, error);
        }
    }

    internal static bool HasPicture(Tag tag) => tag.Pictures.Any(p => p.Type != PictureType.NotAPicture);

    internal static bool IsCompilation(TagLib.File file) =>
        file.GetTag(TagTypes.Id3v2, false) is TagLib.Id3v2.Tag { IsCompilation: true }
        || file.GetTag(TagTypes.Xiph, false) is TagLib.Ogg.XiphComment { IsCompilation: true }
        || file.GetTag(TagTypes.Apple, false) is TagLib.Mpeg4.AppleTag { IsCompilation: true };

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static int? Number(uint value) => value is 0 or > int.MaxValue ? null : (int)value;
}
