using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>Files without names of their own once they are in the library: late tags and fill-in.</summary>
public class PlacedNamelessTests
{
    private static readonly byte[] Image = { 4, 5, 6 };
    private readonly Harness h = new();

    private static NamingResult Released() => new(
        "Online Artist", "Online Album", 1994, null, null,
        new[] { new NamedTrack(1, "First", null), new NamedTrack(2, "Second", "Guest") },
        Image, NamingSource.ByPerson, "r1");

    private static NamingResult Typed() => new(
        "Typed Artist", "Typed Album", null, null, null,
        new[] { new NamedTrack(1, "1", null), new NamedTrack(2, "2", null) },
        null, NamingSource.ByPerson, null);

    /// <summary>A file with no names of its own, in the named album's folder under the name it was given.</summary>
    private DiscItem InAlbumFolder(string discPath, NamingResult result, int number, int? year = null, bool cover = false)
    {
        var title = result.Tracks[number - 1].Title;
        var path = $@"MP3\{result.AlbumArtist}\{result.AlbumTitle}\{number:00} - {title}.mp3";
        h.Library.AddFile(path);
        h.TagReader.Info[path] = new EmbeddedInfo(
            new TagFields(null, null, null, null, null, null, null, null, year, false),
            cover,
            TimeSpan.FromSeconds(100));
        return new DiscItem(
            null, discPath, ItemState.Placed, true, Array.Empty<FlaggedRegion>(),
            new[] { new LibraryFile(LibraryTree.Mp3, path) }, false,
            Given: new GivenName(number, title), LackedNames: true);
    }

    private void PutNamed(NamingResult? applied, params DiscItem[] items)
        => h.PutDisc(state: DiscState.Finished, parts: new DiscPart(
            PartKind.AudioFiles,
            items,
            Status(applied is null ? NamingStatus.NeedsName : NamingStatus.ByPerson, applied: applied),
            null));

    private Task TagPlaced(string discPath)
        => h.Run(h.Naming.WriteTagsToPlacedFileAsync(Disc, discPath, CancellationToken.None));

    private static MbRelease Matching(string id, int tracks)
        => Release(id, title: "Typed Album", artist: "Typed Artist", hasCover: true,
            media: Medium(1, Enumerable.Repeat(100.0, tracks).ToArray()));

    private void Online(params MbRelease[] releases)
    {
        h.MusicBrainz.SearchReturns(Found(releases));
        foreach (var release in releases)
        {
            h.CoverArt.ForRelease[release.Id] = FakeCoverArt.Cover(Image);
        }
    }

    private IReadOnlyList<TagWriteRequest> FillWrites(DiscItem item)
        => h.WritesTo(item).Where(w => w.Fields.Year is not null || w.FrontCoverJpeg is not null).ToList();

