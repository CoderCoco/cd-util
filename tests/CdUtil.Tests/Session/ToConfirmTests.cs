using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Stretches the drive agreed on only after re-reading, offered to be confirmed by ear.</summary>
public class ToConfirmTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    private static SessionHarness Finished(TrackVerdictKind verdict, params FlaggedRegion[] flagged)
    {
        var h = new SessionHarness();
        var entry = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 1 ? i : i with
                {
                    Verdict = new TrackVerdict(verdict, 3),
                    FlaggedRegions = flagged,
                    RecoveredRegions = new[] { new RecoveredRegion(1000, 26), new RecoveredRegion(3000, 26), new RecoveredRegion(5010, 26) },
                }).ToList(),
            }).ToList(),
        });
        h.Start();
        return h;
    }

    private static DiscItem First(SessionHarness h) => h.Records.Get(Disc.Id)!.Parts[0].Items[0];

    private static void Rate(SessionHarness h, int start, int length, int? rating) =>
        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, start, length, rating, None));

    // @spec SES-343
    [Fact]
    public void Re_read_stretches_of_a_track_not_proven_are_to_confirm_outside_its_flagged_spots()
    {
        var h = Finished(TrackVerdictKind.Differs, Voted(5000, 100));

        Assert.Equal(
            new[] { new TrackStretch(1000, 26), new TrackStretch(3000, 26) },
            h.View.Finished.Single().Items[0].ToConfirm);
        Assert.Empty(Finished(TrackVerdictKind.Matches).View.Finished.Single().Items[0].ToConfirm);
    }

    // @spec SES-290, SES-345
    [Fact]
    public void A_stretch_to_confirm_is_rated_without_settling_or_unsettling_a_flagged_track()
    {
        var h = Finished(TrackVerdictKind.Differs, Voted(5000, 100));

        Rate(h, 3000, 26, 1);
        Assert.Equal(new[] { HeardSection.Rated(3000, 26, 1) }, First(h).Heard);
        Assert.False(First(h).SoundsFine);

        Rate(h, 5000, 100, 1);
        Assert.True(First(h).SoundsFine);
    }

    // @spec SES-345
    [Fact]
    public void A_track_that_does_not_differ_is_not_said_to_sound_fine_for_its_stretches_to_confirm()
    {
        var h = Finished(TrackVerdictKind.CannotCompare);

        Rate(h, 1000, 26, 1);

        Assert.Single(First(h).Heard!);
        Assert.False(First(h).SoundsFine);
    }

    // @spec SES-344
    [Fact]
    public void On_a_track_that_differs_with_no_flagged_spot_the_stretches_to_confirm_are_its_sections()
    {
        var h = Finished(TrackVerdictKind.Differs);

        Rate(h, 1000, 26, 1);
        Rate(h, 3000, 26, 1);
        Assert.False(First(h).SoundsFine);
        Rate(h, 5010, 26, 1);
        Assert.True(First(h).SoundsFine);
    }
}
