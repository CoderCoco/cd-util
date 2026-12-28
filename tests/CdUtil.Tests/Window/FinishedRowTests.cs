using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The track rows of a Finished card, and what the card asks of the disc in the drive.</summary>
public class FinishedRowTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static ItemView Verified(int number) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.PlacedChecked) with
        {
            Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
            Verdict = new TrackVerdict(TrackVerdictKind.Matches, 109),
        };

    // One unsettled spot at 10 s, and one at 100 s that re-reading settled.
    private static ItemView Spotted(int number) =>
        Views.Track(
                number, $"Song {number}", ItemDisplayState.Flagged, null,
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 75, false))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Spots = new[] { new TrackSpot(RingMarkKind.Voted, 750, 75), new TrackSpot(RingMarkKind.MatchedOnReread, 7500, 75) },
            };

    private static SessionView View(params ItemView[] items) => Views.MainView() with
    {
        Finished = new[] { new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, items) },
    };

    private static (WindowHarness, FinishedDiscViewModel) Shown(SessionView view)
    {
        var h = new WindowHarness();
        h.Show(view);
        return (h, h.Window.Main.FinishedDiscs[0]);
    }

    // @spec UI-510, UI-511
    [Fact]
    public void A_track_to_be_heard_is_open_and_a_verified_one_is_folded()
    {
        var (_, disc) = Shown(View(Verified(1), Spotted(2), Spotted(3) with { SoundsFine = true }));

        Assert.Equal(new[] { false, true, false }, disc.Tracks.Select(t => t.IsOpen));

        disc.Tracks[0].ToggleOpen();
        disc.Tracks[1].ToggleOpen();

        Assert.Equal(new[] { true, false, false }, disc.Tracks.Select(t => t.IsOpen));
    }

    // @spec UI-511
    [Fact]
    public void A_row_folds_only_when_pressed()
    {
        var (h, disc) = Shown(View(Spotted(1)));

        h.Show(View(Spotted(1) with { SoundsFine = true }));
        Assert.True(disc.Tracks[0].IsOpen);

        disc.Tracks[0].ToggleOpen();
        h.Show(View(Spotted(1) with { SoundsFine = true, Title = "Renamed" }));
        Assert.False(disc.Tracks[0].IsOpen);

        // Taking "sounds fine" back gives it something to hear again.
        h.Show(View(Spotted(1)));
        Assert.True(disc.Tracks[0].IsOpen);

        disc.Tracks[0].ToggleOpen();
        h.Show(View(Spotted(1) with { Title = "Renamed" }));
        Assert.False(disc.Tracks[0].IsOpen);
    }

    // @spec UI-510
    [Fact]
    public void A_data_file_has_nothing_to_open()
    {
        var (_, disc) = Shown(View(Views.File("Song.mp3", ItemDisplayState.PlacedNotChecked)));

        disc.Tracks[0].ToggleOpen();

        Assert.False(disc.Tracks[0].CanOpen);
        Assert.False(disc.Tracks[0].IsOpen);
    }

    // @spec UI-512
    [Fact]
    public void A_folded_row_says_how_the_track_stands_in_a_word_or_two()
    {
        var (_, disc) = Shown(View(
            Verified(1),
            Spotted(2) with { SoundsFine = true },
            Spotted(3),
            Verified(4) with { Verdict = null },
            Verified(5) with { State = ItemDisplayState.PlacedNotChecked, Verdict = null },
            Verified(6) with { StillChecking = true, Verdict = null }));

        Assert.Equal(
            new (string, CardTone)?[]
            {
                ("Verified", CardTone.Good), ("Verified", CardTone.Good), ("Scratched", CardTone.Attention),
                ("Checked", CardTone.Good), ("Not checked", CardTone.Plain), ("Still checking", CardTone.Plain),
            },
            disc.Tracks.Select(t => t.Status is { } s ? (s.Text, s.Tone) : ((string, CardTone)?)null));
    }

    // @spec UI-512, UI-605
    [Fact]
    public void A_track_with_stretches_to_confirm_has_a_section_for_them_and_says_so_until_rated()
    {
        var unproven = Verified(1) with
        {
            Verdict = new TrackVerdict(TrackVerdictKind.CannotCompare),
            ToConfirm = new[] { new TrackStretch(7500, 26), new TrackStretch(7560, 26) },
        };
        var (_, disc) = Shown(View(unproven, Spotted(2) with { ToConfirm = new[] { new TrackStretch(7500, 26) } }));

        var row = disc.Tracks[0];
        Assert.True(row.IsOpen);
        var section = Assert.Single(row.Players);
        Assert.Equal(SectionKind.ToConfirm, section.Kind);
        Assert.EndsWith("· 2 spots to confirm", section.Text);
        Assert.True(section.CanRate);
        Assert.Equal(("To confirm", CardTone.Attention), (row.Status!.Text, row.Status.Tone));

        // A flagged track says what its flagged spots make it, with a section for each kind.
        Assert.Equal("Scratched", disc.Tracks[1].Status!.Text);
        Assert.Equal(
            new[] { SectionKind.Spots, SectionKind.ToConfirm },
            disc.Tracks[1].Players.Select(p => p.Kind));
        Assert.EndsWith("· 1 spot to confirm", disc.Tracks[1].Players[1].Text);
    }

    // @spec UI-314, UI-513
    [Fact]
    public void An_open_track_with_spots_is_the_track_of_the_Problems_list()
    {
        var (h, disc) = Shown(View(Spotted(1)));
        var row = disc.Tracks[0];

        Assert.Single(row.Players);
        Assert.Equal(h.Window.Main.DamagedDiscs[0].Tracks[0].RatedSections, row.Players);
        Assert.Equal(h.Window.Main.DamagedDiscs[0].Tracks[0].SummaryText, row.Block!.SummaryText);
        Assert.True(row.ShowsSummary);

        row.ToggleOpen();
        Assert.Empty(row.Players);
    }

    // @spec UI-513
    [Fact]
    public async Task An_open_verified_track_has_a_plain_player_of_the_song()
    {
        var (h, disc) = Shown(View(Verified(1)));
        var row = disc.Tracks[0];
        Assert.Empty(row.Players);

        row.ToggleOpen();

        var player = Assert.Single(row.Players);
        Assert.True(player.IsPlain);
        Assert.False(player.CanRate);
        Assert.False(player.CanSplit);
        Assert.StartsWith("Whole track", player.Text);
        await player.RateAsync(1);
        Assert.Empty(h.Session.RatingRequests);

        // Heard again from the same place after the next view: the player is the same one.
        h.Show(View(Verified(1) with { Title = "Renamed" }));
        Assert.Same(row, disc.Tracks[0]);
        Assert.Equal("Renamed", row.Title);
        Assert.Same(player, Assert.Single(row.Players));
    }

    // @spec UI-513
    [Fact]
    public void A_track_that_is_not_saved_has_no_player()
    {
        var (_, disc) = Shown(View(Views.Track(1, "Lost", ItemDisplayState.Unreadable)));

        disc.Tracks[0].ToggleOpen();

        Assert.True(disc.Tracks[0].IsOpen);
        Assert.Empty(disc.Tracks[0].Players);
    }

    // @spec UI-156, UI-157, UI-514
    [Fact]
    public void An_open_row_keeps_its_words_and_spots_behind_Details()
    {
        var (_, disc) = Shown(View(Spotted(1)));
        var row = disc.Tracks[0];

        Assert.False(row.ShowsDetails);
        Assert.Null(row.OpenCountsText);
        Assert.Null(row.CompareText);
        Assert.Null(row.DamageText);
        Assert.Equal("Details", row.SpotsLinkText);
        Assert.Empty(row.SpotsListed);
        Assert.Empty(row.OtherClips);

        row.ToggleSpots();

        Assert.True(row.ShowsDetails);
        Assert.Equal("Hide details", row.SpotsLinkText);
        Assert.NotNull(row.OpenCountsText);
        Assert.NotEmpty(row.SpotsListed);
        // The first spot is in the section above; the settled one is not.
        Assert.Contains("1:38", Assert.Single(row.OtherClips).TimesText);

        row.ToggleOpen();
        Assert.Null(row.SpotsLinkText);
        Assert.Null(row.OpenCountsText);
        Assert.Empty(row.SpotsListed);
    }

    // @spec UI-275, UI-537
    [Fact]
    public void A_track_with_sections_offers_only_the_undo_of_sounds_fine()
    {
        var (h, disc) = Shown(View(Spotted(1)));
        var row = disc.Tracks[0];
        Assert.False(row.OffersSoundsFine);

        h.Show(View(Spotted(1) with { SoundsFine = true }));
        Assert.False(row.OffersSoundsFine);
        Assert.True(row.OffersUndoSoundsFine);

        row.ToggleOpen();
        Assert.False(row.OffersUndoSoundsFine);
    }

    // @spec UI-515, UI-516
    [Fact]
    public async Task Reading_again_needs_the_disc_in_the_drive()
    {
        var (h, disc) = Shown(View(Verified(1), Spotted(2)));

        Assert.Equal("Put it back in to rip it again", disc.RipAgainHint);
        Assert.Equal("Put the disc back in to read it again", disc.Tracks[1].ReadAgainHint);
        await h.Window.Main.RipAgainAsync(disc);
        await h.Window.Main.ReadTrackAgainAsync(disc, disc.Tracks[1]);
        Assert.Equal(0, h.Session.RipAgainCalls);
        Assert.Empty(h.Session.TracksReadAgain);

        h.Show(View(Verified(1), Spotted(2)) with
        {
            Now = Views.Now("Half Past Harvest", Verified(1), Spotted(2) with { CanReadAgain = true }) with { Actions = new[] { DiscAction.RipAgain } },
        });

        Assert.Null(disc.RipAgainHint);
        Assert.Equal(new[] { false, true }, disc.Tracks.Select(t => t.CanReadAgain));
        await h.Window.Main.RipAgainAsync(disc);
        await h.Window.Main.ReadTrackAgainAsync(disc, disc.Tracks[1]);
        Assert.Equal(1, h.Session.RipAgainCalls);
        Assert.Equal(new[] { 2 }, h.Session.TracksReadAgain);
    }

    // @spec UI-596
    [Fact]
    public async Task A_deep_read_is_offered_on_an_open_track_with_a_given_up_part()
    {
        var given = Spotted(2) with { CanReadDeeply = true };
        var (h, disc) = Shown(View(Verified(1), given) with
        {
            Now = Views.Now("Half Past Harvest", Verified(1), given with { CanReadAgain = true }),
        });
        disc.Tracks[0].ToggleOpen();
        Assert.False(disc.Tracks[0].OffersDeepRead);
        if (!disc.Tracks[1].IsOpen) disc.Tracks[1].ToggleOpen();
        Assert.True(disc.Tracks[1].OffersDeepRead);

        await h.Window.Main.DeepReadTrackAsync(disc, disc.Tracks[1]);

        Assert.Equal(new[] { 2 }, h.Session.TracksDeepRead);
    }

    // @spec UI-515, UI-516
    [Fact]
    public void A_disc_being_read_says_to_wait()
    {
        var (_, disc) = Shown(View(Verified(1)) with { Now = Views.Now("Half Past Harvest", Verified(1)), DiscBeingRead = true });

        Assert.Equal("Wait until the disc has been read", disc.RipAgainHint);
        Assert.Equal("Wait until the disc has been read", disc.Tracks[0].ReadAgainHint);
    }

    // @spec UI-515, UI-516
    [Fact]
    public void Another_disc_in_the_drive_does_not_count()
    {
        var other = Views.Now("Other", Verified(1) with { CanReadAgain = true }) with { Disc = new DiscIdentity("other"), Actions = new[] { DiscAction.RipAgain } };
        var (_, disc) = Shown(View(Verified(1)) with { Now = other });

        Assert.False(disc.CanRipAgain);
        Assert.False(disc.Tracks[0].CanReadAgain);
    }

    // @spec UI-517
    [Fact]
    public void Tracks_and_files_is_unfolded_at_first() => Assert.True(Shown(View(Verified(1))).Item2.ShowsTracks);

    // @spec UI-469
    [Fact]
    public void The_help_card_stands_outside_the_cards_of_the_Problems_list()
    {
        var (h, _) = Shown(View(Spotted(1)));
        Assert.Equal(new object[] { h.Window.Main.DamagedDiscs[0] }, h.Window.Main.ProblemCards);
        Assert.True(h.Window.Main.ShowsRatingGuide);
        Assert.Equal(1, h.Window.Main.ProblemsCount);

        h.Show(View(Verified(1)));
        Assert.Empty(h.Window.Main.ProblemCards);
        Assert.False(h.Window.Main.ShowsRatingGuide);
    }

    // @spec UI-330, UI-470
    [Fact]
    public void Not_fine_without_a_number_is_still_to_rate()
    {
        var (h, _) = Shown(View(Spotted(1) with { Heard = new[] { new HeardSection(750, 75, false) } }));
        var track = h.Window.Main.DamagedDiscs[0].Tracks[0];

        Assert.Equal("Not fine", track.RatedSections[0].RatingText);
        Assert.Equal(CardTone.Problem, track.SummaryTag!.Tone);

        // Of two sections, the one with a number is rated and the other is not.
        var two = Spotted(1) with
        {
            FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 75, false), new FlaggedRegion(FlaggedRegionKind.Disagreement, 7500, 75, false) },
            Heard = new[] { new HeardSection(750, 75, false), HeardSection.Rated(7500, 75, 2) },
        };
        h.Show(View(two));
        Assert.Equal("1 section to hear", h.Window.Main.DamagedDiscs[0].Tracks[0].SummaryText);
    }

    // @spec UI-255
    [Fact]
    public void A_damaged_disc_says_when_it_was_inserted() =>
        Assert.Equal(DateTimeOffset.UnixEpoch, Shown(View(Spotted(1))).Item1.Window.Main.DamagedDiscs[0].Inserted);
}
