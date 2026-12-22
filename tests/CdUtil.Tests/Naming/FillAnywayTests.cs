using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>The fill-in Naming starts itself for the files that took a typed name.</summary>
public class FillAnywayTests
{
    private const string Local = @"C:\work\copy.mp3";
    private static readonly byte[] Image = { 4, 5, 6 };
    private readonly Harness h = new();

    private static DiscItem Unplaced(string discPath)
        => new(null, discPath, ItemState.Read, true, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false, LackedNames: true);

    private void Online(int tracks)
    {
        var release = Release("r1", title: "Typed Album", artist: "Typed Artist", hasCover: true,
            media: Medium(1, Enumerable.Repeat(100.0, tracks).ToArray()));
        h.MusicBrainz.SearchReturns(Found(release));
        h.CoverArt.ForRelease[release.Id] = FakeCoverArt.Cover(Image);
    }

    private Task UseAnyway(string? artist = "Typed Artist") => h.UseAnyway("Typed Album", artist, PartKind.AudioFiles);

    private IReadOnlyList<TagWriteRequest> FillWrites(DiscItem item)
        => h.WritesTo(item).Where(w => w.Fields.Year is not null || w.FrontCoverJpeg is not null).ToList();

    private async Task<TagWriteRequest> TagCopy(string discPath)
    {
        await h.Run(h.Naming.WriteTagsToCopiedFileAsync(Local, Disc, discPath, CancellationToken.None));
        return h.TagWriter.Calls.Last(c => c.Path == Local).Request;
    }

    // @spec NAME-105
    [Fact]
    public async Task Files_placed_after_the_typed_name_get_the_cover_and_year_found_for_the_group()
    {
        h.PutFileDisc(NamingStatus.NeedsName, Unplaced("1.mp3"), Unplaced("2.mp3"));
        Online(2);

        await UseAnyway();

        Assert.Equal(("Typed Album", (string?)"Typed Artist"), Assert.Single(h.MusicBrainz.Searches));
        var write = await TagCopy("2.mp3");
        Assert.Equal(1994, write.Fields.Year);
        Assert.Equal(FakeImageScaler.Output(Image, 600, 600), write.FrontCoverJpeg);
    }

    // @spec NAME-105
    [Fact]
    public async Task A_file_that_landed_without_them_is_given_them_by_a_later_fill_in_with_no_second_search()
    {
        h.PutFileDisc(NamingStatus.NeedsName, Unplaced("1.mp3"), h.Copied("2.mp3"));
        Online(2);
        await UseAnyway();
        var landed = h.Copied("1.mp3");
        const string path = @"MP3\Typed Artist\Typed Album\1.mp3";
        h.Library.AddFile(path);
        h.TagReader.Info[path] = h.TagReader.Info[landed.LibraryFiles[0].RelativePath];
        var file = new LibraryFile(LibraryTree.Mp3, path);
        h.Records.Poke(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.DiscPath == "1.mp3"
                    ? i with { State = ItemState.Placed, LibraryFiles = new[] { file } }
                    : i).ToList(),
            }).ToList(),
        });

        await h.FillIn();

        Assert.Single(h.MusicBrainz.Searches);
        Assert.Equal(1994, Assert.Single(FillWrites(landed with { LibraryFiles = new[] { file } })).Fields.Year);
    }

    // @spec NAME-106
    [Fact]
    public async Task Files_that_kept_their_own_names_are_a_group_of_their_own()
    {
        var nameless = h.Copied("1.mp3");
        var own = h.Copied("2.mp3", title: "Own", album: "Typed Album", albumArtist: "Typed Artist");
        h.PutFileDisc(NamingStatus.NeedsName, nameless, own);
        Online(1);

        await UseAnyway();

        Assert.Single(FillWrites(nameless));
        Assert.Empty(FillWrites(own));
        Assert.Single(h.MusicBrainz.Searches);

        await h.FillIn();

        Assert.Equal(2, h.MusicBrainz.Searches.Count);
        Assert.Single(FillWrites(own));
    }

    // @spec NAME-107
    [Fact]
    public async Task With_no_artist_typed_the_files_named_anyway_are_not_searched_for()
    {
        h.PutFileDisc(NamingStatus.NeedsName, h.Copied("1.mp3"));
        Online(1);

        await UseAnyway(artist: null);
        await h.FillIn();

        Assert.Empty(h.MusicBrainz.Searches);
    }

    // @spec NAME-108
    [Fact]
    public async Task Files_named_from_a_picked_release_are_not_searched_for()
    {
        h.PutFileDisc(NamingStatus.NeedsName, h.Copied("1.mp3"));
        h.MusicBrainz.SearchReturns(Found(Release("r1", media: Medium(1, 100))));
        var found = await h.Search("Online Album", null, PartKind.AudioFiles);
        await h.Choose(found.Results[0], PartKind.AudioFiles);
        // The tags the pick wrote are in the file from now on.
        foreach (var path in h.TagReader.Info.Keys.ToList())
        {
            var info = h.TagReader.Info[path];
            h.TagReader.Info[path] = info with { Fields = info.Fields with { Title = "T", Album = "Online Album" } };
        }

        // Library moves the file out of the Discs tree as it renames it; the fake only moves the path.
        h.Records.Poke(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with
                {
                    LibraryFiles = i.LibraryFiles.Select(f => f with { Tree = LibraryTree.Mp3 }).ToList(),
                }).ToList(),
            }).ToList(),
        });
        var searches = h.MusicBrainz.Searches.Count;

        await h.FillIn();

        Assert.Equal(searches, h.MusicBrainz.Searches.Count);
    }
}
