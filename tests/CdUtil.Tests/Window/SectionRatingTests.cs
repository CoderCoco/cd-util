using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The sections of finished discs' tracks: rating them and splitting them.</summary>
public class SectionRatingTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    // Two sections: 10.0 s to 30.0 s with two spots, and one spot at 60 s.
    private static ItemView Track(params HeardSection[] heard) =>
        Views.Track(
                6, "Long Way Round", ItemDisplayState.Flagged, null,
                Voted(750, 900), Voted(1700, 550), Voted(4500, 75))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Spots = new[] { (750, 900), (1700, 550), (4500, 75) }.Select(s => new TrackSpot(RingMarkKind.Voted, s.Item1, s.Item2)).ToArray(),
                Heard = heard,
            };

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    private static SessionView View(ItemView item, bool reading = false) => Views.MainView() with
    {
        Finished = new[] { new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, new[] { item }) },
        Now = reading ? Views.Now("Half Past Harvest", item) : null,
        DiscBeingRead = reading,
    };

    private static WindowHarness Shown(ItemView item, bool reading = false)
    {
        var h = new WindowHarness();
        h.Show(View(item, reading));
        return h;
    }

    private static IReadOnlyList<SectionViewModel> Sections(WindowHarness h) => h.Window.Main.DamagedDiscs[0].Tracks[0].RatedSections;

    /// <summary>The first section spans sectors 600 to 2400: 8 s to 32 s.</summary>
    private static ItemView Split(params int[] dividers) => Track() with { Splits = new[] { new SectionSplit(600, 1800, dividers) } };

    // @spec UI-605, UI-638
    [Fact]
    public void Stretches_to_confirm_among_flagged_spots_never_make_sections_that_overlap()
    {
        // Stretches to confirm every few seconds, all through two clusters of flagged spots.
        var item = Track() with
        {
            FlaggedRegions = new[] { Voted(750, 75), Voted(975, 75), Voted(2250, 75) },
            ToConfirm = new[] { 300, 525, 850, 1300, 1575, 1850, 2550 }.Select(s => new TrackStretch(s, 75)).ToArray(),
        };
        var h = Shown(item);

        var sections = Sections(h);

        Assert.Equal(
            new[]
            {
                "0:02 – 0:09 · 2 spots to confirm", "0:09 – 0:15 · 3 spots", "0:15 – 0:27 · 3 spots to confirm",
                "0:28 – 0:32 · 1 spot", "0:32 – 0:37 · 1 spot to confirm",
            },
            sections.Select(s => s.Text));
        Assert.All(sections.Zip(sections.Skip(1)), p => Assert.True(p.First.StartSector + p.First.LengthSectors <= p.Second.StartSector));
    }

    // @spec UI-310, UI-314, UI-318
    [Fact]
    public void Every_list_offers_the_same_sections()
    {
        var h = Shown(Track());
        var sections = Sections(h);

        Assert.Equal(new[] { "0:08 – 0:32 · 2 spots", "0:58 – 1:03 · 1 spot" }, sections.Select(s => s.Text));
        Assert.Equal(sections, h.Window.Main.Listen!.Tracks[0].RatedSections);
        h.Window.Main.FinishedDiscs[0].Tracks[0].ToggleOpen();
        Assert.Equal(sections, h.Window.Main.FinishedDiscs[0].Tracks[0].Players);
    }

    // @spec UI-310, UI-318, UI-330
    [Fact]
    public async Task A_differing_track_with_no_spot_is_one_section()
    {
        var h = Shown(Track() with { FlaggedRegions = Array.Empty<FlaggedRegion>(), Spots = Array.Empty<TrackSpot>(), State = ItemDisplayState.PlacedChecked });

        var section = Assert.Single(Sections(h));
        Assert.Equal("Whole track · 0:00 – 3:20", section.Text);
        Assert.Equal("does not match other rips · no spot to point at", h.Window.Main.DamagedDiscs[0].Tracks[0].SummaryText);

        await section.RateAsync(4);
        Assert.Equal((Views.Disc, 6, 0, 15000, (int?)4), Assert.Single(h.Session.RatingRequests));
    }

    // @spec UI-310, UI-318, UI-326, UI-330
    [Fact]
    public void Rebuilt_places_are_sections_that_do_not_overlap()
    {
        var h = Shown(Track() with
        {
            State = ItemDisplayState.PlacedChecked,
            FlaggedRegions = Array.Empty<FlaggedRegion>(),
            Verdict = new TrackVerdict(TrackVerdictKind.Matches, 42),
            Rebuilt = new RebuiltInfo(42, 10, new[] { new RecoveredRegion(3000, 100), new RecoveredRegion(3300, 100) }, 0.99),
            AsReadFiles = new[] { "a.flac", "" },
        });

        var track = h.Window.Main.Listen!.Tracks[0];
        Assert.Equal("repaired: 2 places · matches 42 other rips", track.SummaryText);
        Assert.All(track.RatedSections, s => Assert.EndsWith("· rebuilt", s.Text));
        Assert.Equal(track.RatedSections[0].StartSector + track.RatedSections[0].LengthSectors, track.RatedSections[1].StartSector);
        Assert.Equal("As read", track.RatedSections[0].AsRead!.Label);
        Assert.Null(track.RatedSections[1].AsRead);
    }

    private static ItemView WithAttempts(int? chosen = null) => Track() with
    {
        Attempts = new[]
        {
            new AttemptView(1, 30, new[] { new AttemptPlace(new RecoveredRegion(800, 10), "r.wav", "a1.wav") }),
            new AttemptView(2, 41, new[]
            {
                new AttemptPlace(new RecoveredRegion(800, 10), "r.wav", "a2.wav"),
                new AttemptPlace(new RecoveredRegion(4500, 5), "r2.wav", "b2.wav"),
            }),
        },
        ChosenAttempt = chosen,
    };

    // @spec UI-589, UI-590
    [Fact]
    public async Task A_section_offers_the_attempts_that_change_it_to_be_heard_and_used()
    {
        var h = Shown(WithAttempts());
        var sections = Sections(h);

        Assert.Equal("As read", sections[0].AttemptAsRead!.Label);
        Assert.Equal(new[] { "Attempt 1 · solved parts", "Attempt 2 · solved and filled" }, sections[0].Attempts.Select(a => a.Clip.Label));
        Assert.Equal(new[] { "Attempt 2 · solved and filled" }, sections[1].Attempts.Select(a => a.Clip.Label));
        Assert.All(sections[0].Attempts, a => Assert.True(a.CanUse));
        Assert.False(sections[0].CanGoBack);
        Assert.Null(sections[0].Attempts[0].ChosenText);
        // The clip holds the place with five seconds either side, from the start of its own file.
        Assert.Equal(TimeSpan.Zero, sections[0].Attempts[0].Clip.From);
        Assert.Equal(TimeSpan.FromSeconds(760 / 75.0), sections[0].Attempts[0].Clip.To);

        await sections[0].Attempts[1].UseAsync();

        Assert.Equal((Views.Disc, 6, (int?)2), Assert.Single(h.Session.AttemptRequests));
    }

    // @spec UI-591
    [Fact]
    public async Task A_chosen_attempt_is_shown_and_can_be_taken_back()
    {
        var h = Shown(WithAttempts(chosen: 2));
        var section = Sections(h)[0];

        Assert.Equal("Chosen by ear", section.Attempts[1].ChosenText);
        Assert.False(section.Attempts[1].CanUse);
        Assert.True(section.Attempts[0].CanUse);
        Assert.True(section.CanGoBack);

        await section.GoBackAsync();

        Assert.Equal((Views.Disc, 6, (int?)null), Assert.Single(h.Session.AttemptRequests));
    }

    // @spec UI-590, UI-591
    [Fact]
    public void No_attempt_is_offered_for_use_while_the_disc_is_read()
    {
        var h = Shown(WithAttempts(chosen: 1), reading: true);
        var section = Sections(h)[0];

        Assert.Equal(2, section.Attempts.Count);
        Assert.All(section.Attempts, a => Assert.False(a.CanUse));
        Assert.False(section.CanGoBack);
    }

    // @spec UI-589
    [Fact]
    public void A_section_no_attempt_changes_offers_none()
    {
        var h = Shown(Track());

        Assert.All(Sections(h), s => Assert.Empty(s.Attempts));
        Assert.All(Sections(h), s => Assert.Null(s.AttemptAsRead));
    }

    // @spec UI-311, UI-312
    [Fact]
    public async Task A_section_is_rated_and_the_rating_taken_back()
    {
        var h = Shown(Track());
        var section = Sections(h)[0];
        Assert.False(section.CanUndo);
        Assert.Equal("1, Sounds fine", section.Choices[0].AccessibleName);

        await section.RateAsync(4);
        h.Show(View(Track(HeardSection.Rated(750, 1500, 4))));

        Assert.Same(section, Sections(h)[0]);
        Assert.Equal((4, "Bad", true), (section.Rating, section.RatingText, section.CanUndo));
        Assert.Equal(4, Assert.Single(section.Choices, c => c.IsChosen).Number);

        await section.RateAsync(4);
        await section.UndoAsync();

        Assert.Equal(
            new (DiscIdentity, int, int, int, int?)[] { (Views.Disc, 6, 750, 1500, 4), (Views.Disc, 6, 750, 1500, null) },
            h.Session.RatingRequests);
    }

    // @spec UI-312
    [Fact]
    public async Task What_was_said_before_there_were_ratings_is_shown_as_it_was()
    {
        var h = Shown(Track(new HeardSection(750, 1500, false), new HeardSection(4500, 75, true)));
        var sections = Sections(h);

        Assert.Equal((null, true, "Not fine", true), (sections[0].Rating, sections[0].IsNotFine, sections[0].RatingText, sections[0].CanUndo));
        Assert.DoesNotContain(sections[0].Choices, c => c.IsChosen);
        Assert.Equal((1, "Sounds fine"), (sections[1].Rating, sections[1].RatingText));

        // The 1 settles the track; Undo puts back the verdict without making up a number.
        await sections[0].RateAsync(1);
        await h.Window.Main.UndoClearedAsync();
        Assert.Equal((Views.Disc, 6, 750, 1500, (bool?)false), Assert.Single(h.Session.HeardRequests));
    }

    // @spec UI-313
    [Fact]
    public async Task Nothing_is_rated_while_the_disc_is_read()
    {
        foreach (var h in new[]
        {
            Shown(Track(), reading: true),
            Shown(Track() with { StillChecking = true }),
            Shown(Track() with { Audio = new TrackAudio(15000, Array.Empty<LibraryFile>(), @"I:\") }),
        })
        {
            var section = Sections(h)[0];
            await section.RateAsync(3);
            section.OpenSplit();

            Assert.False(section.CanRate);
            Assert.False(section.CanSplit);
            Assert.False(section.IsSplitting);
            Assert.Empty(h.Session.RatingRequests);
        }
    }

    // @spec UI-314
    [Fact]
    public void A_finished_row_that_sounds_fine_offers_its_sections_while_open()
    {
        var h = Shown(Track() with { SoundsFine = true });
        var disc = h.Window.Main.FinishedDiscs[0];
        Assert.Empty(disc.Tracks[0].Players);

        disc.Tracks[0].ToggleOpen();

        Assert.Equal(2, disc.Tracks[0].Players.Count);
    }

    // @spec UI-316
    [Fact]
    public async Task The_rating_that_settles_a_track_can_be_undone_from_the_top_of_the_list()
    {
        var h = Shown(Track(HeardSection.Rated(4500, 75, 3)));
        await Sections(h)[0].RateAsync(1);
        Assert.Null(h.Window.Main.ClearedText);
        h.Show(View(Track(HeardSection.Rated(750, 1500, 1), HeardSection.Rated(4500, 75, 3))));

        await Sections(h)[1].RateAsync(1);
        Assert.Equal("Half Past Harvest, track 6, 0:58 – 1:03 rated 1 · Sounds fine", h.Window.Main.ClearedText);

        await h.Window.Main.UndoClearedAsync();
        Assert.Equal((Views.Disc, 6, 4500, 75, (int?)3), h.Session.RatingRequests[^1]);
        Assert.Null(h.Window.Main.ClearedText);
    }

    // @spec UI-317
    [Fact]
    public void The_help_card_names_the_five_ratings()
    {
        var guide = new WindowHarness().Window.Main.RatingGuide;

        Assert.Equal(new[] { "Sounds fine", "Barely there", "Noticeable", "Bad", "Ruined" }, guide.Levels.Select(l => l.Name));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, guide.Levels.Select(l => l.Number));
        Assert.True(guide.IsOpen);
        guide.ToggleOpen();
        Assert.False(guide.IsOpen);
    }

    // @spec UI-319, UI-321
    [Fact]
    public async Task A_section_is_split_where_it_was_last_played()
    {
        var h = Shown(Track());
        var section = Sections(h)[0];
        Assert.Null(section.Playhead);
        Assert.Equal("0:00 / 0:24", section.PositionText);

        section.Clip.Toggle();
        Assert.False(section.CanSplitAtPlayhead);
        h.Player.MoveTo(20);
        section.Clip.Toggle();

        Assert.Equal(0.5, section.Playhead!.Value, 2);
        Assert.Equal("0:12 / 0:24", section.PositionText);
        Assert.True(section.CanSplitAtPlayhead);
        await section.SplitAtPlayheadAsync();

        var asked = Assert.Single(h.Session.SplitRequests).Split;
        Assert.Equal((600, 1800), (asked.StartSector, asked.LengthSectors));
        Assert.InRange(Assert.Single(asked.Dividers), 1499, 1501);
    }

    // @spec UI-321
    [Fact]
    public async Task A_double_click_on_the_bar_adds_a_divider_unless_a_piece_would_be_too_short()
    {
        var h = Shown(Split(1500));
        var section = Sections(h)[0];

        await section.SplitAtAsync(0.25);
        await section.SplitAtAsync(0.51);
        await section.SplitAtAsync(0.01);
        await section.SplitAtAsync(1);

        Assert.Equal(new SectionSplit(600, 1800, new[] { 1050, 1500 }), Assert.Single(h.Session.SplitRequests).Split);
    }

    // @spec UI-320, UI-324
    [Fact]
    public async Task Each_piece_is_heard_and_rated_by_itself()
    {
        var h = Shown(Track());
        var section = Sections(h)[0];
        section.OpenSplit();

        h.Show(View(Split(1050, 1680) with { Heard = new[] { HeardSection.Rated(600, 450, 2) } }));

        Assert.Same(section, Sections(h)[0]);
        Assert.True(section.IsSplitting);
        Assert.True(section.IsSplit);
        Assert.False(section.CanRate);
        Assert.Equal(new[] { "0:08 – 0:14", "0:14 – 0:22", "0:22 – 0:32" }, section.Pieces.Select(p => p.TimesText));
        Assert.Equal(new[] { "1 spot", "1 spot", "1 spot" }, section.Pieces.Select(p => p.SpotsText));
        Assert.Equal(new int?[] { 2, null, null }, section.Pieces.Select(p => p.Rating));
        Assert.Equal(new[] { 0.25, 0.6 }, section.Dividers.Select(d => d.Position));
        Assert.Equal("Divider at 0:14", section.Dividers[0].Label);

        section.Pieces[1].Clip.Toggle();
        Assert.Equal((TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(22.4)), (h.Player.Plays[^1].From, h.Player.Plays[^1].To));

        await section.Pieces[1].RateAsync(5);
        Assert.Equal((Views.Disc, 6, 1050, 630, (int?)5), Assert.Single(h.Session.RatingRequests));

        section.CloseSplit();
        Assert.False(section.IsSplitting);
    }

    // @spec UI-322
    [Fact]
    public async Task A_dragged_divider_moves_at_once_and_is_recorded_when_let_go()
    {
        var h = Shown(Split(1050, 1500));
        var section = Sections(h)[0];
        var divider = section.Dividers[0];

        section.DragDivider(divider, 0.4);
        Assert.Equal((1320, "0:08 – 0:17"), (divider.Sector, section.Pieces[0].TimesText));

        // The lists being brought up to date does not take it from under the pointer.
        h.Show(View(Split(1050, 1500)));
        Assert.Equal(1320, divider.Sector);

        section.DragDivider(divider, 0.9);
        Assert.Equal(1425, divider.Sector);
        Assert.Empty(h.Session.SplitRequests);

        await section.DropDividerAsync();
        await section.DropDividerAsync();
        Assert.Equal(new[] { 1425, 1500 }, Assert.Single(h.Session.SplitRequests).Split.Dividers);
    }

    // @spec UI-323
    [Fact]
    public async Task Joining_a_piece_with_the_next_removes_the_divider_between_them()
    {
        var h = Shown(Split(1050, 1500));
        var pieces = Sections(h)[0].Pieces;
        Assert.Equal(new[] { true, true, false }, pieces.Select(p => p.CanJoinWithNext));

        await pieces[1].JoinWithNextAsync();
        await pieces[2].JoinWithNextAsync();

        Assert.Equal(new[] { 1050 }, Assert.Single(h.Session.SplitRequests).Split.Dividers);
    }

    // @spec UI-325
    [Fact]
    public void Round_times_stand_under_the_bar()
    {
        Assert.Equal(new[] { "0:08", "0:10", "0:15", "0:20", "0:25", "0:30" }, Sections(Shown(Track()))[0].BarTimes.Select(t => t.Text));
    }

    // @spec UI-330, UI-331
    [Fact]
    public void A_listed_track_says_what_is_left_and_that_its_files_are_marked()
    {
        ListenTrack Listed(ItemView item) => Shown(item).Window.Main.DamagedDiscs[0].Tracks[0];

        Assert.Equal("2 sections to hear", Listed(Track()).SummaryText);
        Assert.Equal("1 section to hear", Listed(Track(HeardSection.Rated(750, 1500, 3))).SummaryText);
        Assert.Equal("all sections rated", Listed(Track(HeardSection.Rated(750, 1500, 3), HeardSection.Rated(4500, 75, 2))).SummaryText);
        Assert.Equal("12 s of guessed audio", Listed(Track() with { FlaggedRegions = new[] { Voted(750, 900) } }).SummaryText);

        Assert.Null(Listed(Track()).DamageText);
        var marked = Listed(Track() with { Mark = new DamageMark(900, false) });
        Assert.Equal("Long Way Round (SONG DAMAGED)", marked.Title);
        Assert.Contains("(SONG DAMAGED)", marked.DamageText);
        Assert.DoesNotContain("\"", Listed(Track() with { Mark = new DamageMark(80, false) }).DamageText);
        var rated = Listed(Track() with { Mark = new DamageMark(0, false, Damage.Ruined) });
        Assert.Equal("Long Way Round (RUINED)", rated.Title);
        Assert.Contains("(RUINED)", rated.DamageText);
    }
}
