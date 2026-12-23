using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>What the ring, the disc map and the spots show of what the person rated.</summary>
public class RatedDisplayTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    private static SessionHarness Finished(Func<DiscItem, DiscItem>? change = null)
    {
        var h = new SessionHarness();
        var entry = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 1 ? i : (change ?? (x => x))(i with
                {
                    Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                    FlaggedRegions = new[] { Voted(1000, 100), Voted(5000, 100) },
                })).ToList(),
            }).ToList(),
        });
        h.Start();
        return h;
    }

    private static void Rate(SessionHarness h, int start, int length, int? rating) =>
        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, start, length, rating, None));

    private static FinishedEntry Entry(SessionHarness h) => h.View.Finished.Single();

    private static ItemView First(SessionHarness h) => Entry(h).Items[0];

    private static (int, DiscMapStatus)[] Runs(SessionHarness h) =>
        Entry(h).Map!.Runs.Where(r => r.StartSector < 6000).Select(r => (r.StartSector, r.Status)).ToArray();

    private static RingMarkKind[] Marks(SessionHarness h) => Entry(h).Ring!.Segments[0].Marks.Select(m => m.Kind).ToArray();

    // @spec SES-327, SES-329, SES-330, SES-331
    [Fact]
    public void A_rating_of_1_shows_the_sectors_as_verified_and_taking_it_back_shows_them_as_read()
    {
        var h = Finished();
        var before = (Runs(h), Marks(h), SpotCounts.Of(First(h).Spots));

        Rate(h, 1000, 100, 1);

        Assert.Equal(new int?[] { 1, null }, First(h).Spots.Select(s => s.Rating));
        Assert.Equal(new[] { RingMarkKind.Voted }, Marks(h));
        Assert.Contains((1000, DiscMapStatus.SoundsFine), Runs(h));
        Assert.Equal(1, SpotCounts.Of(First(h).Spots).Voted);
        // The record still says how the spot was read.
        Assert.Equal(new[] { Voted(1000, 100), Voted(5000, 100) }, h.Records.Get(Disc.Id)!.Parts[0].Items[0].FlaggedRegions);

        Rate(h, 1000, 100, null);

        Assert.Equal(before.Item1, Runs(h));
        Assert.Equal(before.Item2, Marks(h));
        Assert.Equal(before.Item3, SpotCounts.Of(First(h).Spots));
    }

    // @spec SES-327, SES-329
    [Theory]
    [InlineData(2, RingMarkKind.Rated2, DiscMapStatus.Rated2)]
    [InlineData(3, RingMarkKind.Rated3, DiscMapStatus.Rated3)]
    [InlineData(4, RingMarkKind.Rated4, DiscMapStatus.Rated4)]
    [InlineData(5, RingMarkKind.Rated5, DiscMapStatus.Rated5)]
    public void A_rating_from_2_to_5_is_shown_in_place_of_how_it_was_read(int rating, RingMarkKind mark, DiscMapStatus status)
    {
        var h = Finished();

        Rate(h, 1000, 100, rating);

        Assert.Equal(new[] { RingMarkKind.Voted, mark }, Marks(h));
        Assert.Contains((1000, status), Runs(h));
        Assert.Equal(rating, First(h).Spots[0].Rating);
        Assert.Equal(2, SpotCounts.Of(First(h).Spots).Voted);
    }

    // @spec SES-327, SES-329
    [Fact]
    public void Each_rated_stretch_colours_only_its_own_sectors()
    {
        var h = Finished(i => i with { Heard = new[] { HeardSection.Rated(1000, 40, 1), HeardSection.Rated(1040, 60, 4) } });

        Assert.Equal(
            new[] { (1000, DiscMapStatus.SoundsFine), (1040, DiscMapStatus.Rated4), (1100, DiscMapStatus.Agreed) },
            Runs(h).SkipWhile(r => r.Item1 < 1000).Take(3));
        Assert.Equal(4, First(h).Spots[0].Rating);
    }

    // @spec SES-328
    [Fact]
    public void A_whole_track_rating_is_shown_where_there_is_no_spot()
    {
        var h = Finished(i => i with { FlaggedRegions = Array.Empty<FlaggedRegion>(), Heard = new[] { HeardSection.Rated(0, TestDisc.TrackSectors, 3) } });

        Assert.Equal(new[] { RingMarkKind.Rated3 }, Marks(h));
        Assert.Equal(DiscMapStatus.Rated3, Entry(h).Map!.Runs[0].Status);
        Assert.Empty(First(h).Spots);
    }

    // @spec SES-268, SES-329, SES-330
    [Fact]
    public void A_track_said_to_sound_fine_has_every_spot_rated_1()
    {
        var h = Finished(i => i with { SoundsFine = true, Heard = new[] { HeardSection.Rated(1000, 100, 4) } });

        Assert.All(First(h).Spots, s => Assert.Equal(1, s.Rating));
        Assert.Empty(Marks(h));
        Assert.Equal(0, SpotCounts.Of(First(h).Spots).Voted);
    }

    // @spec SES-292, SES-327
    [Fact]
    public void A_track_rated_all_2s_stays_flagged_and_keeps_the_colour_of_2()
    {
        var h = Finished();

        Rate(h, 1000, 100, 2);
        Rate(h, 5000, 100, 2);

        Assert.False(First(h).SoundsFine);
        Assert.Equal(ItemDisplayState.Flagged, First(h).State);
        Assert.Equal(new[] { RingMarkKind.Rated2, RingMarkKind.Rated2 }, Marks(h));
        Assert.Equal("", CdUtil.Core.Contracts.Damage.SuffixOf(CdUtil.Core.Contracts.Damage.Of(h.Records.Get(Disc.Id)!.Parts[0].Items[0])));
    }
}
