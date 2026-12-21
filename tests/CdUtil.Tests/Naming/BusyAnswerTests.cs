using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Fakes.FakeHttpTransport;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>A server answering "busy" (503) or "too many requests" (429), over the real clients and gate.</summary>
public class BusyAnswerTests
{
    private const string DiscId = "I5l9cCSFccLKFEKS.7wqSZAorPU-";

    private const string ReleasesJson = """
        { "id": "I5l9cCSFccLKFEKS.7wqSZAorPU-", "releases": [ { "id": "r1", "title": "Album" } ] }
        """;

    private readonly FakeClock clock = new();
    private readonly FakeHttpTransport transport;
    private readonly MusicBrainzClient musicBrainz;
    private readonly CoverArtClient coverArt;
    private readonly DateTimeOffset start;

    public BusyAnswerTests()
    {
        transport = new FakeHttpTransport(clock);
        var gate = new OnlineGate(transport, clock, new FakeSystemInfo());
        musicBrainz = new MusicBrainzClient(gate);
        coverArt = new CoverArtClient(gate);
        start = clock.Now;
    }

    private static TableOfContents Toc => Description().TableOfContents.Value!;

    private static bool IsDiscIdRequest(Uri a) => a.Host == "musicbrainz.org" && a.AbsolutePath.Contains("/ws/2/discid/");

    private static bool IsCoverRequest(Uri a) => a.Host == "coverartarchive.org";

    private static Answer Busy(int status = 503) => new(status);

    private static Answer Ok(string body = ReleasesJson) => new(200, body);

    private Task<OnlineReply<MbDiscLookup>> Lookup() => musicBrainz.LookupDiscAsync(DiscId, Toc, CancellationToken.None);

    /// <summary>When each request left, in seconds of fake time from the start of the test.</summary>
    private double[] SendTimes() => transport.Requests.Select(r => (r.At - start).TotalSeconds).ToArray();

    // Moves fake time on in small steps, letting the code under test catch up after each one, so
    // that the times requests are sent at do not depend on how continuations are scheduled.
    private async Task PassTime(TimeSpan by)
    {
        var step = TimeSpan.FromMilliseconds(250);
        await Settle();
        for (var passed = TimeSpan.Zero; passed < by; passed += step)
        {
            clock.Advance(step);
            await Settle();
        }
    }

    private static Task Settle() => Task.Delay(1);

    private async Task Finish(Task task)
    {
        var limit = clock.Now + TimeSpan.FromMinutes(2);
        await Settle();
        while (!task.IsCompleted)
        {
            Assert.True(clock.Now < limit, "Still not complete after 2 minutes on the fake clock.");
            await PassTime(TimeSpan.FromMilliseconds(250));
        }

        await task;
    }

    // @spec NAME-089
    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    public async Task A_busy_answer_has_the_same_request_sent_again_after_2_seconds(int status)
    {
        transport.Script(IsDiscIdRequest, Busy(status), Ok());

        var call = Lookup();
        await Finish(call);

        Assert.Equal(new double[] { 0, 2 }, SendTimes());
        Assert.Equal(transport.Requests[0].Address, transport.Requests[1].Address);
        var reply = await call;
        Assert.True(reply.Answered);
        Assert.Equal("r1", Assert.Single(reply.Value!.Releases).Id);
    }

    // @spec NAME-089
    [Fact]
    public async Task A_second_busy_answer_is_followed_by_a_wait_of_4_seconds()
    {
        transport.Script(IsDiscIdRequest, Busy(), Busy(429), Ok());

        var call = Lookup();
        await Finish(call);

        Assert.Equal(new double[] { 0, 2, 6 }, SendTimes());
        Assert.True((await call).Answered);
    }

    // @spec NAME-089
    [Fact]
    public async Task A_third_busy_answer_is_followed_by_a_wait_of_8_seconds()
    {
        transport.Script(IsDiscIdRequest, Busy(), Busy(), Busy(), Ok());

        var call = Lookup();
        await Finish(call);

        Assert.Equal(new double[] { 0, 2, 6, 14 }, SendTimes());
        Assert.Single(transport.Requests.Select(r => r.Address).Distinct());
        var reply = await call;
        Assert.True(reply.Answered);
        Assert.Equal("r1", Assert.Single(reply.Value!.Releases).Id);
    }

    // @spec NAME-090
    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    public async Task A_fourth_busy_answer_is_a_failed_request(int status)
    {
        transport.Script(IsDiscIdRequest, Busy(status), Busy(status), Busy(status), Busy(status), Ok());

        var call = Lookup();
        await Finish(call);
        await PassTime(TimeSpan.FromSeconds(30));

        Assert.Equal(new double[] { 0, 2, 6, 14 }, SendTimes());
        Assert.False((await call).Answered);
    }

    // @spec NAME-090
    [Fact]
    public async Task A_disc_whose_lookup_stays_busy_is_recorded_as_awaiting_an_answer()
    {
        var h = new Harness();
        var sends = new FakeHttpTransport(clock);
        var gate = new OnlineGate(sends, clock, new FakeSystemInfo());
        var naming = new NamingService(
            new MusicBrainzClient(gate), new CoverArtClient(gate), h.Records, h.Library, h.TagReader, h.TagWriter,
            h.Scaler, clock, h.Diagnostics);
        var events = new List<NamingChangedEvent>();
        naming.NamingChanged += (_, e) => events.Add(e);
        h.PutDisc();
        sends.Script(_ => true, Busy(), Busy(), Busy(), Busy(), Ok());

        await naming.BeginAsync(Disc, PartKind.AudioTracks, CancellationToken.None);
        await Finish(naming.WhenIdleAsync());
        await PassTime(TimeSpan.FromSeconds(30));

        Assert.Equal(4, sends.Requests.Count);
        var part = h.NamingOf();
        Assert.Equal(NamingStatus.AwaitingAnswer, part.Status);
        Assert.True(part.RetryDue);
        Assert.Null(part.AppliedResult);
        Assert.Empty(part.Candidates);
        Assert.Contains(new NamingChangedEvent(Disc, PartKind.AudioTracks, NamingStatus.AwaitingAnswer), events);
    }

