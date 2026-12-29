using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Rating the sections of a finished disc's tracks from 1 to 5, and splitting them.</summary>
public class RatingTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    /// <summary>Track 1 has two sections unless <paramref name="change"/> says otherwise.</summary>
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
                    FlaggedRegions = new[] { Voted(1000, 100), Voted(1300, 50), Voted(5000, 100) },
                })).ToList(),
            }).ToList(),
        });
        h.Start();
        h.Naming.MarkCalls.Clear();
        return h;
    }

    private static DiscItem First(SessionHarness h) => h.Records.Get(Disc.Id)!.Parts[0].Items[0];

    private static void Rate(SessionHarness h, int start, int length, int? rating) =>
        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, start, length, rating, None));

    private static void Split(SessionHarness h, params int[] dividers) =>
        h.Act(() => h.Session.SplitSectionAsync(Disc.Id, 1, 850, 650, dividers, None));

    private static int?[] Pieces(SessionHarness h) => First(h).Splits!.Single().Pieces()
        .Select(p => First(h).Heard!.FirstOrDefault(s => s.Holds(p.StartSector, p.LengthSectors))?.Rating).ToArray();

    // @spec SES-290, SES-291, SES-298
    [Fact]
    public void A_rating_is_recorded_replaced_and_taken_back()
    {
        var h = Finished();

        Rate(h, 1000, 350, 4);
        Rate(h, 1000, 350, 3);

        Assert.Equal(new[] { HeardSection.Rated(1000, 350, 3) }, First(h).Heard);
        Assert.Equal(First(h).Heard, h.View.Finished.Single().Items[0].Heard);
        Assert.Equal(2, h.Naming.MarkCalls.Count);

        Rate(h, 1000, 350, null);

        Assert.Empty(First(h).Heard!);
        Assert.Equal(3, h.Naming.MarkCalls.Count);
    }

    // @spec SES-290
    [Fact]
    public void A_rating_leaves_what_a_wider_one_said_of_other_sections()
    {
        // One rating recorded over both sections of the track.
        var h = Finished(i => i with { Heard = new[] { HeardSection.Rated(900, 4300, 1) } });

        Rate(h, 1000, 350, 4);

        Assert.Equal(
            new[] { HeardSection.Rated(1000, 350, 4), HeardSection.Rated(1350, 3850, 1) },
            First(h).Heard!.OrderBy(s => s.StartSector));

        Rate(h, 1000, 350, null);

        Assert.Equal(new[] { HeardSection.Rated(1350, 3850, 1) }, First(h).Heard);
    }

    // @spec SES-292
    [Fact]
    public void A_track_sounds_fine_once_every_section_is_rated_1()
    {
        var h = Finished();

        Rate(h, 1000, 350, 1);
        Assert.False(First(h).SoundsFine);

        Rate(h, 5000, 100, 2);
        Assert.False(First(h).SoundsFine);

        Rate(h, 5000, 100, 1);
        Assert.True(First(h).SoundsFine);

        Rate(h, 5000, 100, null);
        Assert.False(First(h).SoundsFine);
    }

    // @spec SES-290, SES-292
    [Fact]
    public void A_differing_track_with_no_spot_is_rated_as_a_whole()
    {
        var h = Finished(i => i with { FlaggedRegions = Array.Empty<FlaggedRegion>() });
        var length = Disc.Record().Description.TableOfContents.Value!.Tracks[0].LengthSectors;

        h.ActExpectingRefusal(() => h.Session.RateSectionAsync(Disc.Id, 1, 0, length / 2, 1, None));
        Assert.Null(First(h).Heard);

        Rate(h, 0, length, 5);
        Assert.False(First(h).SoundsFine);
        Rate(h, 0, length, 1);
        Assert.True(First(h).SoundsFine);
    }

    // @spec SES-290, SES-292
    [Fact]
    public void A_rebuilt_place_can_be_rated()
    {
        var h = Finished(i => i with
        {
            FlaggedRegions = Array.Empty<FlaggedRegion>(),
            Verdict = new TrackVerdict(TrackVerdictKind.Matches, 42),
            Rebuilt = new RebuiltInfo(42, 10, new[] { new RecoveredRegion(2000, 50) }, 0.99),
        });

        Rate(h, 2000, 50, 2);

        Assert.Equal(new[] { HeardSection.Rated(2000, 50, 2) }, First(h).Heard);
    }

    // @spec SES-290
    [Theory]
    [InlineData(1, 1000, 100, 0)]
    [InlineData(1, 1000, 100, 6)]
    [InlineData(1, 3000, 100, 2)]
    [InlineData(2, 1000, 100, 2)]
    public void What_cannot_be_rated_is_refused(int track, int start, int length, int rating)
    {
        var h = Finished();

        h.ActExpectingRefusal(() => h.Session.RateSectionAsync(Disc.Id, track, start, length, rating, None));

        Assert.All(h.Records.Get(Disc.Id)!.Parts[0].Items, i => Assert.Null(i.Heard));
    }

    // @spec SES-296
    [Fact]
    public void A_track_still_being_checked_or_read_again_is_not_rated()
    {
        foreach (var change in new Func<DiscItem, DiscItem>[]
        {
            i => i with { StillChecking = true },
            i => i with { ReadingAgain = new TrackReadAgain(Array.Empty<RecoveredRegion>(), Array.Empty<HardToReadRegion>()) },
        })
        {
            var h = Finished(change);

            h.ActExpectingRefusal(() => h.Session.RateSectionAsync(Disc.Id, 1, 1000, 350, 3, None));
            h.ActExpectingRefusal(() => h.Session.SplitSectionAsync(Disc.Id, 1, 850, 650, new[] { 1200 }, None));

            Assert.Null(First(h).Heard);
            Assert.Null(First(h).Splits);
        }
    }

    // @spec SES-296
    [Fact]
    public void A_disc_being_ripped_again_is_not_rated()
    {
        var h = Finished();
        h.Insert(Disc);
        h.Act(() => h.Session.RipAgainAsync(None));
        Assert.True(h.View.DiscBeingRead);

        h.ActExpectingRefusal(() => h.Session.RateSectionAsync(Disc.Id, 1, 1000, 350, 3, None));

        Assert.Null(First(h).Heard);
    }

    // @spec SES-294, SES-298
    [Fact]
    public void A_split_is_recorded_without_dividers_outside_it_and_goes_with_its_last_divider()
    {
        var h = Finished();

        Split(h, 1400, 1200, 850, 9000, 1200);

        Assert.Equal(new[] { new SectionSplit(850, 650, new[] { 1200, 1400 }) }, First(h).Splits);
        Assert.Equal(First(h).Splits, h.View.Finished.Single().Items[0].Splits);

        Split(h);

        Assert.Empty(First(h).Splits!);
    }

    // @spec SES-295
    [Fact]
    public void Pieces_carry_their_ratings_as_dividers_come_move_and_go()
    {
        var h = Finished();
        Rate(h, 1000, 350, 3);

        Split(h, 1200);
        Assert.Equal(new int?[] { 3, 3 }, Pieces(h));

        Rate(h, 1200, 300, 5);
        Split(h, 1250);
        Assert.Equal(new int?[] { 3, 5 }, Pieces(h));

        Split(h, 1250, 1400);
        Assert.Equal(new int?[] { 3, 5, 5 }, Pieces(h));

        Split(h, 1250);
        Assert.Equal(new int?[] { 3, 5 }, Pieces(h));

        Split(h);
        Assert.Empty(First(h).Heard!);
    }

    // @spec SES-295
    [Fact]
    public void A_section_said_to_be_not_fine_without_a_rating_stays_so_in_its_pieces()
    {
        var h = Finished(i => i with { Heard = new[] { new HeardSection(1000, 350, false) } });

        Split(h, 1200);

        Assert.Equal(
            new[] { new HeardSection(850, 350, false), new HeardSection(1200, 300, false) }, First(h).Heard);
    }

    // The spot at 1000 lies across the divider, and the last piece has none.
    // @spec SES-292, SES-293
    [Fact]
    public void A_split_section_is_fine_only_once_every_piece_is()
    {
        var h = Finished();
        Rate(h, 5000, 100, 1);
        Split(h, 1050, 1400);

        Rate(h, 850, 200, 1);
        Rate(h, 1050, 350, 1);
        Assert.False(First(h).SoundsFine);

        Rate(h, 1400, 100, 1);
        Assert.True(First(h).SoundsFine);

        Rate(h, 1400, 100, 4);
        Assert.False(First(h).SoundsFine);
    }

    // @spec SES-297
    [Fact]
    public void Rating_a_split_section_as_a_whole_ends_the_split()
    {
        var h = Finished();
        Split(h, 1200);
        Rate(h, 1200, 300, 5);

        Rate(h, 1000, 350, 2);

        Assert.Empty(First(h).Splits!);
        Assert.Equal(new[] { HeardSection.Rated(1000, 350, 2) }, First(h).Heard);
    }

    // @spec SES-269
    [Fact]
    public void Undo_sounds_fine_takes_back_a_track_settled_by_its_pieces()
    {
        var h = Finished();
        Rate(h, 5000, 100, 1);
        Rate(h, 1000, 350, 1);
        Split(h, 1200);
        Assert.True(First(h).SoundsFine);

        h.Act(() => h.Session.UndoSoundsFineAsync(Disc.Id, 1, None));

        Assert.False(First(h).SoundsFine);
        Assert.Null(First(h).Heard);
    }
}
