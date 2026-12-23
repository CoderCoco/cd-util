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
    public void Sounds_fine_is_offered_only_where_there_is_damaged_audio_to_take_off()
    {
        var unchecked_ = Track(1, kind: TrackVerdictKind.Differs) with
        {
            FlaggedRegions = new[] { new FlaggedRegion(FlaggedRegionKind.Unchecked, 75, 26, false) },
        };
        var h = Showing(unchecked_, Track(2, soundsFine: true, TrackVerdictKind.Differs), Track(3, kind: TrackVerdictKind.Differs) with { StillChecking = true });
        var main = h.Window.Main;

        var offered = main.Items.Select(r =>
        {
            main.SelectedItem = r;
            return r.ShowSoundsFine;
        });

        Assert.Equal(new[] { false, false, false }, offered);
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
}
