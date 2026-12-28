using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class ReadTrackAgainTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness With(Func<DiscRecordEntry, DiscRecordEntry> change)
    {
        var h = new SessionHarness();
        h.Records.Put(change(Disc.Record().NamingOfAllParts(Names.Confident())));
        h.Start();
        h.Insert(Disc);
        return h;
    }

    private static SessionHarness Finished() => With(e => e.AllItems(ItemState.Placed).Flagged(PartKind.AudioTracks, 1));

    private static IReadOnlyList<bool> Offers(SessionHarness h) => h.View.Now!.Items.Select(i => i.CanReadAgain).ToList();

    private static DiscItem Track(SessionHarness h, int number) =>
        h.Records.Get(Disc.Id)!.Parts[0].Items.Single(i => i.TrackNumber == number);

    // @spec SES-180
    [Theory]
    [InlineData(ItemState.Placed)]
    [InlineData(ItemState.Unreadable)]
    public void Is_offered_for_each_track_of_a_disc_at_rest_in_the_drive(ItemState state)
    {
        var h = With(e => e.AllItems(state));

        Assert.Equal(new[] { true, true, true }, Offers(h));
    }

    // @spec SES-341
    [Fact]
    public void A_deep_read_is_taken_only_for_a_track_with_a_given_up_part()
    {
        var given = new FlaggedRegion(FlaggedRegionKind.Unchecked, 0, 26, false, Stalled: true);
        var h = With(e => e.AllItems(ItemState.Read) is var all
            ? all with { Parts = all.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber != 2 ? i : i with { FlaggedRegions = new[] { given } }).ToList() }).ToList() }
            : all);

        h.ActExpectingRefusal(() => h.Session.DeepReadTrackAsync(1, None));
        Assert.Empty(h.Handlers.ProcessCalls);
        h.Act(() => h.Session.DeepReadTrackAsync(2, None));

        Assert.Equal(ReadMode.TrackAgain, Assert.Single(h.Handlers.ProcessCalls).Mode);
        Assert.True(Track(h, 2).ReadingAgain!.Deep);
    }

    // @spec SES-180
    [Fact]
    public void Is_not_offered_for_a_failed_track_nor_once_the_disc_has_left()
    {
        var h = With(e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Failed, ItemState.Placed));
        Assert.Equal(new[] { true, false, true }, Offers(h));

        h.TakeOut();

        Assert.DoesNotContain(true, h.View.Now?.Items.Select(i => i.CanReadAgain) ?? Array.Empty<bool>());
        h.ActExpectingRefusal(() => h.Session.ReadTrackAgainAsync(1, None));
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-180, SES-182
    [Fact]
    public void Is_not_offered_while_a_disc_is_being_read()
    {
        var h = SessionHarness.Reading(Disc);

        Assert.DoesNotContain(true, Offers(h));
        h.ActExpectingRefusal(() => h.Session.ReadTrackAgainAsync(1, None));
        Assert.Single(h.Handlers.ProcessCalls);
        Assert.Null(Track(h, 1).ReadingAgain);
    }

    // @spec SES-181
    [Fact]
    public void Has_that_one_track_read_again_and_shows_the_disc_as_being_read()
    {
        var h = Finished();

        h.Act(() => h.Session.ReadTrackAgainAsync(2, None));

        Assert.Equal(ReadMode.TrackAgain, Assert.Single(h.Handlers.ProcessCalls).Mode);
        Assert.NotNull(Track(h, 2).ReadingAgain);
        Assert.Null(Track(h, 1).ReadingAgain);
        Assert.Equal(DiscState.Finished, h.Records.Get(Disc.Id)!.State);
        Assert.Equal(Disc.Id, h.View.DiscBeingRead ? h.View.Now!.Disc : null);
        Assert.DoesNotContain(true, Offers(h));

        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 2, null), ReadPass.First, 40));

        Assert.Equal(ItemDisplayState.Reading, h.View.Now!.Items[1].State);
    }

    // @spec SES-182
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Does_nothing_for_a_track_it_is_not_offered_for(int track)
    {
        var h = Finished();

        h.ActExpectingRefusal(() => h.Session.ReadTrackAgainAsync(track, None));

        Assert.Empty(h.Handlers.ProcessCalls);
        Assert.All(h.Records.Get(Disc.Id)!.Parts[0].Items, i => Assert.Null(i.ReadingAgain));
    }

    // @spec SES-181
    [Fact]
    public void Remembers_the_regions_the_track_had()
    {
        var recovered = new[] { new RecoveredRegion(26, 26) };
        var hard = new[] { new HardToReadRegion(52, 26) };
        var h = With(e => e.AllItems(ItemState.Placed) is var all
            ? all with { Parts = all.Parts.Select(p => p with { Items = p.Items.Select(i => i with { RecoveredRegions = recovered, HardToReadRegions = hard }).ToList() }).ToList() }
            : all);

        h.Act(() => h.Session.ReadTrackAgainAsync(1, None));

        var marker = Track(h, 1).ReadingAgain!;
        Assert.Equal(recovered, marker.RecoveredRegions);
        Assert.Equal(hard, marker.HardToReadRegions);
        Assert.False(marker.Started);
        Assert.Null(marker.Result);
    }

    // @spec RIP-177, SES-184
    [Fact]
    public void A_finished_disc_with_an_interrupted_reading_again_continues_it_when_it_arrives()
    {
        var h = With(e => e.AllItems(ItemState.Placed) is var all
            ? all with { Parts = all.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == 2
                ? i with { ReadingAgain = new TrackReadAgain(i.RecoveredRegions, i.HardToReadRegions, Started: true) } : i).ToList() }).ToList() }
            : all);

        Assert.Equal(ReadMode.TrackAgain, Assert.Single(h.Handlers.ProcessCalls).Mode);
    }

    // @spec SES-183
    [Theory]
    [InlineData(false, "Track 2 has been read again.")]
    [InlineData(true, "Track 2 could not be read; the earlier copy is kept.")]
    public void Ends_without_ejecting_or_announcing_the_disc_and_says_how_the_track_went(bool gotNothing, string message)
    {
        var h = Finished();
        h.Events.Sounds.Clear();
        h.Events.Notifications.Clear();
        h.Act(() => h.Session.ReadTrackAgainAsync(2, None));

        if (gotNothing)
        {
            // As the rip pipeline leaves the record when it keeps the earlier files.
            h.Change(Disc, e => e with { Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { ReadingAgain = null }).ToList() }).ToList() });
            h.Pipeline(p => p.ReadAgainGotNothing(Disc.Id, 2));
        }

        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Empty(h.Events.Sounds);
        Assert.Empty(h.Events.Notifications);
        Assert.Equal(0, h.Drive.Ejects);
        Assert.Contains(message, h.View.Now!.Messages);
        Assert.DoesNotContain("Read — can be removed", h.View.Now!.Messages);
        Assert.Contains(DiscAction.RipAgain, h.OfferedActions);
    }

    // @spec SES-183, SES-184
    [Fact]
    public void A_continued_reading_again_ends_the_same_way()
    {
        var h = With(e => e.AllItems(ItemState.Placed) is var all
            ? all with { Parts = all.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == 3
                ? i with { ReadingAgain = new TrackReadAgain(i.RecoveredRegions, i.HardToReadRegions, Started: true) } : i).ToList() }).ToList() }
            : all);

        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Empty(h.Events.Sounds);
        Assert.Equal(0, h.Drive.Ejects);
        Assert.Contains("Track 3 has been read again.", h.View.Now!.Messages);
    }

    // @spec SES-180
    [Fact]
    public void Is_not_offered_for_a_track_whose_new_read_is_still_being_encoded_or_placed()
    {
        var h = Finished();
        h.Act(() => h.Session.ReadTrackAgainAsync(2, None));
        // As the rip pipeline records a finished read whose files are not yet placed.
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 2 ? i : i with
                {
                    ReadingAgain = i.ReadingAgain! with { Started = true, Result = new ReadAgainResult(Array.Empty<FlaggedRegion>(), false) },
                }).ToList(),
            }).ToList(),
        });
        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Equal(new[] { true, false, true }, Offers(h));
        h.ActExpectingRefusal(() => h.Session.ReadTrackAgainAsync(2, None));
        Assert.Single(h.Handlers.ProcessCalls);
        Assert.NotNull(Track(h, 2).ReadingAgain!.Result);
    }

    // @spec SES-056
    [Fact]
    public void Does_not_call_an_unfinished_disc_read_when_the_one_track_is_done()
    {
        var h = With(e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Pending, ItemState.Pending));
        h.EndReading(Disc, DiscReadEnd.Problem, "drive error");
        h.Events.Sounds.Clear();

        h.Act(() => h.Session.ReadTrackAgainAsync(1, None));
        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Empty(h.Events.Sounds);
    }
}
