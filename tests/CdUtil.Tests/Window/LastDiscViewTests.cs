using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The last disc as the main view is given it.</summary>
public class LastDiscViewTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static ItemView Track(int number, params int[] spots) =>
        Views.Track(
                number, $"Song {number}", spots.Length == 0 ? ItemDisplayState.PlacedChecked : ItemDisplayState.Flagged, null,
                spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 26, false)).ToArray())
            with { Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\") };

    private static LastDiscView Last(DateTimeOffset? cameOut = null)
    {
        var items = new[] { Track(1), Track(2, 750) };
        var entry = new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, items,
            new DiscRing(Array.Empty<RingSegment>(), 100, 2, 2),
            new FinishedFigures(TimeSpan.FromSeconds(552), TimeSpan.FromMinutes(5), 640, 0, 6.2));
        var figures = new DiscFigures(
            TimeSpan.FromSeconds(552), null, 0, 1, 640, TimeSpan.FromMinutes(5), OutputFormats.Both, 71L << 20, 436L << 20,
            2, 0, 0, null, Spots: new SpotCounts(30, 4, 80, 5, 2), AudioBytesRead: 100, AudioBytesTotal: 100);
        var speeds = new SpeedHistory(new[] { new SpeedSample(DateTimeOffset.UnixEpoch, 8, false) }, 24, DateTimeOffset.UnixEpoch);
        return new LastDiscView(entry, cameOut, figures, speeds);
    }

    private static SessionView Out(LastDiscView? last) => Views.MainView() with { LastDisc = last };

    // @spec UI-370, UI-371
    [Fact]
    public void The_last_disc_is_kept_until_session_gives_none()
    {
        var h = new WindowHarness();
        var local = new DateTime(2026, 12, 23, 12, 40, 0);
        var at = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));

        h.Show(Out(Last(at)));

        var shown = h.Window.Main.LastDisc!;
        Assert.Equal("Half Past Harvest", shown.Disc.Title);
        Assert.Equal("Came out at 12:40 pm · 2 of 2 saved", shown.CameOutLine);
        Assert.Equal("100%", shown.RingPercentText);
        Assert.True(shown.Dashboard.HasFigures);
        Assert.Equal(new[] { "MP3", "FLAC" }, shown.Dashboard.Saved.Select(s => s.Name));

        h.Show(Out(Last()));
        Assert.Same(shown, h.Window.Main.LastDisc);
        Assert.Equal("2 of 2 saved", shown.CameOutLine);

        h.Show(Out(null));
        Assert.Null(h.Window.Main.LastDisc);
    }

    // @spec UI-372
    [Fact]
    public void The_tag_says_what_is_wrong()
    {
        var h = new WindowHarness();

        h.Show(Out(Last()));

        Assert.Equal("Track 2 has spots to listen to", h.Window.Main.LastDisc!.Tag!.Text);
    }

    // @spec UI-373
    [Fact]
    public void The_tiles_give_the_discs_figures()
    {
        var h = new WindowHarness();

        h.Show(Out(Last()));

        var tiles = h.Window.Main.LastDisc!.Tiles;
        Assert.Equal(new[] { "Time on disc", "Trouble spots", "Extra reads", "Average read speed" }, tiles.Select(t => t.Label));
        Assert.Equal("121", tiles[1].Value);
        Assert.Equal("34 settled · 87 left", tiles[1].Detail);
    }

    // @spec UI-374, UI-375
    [Fact]
    public void Its_hard_spots_and_tracks_work_as_on_a_finished_card()
    {
        var h = new WindowHarness();
        h.Show(Out(Last()));
        var shown = h.Window.Main.LastDisc!;
        var track = Assert.Single(shown.HardSpots);
        Assert.Equal("02  Song 2", track.Heading);
        Assert.True(Assert.Single(track.Clips).IsEnabled);
        var row = shown.Disc.Tracks[1];
        shown.Disc.SelectedTrack = row;

        h.Show(Out(Last()));

        Assert.Same(row, shown.Disc.SelectedTrack);
        // It has sections to rate, which settle it. @spec UI-537
        Assert.False(row.ShowSoundsFine);
    }

    // @spec UI-376
    [Fact]
    public void Rip_again_waits_for_the_disc()
    {
        var h = new WindowHarness();

        h.Show(Out(Last()));

        Assert.Equal("Put it back in to rip it again", h.Window.Main.LastDisc!.RipAgainHint);
    }

    // @spec UI-377
    [Fact]
    public void Its_speed_chart_stands_still()
    {
        var h = new WindowHarness();

        h.Show(Out(Last()));

        var chart = h.Window.Main.LastDisc!.Dashboard.Chart;
        var later = DateTimeOffset.UnixEpoch.AddHours(2);
        Assert.False(chart.MovesAt(later));
        Assert.Equal(1, Assert.Single(chart.At(later).Points).X);
    }

    // @spec UI-378
    [Fact]
    public void Its_disc_map_opens()
    {
        var h = new WindowHarness();
        var map = new DiscMap(
            new[] { new DiscMapTrack(1, 0) }, new[] { new DiscMapRun(0, DiscMapStatus.Agreed) }, 75 * 200);
        h.Show(Out(Last() with { Entry = Last().Entry with { Map = map } }));
        CdUtil.Core.Window.DiscMapViewModel? opened = null;
        h.Window.DiscMapRequested += m => opened = m;

        h.Window.Main.OpenDiscMap(Views.Disc);

        Assert.Equal("Corwin Addy – Half Past Harvest", opened!.Title);
    }
}
