using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

public class FewerRequestsTests
{
    private readonly FakeClock clock = new();
    private readonly FakeHttpTransport transport;
    private readonly FakeDiagnostics diagnostics = new();
    private readonly MusicBrainzClient musicBrainz;

    public FewerRequestsTests()
    {
        transport = new FakeHttpTransport(clock);
        musicBrainz = new MusicBrainzClient(new OnlineGate(transport, clock, new FakeSystemInfo(), diagnostics));
    }

    private async Task<T> Drive<T>(Task<T> call)
    {
        await clock.RunUntilAsync(call, TimeSpan.FromMinutes(5));
        return await call;
    }

    private Task<OnlineReply<IReadOnlyList<MbRelease>>> Search(int fewestTracks = 0)
        => Drive(musicBrainz.SearchReleasesAsync("Album", "Artist", CancellationToken.None, fewestTracks: fewestTracks));

    private static bool IsSearch(Uri a) => a.Query.Contains("query=");

    private static bool IsBrowse(Uri a) => a.Query.Contains("release-group=");

    private static string Found(string id, string group, int tracks = 2)
        => $$"""{ "id": "{{id}}", "release-group": { "id": "{{group}}" }, "media": [ { "track-count": {{tracks}} } ] }""";

    private static string Full(string id)
        => $$"""
           { "id": "{{id}}", "title": "Album {{id}}", "media": [ { "position": 1, "tracks": [
             { "position": 1, "title": "One", "length": 1000 }, { "position": 2, "title": "Two", "length": 1000 } ] } ] }
           """;

    private void SearchFinds(params string[] found)
        => transport.Json(IsSearch, $$"""{ "releases": [ {{string.Join(",", found)}} ] }""");

    private void GroupHolds(string group, params string[] ids)
        => transport.Json(
            a => a.Query.Contains("release-group=" + group),
            $$"""{ "release-count": {{ids.Length}}, "release-offset": 0, "releases": [ {{string.Join(",", ids.Select(Full))}} ] }""");

    private void ReleaseIs(string id) => transport.Json(a => a.AbsolutePath.EndsWith("/release/" + id), Full(id));

    private int Sent => transport.Requests.Count;

    // @spec NAME-115, NAME-031
    [Fact]
    public async Task Releases_of_one_group_are_listed_in_one_request_and_keep_the_ranking()
    {
        SearchFinds(Found("r3", "g"), Found("r1", "g"), Found("r2", "g"));
        GroupHolds("g", "r1", "r2", "r3", "unwanted");

        var reply = await Search();

        Assert.Equal(new[] { "r3", "r1", "r2" }, reply.Value!.Select(r => r.Id));
        Assert.Equal(2, Sent);
        var browse = transport.Requests[1].Address.Query;
        Assert.Contains("limit=100", browse);
        Assert.Contains("recordings", browse);
    }

    // @spec NAME-115
    [Fact]
    public async Task A_release_alone_in_its_group_is_asked_for_by_its_identifier()
    {
        SearchFinds(Found("r1", "g1"));
        ReleaseIs("r1");

        var reply = await Search();

        Assert.Equal("r1", Assert.Single(reply.Value!).Id);
        Assert.EndsWith("/release/r1", transport.Requests[1].Address.AbsolutePath);
    }

    // @spec NAME-116
    [Fact]
    public async Task Releases_the_list_does_not_supply_are_asked_for_singly()
    {
        SearchFinds(Found("r1", "g"), Found("r2", "g"), Found("r3", "g"));
        transport.Json(IsBrowse, $$"""{ "release-count": 500, "releases": [ {{Full("r1")}} ] }""");
        ReleaseIs("r2");
        ReleaseIs("r3");

        var reply = await Search();

        Assert.Equal(new[] { "r1", "r2", "r3" }, reply.Value!.Select(r => r.Id));
        Assert.Equal(4, Sent); // search, one part of the list, two releases
    }

    // @spec NAME-116
    [Fact]
    public async Task The_next_part_of_a_list_is_read_while_it_is_worth_it()
    {
        SearchFinds(Found("r1", "g"), Found("r2", "g"), Found("r3", "g"), Found("r4", "g"));
        transport.Json(a => IsBrowse(a) && a.Query.Contains("offset=0"),
            $$"""{ "release-count": 4, "releases": [ {{Full("r1")}}, {{Full("r2")}} ] }""");
        transport.Json(a => IsBrowse(a) && a.Query.Contains("offset=2"),
            $$"""{ "release-count": 4, "releases": [ {{Full("r3")}}, {{Full("r4")}} ] }""");

        var reply = await Search();

        Assert.Equal(4, reply.Value!.Count);
        Assert.Equal(3, Sent);
    }

    // @spec NAME-114
    [Fact]
    public async Task A_release_with_too_few_tracks_on_every_disc_is_not_asked_for()
    {
        SearchFinds(Found("short", "g1", tracks: 1), Found("exact", "g2", tracks: 2), Found("longer", "g3", tracks: 3));
        ReleaseIs("exact");
        ReleaseIs("longer");

        var reply = await Search(fewestTracks: 2);

        Assert.Equal(new[] { "exact", "longer" }, reply.Value!.Select(r => r.Id));
        Assert.Equal(3, Sent);
    }

    // @spec NAME-112, NAME-113, NAME-086
    [Fact]
    public async Task A_repeated_search_and_a_release_already_received_send_nothing()
    {
        SearchFinds(Found("r1", "g"), Found("r2", "g"));
        GroupHolds("g", "r1", "r2");
        await Search();

        var again = await Search();
        var picked = await Drive(musicBrainz.GetReleaseAsync("r2", CancellationToken.None));

        Assert.Equal(2, again.Value!.Count);
        Assert.Equal("Album r2", picked.Value!.Title);
        Assert.Equal(2, Sent);
    }

    // @spec NAME-113
    [Fact]
    public async Task A_search_that_found_nothing_is_sent_again()
    {
        SearchFinds();

        await Search();
        await Search();

        Assert.Equal(2, Sent);
    }

    // @spec NAME-112
    [Fact]
    public async Task A_release_received_from_a_disc_id_lookup_is_not_fetched_again()
    {
        transport.Json(a => a.AbsolutePath.Contains("/discid/"), $$"""{ "id": "d", "releases": [ {{Full("r1")}} ] }""");
        var toc = Harness.Description().TableOfContents.Value!;
        await Drive(musicBrainz.LookupDiscAsync("d", toc, CancellationToken.None));

        var reply = await Drive(musicBrainz.GetReleaseAsync("r1", CancellationToken.None));

        Assert.Equal("r1", reply.Value!.Id);
        Assert.Equal(1, Sent);
    }

    // @spec NAME-117
    [Fact]
    public async Task A_busy_answer_is_logged_with_what_the_service_said()
    {
        transport.Script(_ => true,
            new FakeHttpTransport.Answer(503, """{ "error": "The server is currently busy." }"""),
            new FakeHttpTransport.Answer(200, """{ "releases": [] }"""));

        await Search();

        Assert.Contains(diagnostics.Lines, l => l.Message.Contains("HTTP 503: The server is currently busy."));
    }
}
