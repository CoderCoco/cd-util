using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public class AudioFileNamingTests
{
    private static readonly byte[] Image = { 4, 5, 6 };
    private readonly Harness h = new();

    private DiscItem Named(string path, string album = "Album", string? albumArtist = "Band", string? artist = "Band",
        int? year = null, bool cover = false)
        => h.Copied(path, title: Path.GetFileNameWithoutExtension(path), album: album, albumArtist: albumArtist, artist: artist, year: year, cover: cover);

    private static MbRelease Matching(string id, int tracks, string title = "Album", string artist = "Band")
        => Release(id, title: title, artist: artist, hasCover: true,
            media: Medium(1, Enumerable.Repeat(100.0, tracks).ToArray()));

    private void CoverFor(string id) => h.CoverArt.ForRelease[id] = FakeCoverArt.Cover(Image);

    // @spec NAME-050
    [Fact]
    public async Task Copied_files_that_have_names_cause_no_online_request_to_name_them()
    {
        h.PutFileDisc(NamingStatus.NotApplicable, Named("a.mp3", year: 1990, cover: true), Named("b.mp3", year: 1990, cover: true));

        await h.Begin(PartKind.AudioFiles);
        await h.FillIn();

        Assert.Empty(h.MusicBrainz.Lookups);
        Assert.Empty(h.MusicBrainz.Searches);
        Assert.Empty(h.CoverArt.ReleaseRequests);
    }

    // @spec NAME-051
    [Fact]
    public async Task Information_added_to_a_copied_file_only_ever_fills_empty_fields()
    {
        var item = Named("a.mp3");
        h.PutFileDisc(NamingStatus.NotApplicable, item);
        h.MusicBrainz.SearchReturns(Found(Matching("r1", 1)));
        CoverFor("r1");

        await h.FillIn();

        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, Assert.Single(h.WritesTo(item)).Mode);
    }

    // @spec NAME-052
    [Fact]
    public async Task Named_files_are_searched_once_per_album_artist_and_album_that_lacks_a_cover_or_year()
    {
        h.PutFileDisc(
            NamingStatus.NotApplicable,
            Named("1.mp3", artist: "Singer A"),
            Named("2.mp3", artist: "Singer B", year: 1990, cover: true),
            Named("3.mp3", album: "Complete", year: 1990, cover: true),
            Named("4.mp3", album: "No Cover", albumArtist: "Other Band", year: 1990));

        await h.FillIn();

        Assert.Equal(2, h.MusicBrainz.Searches.Count);
        Assert.Contains(("Album", (string?)"Band"), h.MusicBrainz.Searches);
        Assert.Contains(("No Cover", (string?)"Other Band"), h.MusicBrainz.Searches);
    }

    // @spec NAME-052, NAME-053
    [Fact]
    public async Task The_one_release_with_as_many_tracks_as_the_whole_group_supplies_cover_and_year_to_files_lacking_them()
    {
        var lacking = Named("1.mp3");
        var complete = Named("2.mp3", year: 1980, cover: true);
        h.PutFileDisc(NamingStatus.NotApplicable, lacking, complete);
        h.MusicBrainz.SearchReturns(Found(
            Matching("wrong-count", 1),
            Matching("r1", 2, title: "ALBUM", artist: "The Band"),
            Matching("wrong-title", 2, title: "Other Album")));
        CoverFor("r1");

        await h.FillIn();

        var write = Assert.Single(h.WritesTo(lacking));
        Assert.Equal(1994, write.Fields.Year);
        Assert.Equal(FakeImageScaler.Output(Image, 600, 600), write.FrontCoverJpeg);
        Assert.Empty(h.WritesTo(complete));
    }

    // @spec NAME-054
    [Theory]
    [InlineData("none")]
    [InlineData("two")]
    [InlineData("wrong artist")]
    public async Task Nothing_is_added_unless_exactly_one_release_matches(string answer)
    {
        h.PutFileDisc(NamingStatus.NotApplicable, Named("1.mp3"), Named("2.mp3"));
        h.MusicBrainz.SearchReturns(answer switch
        {
            "none" => Found(),
            "two" => Found(Matching("r1", 2), Matching("r2", 2)),
            _ => Found(Matching("r1", 2, artist: "Someone Else")),
        });
        CoverFor("r1");
        CoverFor("r2");

        await h.FillIn();

        Assert.Empty(h.TagWriter.Calls);
        Assert.Empty(h.Library.Rewrites);
    }

    // @spec NAME-066
    [Fact]
    public async Task An_interrupted_fill_in_records_no_pending_operation()
    {
        var first = Named("1.mp3");
        var second = Named("2.mp3");
        h.PutFileDisc(NamingStatus.NotApplicable, first, second);
        h.MusicBrainz.SearchReturns(Found(Matching("r1", 2)));
        CoverFor("r1");
        h.Library.SaveGoesAfterRewrites = 1;

        await h.FillIn();

        Assert.Single(h.TagWriter.Calls);
        Assert.All(h.Records.Updates, e => Assert.All(e.Parts, p => Assert.Null(p.PendingOperation)));
        Assert.Null(h.Records.Part(Disc, PartKind.AudioFiles).PendingOperation);
    }

    // @spec NAME-055, NAME-048
    [Fact]
    public async Task A_search_for_a_file_disc_compares_file_count_and_durations_in_file_order()
    {
        h.PutFileDisc(
            NamingStatus.NeedsName,
            h.Copied(@"CD\Track 10.mp3", seconds: 200),
            h.Copied(@"CD\Track 2.mp3", seconds: 100));
        h.MusicBrainz.SearchReturns(Found(
            Release("in-order", media: Medium(1, 104, 196)),
            Release("reversed", media: Medium(1, 200, 100)),
            Release("too-far", media: Medium(1, 106, 200)),
            Release("one-track", media: Medium(1, 100))));

        var found = await h.Search("Album", "Band", PartKind.AudioFiles);

        Assert.Equal("in-order", Assert.Single(found.Results).ReleaseId);
    }

    // @spec NAME-048
    [Fact]
    public async Task File_order_is_by_full_path_ignoring_case_with_numbers_by_value_across_folders()
    {
        var third = h.Copied(@"B\Track 1.mp3");
        var second = h.Copied(@"a\track 10.mp3");
        var first = h.Copied(@"a\Track 2.mp3");
        h.PutFileDisc(NamingStatus.NeedsName, third, second, first);

        await h.UseAnyway("Album", "Band", PartKind.AudioFiles);

        Assert.Equal(1, Assert.Single(h.WritesTo(first)).Fields.TrackNumber);
        Assert.Equal(2, Assert.Single(h.WritesTo(second)).Fields.TrackNumber);
        Assert.Equal(3, Assert.Single(h.WritesTo(third)).Fields.TrackNumber);
    }

    // @spec NAME-056
    [Fact]
    public async Task A_picked_release_is_offered_to_every_file_on_the_disc_on_an_empty_fields_basis()
    {
        var unnamed = h.Copied("1.mp3");
        var named = Named("2.mp3", album: "Mine", year: 1970, cover: true);
        h.PutFileDisc(NamingStatus.NeedsName, unnamed, named);
        h.MusicBrainz.SearchReturns(Found(Release("r1", hasCover: true, media: Medium(1, 100, 100))));
        CoverFor("r1");
        var found = await h.Search("Online Album", null, PartKind.AudioFiles);

        await h.Choose(found.Results[0], PartKind.AudioFiles);

        var items = new[] { unnamed, named };
        for (var i = 0; i < items.Length; i++)
        {
            var write = Assert.Single(h.WritesTo(items[i]));
            Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Mode);
            Assert.Equal("Online Artist", write.Fields.Artist);
            Assert.Equal("Online Album", write.Fields.Album);
            Assert.Equal($"Medium 1 Track {i + 1}", write.Fields.Title);
            Assert.Equal(i + 1, write.Fields.TrackNumber);
            Assert.Equal(1994, write.Fields.Year);
            Assert.NotNull(write.FrontCoverJpeg);
        }
    }

    // @spec NAME-048, NAME-056
    [Fact]
    public async Task A_picked_releases_tracks_are_paired_with_files_in_file_order_in_the_rename_request()
    {
        var tenth = h.Copied("Track 10.mp3");
        var second = h.Copied("Track 2.mp3");
        h.PutFileDisc(NamingStatus.NeedsName, tenth, second);
        h.MusicBrainz.SearchReturns(Found(Release("r1", media: Medium(1, 100, 100))));
        var found = await h.Search("Online Album", null, PartKind.AudioFiles);

        await h.Choose(found.Results[0], PartKind.AudioFiles);

        var files = Assert.Single(h.Library.Renames).Files!;
        Assert.Equal(new RenamedFile("Track 2.mp3", 1, "Medium 1 Track 1"), Assert.Single(files, f => f.DiscPath == "Track 2.mp3"));
        Assert.Equal(new RenamedFile("Track 10.mp3", 2, "Medium 1 Track 2"), Assert.Single(files, f => f.DiscPath == "Track 10.mp3"));
    }

    // @spec NAME-085
    [Fact]
    public async Task Use_this_name_anyway_asks_for_each_renamed_file_to_be_titled_by_its_own_name_and_numbered_in_file_order()
    {
        var unnamed = h.Copied("zz song.mp3");
        var named = Named("aa.mp3", album: "Mine");
        h.PutFileDisc(NamingStatus.NeedsName, unnamed, named);

        await h.UseAnyway("Typed Album", "Typed Artist", PartKind.AudioFiles);

        var files = Assert.Single(h.Library.Renames).Files!;
        Assert.Equal(new RenamedFile("zz song.mp3", 2, "zz song"), Assert.Single(files, f => f.DiscPath == "zz song.mp3"));
    }

    // @spec NAME-087
    [Fact]
    public async Task Use_this_name_anyway_without_an_artist_writes_no_Unknown_Artist_tag_to_copied_files()
    {
        var unnamed = h.Copied("1.mp3");
        h.PutFileDisc(NamingStatus.NeedsName, unnamed);

        await h.UseAnyway("Typed Album", null, PartKind.AudioFiles);

        var write = Assert.Single(h.WritesTo(unnamed));
        Assert.NotEqual("Unknown Artist", write.Fields.Artist);
        Assert.NotEqual("Unknown Artist", write.Fields.AlbumArtist);
    }

    // @spec NAME-057, NAME-065
    [Fact]
    public async Task Picking_a_release_moves_only_the_files_that_lacked_names()
    {
        var unnamed = h.Copied("1.mp3");
        var named = Named("2.mp3", album: "Mine");
        h.PutFileDisc(NamingStatus.NeedsName, unnamed, named);
        h.MusicBrainz.SearchReturns(Found(Release("r1", media: Medium(1, 100, 100))));
        var found = await h.Search("Online Album", null, PartKind.AudioFiles);

        await h.Choose(found.Results[0], PartKind.AudioFiles);

        var rename = Assert.Single(h.Library.Renames);
        Assert.Equal(PartKind.AudioFiles, rename.Part);
        Assert.Equal(("Online Artist", "Online Album"), (rename.Result.AlbumArtist, rename.Result.AlbumTitle));
        var paths = h.Records.Part(Disc, PartKind.AudioFiles).Items
            .ToDictionary(i => i.DiscPath!, i => i.LibraryFiles.Single().RelativePath);
        Assert.Equal(@"MP3\Online Artist\Online Album\1.mp3", paths["1.mp3"]);
        Assert.Equal(named.LibraryFiles[0].RelativePath, paths["2.mp3"]);
    }

    // @spec NAME-058
    [Fact]
    public async Task Use_this_name_anyway_offers_artist_album_and_track_number_and_moves_files_under_their_own_names()
    {
        var unnamed = h.Copied("zz song.mp3");
        var named = Named("aa.mp3", album: "Mine");
        h.PutFileDisc(NamingStatus.NeedsName, unnamed, named);

        await h.UseAnyway("Typed Album", "Typed Artist", PartKind.AudioFiles);

        foreach (var (item, number) in new[] { (named, 1), (unnamed, 2) })
        {
            var write = Assert.Single(h.WritesTo(item));
            Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Mode);
            Assert.Equal("Typed Artist", write.Fields.Artist);
            Assert.Equal("Typed Album", write.Fields.Album);
            Assert.Equal(number, write.Fields.TrackNumber);
            Assert.Null(write.Fields.Title);
        }

        var paths = h.Records.Part(Disc, PartKind.AudioFiles).Items
            .ToDictionary(i => i.DiscPath!, i => i.LibraryFiles.Single().RelativePath);
        Assert.Equal(@"MP3\Typed Artist\Typed Album\zz song.mp3", paths["zz song.mp3"]);
        Assert.Equal(named.LibraryFiles[0].RelativePath, paths["aa.mp3"]);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf(PartKind.AudioFiles).Status);
    }

    // @spec NAME-059
    [Fact]
    public async Task A_file_whose_tags_cannot_be_written_is_still_renamed_and_noted_in_the_disc_entry()
    {
        h.PutFileDisc(NamingStatus.NeedsName, h.Copied("1.mp3"), h.Copied("2.wma"));
        h.TagWriter.NotWritable = path => path.Contains(".wma", StringComparison.OrdinalIgnoreCase);

        await h.UseAnyway("Album", "Band", PartKind.AudioFiles);

        var items = h.Records.Part(Disc, PartKind.AudioFiles).Items.ToDictionary(i => i.DiscPath!);
        Assert.True(items["2.wma"].TagsNotWritable);
        Assert.False(items["1.mp3"].TagsNotWritable);
        Assert.Equal(@"Other\Band\Album\2.wma", items["2.wma"].LibraryFiles.Single().RelativePath);
    }
}
