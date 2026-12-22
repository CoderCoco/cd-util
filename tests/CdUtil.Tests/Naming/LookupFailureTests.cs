using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Fakes.FakeHttpTransport;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>Why a request got no answer, and what is told while it is tried again.</summary>
public class LookupFailureTests
{
    private const string DiscId = "I5l9cCSFccLKFEKS.7wqSZAorPU-";

    private readonly FakeClock clock = new();
    private readonly FakeHttpTransport transport;
    private readonly MusicBrainzClient musicBrainz;

    public LookupFailureTests()
    {
        transport = new FakeHttpTransport(clock);
        musicBrainz = new MusicBrainzClient(new OnlineGate(transport, clock, new FakeSystemInfo()));
    }

    private sealed class Told : IProgress<LookupAttempt>
    {
        public List<LookupAttempt> Attempts { get; } = new();
        public void Report(LookupAttempt value) => Attempts.Add(value);
    }

    private async Task<T> Drive<T>(Task<T> call)
    {
        await clock.RunUntilAsync(call, TimeSpan.FromMinutes(2));
        return await call;
    }

    private Task<OnlineReply<MbDiscLookup>> Lookup() => Drive(musicBrainz.LookupDiscAsync(
        DiscId, Harness.Description().TableOfContents.Value!, CancellationToken.None));

    private Task<OnlineReply<IReadOnlyList<MbRelease>>> Search(Told told) =>
        Drive(musicBrainz.SearchReleasesAsync("Album", "Artist", CancellationToken.None, told));

