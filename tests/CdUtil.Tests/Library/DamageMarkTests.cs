using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class DamageMarkTests : LibraryTestBase
{
    private const string Album = @"MP3\Blur\Parklife";

    private DiscIdentity Placed(string name = "01 - Girls & Boys.mp3")
    {
        var disc = SeedAudioDisc("d1", 1, Named("Blur", "Parklife", new[] { "Girls & Boys" }));
        SeedPlaced(disc, LibraryTree.Mp3, $@"{Album}\{name}", 1, Bytes("audio"));
        return disc;
    }

    private Task<LibraryError?> Mark(DiscIdentity disc, bool damaged) => Sut.MarkTrackAsync(disc, 1, damaged, CancellationToken.None);

    private void SetMark(DiscIdentity disc, DamageMark mark) => Store.Change(disc, e => e with
    {
        Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { Mark = mark }).ToList() }).ToList(),
    });

    // @spec LIB-082
    [Fact]
    public async Task Marks_and_unmarks_a_tracks_file_name_in_its_folder()
    {
        var disc = Placed();

        Assert.Null(await Mark(disc, true));
        Assert.Equal(new[] { Abs($@"{Album}\01 - Girls & Boys (SONG DAMAGED).mp3") }, Fs.FilesUnder(Save.Path));
        Assert.Equal($@"{Album}\01 - Girls & Boys (SONG DAMAGED).mp3", TrackItem(disc, 1).LibraryFiles.Single().RelativePath);

        Assert.Null(await Mark(disc, false));
        Assert.Equal(new[] { Abs($@"{Album}\01 - Girls & Boys.mp3") }, Fs.FilesUnder(Save.Path));
        Assert.Equal(Bytes("audio"), Fs.ReadAllBytes(Abs($@"{Album}\01 - Girls & Boys.mp3")));
    }

    // @spec LIB-082
    [Fact]
    public async Task Never_replaces_another_file_to_mark_one()
    {
        var disc = Placed();
        Fs.SeedFile(Abs($@"{Album}\01 - Girls & Boys (SONG DAMAGED).mp3"), Bytes("theirs"));

        var error = await Mark(disc, true);

        Assert.NotNull(error);
        Assert.Equal(Bytes("theirs"), Fs.ReadAllBytes(Abs($@"{Album}\01 - Girls & Boys (SONG DAMAGED).mp3")));
        Assert.Equal($@"{Album}\01 - Girls & Boys.mp3", TrackItem(disc, 1).LibraryFiles.Single().RelativePath);
    }

    // @spec LIB-083
    [Fact]
    public async Task A_rename_keeps_the_marker_of_a_marked_track()
    {
        var disc = Placed("01 - Girls & Boys (SONG DAMAGED).mp3");
        SetMark(disc, new DamageMark(900, false));
        var naming = Named("Blur", "Parklife", new[] { "Tracy Jacks" });
        ApplyNaming(disc, PartKind.AudioTracks, naming);

        await Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);

        Assert.Equal(new[] { Abs($@"{Album}\01 - Tracy Jacks (SONG DAMAGED).mp3") }, Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-083
    [Fact]
    public async Task A_long_title_is_shortened_and_the_marker_kept_whole()
    {
        var disc = Placed();
        SetMark(disc, new DamageMark(900, false));
        var naming = Named("Blur", "Parklife", new[] { new string('a', 150) });
        ApplyNaming(disc, PartKind.AudioTracks, naming);

        await Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);

        var name = Path.GetFileNameWithoutExtension(Assert.Single(Fs.FilesUnder(Save.Path)));
        Assert.Equal(100, name.Length);
        Assert.EndsWith("a (SONG DAMAGED)", name);
    }
}
