using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

public class GenreTests
{
    private static MbRelease WithGenres(string id, params string?[] genres)
    {
        var release = Harness.Release(id, title: "Disc Album");
        var medium = release.Media[0];
        return release with
        {
            Media = new[]
            {
                medium with { Tracks = medium.Tracks.Select((t, i) => t with { Genre = i < genres.Length ? genres[i] : null }).ToList() },
            },
        };
    }

    private static NamingResult Result(string? releaseId = "r1", bool lookedUp = false)
        => new("Online Artist", "Disc Album", 1994, 1, 1,
            Enumerable.Range(1, 3).Select(n => new NamedTrack(n, $"Song {n}", "Online Artist")).ToList(),
            null, NamingSource.Online, releaseId)
        {
            GenresLookedUp = lookedUp,
        };

    private static Harness Placed(NamingResult result)
    {
        var h = new Harness();
        h.PutDisc(state: DiscState.Finished,
            parts: h.PlacedAudioPart(Harness.Status(NamingStatus.Confident, applied: result)));
        return h;
    }

    private static IEnumerable<string?> WrittenGenres(Harness h)
        => h.TagWriter.Calls.Select(c => c.Request.Fields.Genre);

    // @spec NAME-170, NAME-174
    [Fact]
    public async Task A_confident_lookup_keeps_each_tracks_genre_and_writes_it()
    {
        var h = new Harness();
        h.MusicBrainz.LookupReturns(Harness.Exact(WithGenres("r1", "Country", "Rock", null)));
        h.PutDisc(parts: h.PlacedAudioPart());

        await h.Begin();

        Assert.Equal(new[] { "Country", "Rock", null }, h.Applied().Tracks.Select(t => t.Genre));
        Assert.True(h.Applied().GenresLookedUp);
        Assert.Contains("Country", WrittenGenres(h));
        Assert.Contains("Rock", WrittenGenres(h));
        Assert.Empty(h.MusicBrainz.ReleaseRequests);
    }

    // @spec NAME-173
    [Fact]
    public async Task A_disc_named_from_its_own_text_takes_genres_from_the_year_and_cover_lookup()
    {
        var h = new Harness();
        h.MusicBrainz.LookupReturns(Harness.Exact(WithGenres("r1", "Country", "Country", "Country")));
        h.PutDisc(Harness.Description(text: Harness.CompleteText()));

        await h.Begin();

        Assert.All(h.Applied().Tracks, t => Assert.Equal("Country", t.Genre));
        Assert.Equal("Text One", h.Applied().Tracks[0].Title);
        Assert.True(h.Applied().GenresLookedUp);
    }

