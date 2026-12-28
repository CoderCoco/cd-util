using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

public class OnlineClientTests
{
    private const string DiscId = "I5l9cCSFccLKFEKS.7wqSZAorPU-";
    private const string VariousArtistsMbid = "89ad4ac3-39f7-470e-963a-56509c546377";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    private readonly FakeClock clock = new();
    private readonly FakeHttpTransport transport;
    private readonly MusicBrainzClient musicBrainz;
    private readonly CoverArtClient coverArt;

    public OnlineClientTests()
    {
        transport = new FakeHttpTransport(clock);
        var gate = new OnlineGate(transport, clock, new FakeSystemInfo());
        musicBrainz = new MusicBrainzClient(gate);
        coverArt = new CoverArtClient(gate);
    }

    private static TableOfContents Toc => Harness.Description().TableOfContents.Value!;

    // The gate may pace requests on the fake clock, so every call is driven forward.
    private async Task<T> Drive<T>(Task<T> call)
    {
        await clock.RunUntilAsync(call, TimeSpan.FromMinutes(1));
        return await call;
    }

    private Task<OnlineReply<MbDiscLookup>> Lookup() => Drive(musicBrainz.LookupDiscAsync(DiscId, Toc, CancellationToken.None));

    private static bool IsDiscIdRequest(Uri a) => a.AbsolutePath.Contains("/ws/2/discid/");

    private static string ReleaseJson(string id, string title, string artistCredit, string? date, bool front) => $$"""
        {
          "id": "{{id}}",
          "title": "{{title}}",
          {{(date is null ? "" : $"\"date\": \"{date}\",")}}
          "artist-credit": [{{artistCredit}}],
          "release-group": { "id": "rg-{{id}}" },
          "cover-art-archive": { "front": {{(front ? "true" : "false")}}, "artwork": {{(front ? "true" : "false")}}, "count": {{(front ? 1 : 0)}} },
          "media": [
            {
              "position": 2,
              "track-count": 2,
              "tracks": [
                { "position": 1, "number": "1", "title": "First Song", "length": 200000,
                  "artist-credit": [{ "name": "Guest", "joinphrase": "", "artist": { "id": "g", "name": "Guest" } }] },
                { "position": 2, "number": "2", "title": "Second Song", "length": null }
              ]
            }
          ]
        }
        """;

    private static string Credit(string name, string id = "a1", string join = "")
        => $$"""{ "name": "{{name}}", "joinphrase": "{{join}}", "artist": { "id": "{{id}}", "name": "{{name}}" } }""";

    // @spec NAME-001, NAME-020
    [Fact]
    public async Task Disc_id_lookup_asks_MusicBrainz_for_the_disc_id_with_the_table_of_contents_attached()
    {
        transport.Json(IsDiscIdRequest, """{ "error": "Not Found" }""", 404);

        await Lookup();

        var request = Assert.Single(transport.Requests);
        Assert.Equal("musicbrainz.org", request.Address.Host);
        Assert.EndsWith("/ws/2/discid/" + DiscId, request.Address.AbsolutePath);
        var query = Uri.UnescapeDataString(request.Address.Query);
        Assert.Contains("fmt=json", query);
        var toc = query.TrimStart('?').Split('&').Single(p => p.StartsWith("toc="))[4..]
            .Split(new[] { '+', ' ' }).Select(int.Parse).ToArray();
        // first track, last track, lead-out, then one offset per track
        Assert.Equal(6, toc.Length);
        Assert.Equal(new[] { 1, 3 }, toc[..2]);
        Assert.Equal(200 * 75, toc[4] - toc[3]);
        Assert.Equal(180 * 75, toc[5] - toc[4]);
        Assert.Equal(240 * 75, toc[2] - toc[5]);
    }

    // @spec NAME-170, NAME-171, NAME-172
    [Theory]
    [InlineData("""[{ "name": "rock", "count": 2 }, { "name": "hip hop", "count": 5 }]""", "[]", "[]", "Hip Hop")]
    [InlineData("""[{ "name": "rock", "count": 2 }, { "name": "pop", "count": 2 }]""", "[]", "[]", "Pop")]
    [InlineData("[]", """[{ "name": "r&b", "count": 1 }]""", """[{ "name": "rock", "count": 9 }]""", "R&B")]
    [InlineData("[]", "[]", """[{ "name": "lo-fi", "count": 1 }]""", "Lo-Fi")]
    [InlineData("[]", "[]", "[]", null)]
    public async Task A_tracks_genre_comes_from_its_recording_then_the_release_then_the_group(
        string recording, string release, string group, string? expected)
    {
        transport.Json(IsDiscIdRequest, $$"""
            { "id": "{{DiscId}}", "releases": [ {
              "id": "r1", "title": "Album", "genres": {{release}},
              "release-group": { "id": "rg", "genres": {{group}} },
              "media": [ { "position": 1, "tracks": [
                { "position": 1, "title": "Song", "recording": { "genres": {{recording}} } } ] } ]
            } ] }
            """);

        var reply = await Lookup();

        Assert.Equal(expected, reply.Value!.Releases[0].Media[0].Tracks[0].Genre);
        Assert.Contains("+genres", Assert.Single(transport.Requests).Address.Query);
    }