    // @spec NAME-089
    [Fact]
    public async Task An_error_other_than_busy_is_not_repeated()
    {
        transport.Script(IsDiscIdRequest, new Answer(500), Ok());

        var call = Lookup();
        await Finish(call);
        await PassTime(TimeSpan.FromSeconds(30));

        Assert.Single(transport.Requests);
        Assert.False((await call).Answered);
    }

    // @spec NAME-089
    [Fact]
    public async Task Repeating_stops_at_the_first_answer_that_is_not_busy()
    {
        transport.Script(IsDiscIdRequest, Busy(), new Answer(500), Ok());

        var call = Lookup();
        await Finish(call);
        await PassTime(TimeSpan.FromSeconds(30));

        Assert.Equal(new double[] { 0, 2 }, SendTimes());
        Assert.False((await call).Answered);
    }

    // @spec NAME-089
    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    public async Task A_cover_request_answered_busy_is_sent_again_too(int status)
    {
        transport.Script(IsCoverRequest, Busy(status), Ok("cover"));

        var call = coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None);
        await Finish(call);

        Assert.Equal(new double[] { 0, 2 }, SendTimes());
        Assert.Equal(transport.Requests[0].Address, transport.Requests[1].Address);
        var reply = await call;
        Assert.True(reply.Answered);
        Assert.Equal("cover"u8.ToArray(), reply.Value);
    }

    // The 10 seconds are each send's own: here the three answers take 24 seconds in all.
    // @spec NAME-089
    [Fact]
    public async Task Each_repeat_has_10_seconds_of_its_own_and_its_wait_starts_at_the_busy_answer()
    {
        var after = TimeSpan.FromSeconds(6);
        transport.Script(
            IsDiscIdRequest,
            new Answer(503, After: after),
            new Answer(503, After: after),
            new Answer(200, ReleasesJson, after));

        var call = Lookup();
        await Finish(call);

        Assert.Equal(new double[] { 0, 8, 18 }, SendTimes());
        Assert.True((await call).Answered);
    }

    // @spec NAME-089
    [Fact]
    public async Task A_repeat_that_gets_no_reply_fails_after_10_seconds_and_is_not_sent_again()
    {
        transport.Script(IsDiscIdRequest, Busy(), new Answer(0, Never: true), Ok());

        var call = Lookup();
        await Finish(call);
        var finished = (clock.Now - start).TotalSeconds;
        await PassTime(TimeSpan.FromSeconds(30));

        Assert.Equal(new double[] { 0, 2 }, SendTimes());
        Assert.Equal(12, finished);
        Assert.False((await call).Answered);
    }

    // @spec NAME-091
    [Fact]
    public async Task No_other_request_is_sent_while_one_is_waiting_to_be_repeated()
    {
        transport.Script(IsDiscIdRequest, Busy(), Busy(), Busy(), Ok());
        transport.Script(IsCoverRequest, Ok("cover"));

        var lookup = Lookup();
        await PassTime(TimeSpan.FromMilliseconds(500));
        var cover = coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None);
        await Finish(Task.WhenAll(lookup, cover));

        var hosts = transport.Requests.Select(r => r.Address.Host).ToArray();
        Assert.Equal(
            new[] { "musicbrainz.org", "musicbrainz.org", "musicbrainz.org", "musicbrainz.org", "coverartarchive.org" },
            hosts);
        var times = SendTimes();
        Assert.Equal(new double[] { 0, 2, 6, 14 }, times[..4]);
        Assert.True(times[4] >= 15, $"the other request left at {times[4]} s");
        Assert.True((await lookup).Answered);
        Assert.True((await cover).Answered);
    }

    // @spec NAME-091
    [Fact]
    public async Task A_request_held_back_by_a_busy_one_still_goes_out_when_that_one_fails()
    {
        transport.Script(IsDiscIdRequest, Busy());
        transport.Script(IsCoverRequest, Ok("cover"));

        var lookup = Lookup();
        await PassTime(TimeSpan.FromMilliseconds(500));
        var cover = coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None);
        await Finish(Task.WhenAll(lookup, cover));

        Assert.Equal(5, transport.Requests.Count);
        Assert.Equal("coverartarchive.org", transport.Requests[4].Address.Host);
        Assert.True(SendTimes()[4] >= 15, $"the other request left at {SendTimes()[4]} s");
        Assert.False((await lookup).Answered);
        Assert.True((await cover).Answered);
    }

    // @spec NAME-080
    [Fact]
    public async Task Repeats_and_the_requests_around_them_still_leave_at_most_one_per_second()
    {
        transport.Script(IsDiscIdRequest, Busy(), Ok());
        transport.Script(IsCoverRequest, Ok("cover"));

        var lookup = Lookup();
        var first = coverArt.GetFrontCoverForReleaseAsync("r1", CancellationToken.None);
        var second = coverArt.GetFrontCoverForReleaseGroupAsync("g1", CancellationToken.None);
        await Finish(Task.WhenAll(lookup, first, second));

        var times = SendTimes();
        Assert.Equal(4, times.Length);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 1));
    }
}
