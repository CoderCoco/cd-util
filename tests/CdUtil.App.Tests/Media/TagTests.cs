using System.IO;
using System.Text;
using CdUtil.App.Media;
using CdUtil.Core.Contracts;
using NAudio.Wave;
using TagLib;
using File = System.IO.File;

namespace CdUtil.App.Tests.Media;

// @spec NAME-059, NAME-070, NAME-071, NAME-072, NAME-073, NAME-074, NAME-077, NAME-078, NAME-079, COPY-030
public sealed class TagTests : IDisposable
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 0xFF, 0xD9];

    private static readonly TagFields Full = new(
        "Jóga ✓", "AC/DC", "Sigur Rós", "Ágætis byrjun", 3, 10, 1, 2, 1999, false);

    private static readonly TagFields None = new(null, null, null, null, null, null, null, null, null, false);

    private readonly TempFolder _folder = new();
    private readonly TagLibTagWriter _writer = new();
    private readonly TagLibTagReader _reader = new();

    public void Dispose() => _folder.Dispose();

    private Task<bool> Encoded(string path, TagFields fields, byte[]? cover = null) =>
        _writer.WriteAsync(path, new(fields, cover, TagWriteMode.EncodedByApp), default);

    private Task<bool> Fill(string path, TagFields fields, byte[]? cover = null) =>
        _writer.WriteAsync(path, new(fields, cover, TagWriteMode.FillEmptyFieldsOnly), default);

    private Task<EmbeddedInfo> Read(string path) => _reader.ReadAsync(path, default);

    private static int Id3v2Version(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Encoding.ASCII.GetString(bytes, 0, 3) == "ID3" ? bytes[3] : 0;
    }

    private static bool HasId3v1(string path) =>
        Encoding.ASCII.GetString(File.ReadAllBytes(path)[^128..^125]) == "TAG";

    /// <summary>The ID3v2.3 frames as on disk: identifier and body.</summary>
    private static List<(string Id, byte[] Body)> Frames(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var end = 10 + (bytes[6] << 21 | bytes[7] << 14 | bytes[8] << 7 | bytes[9]);
        var frames = new List<(string, byte[])>();
        for (var at = 10; at + 10 <= end && bytes[at] != 0;)
        {
            var size = bytes[at + 4] << 24 | bytes[at + 5] << 16 | bytes[at + 6] << 8 | bytes[at + 7];
            frames.Add((Encoding.ASCII.GetString(bytes, at, 4), bytes[(at + 10)..(at + 10 + size)]));
            at += 10 + size;
        }

        return frames;
    }

    [Theory]
    [InlineData("track.mp3")]
    [InlineData("track.mp3.part")]
    public async Task Encoded_mp3_gets_id3v23_utf16_and_id3v1(string name)
    {
        var path = await MediaTestData.Mp3(_folder, name);

        Assert.True(await Encoded(path, Full, Jpeg));

        Assert.Equal(3, Id3v2Version(path));
        Assert.True(HasId3v1(path));
        var frames = Frames(path);
        var text = frames.Where(f => f.Id.StartsWith('T')).ToList();
        Assert.All(text, f => Assert.Equal(1, f.Body[0])); // 1 = UTF-16 with byte order mark
        foreach (var id in new[] { "TIT2", "TPE1", "TPE2", "TALB", "TRCK", "TPOS", "TYER" })
            Assert.Contains(text, f => f.Id == id);
        Assert.DoesNotContain(frames, f => f.Id == "TDRC");
        Assert.Single(frames, f => f.Id == "APIC");

        var info = await Read(path);
        Assert.Equal(Full, info.Fields);
        Assert.True(info.HasCover);
        Assert.InRange(info.Duration!.Value.TotalSeconds, 0.9, 1.2);

        using var file = TagLib.File.Create(path, "taglib/mp3", ReadStyle.Average);
        var picture = Assert.Single(file.Tag.Pictures);
        Assert.Equal(PictureType.FrontCover, picture.Type);
        Assert.Equal("image/jpeg", picture.MimeType);
        Assert.Equal(Jpeg, picture.Data.Data);
        Assert.Equal("Ágætis byrjun", file.GetTag(TagTypes.Id3v1).Album);
        Assert.Equal(3u, file.GetTag(TagTypes.Id3v1).Track);
    }

    [Fact]
    public async Task Encoded_flac_gets_vorbis_comments_and_one_front_cover()
    {
        var path = await MediaTestData.Flac(_folder);
        var fields = Full with { IsCompilation = true };

        Assert.True(await Encoded(path, fields, Jpeg));
        Assert.True(await Encoded(path, fields, Jpeg)); // writing again adds nothing twice

        using (var file = TagLib.File.Create(path))
        {
            Assert.Equal(TagTypes.Xiph, file.TagTypesOnDisk & ~TagTypes.FlacMetadata);
            var comment = (TagLib.Ogg.XiphComment)file.GetTag(TagTypes.Xiph);
            Assert.Equal("Jóga ✓", comment.GetFirstField("TITLE"));
            Assert.Equal("AC/DC", comment.GetFirstField("ARTIST"));
            Assert.Equal("Sigur Rós", comment.GetFirstField("ALBUMARTIST"));
            Assert.Equal("1999", comment.GetFirstField("DATE"));
            Assert.Equal("1", comment.GetFirstField("COMPILATION"));
            Assert.Equal(PictureType.FrontCover, Assert.Single(file.Tag.Pictures).Type);
        }

        var info = await Read(path);
        Assert.Equal(fields, info.Fields);
        Assert.True(info.HasCover);

        // The audio is untouched by tagging.
        var decoded = new MemoryStream();
        using (var input = File.OpenRead(path))
            await new CueToolsFlacEncoder().DecodeAsync(input, decoded, default);
        Assert.Equal(MediaTestData.Pcm("noise", 44100), decoded.ToArray());
    }

    [Theory]
    [InlineData("track.mp3")]
    [InlineData("track.flac")]
    public async Task Encoded_mode_replaces_everything_with_the_request(string name)
    {
        var path = name.EndsWith("mp3") ? await MediaTestData.Mp3(_folder, name) : await MediaTestData.Flac(_folder, name);
        await Encoded(path, Full, Jpeg);

        Assert.True(await Encoded(path, None with { Title = "Track 01" }));

        var info = await Read(path);
        Assert.Equal(None with { Title = "Track 01" }, info.Fields);
        Assert.False(info.HasCover);
    }

    [Fact]
    public async Task Fill_adds_only_what_is_missing_and_keeps_other_frames()
    {
        var path = await MediaTestData.Mp3(_folder);
        using (var file = TagLib.File.Create(path))
        {
            file.RemoveTags(TagTypes.AllTags);
            var tag = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, true);
            tag.Version = 3;
            tag.Title = "Mine";
            tag.Track = 7;
            tag.AddFrame(new TagLib.Id3v2.UserTextInformationFrame("MYNOTE") { Text = ["keep"] });
            var secret = new TagLib.Id3v2.PrivateFrame("owner") { PrivateData = new ByteVector(new byte[] { 9, 8 }) };
            tag.AddFrame(secret);
            file.RemoveTags(TagTypes.Id3v1);
            file.Save();
        }

        var before = Frames(path).Select(f => f.Id).ToList();

        Assert.True(await Fill(path, Full, Jpeg));

        Assert.Equal(3, Id3v2Version(path));
        Assert.False(HasId3v1(path));
        var after = Frames(path);
        Assert.All(before, id => Assert.Contains(after, f => f.Id == id));
        var info = await Read(path);
        Assert.Equal(Full with { Title = "Mine", TrackNumber = 7 }, info.Fields);
        Assert.True(info.HasCover);
    }

    [Fact]
    public async Task Fill_keeps_the_id3v23_frames_TagLib_would_drop()
    {
        var path = await MediaTestData.Mp3(_folder);
        var audio = File.ReadAllBytes(path);
        var frames = new[] { "EQUA", "RVAD", "TRDA", "TSIZ" }
            .SelectMany(id => Encoding.ASCII.GetBytes(id).Concat(new byte[] { 0, 0, 0, 4, 0, 0, 0, (byte)'a', (byte)'b', (byte)'c' }))
            .ToArray();
        var header = new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, (byte)frames.Length };
        File.WriteAllBytes(path, [.. header, .. frames, .. audio]);
        var before = File.ReadAllBytes(path);

        Assert.True(await Fill(path, None));
        Assert.Equal(before, File.ReadAllBytes(path));

        Assert.True(await Fill(path, Full));

        var after = Frames(path);
        foreach (var id in new[] { "EQUA", "RVAD", "TRDA", "TSIZ" })
            Assert.Equal(new byte[] { 0, (byte)'a', (byte)'b', (byte)'c' }, Assert.Single(after, f => f.Id == id).Body);
        Assert.Contains(after, f => f.Id == "TIT2");
    }

    [Fact]
    public async Task Fill_keeps_an_id3v24_tag_in_its_version()
    {
        var path = await MediaTestData.Mp3(_folder);
        using (var file = TagLib.File.Create(path))
        {
            var tag = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, true);
            tag.Version = 4;
            tag.Title = "Mine";
            file.Save();
        }

        Assert.True(await Fill(path, Full));

        Assert.Equal(4, Id3v2Version(path));
        Assert.Equal("Mine", (await Read(path)).Fields.Title);
        Assert.Equal(1999, (await Read(path)).Fields.Year);
    }

    [Fact]
    public async Task Fill_gives_a_file_without_id3v2_a_v23_tag_and_leaves_its_values()
    {
        var path = await MediaTestData.Mp3(_folder);
        using (var file = TagLib.File.Create(path))
        {
            file.RemoveTags(TagTypes.AllTags);
            var old = file.GetTag(TagTypes.Id3v1, true);
            old.Title = "Old title";
            file.RemoveTags(TagTypes.Id3v2);
            file.Save();
        }

        Assert.Equal(0, Id3v2Version(path));

        Assert.True(await Fill(path, Full));

        Assert.Equal(3, Id3v2Version(path));
        Assert.True(HasId3v1(path));
        Assert.Equal(Full with { Title = "Old title" }, (await Read(path)).Fields);
        using var written = TagLib.File.Create(path);
        Assert.Equal("Old title", written.GetTag(TagTypes.Id3v2).Title);
    }

    [Theory]
    [InlineData("track.mp3")]
    [InlineData("track.flac")]
    public async Task Fill_with_nothing_missing_leaves_the_file_byte_for_byte(string name)
    {
        var path = name.EndsWith("mp3") ? await MediaTestData.Mp3(_folder, name) : await MediaTestData.Flac(_folder, name);
        await Encoded(path, Full, Jpeg);
        var before = File.ReadAllBytes(path);

        Assert.True(await Fill(path, Full with { Title = "Other", Year = 2001 }, [0xFF, 0xD8, 5, 0xFF, 0xD9]));

        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("song.flac")]
    [InlineData("song.flac.part")]
    [InlineData("song.wav")]
    public async Task Fill_works_on_other_copied_files(string name)
    {
        string path;
        if (name.Contains("wav"))
        {
            path = _folder.File(name);
            using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
            writer.Write(MediaTestData.Pcm("sine", 4410));
        }
        else
        {
            path = await MediaTestData.Flac(_folder, name);
        }

        Assert.True(await Fill(path, Full, name.Contains("flac") ? Jpeg : null));

        var copy = name.EndsWith(".part") ? _folder.File("readback.flac") : path;
        if (copy != path)
            File.Copy(path, copy);
        var info = await Read(copy);
        Assert.Equal("Jóga ✓", info.Fields.Title);
        Assert.Equal("Ágætis byrjun", info.Fields.Album);
        Assert.Equal(name.Contains("flac"), info.HasCover);
    }

    [Theory]
    [InlineData("noise.xyz")]
    [InlineData("broken.mp3")]
    [InlineData("broken.flac.part")]
    [InlineData("noextension")]
    public async Task Formats_that_cannot_be_tagged_are_left_alone(string name)
    {
        var path = _folder.File(name);
        var content = Encoding.ASCII.GetBytes("this is not audio");
        File.WriteAllBytes(path, content);

        Assert.False(await Fill(path, Full));
        Assert.False(await Encoded(path, Full));

        Assert.Equal(content, File.ReadAllBytes(path));
        await Assert.ThrowsAnyAsync<Exception>(() => Read(path));
    }

    [Fact]
    public async Task Untagged_file_reads_as_blank_fields()
    {
        var info = await Read(await MediaTestData.Mp3(_folder));

        Assert.Equal(None, info.Fields);
        Assert.False(info.HasCover);
        Assert.NotNull(info.Duration);
    }

    [Fact]
    public async Task Missing_file_is_reported_as_a_file_failure()
    {
        var failure = await Assert.ThrowsAsync<FileSystemException>(() => Fill(_folder.File("gone.mp3"), Full));

        Assert.Equal(FileFailureKind.Other, failure.Kind);
    }

    // @spec NAME-136
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    public async Task A_damage_mark_goes_on_and_comes_off_leaving_the_other_tags(string extension)
    {
        var path = extension == "mp3" ? await MediaTestData.Mp3(_folder) : await MediaTestData.Flac(_folder);
        await Encoded(path, Full, Jpeg);
        Task<bool> Mark(string suffix, string? comment) => _writer.WriteAsync(
            path, new(None with { Title = Full.Title, Comment = comment }, null, TagWriteMode.DamageMarkOnly, suffix), default);

        await Mark(Damage.Unrated, Damage.Comment(900));
        await Mark(Damage.Ruined, Damage.Comment(900));

        using (var marked = TagLib.File.Create(path))
        {
            Assert.Equal(Full.Title + Damage.Ruined, marked.Tag.Title);
            Assert.Equal(Damage.Comment(900), marked.Tag.Comment);
            Assert.Equal(Full.Album, marked.Tag.Album);
            Assert.Single(marked.Tag.Pictures);
        }

        await Mark("", null);

        using var cleared = TagLib.File.Create(path);
        Assert.Equal(Full.Title, cleared.Tag.Title);
        Assert.True(string.IsNullOrEmpty(cleared.Tag.Comment));
        Assert.Equal(Full.Album, cleared.Tag.Album);
        Assert.Equal((uint)Full.TrackNumber!.Value, cleared.Tag.Track);
        Assert.Single(cleared.Tag.Pictures);
    }

    // @spec NAME-174
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    public async Task A_genre_is_written_by_name_and_read_back(string extension)
    {
        var path = extension == "mp3" ? await MediaTestData.Mp3(_folder) : await MediaTestData.Flac(_folder);

        await Encoded(path, Full with { Genre = "Country" });

        Assert.Equal("Country", (await Read(path)).Fields.Genre);
        if (extension == "mp3")
        {
            var frame = Assert.Single(Frames(path), f => f.Id == "TCON");
            Assert.Contains("Country", Encoding.Unicode.GetString(frame.Body, 1, frame.Body.Length - 1));
            using var file = TagLib.File.Create(path, "taglib/mp3", ReadStyle.Average);
            Assert.Equal("Country", file.GetTag(TagTypes.Id3v1).FirstGenre);
        }
    }

    // @spec NAME-175
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    public async Task A_genre_is_filled_in_only_where_the_file_has_none(string extension)
    {
        var path = extension == "mp3" ? await MediaTestData.Mp3(_folder) : await MediaTestData.Flac(_folder);
        await Encoded(path, Full);

        await Fill(path, None with { Genre = "Country" });
        await Fill(path, None with { Genre = "Rock" });

        Assert.Equal("Country", (await Read(path)).Fields.Genre);
    }

    // @spec NAME-137
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    public async Task A_full_write_includes_the_comment(string extension)
    {
        var path = extension == "mp3" ? await MediaTestData.Mp3(_folder) : await MediaTestData.Flac(_folder);

        await Encoded(path, Full with { Comment = Damage.Comment(900) });

        using var file = TagLib.File.Create(path);
        Assert.Equal(Damage.Comment(900), file.Tag.Comment);
    }
}
