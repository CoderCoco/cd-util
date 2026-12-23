using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Finished discs with tracks that are not right.</summary>
public class DamagedDiscTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static ItemView Track(int number, ItemDisplayState state, TrackVerdictKind? verdict, params int[] spots) =>
        Views.Track(
                number, $"Song {number}", state, null,
                spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 26, false)).ToArray())
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = verdict is { } kind ? new TrackVerdict(kind, 3) : null,
                Spots = spots.Select(s => new TrackSpot(RingMarkKind.Voted, s, 26)).ToArray(),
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

    // @spec UI-255
    [Fact]
    public void A_disc_with_tracks_that_are_not_right_is_listed_under_problems()
    {
        var h = Shown(
            Track(1, ItemDisplayState.PlacedChecked, TrackVerdictKind.Differs),
            Track(2, ItemDisplayState.Flagged, TrackVerdictKind.Differs, 750),
            Track(3, ItemDisplayState.Flagged, null, 750),
            Track(4, ItemDisplayState.Flagged, TrackVerdictKind.Matches, 750));

        var disc = Assert.Single(h.Window.Main.DamagedDiscs);
        Assert.Equal("Tracks 1 and 2 do not match other rips. Track 3 has spots to listen to", disc.Reason);
        Assert.Equal(new[] { "01  Song 1", "02  Song 2", "03  Song 3" }, disc.Tracks.Select(t => t.Heading));
        Assert.Equal(1, h.Window.Main.ProblemsCount);
        Assert.True(h.Window.Main.ProblemsEmphasised);
    }

    // @spec UI-255
    [Fact]
    public void A_repaired_disc_is_no_problem()
    {
        var h = Shown(Track(1, ItemDisplayState.Flagged, TrackVerdictKind.Matches, 750));

        Assert.Empty(h.Window.Main.DamagedDiscs);
        Assert.Equal(0, h.Window.Main.ProblemsCount);
    }

    // @spec UI-267
    [Fact]
    public void A_finished_row_offers_its_unsettled_spots_without_being_clicked()
    {
        var h = Shown(Track(1, ItemDisplayState.Flagged, TrackVerdictKind.Differs, 750));

        Assert.Single(h.Window.Main.FinishedDiscs[0].Tracks[0].ClipsUnder);
    }

    // @spec UI-252
    [Fact]
    public void An_open_list_takes_the_room_of_the_offered_spots()
    {
        var h = Shown(Track(1, ItemDisplayState.Flagged, TrackVerdictKind.Differs, 750));
        Assert.NotNull(h.Window.Main.Listen);

        h.Window.Main.OpenList(MainList.Finished);
        Assert.Null(h.Window.Main.Listen);

        h.Window.Main.CloseList();
        Assert.NotNull(h.Window.Main.Listen);
    }

    // @spec UI-269
    [Fact]
    public void A_disc_whose_tracks_are_said_to_sound_fine_is_no_problem()
    {
        var h = Shown(
            Track(1, ItemDisplayState.PlacedChecked, TrackVerdictKind.Differs) with { SoundsFine = true },
            Track(2, ItemDisplayState.Flagged, null, 750) with { SoundsFine = true });

        Assert.Empty(h.Window.Main.DamagedDiscs);
        Assert.Empty(h.Window.Main.FinishedDiscs[0].Tracks[1].ClipsUnder);
    }

    // @spec UI-272, UI-273
    [Fact]
    public void A_differing_track_with_no_spot_offers_the_whole_track_and_Sounds_fine()
    {
        var h = Shown(Track(5, ItemDisplayState.PlacedChecked, TrackVerdictKind.Differs));

        var track = Assert.Single(Assert.Single(h.Window.Main.DamagedDiscs).Tracks);

        var clip = Assert.Single(track.Clips);
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(200)), (clip.From, clip.To));
        Assert.True(track.OffersSoundsFine);
    }

    // @spec UI-273, UI-274
    [Fact]
    public async Task Sounds_fine_on_a_problem_can_be_taken_back()
    {
        var h = Shown(Track(5, ItemDisplayState.PlacedChecked, TrackVerdictKind.Differs));
        var main = h.Window.Main;

        await main.SoundsFineAsync(main.DamagedDiscs[0].Tracks[0]);

        Assert.Equal((Views.Disc, 5), Assert.Single(h.Session.SoundsFineRequests));
        Assert.Equal("Mine, track 5: marked as sounding fine", main.ClearedText);

        await main.UndoClearedAsync();

        Assert.Equal((Views.Disc, 5), Assert.Single(h.Session.UndoRequests));
        Assert.Null(main.ClearedText);
    }

    // @spec UI-275
    [Fact]
    public void A_selected_row_said_to_sound_fine_offers_to_take_that_back()
    {
        var h = Shown(Track(1, ItemDisplayState.PlacedChecked, TrackVerdictKind.Differs) with { SoundsFine = true });
        var disc = h.Window.Main.FinishedDiscs[0];
        Assert.False(disc.Tracks[0].ShowUndoSoundsFine);

        disc.SelectedTrack = disc.Tracks[0];

        Assert.True(disc.Tracks[0].ShowUndoSoundsFine);
    }
}