    // @spec NAME-021, NAME-022, NAME-026
    [Fact]
    public async Task An_exact_disc_id_answer_is_parsed_with_releases_tracks_dates_and_cover_art()
    {
        transport.Json(IsDiscIdRequest, $$"""
            { "id": "{{DiscId}}", "releases": [
              {{ReleaseJson("r1", "Album", Credit("Alice", join: " & ") + "," + Credit("Bob", "a2"), "1994-03", true)}},
              {{ReleaseJson("r2", "Album", Credit("Alice"), null, false)}}
            ] }
            """);

        var reply = await Lookup();

        Assert.True(reply.Answered);
        Assert.Equal(MbDiscMatch.Exact, reply.Value!.Match);
        Assert.Equal(2, reply.Value.Releases.Count);
        var first = reply.Value.Releases[0];
        Assert.Equal("r1", first.Id);
        Assert.Equal("rg-r1", first.ReleaseGroupId);
        Assert.Equal("Album", first.Title);
        Assert.Equal("Alice & Bob", first.Artist);
        Assert.False(first.IsVariousArtists);
        Assert.Equal("1994-03", first.Date);
        Assert.True(first.HasCoverArt);
        var medium = Assert.Single(first.Media);
        Assert.Equal(2, medium.Position);
        Assert.Equal(new[] { "First Song", "Second Song" }, medium.Tracks.Select(t => t.Title));
        Assert.Equal("Guest", medium.Tracks[0].Artist);
        Assert.Equal(TimeSpan.FromSeconds(200), medium.Tracks[0].Length);
        Assert.Null(medium.Tracks[1].Length);
        Assert.Null(reply.Value.Releases[1].Date);
        Assert.False(reply.Value.Releases[1].HasCoverArt);
    }

    // @spec NAME-023
    [Fact]
    public async Task Releases_found_by_table_of_contents_alone_are_reported_as_approximate()
    {
        transport.Json(IsDiscIdRequest, $$"""
            { "release-count": 1, "release-offset": 0,
              "releases": [ {{ReleaseJson("r1", "Album", Credit("Alice"), "1994", false)}} ] }
            """);

        var reply = await Lookup();

        Assert.Equal(MbDiscMatch.Approximate, reply.Value!.Match);
        Assert.Equal("r1", Assert.Single(reply.Value.Releases).Id);
    }

    // @spec NAME-024, NAME-041
    [Fact]
    public async Task A_not_found_answer_to_a_disc_id_lookup_is_an_answer_with_no_matches()
    {
        transport.Json(IsDiscIdRequest, """{ "error": "Not Found" }""", 404);

        var reply = await Lookup();

        Assert.True(reply.Answered);
        Assert.Equal(MbDiscMatch.None, reply.Value!.Match);
        Assert.Empty(reply.Value.Releases);
    }

    // @spec NAME-006
    [Fact]
    public async Task A_release_credited_to_the_Various_Artists_artist_is_flagged_as_such()
    {
        transport.Json(IsDiscIdRequest, $$"""
            { "id": "{{DiscId}}", "releases": [ {{ReleaseJson("r1", "Hits", Credit("Various Artists", VariousArtistsMbid), "1999", false)}} ] }
            """);

        var reply = await Lookup();

        Assert.True(Assert.Single(reply.Value!.Releases).IsVariousArtists);
    }

    // @spec NAME-040, NAME-041
    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    public async Task A_server_error_is_no_answer_rather_than_no_match(int status)
    {
        transport.Json(IsDiscIdRequest, """{ "error": "busy" }""", status);

        var reply = await Lookup();

        Assert.False(reply.Answered);
    }

    // @spec NAME-040, NAME-041
    [Fact]
    public async Task A_failed_request_is_no_answer_rather_than_no_match()
    {
        transport.Failure = new HttpRequestException("no network");

        var lookup = await Lookup();
        var search = await Drive(musicBrainz.SearchReleasesAsync("Album", null, CancellationToken.None));

        Assert.False(lookup.Answered);
        Assert.False(search.Answered);
    }

    // @spec NAME-040
    [Fact]
    public async Task A_request_with_no_reply_is_given_up_after_10_seconds()
    {
        transport.Hang = true;

        var call = musicBrainz.LookupDiscAsync(DiscId, Toc, CancellationToken.None);
        var elapsed = await clock.RunUntilAsync(call, TimeSpan.FromSeconds(10));

        Assert.Equal(TimeSpan.FromSeconds(10), elapsed);
        Assert.False((await call).Answered);
    }

