using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public class ApplyAndTagTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 1, 2 };
    private readonly Harness h = new();

    private static NamingResult Result(byte[]? cover = null, string artist = "AC/DC", string album = "Who Made Who?")
        => new(artist, album, 1986, 1, 2,
            new[]
            {
                new NamedTrack(1, "One: \"Quoted\"", "Guest <1>"),
                new NamedTrack(2, "Two", null),
                new NamedTrack(3, "Three", null),
            },
            cover, NamingSource.Online, "r1");

    private void PutPlaced() => h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());

    private async Task<TagWriteRequest> WriteEncoded(string path, NamingResult? result, int track = 1)
    {
        h.PutDisc();
        await h.Run(h.Naming.WriteTagsToEncodedFileAsync(path, Disc, track, result, CancellationToken.None));
        var call = Assert.Single(h.TagWriter.Calls);
        Assert.Equal(path, call.Path);
        return call.Request;
    }

    // @spec NAME-060
    [Fact]
    public async Task Applying_a_result_moves_every_ripped_file_and_rewrites_its_tags_and_cover()
    {
        PutPlaced();

        await h.UseAnyway("Album", "Band");

        var rename = Assert.Single(h.Library.Renames);
        Assert.Equal((Disc, PartKind.AudioTracks), (rename.Disc, rename.Part));
        Assert.Equal(("Band", "Album"), (rename.Result.AlbumArtist, rename.Result.AlbumTitle));
        Assert.Equal(6, h.Library.Rewrites.Select(r => r.OriginalPath).Distinct().Count());
        Assert.All(h.Library.Rewrites, r => Assert.Null(r.Returned));
        Assert.Equal(6, h.TagWriter.Calls.Count);
        Assert.All(h.TagWriter.Calls, c => Assert.Equal("Album", c.Request.Fields.Album));
    }

    // @spec NAME-060
    [Fact]
    public async Task The_cover_of_a_result_is_written_into_every_file_already_in_the_library()
    {
        PutPlaced();
        h.MusicBrainz.LookupReturns(Exact(Release("r1", hasCover: true)));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.Cover(Png);

        await h.Begin();

        Assert.Equal(6, h.TagWriter.Calls.Count);
        Assert.All(h.TagWriter.Calls, c => Assert.NotNull(c.Request.FrontCoverJpeg));
    }

    // @spec NAME-061
    [Fact]
    public async Task A_track_encoded_before_the_name_arrived_is_tagged_with_the_applied_result_when_placed()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(Release("r1")));
        await h.Begin();

        // Library hands the result recorded for the disc to the tagger as it places the file.
        await h.Run(h.Naming.WriteTagsToEncodedFileAsync(@"C:\work\2.mp3", Disc, 2, h.Applied(), CancellationToken.None));

        var fields = Assert.Single(h.TagWriter.Calls).Request.Fields;
        Assert.Equal(("r1 track 2", "Online Album", 2), (fields.Title, fields.Album, fields.TrackNumber!.Value));
    }

    // @spec NAME-062
    [Fact]
    public async Task The_operation_is_recorded_as_pending_before_it_starts_and_cleared_when_it_ends()
    {
        PutPlaced();

        await h.UseAnyway("Album", "Band");

        var pending = Assert.IsType<PendingOperation>(Assert.Single(h.Library.Renames).PendingAtCall);
        Assert.Equal(PendingOperationKind.Rename, pending.Kind);
        Assert.Equal("Album", pending.Result.AlbumTitle);
        Assert.All(h.Library.Rewrites, r => Assert.NotNull(r.PendingAtCall));
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-062, NAME-063
    [Fact]
    public async Task An_operation_interrupted_by_the_save_folder_going_is_completed_when_it_is_back()
    {
        PutPlaced();
        h.Library.SaveGoesAfterRewrites = 2;
        await h.UseAnyway("Album", "Band");
        Assert.NotNull(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);

        h.Library.SaveGoesAfterRewrites = null;
        await h.CompletePending();

        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Equal(6, h.Library.Rewrites.Where(r => r.Returned is null).Select(r => r.OriginalPath).Distinct().Count());
    }

    // @spec NAME-063
    [Theory]
    [InlineData(PendingOperationKind.Rename)]
    [InlineData(PendingOperationKind.Retag)]
    public async Task A_pending_operation_found_at_start_is_completed_from_the_record_alone(PendingOperationKind kind)
    {
        var result = Result(artist: "Band", album: "Album");
        var part = h.PlacedAudioPart(Status(NamingStatus.ByPerson, applied: result));
        var pending = new PendingOperation(kind, result, part.Items.SelectMany(i => i.LibraryFiles).Select(f => f.RelativePath).ToList());
        h.PutDisc(state: DiscState.Finished, parts: part with { PendingOperation = pending });

        await h.CompletePending();

        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Equal(6, h.TagWriter.Calls.Count);
        Assert.Equal(kind == PendingOperationKind.Rename ? 1 : 0, h.Library.Renames.Count);
        Assert.Empty(h.MusicBrainz.Lookups);
        Assert.Empty(h.MusicBrainz.Searches);
    }

    // @spec NAME-064
    [Fact]
    public async Task Library_files_are_only_tagged_as_copies_handed_out_by_Library()
    {
        PutPlaced();

        await h.UseAnyway("Album", "Band");

        Assert.Equal(6, h.TagWriter.Calls.Count);
        Assert.All(h.TagWriter.Calls, c =>
        {
            Assert.EndsWith(".part", c.Path);
            Assert.NotNull(h.Library.OriginalOfCopy(c.Path));
        });
    }

    // @spec NAME-180
    [Fact]
    public async Task A_file_the_person_removed_does_not_stop_the_others_being_tagged()
    {
        var result = Result(artist: "Band", album: "Album");
        var part = h.PlacedAudioPart(Status(NamingStatus.ByPerson, applied: result));
        var files = part.Items.SelectMany(i => i.LibraryFiles).Select(f => f.RelativePath).ToList();
        h.PutDisc(state: DiscState.Finished, parts: part with { PendingOperation = new PendingOperation(PendingOperationKind.Retag, result, files) });
        h.Library.Removed.Add(files[0]);

        await h.CompletePending();

        Assert.Equal(5, h.TagWriter.Calls.Count);
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-070
    [Fact]
    public async Task An_encoded_MP3_is_written_in_the_app_encoded_tag_format()
    {
        var request = await WriteEncoded(@"C:\work\1.mp3", Result());

        Assert.Equal(TagWriteMode.EncodedByApp, request.Mode);
    }

    // @spec NAME-078, NAME-079
    [Fact]
    public async Task A_copied_MP3_is_written_in_the_mode_that_keeps_its_existing_tag()
    {
        var item = h.Copied("1.mp3");
        h.PutFileDisc(NamingStatus.NeedsName, item);

        await h.UseAnyway("Album", "Band", PartKind.AudioFiles);

        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, Assert.Single(h.WritesTo(item)).Mode);
    }

    // @spec NAME-071, NAME-072
    [Theory]
    [InlineData(@"C:\work\1.mp3")]
    [InlineData(@"C:\work\1.flac")]
    public async Task Every_known_field_is_written_to_MP3_and_FLAC(string path)
    {
        var request = await WriteEncoded(path, Result());

        var f = request.Fields;
        Assert.Equal("One: \"Quoted\"", f.Title);
        Assert.Equal("Guest <1>", f.Artist);
        Assert.Equal("AC/DC", f.AlbumArtist);
        Assert.Equal("Who Made Who?", f.Album);
        Assert.Equal(1, f.TrackNumber);
        Assert.Equal(3, f.TrackTotal);
        Assert.Equal(1, f.DiscNumber);
        Assert.Equal(2, f.DiscTotal);
        Assert.Equal(1986, f.Year);
        Assert.Equal(TagWriteMode.EncodedByApp, request.Mode);
    }

    // @spec NAME-073, NAME-074, NAME-075, NAME-084
    [Theory]
    [InlineData(@"C:\work\1.mp3", 600)]
    [InlineData(@"C:\work\1.flac", 1200)]
    public async Task The_embedded_cover_is_the_one_scaled_to_the_limit_for_the_format(string path, int limit)
    {
        var cover = new byte[] { 0xFF, 0xD8, 0xFF, 3 };

        var request = await WriteEncoded(path, Result(cover));

        var call = Assert.Single(h.Scaler.Calls);
        Assert.Equal(cover, call.Image);
        Assert.Equal((limit, limit), (call.MaxWidth, call.MaxHeight));
        Assert.Equal(FakeImageScaler.Output(cover, limit, limit), request.FrontCoverJpeg);
    }

    // @spec NAME-076
    [Fact]
    public async Task A_cover_that_is_not_a_JPEG_is_converted_before_it_is_embedded()
    {
        var request = await WriteEncoded(@"C:\work\1.mp3", Result(Png));

        Assert.Equal(Png, Assert.Single(h.Scaler.Calls).Image);
        Assert.Equal(FakeImageScaler.Output(Png, 600, 600), request.FrontCoverJpeg);
    }

    // @spec NAME-077
    [Fact]
    public async Task Tags_keep_the_original_names_with_characters_a_path_could_not_hold()
    {
        PutPlaced();

        await h.UseAnyway("What? <Live>: 1/2", "AC/DC");

        Assert.NotEmpty(h.TagWriter.Calls);
        Assert.All(h.TagWriter.Calls, c =>
        {
            Assert.Equal("What? <Live>: 1/2", c.Request.Fields.Album);
            Assert.Equal("AC/DC", c.Request.Fields.AlbumArtist);
        });
    }
}
