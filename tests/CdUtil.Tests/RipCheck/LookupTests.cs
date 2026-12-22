using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.RipCheck;

public class LookupTests
{
    private static readonly string Address = "https://db.cue.tools/lookup2.php?version=3&ctdb=1&fuzzy=0&metadata=none&toc=";

    private static readonly TableOfContents TwoTracks = new(
        new[] { new TocSession(1, 1, 2, 30000) },
        new[] { new TocTrack(1, 1, TrackType.Audio, 0, 15000), new TocTrack(2, 1, TrackType.Audio, 15000, 15000) },
        Array.Empty<byte>());

    private static void Answer(Rig rig, params FakeHttpTransport.Answer[] answers) => rig.Http.Script(_ => true, answers);

    // @spec CHECK-001
    [Fact]
    public async Task The_address_names_every_tracks_start_and_the_lead_out_with_data_tracks_marked()
    {
        var rig = new Rig();
        var toc = new TableOfContents(
            new[] { new TocSession(1, 1, 3, 40000), new TocSession(2, 4, 4, 90000) },
            new[]
            {
                new TocTrack(1, 1, TrackType.Data, 0, 1000),
                new TocTrack(2, 1, TrackType.Audio, 1000, 14000),
                new TocTrack(3, 1, TrackType.Audio, 15000, 25000),
                new TocTrack(4, 2, TrackType.Data, 51400, 38600),
            },
            Array.Empty<byte>());

        await rig.LookUp(toc);

        Assert.Equal(Address + "-0:1000:15000:-51400:90000", Assert.Single(rig.Http.Requests).Address.OriginalString);
    }

    // @spec CHECK-002
    [Fact]
    public async Task The_request_carries_the_apps_user_agent()
    {
        var rig = new Rig();

        await rig.LookUp(TwoTracks);

        Assert.Equal("CdUtil/1.0.0 ( https://github.com/CoderCoco/cd-util )", Assert.Single(rig.Http.Requests).UserAgent);
    }

    // @spec CHECK-003
    [Fact]
    public async Task An_address_given_in_a_reply_is_never_asked_for()
    {
        var rig = new Rig();
        Answer(rig, new FakeHttpTransport.Answer(200, Reply.Xml(Reply.Entry(5, new uint[] { 1, 2 },
            extra: "hasparity=\"http://p.cuetools.net/1\" syndrome=\"abc\""))));

        var lookup = await rig.LookUp(TwoTracks);

        Assert.Equal(RipLookupOutcome.Found, lookup.Result.Outcome);
        Assert.Single(rig.Http.Requests);
    }

    // @spec CHECK-004
    [Fact]
    public async Task Only_entries_of_the_right_stride_and_track_count_are_used()
    {
        var rig = new Rig();
        Answer(rig, new FakeHttpTransport.Answer(200, Reply.Xml(
            Reply.Entry(23, new uint[] { 0xAABBCCDD, 0x00000011 }),
            Reply.Entry(9, new uint[] { 1, 2 }, stride: 2940),
            Reply.Entry(8, new uint[] { 1 }),
            Reply.Entry(7, new uint[] { 1, 2, 3 }),
            "<entry confidence=\"4\" crc32=\"1\" stride=\"5880\"/>",
            Reply.Entry(2, new uint[] { 3, 4 }))));

        var lookup = await rig.LookUp(TwoTracks);

        Assert.Equal(new[] { 23, 2 }, lookup.Entries.Select(e => e.Confidence));
        Assert.Equal(new uint[] { 0xAABBCCDD, 0x11 }, lookup.Entries[0].TrackCrcs);
        Assert.Equal(0x0A1B2C3Du, lookup.Entries[0].Crc32);
        Assert.Equal(5880, lookup.Entries[0].Stride);
    }