    // @spec NAME-103
    [Fact]
    public async Task A_late_placed_file_is_given_the_picked_releases_fields_through_a_copy_of_the_library_file()
    {
        var release = Released();
        var item = InAlbumFolder("2.mp3", release, 2);
        var other = InAlbumFolder("1.mp3", release, 1);
        PutNamed(release, other, item);

        await TagPlaced("2.mp3");

        var rewrite = Assert.Single(h.Library.Rewrites);
        Assert.Equal(item.LibraryFiles[0].RelativePath, rewrite.RelativePath);
        var call = Assert.Single(h.TagWriter.Calls);
        Assert.EndsWith(".part", call.Path);
        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, call.Request.Mode);
        Assert.Equal("Second", call.Request.Fields.Title);
        Assert.Equal("Guest", call.Request.Fields.Artist);
        Assert.Equal("Online Album", call.Request.Fields.Album);
        Assert.Equal(2, call.Request.Fields.TrackNumber);
        Assert.Equal(1994, call.Request.Fields.Year);
        Assert.Equal(FakeImageScaler.Output(Image, 600, 600), call.Request.FrontCoverJpeg);
    }

    // @spec NAME-103
    [Fact]
    public async Task A_late_placed_file_named_by_use_this_name_anyway_is_given_artist_album_and_number()
    {
        var typed = Typed();
        var item = InAlbumFolder("2.mp3", typed, 2);
        PutNamed(typed, InAlbumFolder("1.mp3", typed, 1), item);

        await TagPlaced("2.mp3");

        var write = Assert.Single(h.WritesTo(item));
        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Mode);
        Assert.Equal("Typed Artist", write.Fields.Artist);
        Assert.Equal("Typed Album", write.Fields.Album);
        Assert.Equal(2, write.Fields.TrackNumber);
        Assert.Null(write.Fields.Title);
    }

    // @spec NAME-103
    [Fact]
    public async Task Nothing_is_written_into_a_late_placed_file_while_the_part_has_no_applied_result()
    {
        PutNamed(null, InAlbumFolder("1.mp3", Typed(), 1));

        await TagPlaced("1.mp3");

        Assert.Empty(h.Library.Rewrites);
        Assert.Empty(h.TagWriter.Calls);
    }

    // @spec NAME-104
    [Fact]
    public async Task Fill_in_treats_the_files_named_anyway_as_one_group_under_the_typed_artist_and_album()
    {
        var typed = Typed();
        var first = InAlbumFolder("1.mp3", typed, 1);
        var second = InAlbumFolder("2.mp3", typed, 2);
        PutNamed(typed, first, second);
        Online(Matching("wrong-count", 1), Matching("r1", 2));

        await h.FillIn();

        Assert.Equal(("Typed Album", (string?)"Typed Artist"), Assert.Single(h.MusicBrainz.Searches));
        foreach (var item in new[] { first, second })
        {
            var write = Assert.Single(h.WritesTo(item));
            Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Mode);
            Assert.Equal(1994, write.Fields.Year);
            Assert.Equal(FakeImageScaler.Output(Image, 600, 600), write.FrontCoverJpeg);
        }
    }

    // @spec NAME-104, NAME-053
    [Fact]
    public async Task Fill_in_of_files_named_anyway_counts_them_all_but_adds_only_to_those_lacking()
    {
        var typed = Typed();
        var lacking = InAlbumFolder("1.mp3", typed, 1);
        var complete = InAlbumFolder("2.mp3", typed, 2, year: 1980, cover: true);
        PutNamed(typed, lacking, complete);
        Online(Matching("r1", 2));

        await h.FillIn();

        Assert.Equal(1994, Assert.Single(h.WritesTo(lacking)).Fields.Year);
        Assert.Empty(h.WritesTo(complete));
    }

    // @spec NAME-104, NAME-054
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Fill_in_of_files_named_anyway_adds_nothing_unless_exactly_one_release_matches(int matches)
    {
        var typed = Typed();
        PutNamed(typed, InAlbumFolder("1.mp3", typed, 1), InAlbumFolder("2.mp3", typed, 2));
        Online(Enumerable.Range(1, matches).Select(n => Matching("r" + n, 2)).ToArray());

        await h.FillIn();

        Assert.Single(h.MusicBrainz.Searches);
        Assert.Empty(h.TagWriter.Calls);
        Assert.Empty(h.Library.Rewrites);
    }

    // @spec NAME-104
    [Fact]
    public async Task Use_this_name_anyway_on_a_disc_of_nameless_files_adds_cover_and_year_to_them()
    {
        var first = h.Copied("1.mp3");
        var second = h.Copied("2.mp3");
        h.PutFileDisc(NamingStatus.NeedsName, first, second);
        Online(Matching("r1", 2));

        await h.UseAnyway("Typed Album", "Typed Artist", PartKind.AudioFiles);

        foreach (var item in new[] { first, second })
        {
            // The fake library records rewrites against the path the file had before the rename.
            var fill = Assert.Single(FillWrites(item));
            Assert.Equal(1994, fill.Fields.Year);
            Assert.Equal(FakeImageScaler.Output(Image, 600, 600), fill.FrontCoverJpeg);
        }
    }
}