    // @spec NAME-109
    [Theory]
    [InlineData(500)]
    [InlineData(400)]
    public async Task An_error_answer_is_a_site_error_with_its_status(int status)
    {
        transport.Json(_ => true, "{}", status);

        var reply = await Lookup();

        Assert.False(reply.Answered);
        Assert.Equal(new LookupFailure(LookupFailureCause.SiteError, status), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_site_that_stays_busy_is_a_site_error_with_its_status()
    {
        transport.Json(_ => true, "{}", 503);

        var reply = await Search(new Told());

        Assert.Equal(new LookupFailure(LookupFailureCause.SiteError, 503), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_request_that_could_not_be_sent_is_no_connection()
    {
        transport.Failure = new HttpRequestException("No such host is known.");

        var reply = await Lookup();

        Assert.Equal(new LookupFailure(LookupFailureCause.NoConnection), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task No_answer_within_the_limit_is_timed_out()
    {
        transport.Hang = true;

        var reply = await Lookup();

        Assert.Equal(new LookupFailure(LookupFailureCause.TimedOut), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_transports_own_time_limit_is_timed_out()
    {
        transport.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

        var reply = await Lookup();

        Assert.Equal(new LookupFailure(LookupFailureCause.TimedOut), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_search_whose_track_fetch_fails_gives_that_cause()
    {
        transport.Json(a => a.Query.Contains("query="), """{ "releases": [ { "id": "r1" } ] }""");
        transport.Json(a => a.AbsolutePath.EndsWith("/release/r1"), "{}", 502);

        var reply = await Search(new Told());

        Assert.Equal(new LookupFailure(LookupFailureCause.SiteError, 502), reply.Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_disc_lookup_without_an_answer_records_its_cause_and_a_later_one_replaces_it()
    {
        var h = new Harness();
        h.PutDisc();
        var busy = new LookupFailure(LookupFailureCause.SiteError, 503);
        h.MusicBrainz.LookupReturns(new OnlineReply<MbDiscLookup>(false, null, "HTTP 503", busy));

        await h.Begin();

        Assert.Equal(NamingStatus.AwaitingAnswer, h.NamingOf().Status);
        Assert.Equal(busy, h.NamingOf().Failure);

        var offline = new LookupFailure(LookupFailureCause.NoConnection);
        h.MusicBrainz.LookupReturns(new OnlineReply<MbDiscLookup>(false, null, "failed", offline));
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Equal(offline, h.NamingOf().Failure);
    }

    // @spec NAME-109
    [Fact]
    public async Task A_text_search_without_an_answer_gives_its_cause()
    {
        var h = new Harness();
        h.PutDisc();
        var cause = new LookupFailure(LookupFailureCause.SiteError, 503);
        h.MusicBrainz.SearchReturns(new OnlineReply<IReadOnlyList<MbRelease>>(false, null, "HTTP 503", cause));

        var found = await h.Search("Album", "Artist");

        Assert.False(found.Answered);
        Assert.Equal(cause, found.Failure);
        Assert.Single(h.MusicBrainz.Searches);
    }

    // @spec NAME-110
    [Fact]
    public async Task Each_further_attempt_of_a_text_search_is_told_with_the_number_allowed()
    {
        transport.Script(_ => true, new Answer(503), new Answer(429), new Answer(503), new Answer(200, """{ "releases": [] }"""));
        var told = new Told();

        var reply = await Search(told);

        Assert.True(reply.Answered);
        Assert.Equal(
            new[] { new LookupAttempt(2, 4), new LookupAttempt(3, 4), new LookupAttempt(4, 4), new LookupAttempt(1, 4) },
            told.Attempts);
    }

    // @spec NAME-110
    [Fact]
    public async Task A_search_answered_first_time_tells_of_no_attempts()
    {
        transport.Json(_ => true, """{ "releases": [] }""");
        var told = new Told();

        await Search(told);

        Assert.Empty(told.Attempts);
    }

    // @spec NAME-110
    [Fact]
    public async Task Naming_passes_the_attempts_of_a_search_on_to_the_caller()
    {
        var h = new Harness();
        h.PutDisc();
        h.MusicBrainz.Attempts.Add(new LookupAttempt(2, 4));
        h.MusicBrainz.SearchReturns(Found(Release("r1")));
        var told = new Told();

        await h.Naming.SearchAsync(Disc, PartKind.AudioTracks, "Album", null, CancellationToken.None, told);

        Assert.Equal(new[] { new LookupAttempt(2, 4) }, told.Attempts);
    }

    // @spec NAME-111
    [Fact]
    public async Task No_match_with_album_and_artist_searches_once_more_with_them_exchanged()
    {
        var h = new Harness();
        h.PutDisc();
        h.MusicBrainz.SearchReturns((album, _) => album == "Real Album" ? Found(Release("r1")) : Found());

        var found = await h.Search("Real Artist", "Real Album");

        Assert.Equal(
            new[] { ("Real Artist", (string?)"Real Album"), ("Real Album", "Real Artist") }, h.MusicBrainz.Searches);
        Assert.True(found.Answered);
        Assert.True(found.Exchanged);
        Assert.Equal("r1", Assert.Single(found.Results).ReleaseId);
    }

    // @spec NAME-111
    [Fact]
    public async Task A_match_that_does_not_fit_the_disc_counts_as_no_match()
    {
        var h = new Harness();
        h.PutDisc();
        h.MusicBrainz.SearchReturns((album, _) =>
            album == "B" ? Found(Release("fits")) : Found(Release("too-short", media: Medium(1, 200))));

        var found = await h.Search("A", "B");

        Assert.True(found.Exchanged);
        Assert.Equal("fits", Assert.Single(found.Results).ReleaseId);
    }

    // @spec NAME-111
    [Fact]
    public async Task A_search_with_matches_or_without_an_artist_is_made_once()
    {
        var h = new Harness();
        h.PutDisc();
        h.MusicBrainz.SearchReturns(Found(Release("r1")));
        var found = await h.Search("Album", "Artist");
        Assert.False(found.Exchanged);
        Assert.Single(h.MusicBrainz.Searches);

        h.MusicBrainz.SearchReturns(Found());
        var none = await h.Search("Album", "  ");

        Assert.False(none.Exchanged);
        Assert.Equal(2, h.MusicBrainz.Searches.Count);
    }

    // @spec NAME-111
    [Fact]
    public async Task No_match_either_way_round_is_no_match_and_not_exchanged()
    {
        var h = new Harness();
        h.PutDisc();

        var found = await h.Search("A", "B");

        Assert.True(found.Answered);
        Assert.False(found.Exchanged);
        Assert.Empty(found.Results);
        Assert.Equal(2, h.MusicBrainz.Searches.Count);
    }

    // @spec NAME-111, NAME-041
    [Fact]
    public async Task An_exchanged_search_without_an_answer_is_not_reported_as_no_match()
    {
        var h = new Harness();
        h.PutDisc();
        var cause = new LookupFailure(LookupFailureCause.TimedOut);
        h.MusicBrainz.SearchReturns((album, _) =>
            album == "A" ? Found() : new OnlineReply<IReadOnlyList<MbRelease>>(false, null, "timed out", cause));

        var found = await h.Search("A", "B");

        Assert.False(found.Answered);
        Assert.Equal(cause, found.Failure);
    }
}
