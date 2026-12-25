using System.IO;
using CdUtil.Core.Contracts;
using TagLib;

namespace CdUtil.App.Media;

/// <summary>
/// Writes tags into a local file or a <c>.part</c> copy. Returns false, leaving the file as it
/// was, when the format's tags cannot be written.
/// </summary>
// @spec NAME-136, NAME-137, NAME-059, NAME-070, NAME-071, NAME-072, NAME-073, NAME-074, NAME-077, NAME-078, NAME-079
public sealed class TagLibTagWriter : ITagWriter
{
    private const byte CarStereoVersion = 3;

    // A genre is written by name: some players show TagLib's numeric form as a number.
    static TagLibTagWriter() => TagLib.Id3v2.Tag.UseNumericGenres = false;

    public Task<bool> WriteAsync(string filePath, TagWriteRequest request, CancellationToken cancellationToken) =>
        Task.Run(() => Write(filePath, request, cancellationToken), cancellationToken);

    private static bool Write(string filePath, TagWriteRequest request, CancellationToken cancellationToken)
    {
        var extension = AudioFileTags.Extension(filePath);
        var shield = extension == "mp3" && request.Mode == TagWriteMode.FillEmptyFieldsOnly;
        try
        {
            if (shield)
                Id3v23FrameShield.Apply(filePath);
            try
            {
                return Save(filePath, extension, request, cancellationToken);
            }
            finally
            {
                if (shield)
                    Id3v23FrameShield.Remove(filePath);
            }
        }
        catch (Exception error) when (error is UnsupportedFormatException or CorruptFileException or NotSupportedException)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw AudioFileTags.Failure(filePath, error);
        }
    }

    private static bool Save(string filePath, string extension, TagWriteRequest request, CancellationToken cancellationToken)
    {
        using var file = AudioFileTags.Open(filePath);
        if (!file.Writeable)
            return false;

        cancellationToken.ThrowIfCancellationRequested();
        if (request.Mode == TagWriteMode.FillEmptyFieldsOnly)
        {
            if (Fill(file, extension, request))
                file.Save();
            return true;
        }

        if (request.Mode == TagWriteMode.DamageMarkOnly)
        {
            if (extension is not ("mp3" or "flac"))
                return false;
            MarkDamage(file, extension, request);
            file.Save();
            return true;
        }

        switch (extension)
        {
            case "mp3":
                ReplaceMp3(file, request);
                break;
            case "flac":
                ReplaceFlac(file, request);
                break;
            default:
                // The app encodes MP3 and FLAC only.
                return false;
        }

        file.Save();
        return true;
    }

    private static void ReplaceMp3(TagLib.File file, TagWriteRequest request)
    {
        file.RemoveTags(TagTypes.AllTags);

        var id3v2 = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, true);
        id3v2.Version = CarStereoVersion;
        Set(id3v2, request);
        id3v2.Comment = request.Fields.Comment;
        id3v2.IsCompilation = request.Fields.IsCompilation;
        foreach (var frame in id3v2.GetFrames<TagLib.Id3v2.TextInformationFrame>())
            frame.TextEncoding = StringType.UTF16;

        Set(file.GetTag(TagTypes.Id3v1, true), request with { FrontCoverJpeg = null });
    }

    private static void ReplaceFlac(TagLib.File file, TagWriteRequest request)
    {
        file.RemoveTags(TagTypes.AllTags);

        var comment = (TagLib.Ogg.XiphComment)file.GetTag(TagTypes.Xiph, true);
        Set(comment, request with { FrontCoverJpeg = null });
        SetComment(comment, request.Fields.Comment);
        comment.IsCompilation = request.Fields.IsCompilation;

        // FLAC keeps pictures in their own blocks, reached through the file's combined tag.
        if (request.FrontCoverJpeg is { } cover)
            file.Tag.Pictures = [FrontCover(cover)];
    }

    // Only the title's marker and the app's own comment change; a comment of the person's stays.
    private static void MarkDamage(TagLib.File file, string extension, TagWriteRequest request)
    {
        var note = request.Fields.Comment;
        if (extension == "flac")
        {
            var xiph = (TagLib.Ogg.XiphComment)file.GetTag(TagTypes.Xiph, true);
            if (xiph.Title is { } title)
                xiph.Title = Damage.Marked(title, request.TitleSuffix, request.Fields.Title ?? "");
            SetComment(xiph, note);
            return;
        }

        var id3v2 = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, true);
        if (id3v2.Title is { } name)
            id3v2.Title = Damage.Marked(name, request.TitleSuffix, request.Fields.Title ?? "");
        if (id3v2.Comment is null || Damage.IsOurComment(id3v2.Comment))
            id3v2.Comment = note;
        foreach (var frame in id3v2.GetFrames<TagLib.Id3v2.TextInformationFrame>())
            frame.TextEncoding = StringType.UTF16;

        if (file.GetTag(TagTypes.Id3v1, false) is { } id3v1)
        {
            // ID3v1 holds 30 characters, too few for the marker after a title or for the note.
            id3v1.Title = id3v2.Title;
            if (id3v1.Comment is null || Damage.IsOurComment(id3v1.Comment))
                id3v1.Comment = note;
        }
    }

    // COMMENT is the field players read; TagLib's own Comment property writes DESCRIPTION.
    private static void SetComment(TagLib.Ogg.XiphComment xiph, string? note)
    {
        foreach (var field in new[] { "DESCRIPTION", "COMMENT" })
        {
            var kept = (xiph.GetField(field) ?? []).Where(c => !Damage.IsOurComment(c)).ToArray();
            xiph.RemoveField(field);
            if (field == "COMMENT" && note is not null)
                kept = [.. kept, note];
            if (kept.Length > 0)
                xiph.SetField(field, kept);
        }
    }

    private static void Set(Tag tag, TagWriteRequest request)
    {
        var fields = request.Fields;
        tag.Title = fields.Title;
        tag.Performers = Names(fields.Artist);
        tag.AlbumArtists = Names(fields.AlbumArtist);
        tag.Album = fields.Album;
        tag.Track = Number(fields.TrackNumber);
        tag.TrackCount = fields.TrackNumber is null ? 0 : Number(fields.TrackTotal);
        tag.Disc = Number(fields.DiscNumber);
        tag.DiscCount = fields.DiscNumber is null ? 0 : Number(fields.DiscTotal);
        tag.Year = Number(fields.Year);
        // @spec NAME-174
        tag.Genres = Names(fields.Genre);
        if (request.FrontCoverJpeg is { } cover)
            tag.Pictures = [FrontCover(cover)];
    }

    /// <summary>Adds what the file lacks. True when there was something to add.</summary>
    private static bool Fill(TagLib.File file, string extension, TagWriteRequest request)
    {
        var fields = request.Fields;
        var present = file.Tag;
        var onDisk = file.TagTypesOnDisk;

        // An MP3 is added to through its ID3v2 tag alone, which keeps the version it came with.
        // TagLib has already carried any ID3v1 values into a tag it creates.
        var target = present;
        if (extension == "mp3")
        {
            var id3v2 = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, true);
            if (!onDisk.HasFlag(TagTypes.Id3v2))
                id3v2.Version = CarStereoVersion;
            target = id3v2;
        }
        else if (extension == "flac")
        {
            target = file.GetTag(TagTypes.Xiph, true);
        }

        var changed = false;
        void Add(bool empty, bool offered, Action write)
        {
            if (!empty || !offered)
                return;
            write();
            changed = true;
        }

        Add(Blank(present.Title), !Blank(fields.Title), () => target.Title = fields.Title);
        Add(present.Performers.All(Blank), !Blank(fields.Artist), () => target.Performers = Names(fields.Artist));
        Add(present.AlbumArtists.All(Blank), !Blank(fields.AlbumArtist), () => target.AlbumArtists = Names(fields.AlbumArtist));
        Add(Blank(present.Album), !Blank(fields.Album), () => target.Album = fields.Album);
        Add(present.Year == 0, fields.Year > 0, () => target.Year = Number(fields.Year));
        Add(present.Genres.All(Blank), !Blank(fields.Genre), () => target.Genres = Names(fields.Genre));

        // A total is written only beside a number. Number and total share one ID3 frame, so a
        // new ID3v2 tag is given both together.
        var track = present.Track != 0 ? present.Track : Number(fields.TrackNumber);
        var trackCount = present.TrackCount != 0 ? present.TrackCount : Number(fields.TrackTotal);
        Add(present.Track == 0, fields.TrackNumber > 0, () => target.Track = track);
        Add(present.TrackCount == 0, track != 0 && fields.TrackTotal > 0, () =>
        {
            target.Track = track;
            target.TrackCount = trackCount;
        });
        var disc = present.Disc != 0 ? present.Disc : Number(fields.DiscNumber);
        var discCount = present.DiscCount != 0 ? present.DiscCount : Number(fields.DiscTotal);
        Add(present.Disc == 0, fields.DiscNumber > 0, () => target.Disc = disc);
        Add(present.DiscCount == 0, disc != 0 && fields.DiscTotal > 0, () =>
        {
            target.Disc = disc;
            target.DiscCount = discCount;
        });

        var cover = request.FrontCoverJpeg;
        Add(!TagLibTagReader.HasPicture(present), cover is not null,
            () => (extension == "flac" ? present : target).Pictures = [FrontCover(cover!)]);

        if (fields.IsCompilation && !TagLibTagReader.IsCompilation(file))
        {
            var kind = extension switch { "mp3" => TagTypes.Id3v2, "flac" => TagTypes.Xiph, _ => TagTypes.Apple };
            switch (file.GetTag(kind, false))
            {
                case TagLib.Id3v2.Tag id3:
                    id3.IsCompilation = changed = true;
                    break;
                case TagLib.Ogg.XiphComment xiph:
                    xiph.IsCompilation = changed = true;
                    break;
                case TagLib.Mpeg4.AppleTag apple:
                    apple.IsCompilation = changed = true;
                    break;
            }
        }

        // TagLib holds an empty ID3v1 tag for every MP3; it must not appear in a file without one.
        if (extension == "mp3" && !onDisk.HasFlag(TagTypes.Id3v1))
            file.RemoveTags(TagTypes.Id3v1);

        return changed;
    }

    private static Picture FrontCover(byte[] jpeg) => new(new ByteVector(jpeg))
    {
        Type = PictureType.FrontCover,
        MimeType = "image/jpeg",
        Description = string.Empty,
    };

    private static string[] Names(string? name) => Blank(name) ? [] : [name!];

    private static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);

    private static uint Number(int? value) => value > 0 ? (uint)value : 0;
}
