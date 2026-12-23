using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Rows of flagged tracks that match other rips.</summary>
public class RepairedTests
{
    private static ItemView Track(int number, bool soundsFine = false, TrackVerdictKind kind = TrackVerdictKind.Matches) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.Flagged, null, new FlaggedRegion(FlaggedRegionKind.Disagreement, 75, 26, false))
            with { Verdict = new TrackVerdict(kind, 4), SoundsFine = soundsFine };

    private static FinishedEntry Entry(params ItemView[] items) => new(Views.Disc, "Disc", DateTimeOffset.UnixEpoch, items);

    private static WindowHarness Showing(params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Disc", items), Finished = new[] { Entry(items) } });
        return h;
    }

    // @spec UI-186, UI-221
    [Fact]
    public void A_row_reads_repaired_until_it_is_said_to_sound_fine()
    {
        var h = Showing(Track(1), Track(2, soundsFine: true));

        foreach (var (state, mark) in new[]
        {
            (h.Window.Main.Items.Select(r => r.StateText), h.Window.Main.Items.Select(r => r.Mark)),
            (h.Window.Main.FinishedDiscs[0].Tracks.Select(r => r.StateText), h.Window.Main.FinishedDiscs[0].Tracks.Select(r => r.Mark)),
        })
        {
            Assert.Equal(new[] { "repaired", "verified" }, state);
            Assert.Equal(new[] { "✚", "✔" }, mark);
        }

        Assert.Equal(new[] { null, "verified against other rips" }, h.Window.Main.Items.Select(r => r.VerifiedText));
    }

    // @spec UI-258
    [Fact]
    public void Sounds_fine_is_offered_for_a_saved_track_with_something_to_check()
    {
        var unchecked_ = Track(1, kind: TrackVerdictKind.Differs) with
        {
            FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Unchecked, 75, 26, false) },
        };
        var h = Showing(unchecked_, Track(2, soundsFine: true, TrackVerdictKind.Differs), Track(3, kind: TrackVerdictKind.Differs) with { StillChecking = true },
            Track(4, kind: TrackVerdictKind.Differs) with { State = ItemDisplayState.PlacedChecked, FlaggedRegions = Array.Empty<FlaggedRegion>() },
            Track(5, kind: TrackVerdictKind.Differs) with { State = ItemDisplayState.Failed });
        var main = h.Window.Main;

        var offered = main.Items.Select(r =>
        {
            main.SelectedItem = r;
            return r.ShowSoundsFine;
        });

        Assert.Equal(new[] { true, false, false, true, false }, offered);
    }

    // @spec UI-220
    [Fact]
    public async Task A_selected_repaired_row_offers_Sounds_fine()
    {
        var h = Showing(Track(1), Track(2, soundsFine: true), Track(3, kind: TrackVerdictKind.Differs));
        var main = h.Window.Main;
        Assert.All(main.Items, r => Assert.False(r.ShowSoundsFine));

        var offered = main.Items.Select(r =>
        {
            main.SelectedItem = r;
            return r.ShowSoundsFine;
        }).ToList();
        Assert.Equal(new[] { true, false, true }, offered);

        main.SelectedItem = main.Items[0];
        await main.SoundsFineAsync(main.Items[0]);
        var disc = main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];
        Assert.True(disc.Tracks[0].ShowSoundsFine);
        await main.SoundsFineAsync(disc, disc.Tracks[0]);

        Assert.Equal(new[] { (Views.Disc, 1), (Views.Disc, 1) }, h.Session.SoundsFineRequests);
    }

    // @spec UI-269
    [Fact]
    public void A_track_taken_as_sounding_fine_shows_as_settled()
    {
        var h = Showing(Track(1, soundsFine: true, TrackVerdictKind.Differs));

        var row = h.Window.Main.Items[0];

        Assert.Equal("sounds fine", row.StateText);
        Assert.Equal(ItemDisplayState.PlacedChecked, row.State);
    }

    // @spec UI-270
    [Fact]
    public async Task A_row_whose_save_failed_tries_that_save_again()
    {
        var h = Showing(Track(1, kind: TrackVerdictKind.Differs) with { State = ItemDisplayState.Failed });
        var main = h.Window.Main;
        main.SelectedItem = main.Items[0];

        Assert.True(main.Items[0].ShowReadAgain);
        Assert.Equal("Try again", main.Items[0].ReadAgainText);
        await main.ReadTrackAgainAsync(main.Items[0]);

        Assert.Equal((Views.Disc, 1), Assert.Single(h.Session.SaveTrackRequests));
    }

    // @spec UI-270
    [Fact]
    public void The_button_on_a_row_with_nothing_wrong_offers_reading_it_again()
    {
        var h = Showing(Track(1, soundsFine: true, TrackVerdictKind.Differs) with { CanReadAgain = true });

        Assert.Equal("Read this track again", h.Window.Main.Items[0].ReadAgainText);
    }

    // @spec UI-271
    [Fact]
    public async Task Trying_all_again_saves_what_failed_and_reads_what_has_spots()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album") with { Actions = new[] { DiscAction.TryThoseAgain, DiscAction.TryAgain } } });
        var main = h.Window.Main;

        Assert.True(main.CanTryAllAgain);
        await main.TryAllAgainAsync();

        Assert.Single(h.Session.TryAgainRequests);
        Assert.Equal(1, h.Session.TryThoseAgainCalls);
    }
}
