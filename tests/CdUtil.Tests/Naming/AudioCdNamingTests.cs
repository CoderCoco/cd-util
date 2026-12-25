using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public class AudioCdNamingTests
{
    private static readonly byte[] Image = { 9, 8, 7 };
    private readonly Harness h = new();

    // @spec NAME-003
    [Fact]
    public async Task An_online_result_carries_names_year_disc_numbers_tracks_cover_source_and_release_id()
    {
        h.PutDisc();
        var release = Release("r1", hasCover: true, media: new[] { Medium(1, 10, 20), Medium(2, 200, 180, 240) });
        h.MusicBrainz.LookupReturns(Exact(release));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.Cover(Image);

        await h.Begin();

        var result = h.Applied();
        Assert.Equal("Online Artist", result.AlbumArtist);
        Assert.Equal("Online Album", result.AlbumTitle);
        Assert.Equal(1994, result.Year);
        Assert.Equal(2, result.DiscNumber);
        Assert.Equal(2, result.DiscCount);
        Assert.Equal(new[] { 1, 2, 3 }, result.Tracks.Select(t => t.Number));
        Assert.Equal(new[] { "Medium 2 Track 1", "Medium 2 Track 2", "Medium 2 Track 3" }, result.Tracks.Select(t => t.Title));
        Assert.Equal(Image, result.FrontCover);
        Assert.Equal(NamingSource.Online, result.Source);
        Assert.Equal("r1", result.ReleaseId);
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
    }

    // @spec NAME-004
    [Fact]
    public async Task A_result_for_the_audio_tracks_is_not_applied_to_the_audio_files()
    {
        var files = FilesPart(NamingStatus.NeedsName, h.Copied("song.mp3"));
        h.PutDisc(parts: new[] { AudioPart(), files });
        h.MusicBrainz.LookupReturns(Exact(Release("r1")));

        await h.Begin();

        Assert.Equal("Online Album", h.Applied().AlbumTitle);
        Assert.Equal(NamingStatus.NeedsName, h.NamingOf(PartKind.AudioFiles).Status);
        Assert.Null(h.NamingOf(PartKind.AudioFiles).AppliedResult);
        Assert.DoesNotContain(h.Library.Renames, r => r.Part == PartKind.AudioFiles);
    }

    // @spec NAME-002
    [Fact]
    public async Task Starting_to_name_does_not_wait_and_a_late_confident_result_is_applied_to_a_complete_disc()
    {
        h.PutDisc();
        var lookup = h.MusicBrainz.LookupHangs();

        await h.Naming.BeginAsync(Disc, PartKind.AudioTracks, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(h.NamingOf().AppliedResult);

        var placed = h.PlacedAudioPart();
        h.Records.Poke(Disc, e => e with { State = DiscState.Finished, Parts = new[] { placed } });
        lookup.SetResult(Exact(Release("r1")));
        await h.Naming.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Online Album", h.Applied().AlbumTitle);
        Assert.Single(h.Library.Renames);
        Assert.Equal(6, h.Library.Rewrites.Count);
    }

    // @spec NAME-005
    [Fact]
    public async Task A_late_online_result_never_replaces_what_the_person_supplied()
    {
        h.PutDisc();
        var lookup = h.MusicBrainz.LookupHangs();
        await h.Naming.BeginAsync(Disc, PartKind.AudioTracks, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        var choosing = h.Naming.UseThisNameAnywayAsync(Disc, PartKind.AudioTracks, "My Album", "Me", CancellationToken.None);
        await choosing.WaitAsync(TimeSpan.FromSeconds(5));

        lookup.SetResult(Exact(Release("r1")));
        await h.Naming.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("My Album", h.Applied().AlbumTitle);
        Assert.Equal(NamingSource.ByPerson, h.Applied().Source);
        Assert.Equal(NamingStatus.ByPerson, h.NamingOf().Status);
    }

    // @spec NAME-005
    [Fact]
    public async Task A_further_choice_by_the_person_does_change_their_earlier_one()
    {
        h.PutDisc();

        await h.UseAnyway("First", "Me");
        await h.UseAnyway("Second", "Me");

        Assert.Equal("Second", h.Applied().AlbumTitle);
    }

    // @spec NAME-006
    [Fact]
    public async Task A_various_artists_release_gives_the_album_artist_Various_Artists()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(Release("r1", artist: "Verschiedene", variousArtists: true)));

        await h.Begin();

        Assert.Equal("Various Artists", h.Applied().AlbumArtist);
    }

    // @spec NAME-010, NAME-012
    [Fact]
    public async Task Complete_on_disc_text_is_used_as_decoded_in_the_disc_description()
    {
        h.PutDisc(Description(text: CompleteText()));
        h.MusicBrainz.LookupReturns(Exact(Release("r1")));

        await h.Begin();

        var result = h.Applied();
        Assert.Equal("Disc Album", result.AlbumTitle);
        Assert.Equal("Disc Artist", result.AlbumArtist);
        Assert.Equal(new[] { "Text One", "Text Two", "Text Three" }, result.Tracks.Select(t => t.Title));
        Assert.Equal(NamingSource.OnDiscText, result.Source);
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Empty(h.MusicBrainz.Searches);
    }

    // @spec NAME-011
    [Fact]
    public async Task On_disc_text_needs_no_title_for_a_data_track_to_be_complete()
    {
        h.PutDisc(Description(text: CompleteText(), dataTrack: true));

        await h.Begin();

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal(NamingSource.OnDiscText, h.Applied().Source);
    }

    // @spec NAME-011
    [Theory]
    [InlineData(null, "Disc Artist", "Three")]
    [InlineData("Disc Album", null, "Three")]
    [InlineData("Disc Album", "Disc Artist", null)]
    public async Task On_disc_text_missing_the_album_artist_or_any_track_title_is_not_complete(string? album, string? artist, string? third)
    {
        h.PutDisc(Description(text: Text(album, artist, "One", "Two", third)));
        h.MusicBrainz.LookupReturns(NoMatch());

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Null(h.NamingOf().AppliedResult);
    }

    // @spec NAME-013
    [Fact]
    public async Task A_disc_named_from_its_text_is_looked_up_once_by_disc_id()
    {
        var entry = h.PutDisc(Description(text: CompleteText()));

        await h.Begin();

        var lookup = Assert.Single(h.MusicBrainz.Lookups);
        Assert.Equal(Disc.Value, lookup.DiscId);
        Assert.Equal(entry.Description.TableOfContents.Value!.Tracks, lookup.Toc.Tracks);
        Assert.Empty(h.MusicBrainz.Searches);
    }

    // @spec NAME-014
    [Fact]
    public async Task A_confident_lookup_with_the_same_title_adds_year_and_cover_but_no_names()
    {
        h.PutDisc(Description(text: CompleteText()));
        h.MusicBrainz.LookupReturns(Exact(Release("r1", title: "The Disc-Album", hasCover: true)));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.Cover(Image);

        await h.Begin();

        var result = h.Applied();
        Assert.Equal(1994, result.Year);
        Assert.Equal(Image, result.FrontCover);
        Assert.Equal("Disc Album", result.AlbumTitle);
        Assert.Equal("Disc Artist", result.AlbumArtist);
        Assert.Equal("Text One", result.Tracks[0].Title);
        Assert.Equal(NamingSource.OnDiscText, result.Source);
    }

    // @spec NAME-015
    [Theory]
    [InlineData("different title")]
    [InlineData("releases disagree")]
    [InlineData("approximate only")]
    [InlineData("no match")]
    public async Task An_answered_lookup_that_does_not_fit_leaves_no_year_or_cover_and_is_not_repeated(string answer)
    {
        h.PutDisc(Description(text: CompleteText()));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.Cover(Image);
        h.MusicBrainz.LookupReturns(answer switch
        {
            "different title" => Exact(Release("r1", title: "Something Else", hasCover: true)),
            "releases disagree" => Exact(Release("r1", title: "Disc Album", hasCover: true), Release("r2", title: "Other")),
            "approximate only" => Approximate(Release("r1", title: "Disc Album", hasCover: true)),
            _ => NoMatch(),
        });

        await h.Begin();
        await h.Retry(RetryTrigger.AppStart);
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Null(h.Applied().Year);
        Assert.Null(h.Applied().FrontCover);
        Assert.False(h.NamingOf().RetryDue);
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Single(h.MusicBrainz.Lookups);
    }

    // @spec NAME-016
    [Fact]
    public async Task A_failed_year_and_cover_lookup_keeps_the_name_confident_and_is_retried_later()
    {
        h.PutDisc(Description(text: CompleteText()));
        h.MusicBrainz.LookupReturns(NoAnswer());

        await h.Begin();

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.True(h.NamingOf().RetryDue);
        Assert.DoesNotContain(h.Events, e => e.Status is NamingStatus.AwaitingAnswer or NamingStatus.NeedsName);

        h.MusicBrainz.LookupReturns(Exact(Release("r1", title: "Disc Album")));
        await h.Retry(RetryTrigger.AppStart);

        Assert.Equal(1994, h.Applied().Year);
        Assert.Equal("Disc Album", h.Applied().AlbumTitle);
        Assert.False(h.NamingOf().RetryDue);
    }

    // @spec NAME-020
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_disc_with_absent_or_incomplete_text_is_looked_up_by_disc_id(bool partial)
    {
        h.PutDisc(Description(text: partial ? Text("Album", null) : null));

        await h.Begin();

        var lookup = Assert.Single(h.MusicBrainz.Lookups);
        Assert.Equal(Disc.Value, lookup.DiscId);
        Assert.Equal(3, lookup.Toc.Tracks.Count);
    }

    // @spec NAME-021, NAME-025
    [Theory]
    [InlineData("Upbeat", "Up-Beat")]
    [InlineData("Upbeat", "Up Beat")]
    [InlineData("AC/DC", "ACDC")]
    [InlineData("Rock & Roll", "rock and roll")]
    [InlineData("The Wall", "WALL")]
    [InlineData("Café Bleu", "Cafe Bleu")]
    public async Task An_exact_match_whose_releases_agree_after_normalisation_is_confident(string one, string other)
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(Release("r1", title: one, artist: one), Release("r2", title: other, artist: other)));

        await h.Begin();

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Empty(h.NamingOf().Candidates);
    }

    // @spec NAME-022, NAME-025
    [Theory]
    [InlineData("Theory", "X", "ory", "X")]
    [InlineData("Album", "Theory", "Album", "ory")]
    [InlineData("Album", "Alice", "Album", "Bob")]
    [InlineData("Album 1", "Alice", "Album 2", "Alice")]
    public async Task An_exact_match_whose_releases_differ_offers_each_distinct_album(string title1, string artist1, string title2, string artist2)
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(
            Release("r1", title: title1, artist: artist1),
            Release("r2", title: title2, artist: artist2),
            Release("r3", title: title1.ToUpperInvariant(), artist: artist1)));

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Null(h.NamingOf().AppliedResult);
        var candidates = h.NamingOf().Candidates;
        Assert.Equal(2, candidates.Count);
        Assert.Contains(candidates, c => c.AlbumTitle.Equals(title1, StringComparison.OrdinalIgnoreCase) && c.AlbumArtist == artist1);
        Assert.Contains(candidates, c => c.AlbumTitle == title2 && c.AlbumArtist == artist2);
    }

    // @spec NAME-023
    [Fact]
    public async Task Approximate_matches_are_never_applied_and_each_is_a_candidate()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Approximate(Release("r1", title: "One"), Release("r2", title: "Two")));

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Null(h.NamingOf().AppliedResult);
        Assert.Equal(new[] { "r1", "r2" }, h.NamingOf().Candidates.Select(c => c.ReleaseId));
        var first = h.NamingOf().Candidates[0];
        Assert.Equal(("Online Artist", "One", 1994, 3), (first.AlbumArtist, first.AlbumTitle, first.Year!.Value, first.TrackCount));
    }

    // @spec NAME-024, NAME-028
    [Fact]
    public async Task No_matches_reports_that_the_audio_part_needs_a_name_with_no_candidates()
    {
        h.PutDisc();

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Empty(h.NamingOf().Candidates);
        Assert.Contains(h.Events, e => e == new NamingChangedEvent(Disc, PartKind.AudioTracks, NamingStatus.NeedsName));
    }

    // @spec NAME-026
    [Fact]
    public async Task The_earliest_release_with_cover_art_supplies_both_year_and_cover()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(
            Release("undated", date: null, hasCover: true),
            Release("later", date: "2005-01-01", hasCover: true),
            Release("earliest-bare", date: "1980", hasCover: false),
            Release("chosen", date: "1999-06", hasCover: true)));
        h.CoverArt.ForRelease["chosen"] = FakeCoverArt.Cover(Image);

        await h.Begin();

        Assert.Equal("chosen", h.Applied().ReleaseId);
        Assert.Equal(1999, h.Applied().Year);
        Assert.Equal(Image, h.Applied().FrontCover);
        Assert.Equal(new[] { "chosen" }, h.CoverArt.ReleaseRequests);
    }

    // @spec NAME-026
    [Fact]
    public async Task With_no_cover_art_anywhere_the_earliest_dated_release_is_used_and_undated_count_as_latest()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(
            Release("undated", date: null),
            Release("later", date: "2005"),
            Release("chosen", date: "1980-12-31")));

        await h.Begin();

        Assert.Equal("chosen", h.Applied().ReleaseId);
        Assert.Equal(1980, h.Applied().Year);
    }

    // @spec NAME-027
    [Fact]
    public async Task A_candidate_matching_the_partial_on_disc_album_title_is_listed_first()
    {
        h.PutDisc(Description(text: Text("The Second Album", null)));
        h.MusicBrainz.LookupReturns(Approximate(
            Release("r1", title: "First"),
            Release("r2", title: "Second Album"),
            Release("r3", title: "Third")));

        await h.Begin();

        var ids = h.NamingOf().Candidates.Select(c => c.ReleaseId).ToList();
        Assert.Equal(3, ids.Count);
        Assert.Equal("r2", ids[0]);
    }

    // @spec NAME-029
    [Fact]
    public async Task Incomplete_on_disc_text_is_only_suggested_text_and_not_a_candidate()
    {
        h.PutDisc(Description(text: Text("Half Album", "Half Artist", "Only One")));

        await h.Begin();

        Assert.Equal(new SuggestedText("Half Album", "Half Artist"), h.Naming.GetSuggestedText(Disc, PartKind.AudioTracks));
        Assert.Empty(h.NamingOf().Candidates);
        Assert.Null(h.NamingOf().AppliedResult);
    }

    // @spec NAME-029
    [Fact]
    public async Task Incomplete_on_disc_text_is_not_used_in_placeholder_tags()
    {
        h.PutDisc(Description(text: Text("Half Album", "Half Artist", "Only One")));

        await h.Run(h.Naming.WriteTagsToEncodedFileAsync(@"C:\work\1.mp3", Disc, 1, null, CancellationToken.None));

        var fields = Assert.Single(h.TagWriter.Calls).Request.Fields;
        Assert.Equal("Track 01", fields.Title);
        Assert.NotEqual("Half Album", fields.Album);
        Assert.NotEqual("Half Artist", fields.Artist);
        Assert.NotEqual("Half Artist", fields.AlbumArtist);
    }

    // @spec NAME-040, NAME-041
    [Fact]
    public async Task A_lookup_with_no_answer_leaves_the_disc_awaiting_an_answer_under_its_placeholder()
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());
        h.MusicBrainz.LookupReturns(NoAnswer());

        await h.Begin();

        Assert.Equal(NamingStatus.AwaitingAnswer, h.NamingOf().Status);
        Assert.True(h.NamingOf().RetryDue);
        Assert.Null(h.NamingOf().AppliedResult);
        Assert.Empty(h.Library.Renames);
        Assert.DoesNotContain(NamingStatus.NeedsName, h.Records.StatusHistory(Disc, PartKind.AudioTracks));
        Assert.DoesNotContain(h.Events, e => e.Status == NamingStatus.NeedsName);
    }

    // @spec NAME-082
    [Fact]
    public async Task A_release_with_no_cover_falls_back_to_its_release_group()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(Release("r1", hasCover: true)));
        h.CoverArt.ForReleaseGroup["group-of-r1"] = FakeCoverArt.Cover(Image);

        await h.Begin();

        Assert.Equal(new[] { "r1" }, h.CoverArt.ReleaseRequests);
        Assert.Equal(new[] { "group-of-r1" }, h.CoverArt.ReleaseGroupRequests);
        Assert.Equal(Image, h.Applied().FrontCover);
    }

    private static OnlineReply<byte[]> Refused() =>
        new(false, null, "HTTP 403", new LookupFailure(LookupFailureCause.SiteError, 403));

    // @spec NAME-082
    [Fact]
    public async Task A_refused_release_cover_falls_back_to_its_release_group()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Exact(Release("r1", hasCover: true)));
        h.CoverArt.ForRelease["r1"] = Refused();
        h.CoverArt.ForReleaseGroup["group-of-r1"] = FakeCoverArt.Cover(Image);

        await h.Begin();

        Assert.Equal(new[] { "group-of-r1" }, h.CoverArt.ReleaseGroupRequests);
        Assert.Equal(Image, h.Applied().FrontCover);
        Assert.False(h.NamingOf().RetryDue);
    }

    // @spec NAME-168, NAME-083
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_cover_with_none_from_the_group_stays_to_be_retried(bool groupRefused)
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());
        var release = Release("r1", hasCover: true);
        h.MusicBrainz.LookupReturns(Exact(release));
        h.MusicBrainz.Releases["r1"] = release;
        h.CoverArt.ForRelease["r1"] = Refused();
        if (groupRefused)
        {
            h.CoverArt.ForReleaseGroup["group-of-r1"] = Refused();
        }

        await h.Begin();
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Null(h.Applied().FrontCover);
        Assert.True(h.NamingOf().RetryDue);
    }

    // @spec NAME-082, NAME-083
    [Fact]
    public async Task A_cover_refused_on_retry_is_taken_from_the_release_group()
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());
        var release = Release("r1", hasCover: true);
        h.MusicBrainz.LookupReturns(Exact(release));
        h.MusicBrainz.Releases["r1"] = release;
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.NoAnswer();
        await h.Begin();

        h.CoverArt.ForRelease["r1"] = Refused();
        h.CoverArt.ForReleaseGroup["group-of-r1"] = FakeCoverArt.Cover(Image);
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Equal(Image, h.Applied().FrontCover);
    }

    // @spec NAME-083
    [Fact]
    public async Task A_failed_cover_download_lets_the_disc_be_named_without_it_and_is_retried_later()
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());
        h.MusicBrainz.LookupReturns(Exact(Release("r1", hasCover: true)));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.NoAnswer();

        await h.Begin();

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Null(h.Applied().FrontCover);
        Assert.Null(Assert.Single(h.Library.Renames).Result.FrontCover);

        h.CoverArt.ForRelease["r1"] = FakeCoverArt.Cover(Image);
        await h.Retry(RetryTrigger.DiscInserted, Disc);

        Assert.Equal(Image, h.Applied().FrontCover);
        Assert.Contains(h.TagWriter.Calls, c => c.Request.FrontCoverJpeg is not null);
    }

    // @spec NAME-088
    [Fact]
    public async Task A_discs_own_successful_name_lookup_does_not_retry_its_failed_cover_download()
    {
        h.PutDisc(state: DiscState.Finished, parts: h.PlacedAudioPart());
        h.MusicBrainz.LookupReturns(Exact(Release("r1", hasCover: true)));
        h.CoverArt.ForRelease["r1"] = FakeCoverArt.NoAnswer();

        await h.Begin();

        Assert.Equal("r1", Assert.Single(h.CoverArt.ReleaseRequests));
    }
}
