using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

public class EditSongsTests
{
    private static NamingResult Typed(string artist = "Various Artists", bool edited = false) =>
        new(artist, "Tournament", null, null, null,
            Enumerable.Range(1, 3).Select(n => new NamedTrack(n, $"Track 0{n}", null)).ToList(),
            null, NamingSource.ByPerson, null)
        {
            SongsEdited = edited,
        };

    private static NamingResult Online() =>
        new("Online Artist", "Disc Album", 1994, 1, 1,
            Enumerable.Range(1, 3).Select(n => new NamedTrack(n, $"Song {n}", "Online Artist") { Genre = "Rock" }).ToList(),
            null, NamingSource.Online, "r1");

    private static Harness Placed(NamingResult result, NamingStatus status = NamingStatus.ByPerson)
    {
        var h = new Harness();
        h.PutDisc(state: DiscState.Finished,
            parts: h.PlacedAudioPart(Harness.Status(status, applied: result)));
        return h;
    }

    private static Task Edit(Harness h, params SongEdit[] songs) =>
        h.Run(h.Naming.EditSongsAsync(Harness.Disc, songs, CancellationToken.None));

    private static TagFields LastWritten(Harness h, int track) =>
        h.TagWriter.Calls.Last(c => c.Request.Fields.TrackNumber == track).Request.Fields;

    // @spec NAME-181
    [Fact]
    public async Task Edited_songs_are_recorded_retagged_and_renamed()
    {
        var h = Placed(Typed());

        await Edit(h, new SongEdit(1, " Opening ", "The Choir", "Spoken"), new SongEdit(2, "Anthem", null, null));

        var applied = h.Applied();
        Assert.Equal(new[] { "Opening", "Anthem", "Track 03" }, applied.Tracks.Select(t => t.Title));
        Assert.Equal(new[] { "The Choir", null, null }, applied.Tracks.Select(t => t.Artist));
        Assert.Equal(new[] { "Spoken", null, null }, applied.Tracks.Select(t => t.Genre));
        Assert.True(applied.SongsEdited);
        Assert.Equal("Tournament", applied.AlbumTitle);
        Assert.Equal("The Choir", LastWritten(h, 1).Artist);
        Assert.Equal("Various Artists", LastWritten(h, 1).AlbumArtist);
        Assert.Equal("Spoken", LastWritten(h, 1).Genre);
        Assert.Contains(h.Library.Renames, r => r.Result.Tracks[0].Title == "Opening");
        Assert.Null(h.Records.Part(Harness.Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-182
    [Fact]
    public async Task Blank_boxes_fall_back()
    {
        var h = Placed(Online(), NamingStatus.Confident);

        await Edit(h, new SongEdit(1, "  ", "Online Artist", " "), new SongEdit(2, "Song 2", "", "Rock"));

        var tracks = h.Applied().Tracks;
        Assert.Equal("Track 01", tracks[0].Title);
        Assert.Null(tracks[0].Artist);
        Assert.Null(tracks[0].Genre);
        Assert.Null(tracks[1].Artist);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
        Assert.Equal(NamingSource.ByPerson, h.Applied().Source);
    }

    // @spec NAME-183
    [Fact]
    public async Task Saving_without_a_change_changes_nothing()
    {
        var h = Placed(Online(), NamingStatus.Confident);

        await Edit(h,
            new SongEdit(1, "Song 1", "Online Artist", "Rock"),
            new SongEdit(2, "Song 2", "Online Artist", "Rock"),
            new SongEdit(3, "Song 3", "Online Artist", "Rock"));

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.False(h.Applied().SongsEdited);
        Assert.Empty(h.TagWriter.Calls);
    }

    // @spec NAME-184
    [Fact]
    public async Task No_genres_are_looked_up_after_an_edit()
    {
        var h = Placed(Online(), NamingStatus.Confident);

        await Edit(h, new SongEdit(1, "Mine", "Online Artist", "Polka"));
        await h.Retry(RetryTrigger.AppStart);

        Assert.Empty(h.MusicBrainz.ReleaseRequests);
        Assert.Equal("Polka", h.Applied().Tracks[0].Genre);
    }

    // @spec NAME-181
    [Fact]
    public async Task A_damage_label_follows_the_new_title()
    {
        var h = Placed(Typed());
        var part = h.Records.Part(Harness.Disc, PartKind.AudioTracks);
        h.PutDisc(state: DiscState.Finished, parts: part with
        {
            Items = part.Items.Select(i => i.TrackNumber == 1 ? i with { Mark = new DamageMark(900, false, Damage.Unrated) } : i).ToList(),
        });

        await Edit(h, new SongEdit(1, "Opening", null, null));

        Assert.Equal("Opening" + Damage.Unrated, LastWritten(h, 1).Title);
        Assert.Equal("Opening", h.Applied().Tracks[0].Title);
    }

    // @spec NAME-185
    [Theory]
    [InlineData(true, "Opening")]
    [InlineData(false, "Track 01")]
    public async Task Use_this_name_anyway_keeps_songs_the_person_edited(bool edit, string title)
    {
        var h = Placed(Typed());
        if (edit)
        {
            await Edit(h, new SongEdit(1, "Opening", "The Choir", "Spoken"));
        }

        await h.UseAnyway("Basketball", "Various Artists");

        Assert.Equal("Basketball", h.Applied().AlbumTitle);
        Assert.Equal(title, h.Applied().Tracks[0].Title);
        Assert.Equal(edit ? "The Choir" : null, h.Applied().Tracks[0].Artist);
        Assert.Equal(edit ? "Spoken" : null, h.Applied().Tracks[0].Genre);
        Assert.Equal(edit, h.Applied().SongsEdited);
    }
}
