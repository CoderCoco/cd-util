using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public class TrackLengthAndRetryTests
{
    private readonly Harness h = new();

    // The harness's disc has tracks of 200, 180 and 240 seconds.
    private static MbRelease Fitting(string id, string title = "Album", double off = 0)
        => Release(id, title: title, media: new[] { Medium(1, 200 + off, 180, 240) });

    // @spec NAME-120, NAME-121
    [Fact]
    public async Task The_one_album_that_fits_by_track_length_is_applied_and_logged_as_such()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Approximate(
            Fitting("far", "Other", off: 30),
            Fitting("near", off: 2),
            Fitting("near-again", off: 0.5)));

        await h.Begin();

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal("Album", h.Applied().AlbumTitle);
        Assert.Contains(h.Diagnostics.Lines, l => l.Message.Contains("matched by track length"));
    }

    // @spec NAME-023, NAME-120
    [Theory]
    [InlineData(2.5, "Album")] // the only release is too far off
    [InlineData(0.5, "Another")] // two albums fit
    public async Task Otherwise_approximate_matches_are_asked_about(double off, string secondTitle)
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Approximate(
            secondTitle == "Album" ? Fitting("a", off: off) : Fitting("a"),
            Fitting("b", secondTitle, off)));

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Equal(2, h.NamingOf().Candidates.Count);
    }

    // @spec NAME-023, NAME-120
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_disc_of_one_or_two_tracks_is_asked_about_however_well_one_album_fits(int tracks)
    {
        var lengths = new double[] { 200, 180 }[..tracks];
        h.PutDisc(Description(lengths));
        h.MusicBrainz.LookupReturns(Approximate(Release("a", media: new[] { Medium(1, lengths) })));

        await h.Begin();

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.Single(h.NamingOf().Candidates);
    }

    private async Task PassTime(TimeSpan by)
    {
        for (var passed = TimeSpan.Zero; passed < by; passed += TimeSpan.FromSeconds(1))
        {
            h.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1);
        }

        await h.Naming.WhenIdleAsync();
    }

    // @spec NAME-122
    [Fact]
    public async Task An_unanswered_lookup_is_retried_after_30_seconds_2_minutes_and_10_minutes_only()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(NoAnswer());
        await h.Begin();

        await PassTime(TimeSpan.FromSeconds(29));
        Assert.Single(h.MusicBrainz.Lookups);
        await PassTime(TimeSpan.FromSeconds(3));
        Assert.Equal(2, h.MusicBrainz.Lookups.Count);
        await PassTime(TimeSpan.FromMinutes(2));
        Assert.Equal(3, h.MusicBrainz.Lookups.Count);
        await PassTime(TimeSpan.FromMinutes(10));
        Assert.Equal(4, h.MusicBrainz.Lookups.Count);
        await PassTime(TimeSpan.FromMinutes(30));
        Assert.Equal(4, h.MusicBrainz.Lookups.Count);
    }

    // @spec NAME-122
    [Fact]
    public async Task The_retries_stop_once_the_disc_is_named()
    {
        h.PutDisc();
        h.MusicBrainz.LookupReturns(NoAnswer());
        await h.Begin();
        h.MusicBrainz.LookupReturns(Exact(Release("r1")));

        await PassTime(TimeSpan.FromMinutes(20));

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal(2, h.MusicBrainz.Lookups.Count);
    }

    // @spec NAME-123
    [Fact]
    public async Task Opening_the_question_retries_a_disc_already_retried()
    {
        h.PutDisc(state: DiscState.Finished, parts: AudioPart(naming: Status(NamingStatus.AwaitingAnswer, retryDue: true)));
        h.MusicBrainz.LookupReturns(NoAnswer());
        await h.Retry(RetryTrigger.AppStart);

        await h.Retry(RetryTrigger.QuestionOpened, Disc);

        Assert.Equal(2, h.MusicBrainz.Lookups.Count);
    }
}
