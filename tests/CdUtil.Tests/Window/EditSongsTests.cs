using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class EditSongsTests
{
    private static readonly DiscIdentity Disc = new("edit-songs");

    private static DiscRecordEntry Record(NamingResult? applied)
    {
        var description = new DiscDescription(
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null));
        var naming = new PartNaming(NamingStatus.ByPerson, applied, Array.Empty<NamingCandidate>(), false);
        return new DiscRecordEntry(
            Disc, DateTimeOffset.UnixEpoch, description, DiscState.Finished, false, false,
            new[] { new DiscPart(PartKind.AudioTracks, Array.Empty<DiscItem>(), naming, null) },
            new SaveFolder(@"D:\Music", 1), Array.Empty<string>(), null);
    }

    private static NamingResult Result(string albumArtist = "Various Artists") =>
        new(albumArtist, "Tournament", null, null, null,
            new[]
            {
                new NamedTrack(2, "Anthem", "The Choir") { Genre = "Gospel" },
                new NamedTrack(1, "Track 01", null),
            },
            null, NamingSource.ByPerson, null);

    private static async Task<(WindowHarness H, EditSongsViewModel? Editor)> Open(NamingResult? applied)
    {
        var h = new WindowHarness();
        h.Session.Records[Disc] = Record(applied);
        return (h, await h.Window.Main.OpenSongEditorAsync(Disc));
    }

    // @spec UI-661
    [Fact]
    public async Task The_list_holds_each_song_as_it_is()
    {
        var (_, editor) = await Open(Result());

        Assert.Equal("Edit songs · Tournament", editor!.Heading);
        Assert.Equal(
            new[] { (1, "Track 01", "Various Artists", ""), (2, "Anthem", "The Choir", "Gospel") },
            editor.Songs.Select(s => (s.Number, s.Title, s.Artist, s.Genre)));
    }

    // @spec UI-661
    [Fact]
    public async Task An_unknown_album_artist_is_not_shown_as_a_songs_artist()
    {
        var (_, editor) = await Open(Result("Unknown Artist"));

        Assert.Equal("", editor!.Songs[0].Artist);
    }

    // @spec UI-661
    [Fact]
    public async Task A_disc_with_no_name_has_no_list()
    {
        var (_, editor) = await Open(null);

        Assert.Null(editor);
    }

    // @spec UI-662
    [Fact]
    public async Task The_genre_box_offers_the_genres_in_the_other_boxes()
    {
        var (_, editor) = await Open(Result());

        editor!.Songs[0].Genre = "Spoken";

        Assert.Equal(new[] { "Gospel", "Spoken" }, editor.Genres);
    }

    // @spec UI-663
    [Fact]
    public async Task Save_gives_session_every_song()
    {
        var (h, editor) = await Open(Result());
        editor!.Songs[0].Title = "Opening";

        await editor.SaveAsync();

        var (disc, songs) = Assert.Single(h.Session.SongEdits);
        Assert.Equal(Disc, disc);
        Assert.Equal(
            new[] { new SongEdit(1, "Opening", "Various Artists", ""), new SongEdit(2, "Anthem", "The Choir", "Gospel") },
            songs);
    }

    // @spec UI-660
    [Fact]
    public void Editing_is_offered_as_session_says()
    {
        var h = new WindowHarness();
        var entry = new FinishedEntry(Disc, "Various Artists – Tournament", DateTimeOffset.UnixEpoch,
            new[] { Views.Track(1, "Track 01", ItemDisplayState.PlacedChecked) });
        h.Show(Views.MainView() with { Finished = new[] { entry } });
        var disc = Assert.Single(h.Window.Main.FinishedDiscs);
        Assert.False(disc.CanEditSongs);

        h.Show(Views.MainView() with { Finished = new[] { entry with { CanEditSongs = true } } });

        Assert.True(disc.CanEditSongs);
    }

    // @spec UI-681
    [Fact]
    public async Task What_was_typed_comes_back_after_the_list_is_closed()
    {
        var (h, editor) = await Open(Result());
        editor!.Songs[0].Title = "Opening";
        editor.Songs[1].Genre = "Soul";
        editor.Keep();

        var again = (await h.Window.Main.OpenSongEditorAsync(Disc))!;

        Assert.Equal(("Opening", "Soul"), (again.Songs[0].Title, again.Songs[1].Genre));
        Assert.True(again.Restored);
    }

    // @spec UI-663, UI-681
    [Fact]
    public async Task Cancel_and_save_leave_nothing_to_bring_back()
    {
        var (h, editor) = await Open(Result());
        editor!.Songs[0].Title = "Opening";
        editor.Discard();
        editor.Keep();
        var again = (await h.Window.Main.OpenSongEditorAsync(Disc))!;
        Assert.False(again.Restored);

        again.Songs[0].Title = "Opening";
        again.Keep();
        await again.SaveAsync();

        Assert.False((await h.Window.Main.OpenSongEditorAsync(Disc))!.Restored);
    }

    // @spec UI-681
    [Fact]
    public async Task A_song_renamed_since_keeps_its_new_value()
    {
        var (h, editor) = await Open(Result());
        editor!.Songs[0].Title = "Opening";
        editor.Songs[0].Genre = "Soul";
        editor.Keep();
        var renamed = Result();
        h.Session.Records[Disc] = Record(renamed with
        {
            Tracks = renamed.Tracks.Select(t => t.Number == 1 ? t with { Title = "Overture" } : t).ToList(),
        });

        var again = (await h.Window.Main.OpenSongEditorAsync(Disc))!;

        Assert.Equal(("Overture", "Soul"), (again.Songs[0].Title, again.Songs[0].Genre));
    }
}
