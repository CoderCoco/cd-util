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

    private Task<LibraryError?> Mark(DiscIdentity disc, string suffix) =>
        Sut.MarkTrackAsync(disc, 1, suffix, "Girls & Boys", CancellationToken.None);

    private void SetMark(DiscIdentity disc, DamageMark mark) => Store.Change(disc, e => e with
    {
        Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { Mark = mark }).ToList() }).ToList(),
    });

    // @spec LIB-082
    [Fact]
    public async Task Marks_and_unmarks_a_tracks_file_name_in_its_folder()
    {
        var disc = Placed();

        Assert.Null(await Mark(disc, Damage.Unrated));
        Assert.Equal(new[] { Abs($@"{Album}\01 - Girls & Boys (SCRATCHED).mp3") }, Fs.FilesUnder(Save.Path));
        Assert.Equal($@"{Album}\01 - Girls & Boys (SCRATCHED).mp3", TrackItem(disc, 1).LibraryFiles.Single().RelativePath);

        Assert.Null(await Mark(disc, ""));
        Assert.Equal(new[] { Abs($@"{Album}\01 - Girls & Boys.mp3") }, Fs.FilesUnder(Save.Path));
        Assert.Equal(Bytes("audio"), Fs.ReadAllBytes(Abs($@"{Album}\01 - Girls & Boys.mp3")));
    }

    // @spec LIB-082
    [Fact]
    public async Task Never_replaces_another_file_to_mark_one()
    {
        var disc = Placed();
        Fs.SeedFile(Abs($@"{Album}\01 - Girls & Boys (SCRATCHED).mp3"), Bytes("theirs"));

        var error = await Mark(disc, Damage.Unrated);

        Assert.NotNull(error);
        Assert.Equal(Bytes("theirs"), Fs.ReadAllBytes(Abs($@"{Album}\01 - Girls & Boys (SCRATCHED).mp3")));
        Assert.Equal($@"{Album}\01 - Girls & Boys.mp3", TrackItem(disc, 1).LibraryFiles.Single().RelativePath);
    }

    // @spec LIB-082
    [Fact]
    public async Task Changes_one_label_for_another()
    {
        var disc = Placed("01 - Girls & Boys (SONG DAMAGED).mp3");

        Assert.Null(await Mark(disc, Damage.Ruined));

        Assert.Equal(new[] { Abs($@"{Album}\01 - Girls & Boys (RUINED).mp3") }, Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-084
    [Theory]
    [InlineData(Damage.Ruined)]
    [InlineData("")]
    public async Task A_file_renamed_but_not_recorded_is_found_under_its_label(string next)
    {
        var disc = Placed();
        Fs.MoveFile(Abs($@"{Album}\01 - Girls & Boys.mp3"), Abs($@"{Album}\01 - Girls & Boys (FLAWED).mp3"), replace: false);

        Assert.Null(await Mark(disc, next));

        var expected = $@"{Album}\01 - Girls & Boys{next}.mp3";
        Assert.Equal(new[] { Abs(expected) }, Fs.FilesUnder(Save.Path));
        Assert.Equal(expected, TrackItem(disc, 1).LibraryFiles.Single().RelativePath);
    }

    // @spec LIB-083
    [Fact]
    public async Task A_rename_keeps_the_marker_of_a_marked_track()
    {
        var disc = Placed("01 - Girls & Boys (SCRATCHED).mp3");
        SetMark(disc, new DamageMark(900, false, Damage.Unrated));
        var naming = Named("Blur", "Parklife", new[] { "Tracy Jacks" });
        ApplyNaming(disc, PartKind.AudioTracks, naming);

        await Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);

        Assert.Equal(new[] { Abs($@"{Album}\01 - Tracy Jacks (SCRATCHED).mp3") }, Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-083
    [Fact]
    public async Task A_long_title_is_shortened_and_the_marker_kept_whole()
    {
        var disc = Placed();
        SetMark(disc, new DamageMark(900, false, Damage.Unrated));
        var naming = Named("Blur", "Parklife", new[] { new string('a', 150) });
        ApplyNaming(disc, PartKind.AudioTracks, naming);

        await Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);

        var name = Path.GetFileNameWithoutExtension(Assert.Single(Fs.FilesUnder(Save.Path)));
        Assert.Equal(100, name.Length);
        Assert.EndsWith("a (SCRATCHED)", name);
    }
}
