using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The playhead of a section, and playing from it; and what else its player shows.</summary>
public class SectionPlayingTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    /// <summary>One section, of sectors 600 to 2400: 8 s to 32 s.</summary>
    private static ItemView Track(params int[] dividers) =>
        Views.Track(
                6, "Long Way Round", ItemDisplayState.Flagged, null,
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 1500, false))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Splits = dividers.Length == 0 ? null : new[] { new SectionSplit(600, 1800, dividers) },
            };

    private static ItemView Rebuilt(int number) => Track() with
    {
        TrackNumber = number,
        State = ItemDisplayState.PlacedChecked,
        FlaggedRegions = Array.Empty<FlaggedRegion>(),
        Verdict = new TrackVerdict(TrackVerdictKind.Matches, 42),
        Rebuilt = new RebuiltInfo(42, 10, new[] { new RecoveredRegion(3000, 100) }, 0.99),
        AsReadFiles = new[] { "a.flac" },
    };

    private static WindowHarness Shown(params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Finished = new[] { new FinishedEntry(Views.Disc, "Mine", DateTimeOffset.UnixEpoch, items) },
        });
        return h;
    }

    private static SectionViewModel Section(WindowHarness h) => h.Window.Main.DamagedDiscs[0].Tracks[0].RatedSections[0];

    private static (double From, double To) Last(WindowHarness h) =>
        (Math.Round(h.Player.Plays[^1].From.TotalSeconds, 1), Math.Round(h.Player.Plays[^1].To.TotalSeconds, 1));

    // @spec UI-453, UI-454, UI-458, UI-467
    [Fact]
    public void Playing_stops_at_the_playhead_and_carries_on_from_it()
    {
        var h = Shown(Track());
        var section = Section(h);
        Assert.Equal((false, "Play 0:08 – 0:32 · 1 spot"), (section.IsPlaying, section.PlayLabel));

        section.TogglePlay();
        Assert.Equal((8, 32), Last(h));
        Assert.Equal((true, "Pause 0:08 – 0:32 · 1 spot"), (section.IsPlaying, section.PlayLabel));

        h.Player.MoveTo(20);
        section.TogglePlay();
        Assert.False(section.IsPlaying);
        Assert.Equal("0:12 / 0:24", section.PositionText);

        section.TogglePlay();
        Assert.Equal((20, 32), Last(h));
        Assert.Equal("0:12 / 0:24", section.PositionText);
    }

    // @spec UI-319, UI-637
    [Fact]
    public void The_bar_covers_the_audio_played_either_side_of_the_section()
    {
        // A part marked a second after the spot ends at 0:30, so each section stops half way to the other.
        var h = Shown(Track() with { MarkedParts = new[] { new TrackStretch(2325, 75) } });
        var sections = h.Window.Main.DamagedDiscs[0].Tracks[0].RatedSections;
        var (spot, marked) = (sections[0], sections[1]);

        Assert.Equal((0.0, 0.937), (spot.SectionStart, Math.Round(spot.SectionEnd, 3)));
        Assert.Equal((0.299, 1.0), (Math.Round(marked.SectionStart, 3), marked.SectionEnd));
        Assert.Equal("0:00 / 0:05", marked.PositionText);

        marked.TogglePlay();
        Assert.Equal((29, 34), Last(h));
        h.Player.MoveTo(29.5);

        Assert.InRange(marked.Playhead!.Value, 0.09, 0.11);
    }

    // @spec UI-453
    [Fact]
    public void Playing_starts_over_once_it_has_reached_the_end()
    {
        var h = Shown(Track());
        var section = Section(h);
        section.TogglePlay();
        h.Player.MoveTo(31.9);
        h.Player.End();
        Assert.False(section.IsPlaying);

        section.TogglePlay();

        Assert.Equal((8, 32), Last(h));
    }

    // @spec UI-452
    [Fact]
    public void A_placed_playhead_is_where_playing_starts()
    {
        var h = Shown(Track());
        var section = Section(h);

        section.DragPlayhead(0.25);
        section.DragPlayhead(0.5);
        section.DropPlayhead();
        Assert.Empty(h.Player.Plays);
        Assert.Equal(0.5, section.Playhead);

        section.TogglePlay();
        Assert.Equal((20, 32), Last(h));
    }

    // @spec UI-452
    [Fact]
    public void Dragging_the_playhead_while_playing_carries_on_from_where_it_is_let_go()
    {
        var h = Shown(Track());
        var section = Section(h);
        section.TogglePlay();

        section.DragPlayhead(0.5);
        h.Player.MoveTo(9);
        Assert.Equal(0.5, section.Playhead);
        Assert.Single(h.Player.Plays);

        section.DropPlayhead();
        Assert.Equal((20, 32), Last(h));
        Assert.True(section.IsPlaying);

        section.DragPlayhead(1);
        section.DropPlayhead();
        Assert.Equal(2, h.Player.Plays.Count);
        Assert.False(section.IsPlaying);
        Assert.Equal(1, section.Playhead);
    }

    // @spec UI-452, UI-453, UI-454, UI-467
    [Fact]
    public void A_piece_plays_from_the_playhead_only_where_that_is_within_it()
    {
        // 8 s to 14 s, 14 s to 22.4 s, 22.4 s to 32 s.
        var h = Shown(Track(1050, 1680));
        var section = Section(h);
        section.DragPlayhead(0.5);
        section.DropPlayhead();

        section.Pieces[0].TogglePlay();
        Assert.Equal((8, 14), Last(h));
        Assert.True(section.IsPlaying);
        Assert.Equal("Pause 0:08 – 0:14", section.Pieces[0].PlayLabel);
        Assert.Equal("Play 0:14 – 0:22", section.Pieces[1].PlayLabel);

        section.DragPlayhead(0.5);
        section.DropPlayhead();
        Assert.Equal((20, 22.4), Last(h));

        section.Pieces[1].TogglePlay();
        Assert.False(section.IsPlaying);
        section.Pieces[1].TogglePlay();
        Assert.Equal((20, 22.4), Last(h));
    }

    // @spec UI-455
    [Fact]
    public async Task The_playhead_and_the_dividers_move_by_seconds()
    {
        var h = Shown(Track(1050, 1680));
        var section = Section(h);

        section.StepPlayhead(1);
        section.StepPlayhead(1);
        section.StepPlayhead(-1);
        section.DropPlayhead();
        Assert.Equal("0:01 / 0:24", section.PositionText);

        section.StepDivider(section.Dividers[0], 1);
        section.StepDivider(section.Dividers[0], 1);
        Assert.Empty(h.Session.SplitRequests);
        await section.DropDividerAsync();
        Assert.Equal(new[] { 1200, 1680 }, Assert.Single(h.Session.SplitRequests).Split.Dividers);
    }

    // @spec UI-456, UI-470, UI-459
    [Fact]
    public void A_split_section_says_how_many_of_its_pieces_are_rated()
    {
        Assert.Null(Section(Shown(Track())).PiecesText);

        var section = Section(Shown(Track(1050, 1680) with
        {
            Heard = new[] { HeardSection.Rated(600, 450, 5), new HeardSection(1050, 630, false) },
        }));

        Assert.Equal("In 3 pieces · 1 rated", section.PiecesText);
        Assert.Equal(new[] { CardTone.Problem, CardTone.Attention, CardTone.Plain }, section.Pieces.Select(p => p.Tone));
        Assert.Equal(
            new[] { CardTone.Good, CardTone.Good, CardTone.Attention, CardTone.Attention, CardTone.Problem },
            RatingLevel.All.Select(l => l.Tone));
    }

    // @spec UI-450, UI-451
    [Fact]
    public void The_rebuilt_tracks_of_a_damaged_disc_are_listed_with_it()
    {
        var h = Shown(Rebuilt(2), Track(), Rebuilt(10));

        var disc = Assert.Single(h.Window.Main.DamagedDiscs);
        Assert.Equal("Track 6 does not match other rips", disc.Reason);
        Assert.Equal(new CardTag("Tracks 2 and 10 repaired", CardTone.Good), disc.RepairedTag);
        Assert.Equal(new[] { "02", "06", "10" }, disc.Tracks.Select(t => t.NumberText));
        Assert.Equal("repaired: 1 place · matches 42 other rips", disc.Tracks[2].SummaryText);
        Assert.True(disc.Tracks[2].IsRebuilt);
        Assert.EndsWith("· rebuilt", Assert.Single(disc.Tracks[2].RatedSections).Text);
    }

    // @spec UI-450, UI-451
    [Fact]
    public void Rebuilt_tracks_alone_or_said_to_sound_fine_are_no_problem()
    {
        Assert.Empty(Shown(Rebuilt(10)).Window.Main.DamagedDiscs);

        var disc = Assert.Single(Shown(Track(), Rebuilt(10) with { SoundsFine = true }).Window.Main.DamagedDiscs);
        Assert.Null(disc.RepairedTag);
        Assert.Single(disc.Tracks);
    }

    private static ItemView Rated(int rating) => Track() with { Heard = new[] { HeardSection.Rated(750, 1500, rating) } };

    private static ItemView Two(params int[] ratings) => Track() with
    {
        FlaggedRegions = new[] { 750, 6000 }.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 75, false)).ToArray(),
        Heard = ratings.Select((r, i) => HeardSection.Rated(new[] { 750, 6000 }[i], 75, r)).ToArray(),
    };

    // @spec UI-330, UI-468
    [Fact]
    public void What_is_left_to_hear_is_a_tag()
    {
        ListenTrack Listed(ItemView item) => Shown(item).Window.Main.DamagedDiscs[0].Tracks[0];

        Assert.Equal(new CardTag("20 s of guessed audio", CardTone.Problem), Listed(Track()).SummaryTag);
        Assert.Equal(new CardTag("20 s of guessed audio", CardTone.Problem), Listed(Rated(3)).SummaryTag);
        Assert.Equal(new CardTag("2 sections to hear", CardTone.Attention), Listed(Two()).SummaryTag);
        Assert.Equal(new CardTag("all sections rated", CardTone.Problem) { Rating = 5 }, Listed(Two(1, 5)).SummaryTag);
        // Rated all through with a 2 at worst, a track is under Finished alone.
        // @spec UI-547
        var slight = Shown(Two(1, 2)).Window.Main.FinishedDiscs[0].Tracks[0];
        slight.ToggleOpen();
        Assert.Equal(new CardTag("Barely there", CardTone.Good) { Rating = 2 }, slight.Block!.SummaryTag);
        Assert.Null(Listed(Track() with { FlaggedRegions = Array.Empty<FlaggedRegion>(), State = ItemDisplayState.PlacedChecked }).SummaryTag);
    }
}
