using CdUtil.Core.Contracts;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public class PersonAndRetryTests
{
    private readonly Harness h = new();

    // @spec NAME-030
    [Fact]
    public async Task A_search_keeps_only_releases_with_a_disc_of_equal_track_count_and_lengths_within_5_seconds()
    {
        h.PutDisc();
        h.MusicBrainz.SearchReturns(Found(
            Release("same", media: Medium(1, 200, 180, 240)),
            Release("five-off", media: Medium(1, 205, 175, 240)),
            Release("too-long", media: Medium(1, 200, 180, 245.5)),
            Release("too-short", media: Medium(1, 194.5, 180, 240)),
            Release("fewer", media: Medium(1, 200, 180)),
            Release("more", media: Medium(1, 200, 180, 240, 60)),
            Release("second-disc", media: new[] { Medium(1, 60), Medium(2, 201, 181, 241) })));

        var found = await h.Search("Album", "Artist");

        Assert.True(found.Answered);
        Assert.Equal(new[] { "same", "five-off", "second-disc" }, found.Results.Select(r => r.ReleaseId));
        Assert.All(found.Results, r => Assert.Equal(3, r.TrackCount));
        Assert.Equal(("Album", "Artist"), Assert.Single(h.MusicBrainz.Searches));
    }

    // @spec NAME-030
    [Fact]
    public async Task A_search_counts_only_the_audio_tracks_and_needs_no_artist()
    {
        h.PutDisc(Description(dataTrack: true));
        h.MusicBrainz.SearchReturns(Found(Release("r1")));

        var found = await h.Search("Album", null);

        Assert.Equal("r1", Assert.Single(found.Results).ReleaseId);
        Assert.Null(Assert.Single(h.MusicBrainz.Searches).Artist);
    }

    // @spec NAME-031
    [Fact]
    public async Task Search_results_keep_the_order_MusicBrainz_ranked_them()
    {
        h.PutDisc();
        h.MusicBrainz.SearchReturns(Found(
            Release("z", title: "Zed", date: "2010"),
            Release("a", title: "Ay", date: "1970"),
            Release("m", title: "Em", date: "1990")));

        var found = await h.Search("Album", null);

        Assert.Equal(new[] { "z", "a", "m" }, found.Results.Select(r => r.ReleaseId));
    }

    // @spec NAME-041
    [Fact]
    public async Task A_search_with_no_answer_is_not_reported_as_finding_nothing()
    {
        h.PutDisc();
        h.MusicBrainz.SearchReturns(new OnlineReply<IReadOnlyList<MbRelease>>(false, null, "timed out"));

        var found = await h.Search("Album", null);

        Assert.False(found.Answered);
        Assert.Empty(found.Results);
    }

    // @spec NAME-032
    [Fact]
    public async Task A_picked_candidate_becomes_the_result_supplied_by_the_person()
    {
        h.PutDisc();
        var two = Release("r2", title: "Two");
        h.MusicBrainz.LookupReturns(Approximate(Release("r1", title: "One"), two));
        await h.Begin();

        await h.Choose(h.NamingOf().Candidates.Single(c => c.ReleaseId == "r2"));

        var result = h.Applied();
        Assert.Equal("Two", result.AlbumTitle);
        Assert.Equal(new[] { "r2 track 1", "r2 track 2", "r2 track 3" }, result.Tracks.Select(t => t.Title));
        Assert.Equal(NamingSource.ByPerson, result.Source);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
    }

    // @spec NAME-086
    [Fact]
    public async Task Picking_a_candidate_fetches_that_release_by_its_identifier_for_its_track_titles()
    {
        h.PutDisc();
        var two = Release("r2", title: "Two");
        h.MusicBrainz.LookupReturns(Approximate(Release("r1", title: "One"), two));
        await h.Begin();

        await h.Choose(h.NamingOf().Candidates.Single(c => c.ReleaseId == "r2"));

        Assert.Contains("r2", h.MusicBrainz.ReleaseRequests);
        Assert.Equal(new[] { "r2 track 1", "r2 track 2", "r2 track 3" }, h.Applied().Tracks.Select(t => t.Title));
    }

    // @spec NAME-032
    [Fact]
    public async Task A_picked_search_result_becomes_the_result_supplied_by_the_person()
    {
        h.PutDisc();
        h.MusicBrainz.SearchReturns(Found(Release("r1", title: "Found")));
        var found = await h.Search("Found", null);

        await h.Choose(found.Results[0]);

        Assert.Equal("Found", h.Applied().AlbumTitle);
        Assert.Equal(NamingSource.ByPerson, h.Applied().Source);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
    }

    // @spec NAME-033
    [Fact]
    public async Task Use_this_name_anyway_names_the_tracks_Track_NN()
    {
        h.PutDisc();

        await h.UseAnyway("Home Tape", "Uncle Bob");

        var result = h.Applied();
        Assert.Equal("Home Tape", result.AlbumTitle);
        Assert.Equal("Uncle Bob", result.AlbumArtist);
        Assert.Equal(new[] { "Track 01", "Track 02", "Track 03" }, result.Tracks.Select(t => t.Title));
        Assert.Equal(NamingSource.ByPerson, result.Source);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
    }

    // @spec NAME-034
    [Theory]
    [InlineData("found nothing")]
    [InlineData("found something")]
    [InlineData("gave no answer")]
    public async Task Use_this_name_anyway_is_accepted_whatever_a_search_returned(string search)
    {
        h.PutDisc();
        h.MusicBrainz.SearchReturns(search switch
        {
            "found nothing" => Found(),
            "found something" => Found(Release("r1")),
            _ => new OnlineReply<IReadOnlyList<MbRelease>>(false, null, "timed out"),
        });
        await h.Search("Typed", null);

        await h.UseAnyway("Typed", "Me");

        Assert.Equal("Typed", h.Applied().AlbumTitle);
    }

    // @spec NAME-035
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Use_this_name_anyway_without_an_artist_uses_Unknown_Artist(string? artist)
    {
        h.PutDisc();

        await h.UseAnyway("Typed", artist);

        Assert.Equal("Unknown Artist", h.Applied().AlbumArtist);
    }

    // @spec NAME-087
    [Fact]
    public async Task Use_this_name_anyway_without_an_artist_writes_no_Unknown_Artist_tag()
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());

        await h.UseAnyway("Typed", null);

        Assert.NotEmpty(h.TagWriter.Calls);
        Assert.All(h.TagWriter.Calls, call =>
        {
            Assert.NotEqual("Unknown Artist", call.Request.Fields.Artist);
            Assert.NotEqual("Unknown Artist", call.Request.Fields.AlbumArtist);
        });
    }

    private void PutAwaiting(DiscIdentity? disc = null)
        => h.PutDisc(disc: disc, state: DiscState.Finished, parts: AudioPart(naming: Status(NamingStatus.AwaitingAnswer, retryDue: true)));

    private int LookupsOf(DiscIdentity disc) => h.MusicBrainz.Lookups.Count(l => l.DiscId == disc.Value);

    // @spec NAME-042, NAME-044
    [Theory]
    [InlineData(RetryTrigger.AppStart)]
    [InlineData(RetryTrigger.DiscInserted)]
    [InlineData(RetryTrigger.OtherRequestSucceeded)]
    public async Task A_disc_awaiting_an_answer_is_retried_and_a_confident_answer_is_applied(RetryTrigger trigger)
    {
        PutAwaiting();
        h.MusicBrainz.LookupReturns(Exact(Release("r1")));

        await h.Retry(trigger, trigger == RetryTrigger.DiscInserted ? Disc : null);

        Assert.Equal(1, LookupsOf(Disc));
        Assert.Equal("Online Album", h.Applied().AlbumTitle);
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.False(h.NamingOf().RetryDue);
        Assert.Contains(h.Events, e => e == new NamingChangedEvent(Disc, PartKind.AudioTracks, NamingStatus.Confident));
    }

    // @spec NAME-042
    [Fact]
    public async Task A_successful_request_for_another_disc_retries_the_discs_awaiting_an_answer()
    {
        PutAwaiting(OtherDisc);
        h.PutDisc();
        h.MusicBrainz.LookupReturns(_ => Exact(Release("r1")));

        await h.Begin();

        Assert.Equal(1, LookupsOf(OtherDisc));
        Assert.Equal(NamingStatus.Confident, h.NamingOf(disc: OtherDisc).Status);
    }

    // @spec NAME-043
    [Fact]
    public async Task A_disc_awaiting_an_answer_is_retried_at_most_once_per_run()
    {
        PutAwaiting();
        h.MusicBrainz.LookupReturns(NoAnswer());

        await h.Retry(RetryTrigger.AppStart);
        await h.Retry(RetryTrigger.OtherRequestSucceeded);
        await h.Retry(RetryTrigger.OtherRequestSucceeded);

        Assert.Equal(1, LookupsOf(Disc));
        Assert.Equal(NamingStatus.AwaitingAnswer, h.NamingOf().Status);
    }

    // @spec NAME-046
    [Fact]
    public async Task Inserting_the_disc_retries_it_even_after_it_has_been_retried_this_run()
    {
        PutAwaiting();
        h.MusicBrainz.LookupReturns(NoAnswer());
        await h.Retry(RetryTrigger.AppStart);

        await h.Retry(RetryTrigger.DiscInserted, Disc);
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Equal(3, LookupsOf(Disc));
    }

    // @spec NAME-044
    [Fact]
    public async Task A_retried_answer_is_not_applied_once_the_part_is_no_longer_awaiting_one()
    {
        PutAwaiting();
        var lookup = h.MusicBrainz.LookupHangs();
        var retry = h.Naming.RetryAsync(RetryTrigger.AppStart, null, CancellationToken.None);
        await h.Naming.UseThisNameAnywayAsync(Disc, PartKind.AudioTracks, "Mine", "Me", CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        lookup.SetResult(Exact(Release("r1")));
        await h.Run(retry);

        Assert.Equal("Mine", h.Applied().AlbumTitle);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
    }

    // @spec NAME-045
    [Fact]
    public async Task A_retried_answer_that_is_not_confident_reports_that_the_disc_needs_a_name()
    {
        PutAwaiting();
        h.MusicBrainz.LookupReturns(Approximate(Release("r1", media: Medium(1, 260, 180, 240))));

        await h.Retry(RetryTrigger.AppStart);

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Equal("r1", Assert.Single(h.NamingOf().Candidates).ReleaseId);
        Assert.Contains(h.Events, e => e == new NamingChangedEvent(Disc, PartKind.AudioTracks, NamingStatus.NeedsName));
    }
}