    // @spec CHECK-005
    [Theory]
    [InlineData(404, "")]
    [InlineData(200, "<?xml version=\"1.0\"?><ctdb xmlns=\"http://db.cuetools.net/ns/mmd-1.0#\"/>")]
    [InlineData(200, "<ctdb><entry confidence=\"1\" crc32=\"1\" stride=\"5880\" trackcrcs=\"1\"/></ctdb>")]
    public async Task No_usable_entry_or_not_found_is_not_in_the_database(int status, string body)
    {
        var rig = new Rig();
        Answer(rig, new FakeHttpTransport.Answer(status, body));

        var lookup = await rig.LookUp(TwoTracks);

        Assert.Equal(new RipLookupResult(RipLookupOutcome.NotInDatabase), lookup.Result);
        Assert.Single(rig.Http.Requests);
    }

    private async Task<(RipLookup Lookup, double[] Seconds)> Retried(Rig rig)
    {
        var start = rig.Clock.Now;
        var lookup = await rig.LookUp(TwoTracks);
        return (lookup, rig.Http.Requests.Select(r => (r.At - start).TotalSeconds).ToArray());
    }

    // @spec CHECK-006
    [Fact]
    public async Task A_server_error_is_tried_four_times_and_then_is_no_answer_with_its_status()
    {
        var rig = new Rig();
        Answer(rig, new FakeHttpTransport.Answer(503));

        var (lookup, seconds) = await Retried(rig);

        Assert.Equal(new RipLookupResult(RipLookupOutcome.NoAnswer, new LookupFailure(LookupFailureCause.SiteError, 503)), lookup.Result);
        Assert.Equal(new double[] { 0, 2, 6, 14 }, seconds);
    }

    // @spec CHECK-006
    [Fact]
    public async Task A_request_that_fails_is_tried_again_and_then_is_no_connection()
    {
        var rig = new Rig();
        rig.Http.Failure = new HttpRequestException("no route");

        var (lookup, seconds) = await Retried(rig);

        Assert.Equal(new LookupFailure(LookupFailureCause.NoConnection), lookup.Result.Failure);
        Assert.Equal(new double[] { 0, 2, 6, 14 }, seconds);
    }

    // @spec CHECK-006
    [Fact]
    public async Task No_answer_in_fifteen_seconds_is_tried_again_and_then_is_timed_out()
    {
        var rig = new Rig();
        rig.Http.Hang = true;

        var (lookup, seconds) = await Retried(rig);

        Assert.Equal(new LookupFailure(LookupFailureCause.TimedOut), lookup.Result.Failure);
        Assert.Equal(new double[] { 0, 17, 36, 59 }, seconds);
    }

    // @spec CHECK-006
    [Fact]
    public async Task An_answer_after_a_failure_is_taken()
    {
        var rig = new Rig();
        Answer(rig, new FakeHttpTransport.Answer(500),
            new FakeHttpTransport.Answer(200, Reply.Xml(Reply.Entry(3, new uint[] { 1, 2 })), TimeSpan.FromSeconds(14)));

        var task = rig.Check.LookUpAsync(TwoTracks, CancellationToken.None);
        // A second at a time, so that an answer due before the limit is taken up before the limit falls due.
        for (var i = 0; i < 100 && !task.IsCompleted; i++)
        {
            rig.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10);
        }

        Assert.Equal(RipLookupOutcome.Found, (await task).Result.Outcome);
        Assert.Equal(2, rig.Http.Requests.Count);
    }

    // @spec CHECK-006
    [Fact]
    public async Task A_cancelled_lookup_stops()
    {
        var rig = new Rig();
        rig.Http.Hang = true;
        using var cancel = new CancellationTokenSource();
        var task = rig.Check.LookUpAsync(TwoTracks, cancel.Token);

        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(rig.Http.Requests);
    }

    [Fact]
    public async Task The_request_and_its_outcome_are_logged()
    {
        var rig = new Rig();

        await rig.LookUp(TwoTracks);

        Assert.Contains(rig.Diagnostics.Lines, l => l.Component == "RipCheck"
            && l.Message.Contains(Address + "0:15000:30000") && l.Message.Contains("HTTP 404"));
        Assert.Contains(rig.Diagnostics.Lines, l => l.Component == "RipCheck" && l.Message.Contains("not in the database"));
    }
}
