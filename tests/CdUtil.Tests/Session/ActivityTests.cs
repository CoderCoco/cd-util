using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class ActivityTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static ItemRef Track(TestDisc disc, int number) => new(disc.Id, PartKind.AudioTracks, number, null);

    private static IReadOnlyList<Activity> Listed(SessionHarness h) => h.View.Activities!.Select(a => a.Activity).ToList();

    private static Activity Differ(int position) => new(ActivityKind.PassesDiffer, 1, position);

    private static Activity Saved(int track) => new(ActivityKind.TrackSaved, track);

    // @spec SES-160
    [Fact]
    public void The_activity_list_is_empty_at_start()
    {
        Assert.Empty(SessionHarness.Started().View.Activities!);
    }

    // @spec SES-155, SES-156
    [Fact]
    public void Reported_activities_are_listed_newest_first_with_their_times()
    {
        var h = SessionHarness.Reading(Disc);
        var first = h.Clock.Now;
        h.Pipeline(p => p.ActivityReported(Disc.Id, Differ(100)));
        h.Advance(TimeSpan.FromSeconds(5));
        h.Pipeline(p => p.ActivityReported(Disc.Id, Differ(200)));

        Assert.Equal(
            new[] { new TimedActivity(first + TimeSpan.FromSeconds(5), Differ(200)), new TimedActivity(first, Differ(100)) },
            h.View.Activities);
    }

    // @spec SES-155
    [Fact]
    public void Only_the_three_most_recent_are_kept()
    {
        var h = SessionHarness.Reading(Disc);

        foreach (var position in new[] { 1, 2, 3, 4 })
        {
            h.Pipeline(p => p.ActivityReported(Disc.Id, Differ(position)));
        }

        Assert.Equal(new[] { Differ(4), Differ(3), Differ(2) }, Listed(h));
    }

    // @spec SES-157
    [Theory]
    [InlineData(OutputFormats.Both)]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    public void A_track_queued_for_encoding_is_listed_with_the_discs_formats(OutputFormats formats)
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { OutputFormats = formats };
        h.Start().Insert(Disc);

        h.Pipeline(p => p.ItemEncoding(Track(Disc, 1)));

        Assert.Equal(new[] { new Activity(ActivityKind.TrackRead, 1, Formats: formats) }, Listed(h));
    }

    // @spec SES-157
    [Fact]
    public void A_track_reported_encoding_again_while_still_waiting_is_not_listed_twice()
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.ItemEncoding(Track(Disc, 1)));
        h.Pipeline(p => p.ItemEncoding(Track(Disc, 1)));

        Assert.Single(Listed(h));
    }

    // @spec SES-158
    [Fact]
    public void A_placed_track_is_listed_as_saved()
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.ItemPlaced(Disc.Id, Track(Disc, 2)));

        Assert.Equal(new[] { Saved(2) }, Listed(h));
    }

    // @spec SES-158
    [Fact]
    public void A_placed_file_is_not_listed()
    {
        var disc = TestDisc.FileDisc("disc-F");
        var h = SessionHarness.Reading(disc);
        var file = disc.Parts[0].Items[0];

        h.Pipeline(p => p.ItemPlaced(disc.Id, new ItemRef(disc.Id, PartKind.AudioFiles, null, file.DiscPath)));

        Assert.Empty(Listed(h));
    }

    // @spec SES-159
    [Theory]
    [InlineData(WaitingReason.DriveDisconnected)]
    [InlineData(WaitingReason.DriveNotResponding)]
    public void The_drive_dropping_away_and_coming_back_are_listed(WaitingReason reason)
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        Assert.Equal(new[] { new Activity(ActivityKind.DriveStoppedResponding) }, Listed(h));

        h.Pipeline(p => p.ReadingResumed(Disc.Id));
        Assert.Equal(
            new[] { new Activity(ActivityKind.DriveBack), new Activity(ActivityKind.DriveStoppedResponding) },
            Listed(h));
    }

    // @spec SES-159
    [Theory]
    [InlineData(WaitingReason.DiscRemoved)]
    [InlineData(WaitingReason.LocalDiskNearlyFull)]
    [InlineData(WaitingReason.WaitingForEncoding)]
    public void Other_pauses_are_not_listed(WaitingReason reason)
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        h.Pipeline(p => p.ReadingResumed(Disc.Id));

        Assert.Empty(Listed(h));
    }
}
