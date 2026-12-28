using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Choosing what a part plays, and marking parts to be heard.</summary>
public class GuessWindowTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");
    private static readonly TrackStretch Spots = new(750, 1500);

    // One section, 10.0 s to 30.0 s with two spots.
    private static ItemView Track() =>
        Views.Track(6, "Long Way Round", ItemDisplayState.Flagged, null, Voted(750, 900), Voted(1700, 550))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Spots = new[] { (750, 900), (1700, 550) }.Select(s => new TrackSpot(RingMarkKind.Voted, s.Item1, s.Item2)).ToArray(),
                SongsToLearnFrom = 2,
            };

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    private static WindowHarness Shown(ItemView item, bool reading = false)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Finished = new[] { new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, new[] { item }) },
            Now = reading ? Views.Now("Half Past Harvest", item) : null,
            DiscBeingRead = reading,
        });
        return h;
    }

    private static ListenTrack Block(WindowHarness h) => h.Window.Main.DamagedDiscs[0].Tracks[0];

    private static SectionViewModel First(WindowHarness h) => Block(h).RatedSections[0];

    // @spec UI-606, UI-609
    [Fact]
    public async Task A_section_offers_its_audio_as_read_or_a_best_guess()
    {
        var h = Shown(Track());
        var section = First(h);

        Assert.True(section.OffersUse);
        Assert.True(section.AsReadInUse);
        Assert.False(section.GuessInUse);
        Assert.Equal("A guess only changes this part. The song keeps its label.", section.GuessNote);

        _ = section.UseGuessAsync();

        Assert.Equal(("Guess", Views.Disc, 6, Spots), Assert.Single(h.Session.PartRequests));
        Assert.False(Shown(Track() with { ChosenAttempt = 1 }).Window.Main.DamagedDiscs[0].Tracks[0].RatedSections[0].OffersUse);
        Assert.False(Shown(Track(), reading: true).Window.Main.DamagedDiscs[0].Tracks[0].RatedSections[0].OffersUse);
    }

    // @spec UI-606, UI-607
    [Fact]
    public async Task A_guess_in_use_can_be_compared_with_the_part_as_read_and_taken_out()
    {
        var h = Shown(Track() with { Guesses = new[] { new GuessView(Spots, "kept.wav") } });
        var section = First(h);

        Assert.True(section.GuessInUse);
        Assert.False(section.AsReadInUse);
        Assert.Equal("kept.wav", section.GuessAsRead!.Path);

        await section.UseAsReadAsync();

        Assert.Equal(("TakeOut", Views.Disc, 6, Spots), Assert.Single(h.Session.PartRequests));
    }

    // @spec UI-608
    [Fact]
    public async Task The_use_row_says_while_a_guess_works_and_when_it_found_nothing()
    {
        var h = Shown(Track() with { Guessing = new[] { Spots } });
        Assert.Equal("Putting in the guess…", First(h).GuessStatus);

        var plain = Shown(Track());
        var asked = First(plain).UseGuessAsync();
        plain.Session.GuessAnswer.SetResult(0);
        await asked;

        Assert.Equal("Nothing here stands out to change", First(plain).GuessStatus);
    }

    // @spec UI-613
    [Fact]
    public async Task A_marked_part_is_a_section_that_says_so_and_can_be_removed()
    {
        var h = Shown(Track() with { MarkedParts = new[] { new TrackStretch(6000, 75) } });
        var marked = Block(h).RatedSections.Single(s => s.Kind == SectionKind.Marked);

        Assert.EndsWith("· marked by you", marked.Text);
        Assert.True(marked.CanRemove);
        Assert.True(marked.OffersUse);
        Assert.False(First(h).CanRemove);

        await marked.RemoveAsync();

        Assert.Equal(("Remove", Views.Disc, 6, new TrackStretch(6000, 75)), Assert.Single(h.Session.PartRequests));
    }

    // @spec UI-610, UI-611, UI-612
    [Fact]
    public async Task The_mark_editor_picks_a_stretch_outside_the_parts_listed()
    {
        var h = Shown(Track());
        var marker = Block(h).Marker!;
        Assert.Null(Shown(Track() with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 9) }).Window.Main.FinishedDiscs[0].Tracks[0].Block?.Marker);

        marker.Open();

        Assert.True(marker.IsOpen);
        Assert.Equal((0, 225), (marker.StartSector, marker.EndSector));
        Assert.Equal("0:00.0 – 0:03.0", marker.TimesText);
        Assert.Single(marker.Shaded);

        marker.DragEnd(1000.0 / 15000);
        Assert.False(marker.CanMark);
        Assert.Equal("Overlaps a part already listed", marker.WhyNot);

        marker.DragEnd(700.0 / 15000);
        marker.DragStart(450.0 / 15000);
        Assert.True(marker.CanMark);
        await marker.MarkAsync();

        Assert.Equal(("Mark", Views.Disc, 6, new TrackStretch(450, 250)), Assert.Single(h.Session.PartRequests));
        Assert.False(marker.IsOpen);
    }

    // @spec UI-630
    [Fact]
    public async Task A_section_offers_an_ai_guess_where_its_disc_has_a_song_to_learn_from()
    {
        var h = Shown(Track());
        var section = First(h);

        Assert.True(section.CanAiGuess);
        Assert.Null(section.AiGuessNote);
        _ = section.UseAiGuessAsync();

        Assert.Equal(("AiGuess", Views.Disc, 6, Spots), Assert.Single(h.Session.PartRequests));

        var shown = First(Shown(Track() with { Guesses = new[] { new GuessView(Spots, "kept.wav", GuessKind.Ai) } }));
        Assert.True(shown.AiGuessInUse);
        Assert.False(shown.BestGuessInUse);

        var none = Shown(Track() with { SongsToLearnFrom = 0 });
        Assert.False(First(none).CanAiGuess);
        Assert.Equal("Nothing to learn from: no song on this CD matched other rips", First(none).AiGuessNote);
        await First(none).UseAiGuessAsync();
        Assert.Empty(none.Session.PartRequests);
    }

    // @spec UI-631
    [Fact]
    public async Task While_the_cd_is_learnt_the_section_says_how_far_and_can_stop_it()
    {
        var h = Shown(Track() with { Guessing = new[] { Spots }, Learning = 0.4 });
        var section = First(h);

        Assert.Equal("Learning this CD's sound… 40%", section.LearningText);
        Assert.Null(section.GuessStatus);

        await section.StopLearningAsync();

        Assert.Equal("StopLearning", Assert.Single(h.Session.PartRequests).Item1);
        Assert.Null(First(Shown(Track())).LearningText);
    }
}
