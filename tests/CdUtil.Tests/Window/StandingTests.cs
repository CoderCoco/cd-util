using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>How a finished disc and its tracks stand once the person has had their say.</summary>
public class StandingTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static FlaggedRegion Voted(int start) => new(FlaggedRegionKind.Disagreement, start, 75, false);

    /// <summary>A track that differs, with two sections, rated as given.</summary>
    private static ItemView Differing(int number, params int[] ratings) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.Flagged, null, Voted(750), Voted(6000))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Heard = ratings.Select((r, i) => HeardSection.Rated(new[] { 750, 6000 }[i], 75, r)).ToArray(),
                SoundsFine = ratings.Length == 2 && ratings.All(r => r == 1),
            };

    private static ItemView Matching(int number) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.PlacedChecked) with
        {
            Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
            Verdict = new TrackVerdict(TrackVerdictKind.Matches, 9),
        };

    private static SessionView View(params ItemView[] items) => Views.MainView() with
    {
        Finished = new[] { new FinishedEntry(Views.Disc, "Mine", DateTimeOffset.UnixEpoch, items) },
    };

    private static WindowHarness Shown(params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(View(items));
        return h;
    }

    private static CardTag Verified => new("Verified", CardTone.Good);

    // @spec UI-540, UI-541
    [Fact]
    public void A_disc_is_verified_once_every_track_is_one_way_or_the_other()
    {
        var oldButton = Differing(3) with { SoundsFine = true };

        var h = Shown(Matching(1), Differing(2, 1, 1), oldButton);

        Assert.Equal(Verified, h.Window.Main.FinishedDiscs[0].Tag);
    }

    // @spec UI-540, UI-541
    [Theory]
    [InlineData(3, "Flawed", CardTone.Attention)]
    [InlineData(4, "Damaged", CardTone.Attention)]
    [InlineData(5, "Ruined", CardTone.Problem)]
    [InlineData(2, "Barely there", CardTone.Good)]
    public void A_disc_takes_the_word_and_colour_of_its_worst_rating(int rating, string word, CardTone tone)
    {
        var h = Shown(Matching(1), Differing(2, 1, 1), Differing(3, 2, rating));

        Assert.Equal(new CardTag(word, tone) { Rating = rating }, h.Window.Main.FinishedDiscs[0].Tag);
    }

    // @spec UI-540, UI-541
    [Fact]
    public void Something_not_rated_is_scratched_worse_than_a_2_and_better_than_a_3()
    {
        var scratched = new CardTag("Scratched", CardTone.Attention);

        Assert.Equal(scratched, Shown(Differing(1, 2, 2), Differing(2, 1)).Window.Main.FinishedDiscs[0].Tag);
        Assert.Equal("Flawed", Shown(Differing(1, 3, 1), Differing(2)).Window.Main.FinishedDiscs[0].Tag!.Text);
    }

    // @spec UI-540
    [Fact]
    public void The_status_follows_a_rating_taken_back_or_changed()
    {
        var h = Shown(Matching(1), Differing(2, 1, 1));
        var disc = h.Window.Main.FinishedDiscs[0];

        h.Show(View(Matching(1), Differing(2, 1)));
        Assert.Equal("Scratched", disc.Tag!.Text);

        h.Show(View(Matching(1), Differing(2, 1, 4)));
        Assert.Equal("Damaged", disc.Tag!.Text);
        Assert.Equal("Damaged", disc.Tracks[1].Status!.Text);

        h.Show(View(Matching(1), Differing(2, 1, 1)));
        Assert.Equal(Verified, disc.Tag);
    }

    // @spec UI-540
    [Fact]
    public void A_problem_card_carries_the_status_beside_its_reason()
    {
        var disc = Assert.Single(Shown(Differing(1, 2, 2), Differing(2, 3, 3)).Window.Main.DamagedDiscs);

        Assert.Equal(new CardTag("Flawed", CardTone.Attention) { Rating = 3 }, disc.Status);
    }

    // @spec UI-512, UI-542, UI-543
    [Fact]
    public void A_track_checked_by_ear_reads_verified_and_differing_only_as_a_detail()
    {
        var h = Shown(Differing(1, 1, 1));
        var row = h.Window.Main.FinishedDiscs[0].Tracks[0];
        row.ToggleOpen();

        Assert.Equal(Verified, row.Status);
        Assert.Equal("checked by ear · differs from other rips", row.RipText);
        Assert.False(row.RipDiffers);
        Assert.Equal("verified", row.StateText);
    }

    // @spec UI-255, UI-540
    [Fact]
    public void A_track_rated_2_at_worst_leaves_problems_and_is_not_verified()
    {
        var h = Shown(Matching(1), Differing(2, 1, 2));

        Assert.Empty(h.Window.Main.DamagedDiscs);
        Assert.Equal(new CardTag("Barely there", CardTone.Good) { Rating = 2 }, h.Window.Main.FinishedDiscs[0].Tag);
        Assert.Equal("Barely there", h.Window.Main.FinishedDiscs[0].Tracks[1].Status!.Text);
    }

    // @spec UI-255, UI-541
    [Fact]
    public void A_track_with_a_section_still_to_rate_stays_under_problems()
    {
        var h = Shown(Differing(1, 2));

        Assert.Single(h.Window.Main.DamagedDiscs);
    }

    // @spec UI-542, UI-543, UI-544
    [Fact]
    public void A_track_rated_2_says_barely_there_without_a_warning()
    {
        var row = Shown(Differing(1, 2, 2)).Window.Main.FinishedDiscs[0].Tracks[0];

        Assert.Equal("barely there", row.StateText);
        Assert.True(row.IsSlight);
        Assert.False(row.RipDiffers);
        Assert.Equal("checked by ear · differs from other rips", row.RipText);
    }

    // @spec UI-545
    [Fact]
    public void The_note_of_slight_defects_is_worded_for_a_2()
    {
        var row = Shown(Differing(1, 2, 2) with { Mark = new DamageMark(0, false, "", true) }).Window.Main.FinishedDiscs[0].Tracks[0];
        row.ToggleOpen();

        Assert.Equal(
            "A note of slight defects, nothing major, is on this song's files, and its name is unchanged. Rating every section 1 takes it off.",
            row.Block!.DamageText);
    }
}