    // @spec NAME-030, NAME-031
    [Fact]
    public async Task A_text_search_returns_releases_with_their_tracks_in_the_order_MusicBrainz_ranked_them()
    {
        // As in the real service, the search names the releases and each release's tracks are looked up.
        transport.Json(
            a => a.AbsolutePath.EndsWith("/ws/2/release/r2") , ReleaseJson("r2", "Second", Credit("Alice"), "2001", true));
        transport.Json(
            a => a.AbsolutePath.EndsWith("/ws/2/release/r1"), ReleaseJson("r1", "First", Credit("Alice"), "1990", false));
        transport.Json(
            a => a.AbsolutePath.TrimEnd('/').EndsWith("/ws/2/release"),
            """
            { "count": 2, "offset": 0, "releases": [
              { "id": "r2", "score": 100, "title": "Second", "date": "2001", "artist-credit": [{ "name": "Alice", "artist": { "id": "a1", "name": "Alice" } }] },
              { "id": "r1", "score": 80, "title": "First", "date": "1990", "artist-credit": [{ "name": "Alice", "artist": { "id": "a1", "name": "Alice" } }] }
            ] }
            """);

        var reply = await Drive(musicBrainz.SearchReleasesAsync("Some Album", "Alice", CancellationToken.None));

        Assert.True(reply.Answered);
        Assert.Equal(new[] { "r2", "r1" }, reply.Value!.Select(r => r.Id));
        Assert.All(reply.Value!, r => Assert.Equal(2, Assert.Single(r.Media).Tracks.Count));
        var search = Uri.UnescapeDataString(transport.Requests[0].Address.Query).Replace('+', ' ');
        Assert.Contains("Some Album", search);
        Assert.Contains("Alice", search);
    }

    // @spec NAME-080
    [Fact]
    public async Task Requests_from_both_services_leave_at_most_one_per_second()
    {
        var calls = Task.WhenAll(
            musicBrainz.LookupDiscAsync(DiscId, Toc, CancellationToken.None),
            coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None),
            coverArt.GetFrontCoverForReleaseGroupAsync("g1", CancellationToken.None));
        await clock.RunUntilAsync(calls, TimeSpan.FromMinutes(1));

        var times = transport.Requests.Select(r => r.At).OrderBy(t => t).ToList();
        Assert.Equal(3, times.Count);
        Assert.True(times[1] - times[0] >= TimeSpan.FromSeconds(1));
        Assert.True(times[2] - times[1] >= TimeSpan.FromSeconds(1));
    }

    // @spec NAME-081
    [Fact]
    public async Task The_user_agent_holds_the_app_name_version_and_project_page_and_nothing_else()
    {
        await Lookup();
        await Drive(coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None));

        Assert.Equal(2, transport.Requests.Count);
        Assert.All(transport.Requests, r =>
        {
            Assert.Equal("DiscTaker/4.5.6 ( https://github.com/CoderCoco/cd-util )", r.UserAgent);
        });
    }

    // @spec NAME-082
    [Fact]
    public async Task Covers_are_fetched_from_the_Cover_Art_Archive_for_a_release_or_a_release_group()
    {
        transport.Bytes(a => a.AbsolutePath == "/release/r1/front", new byte[] { 1, 1 });
        transport.Bytes(a => a.AbsolutePath == "/release-group/g1/front", new byte[] { 2, 2 });

        var release = await Drive(coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None));
        var group = await Drive(coverArt.GetFrontCoverForReleaseGroupAsync("g1", CancellationToken.None));

        Assert.Equal(new byte[] { 1, 1 }, release.Value);
        Assert.Equal(new byte[] { 2, 2 }, group.Value);
        Assert.All(transport.Requests, r => Assert.Equal("coverartarchive.org", r.Address.Host));
    }

    // @spec NAME-082
    [Fact]
    public async Task A_release_with_no_cover_is_answered_with_no_image()
    {
        var reply = await Drive(coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None));

        Assert.True(reply.Answered);
        Assert.Null(reply.Value);
    }

    // @spec NAME-082, NAME-168
    [Fact]
    public async Task A_refused_cover_says_the_status_the_site_gave()
    {
        transport.Bytes(a => a.AbsolutePath == "/release/r1/front", Array.Empty<byte>(), 403);

        var reply = await Drive(coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None));

        Assert.False(reply.Answered);
        Assert.Equal(new LookupFailure(LookupFailureCause.SiteError, 403), reply.Failure);
    }

    // @spec NAME-083
    [Fact]
    public async Task A_cover_download_that_fails_is_no_answer()
    {
        transport.Failure = new HttpRequestException("reset");

        var reply = await Drive(coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None)).WaitAsync(Guard);

        Assert.False(reply.Answered);
    }
}