    // @spec NAME-176
    [Fact]
    public async Task At_start_a_disc_named_without_genres_is_looked_up_once_and_retagged()
    {
        var h = Placed(Result());
        h.MusicBrainz.Releases["r1"] = WithGenres("r1", "Country", "Rock", "Pop");

        await h.Retry(RetryTrigger.AppStart);
        await h.Retry(RetryTrigger.AppStart);

        Assert.Equal(new[] { "r1" }, h.MusicBrainz.ReleaseRequests);
        Assert.Equal(new[] { "Country", "Rock", "Pop" }, h.Applied().Tracks.Select(t => t.Genre));
        Assert.Equal(new[] { "Song 1", "Song 2", "Song 3" }, h.Applied().Tracks.Select(t => t.Title));
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Contains("Pop", WrittenGenres(h));
        Assert.Null(h.Records.Part(Harness.Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-176
    [Fact]
    public async Task A_release_with_no_genres_is_recorded_as_looked_up_and_nothing_is_rewritten()
    {
        var h = Placed(Result());
        h.MusicBrainz.Releases["r1"] = WithGenres("r1");

        await h.Retry(RetryTrigger.AppStart);

        Assert.True(h.Applied().GenresLookedUp);
        Assert.Empty(h.TagWriter.Calls);
    }

    // @spec NAME-176
    [Theory]
    [InlineData(null, false)]
    [InlineData("r1", true)]
    public async Task Nothing_is_asked_for_a_result_without_a_release_or_already_looked_up(string? releaseId, bool lookedUp)
    {
        var h = Placed(Result(releaseId, lookedUp));

        await h.Retry(RetryTrigger.AppStart);

        Assert.Empty(h.MusicBrainz.ReleaseRequests);
    }

    // @spec NAME-176
    [Fact]
    public async Task Only_the_app_starting_looks_genres_up()
    {
        var h = Placed(Result());

        await h.Retry(RetryTrigger.OtherRequestSucceeded);

        Assert.Empty(h.MusicBrainz.ReleaseRequests);
    }

    // @spec NAME-177
    [Fact]
    public async Task An_unanswered_genre_request_is_asked_again_at_a_later_start()
    {
        var h = Placed(Result());

        await h.Retry(RetryTrigger.AppStart);
        Assert.False(h.Applied().GenresLookedUp);

        h.MusicBrainz.Releases["r1"] = WithGenres("r1", "Country");
        await h.Retry(RetryTrigger.AppStart);

        Assert.True(h.Applied().GenresLookedUp);
        Assert.Equal("Country", h.Applied().Tracks[0].Genre);
    }

    // @spec NAME-177, NAME-178
    [Fact]
    public async Task A_pass_cut_short_is_taken_up_again_after_five_minutes()
    {
        var h = Placed(Result());

        await h.Retry(RetryTrigger.AppStart);

        Assert.Equal(h.Clock.Now + TimeSpan.FromMinutes(5), h.Naming.Genres!.NextTry);
        Assert.Equal((0, 1, (string?)null), (h.Naming.Genres.Done, h.Naming.Genres.Total, h.Naming.Genres.Album));

        h.MusicBrainz.Releases["r1"] = WithGenres("r1", "Country");
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.Settle(() => h.Naming.Genres is null);

        Assert.Equal("Country", h.Applied().Tracks[0].Genre);
        Assert.Equal(2, h.MusicBrainz.ReleaseRequests.Count);
    }

    // @spec NAME-178
    [Fact]
    public async Task How_far_the_look_up_has_got_is_reported_and_then_nothing()
    {
        var h = Placed(Result());
        h.MusicBrainz.Releases["r1"] = WithGenres("r1", "Country");
        var seen = new List<GenreProgress?>();
        h.Naming.GenresChanged += (_, _) => seen.Add(h.Naming.Genres);

        await h.Retry(RetryTrigger.AppStart);

        var songs = h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items.Count;
        var expected = Enumerable.Range(0, songs + 1)
            .Select(n => (GenreProgress?)new GenreProgress(0, 1, null, "Disc Album", n, songs, n, songs))
            .Append(null);
        Assert.Equal(expected, seen);
    }

    // @spec NAME-178
    [Fact]
    public async Task Nothing_is_reported_where_no_disc_needs_genres()
    {
        var h = Placed(Result(lookedUp: true));
        var changes = 0;
        h.Naming.GenresChanged += (_, _) => changes++;

        await h.Retry(RetryTrigger.AppStart);

        Assert.Equal(0, changes);
        Assert.Null(h.Naming.Genres);
    }

    // @spec NAME-179
    [Fact]
    public async Task Genre_requests_are_spaced_out_and_further_after_a_busy_server()
    {
        var h = new Harness();
        foreach (var n in new[] { 1, 2, 3 })
        {
            h.PutDisc(disc: new DiscIdentity("d" + n), state: DiscState.Finished,
                parts: h.PlacedAudioPart(Harness.Status(NamingStatus.Confident, applied: Result("r" + n))));
            h.MusicBrainz.Releases["r" + n] = WithGenres("r" + n);
        }

        h.MusicBrainz.BusyOnce.Add("r2");

        var pass = h.Naming.RetryAsync(RetryTrigger.AppStart, null, CancellationToken.None);
        Assert.Single(h.MusicBrainz.ReleaseRequests);

        h.Clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Single(h.MusicBrainz.ReleaseRequests);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await h.Settle(() => h.MusicBrainz.ReleaseRequests.Count == 2);

        // The second found the server busy, so the third waits twice as long.
        Assert.True(h.Naming.Genres!.Slowed);
        h.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(2, h.MusicBrainz.ReleaseRequests.Count);
        h.Clock.Advance(TimeSpan.FromSeconds(5));
        await pass;

        Assert.Equal(3, h.MusicBrainz.ReleaseRequests.Count);
    }

    // @spec NAME-175
    [Fact]
    public async Task Fill_in_offers_a_file_the_genre_of_the_track_with_its_title()
    {
        var h = new Harness();
        var file = h.Copied(@"a.mp3", title: "r1 track 2", album: "Disc Album", albumArtist: "Online Artist");
        h.PutFileDisc(NamingStatus.Confident, file,
            h.Copied(@"b.mp3", title: "Something else", album: "Disc Album", albumArtist: "Online Artist"),
            h.Copied(@"c.mp3", title: "r1 track 1", album: "Disc Album", albumArtist: "Online Artist"));
        h.MusicBrainz.SearchReturns(Harness.Found(WithGenres("r1", "Country", "Rock", "Pop")));

        await h.FillIn();

        var write = Assert.Single(h.WritesTo(file));
        Assert.Equal("Rock", write.Fields.Genre);
        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Mode);
    }
}
