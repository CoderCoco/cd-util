using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>A badly damaged track's players are made only as they are asked for.</summary>
public class TrackFoldTests
{
    // A spot every ten seconds, so that each is a section of its own.
    private static ItemView Damaged(int spots) =>
        Views.Track(
                1, "Song 1", ItemDisplayState.Flagged, null,
                Enumerable.Range(1, spots).Select(i => new FlaggedRegion(FlaggedRegionKind.Disagreement, i * 750, 75, false)).ToArray())
            with
            {
                Audio = new TrackAudio(75 * 400, new[] { new LibraryFile(LibraryTree.Flac, "01.flac") }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Spots = Enumerable.Range(1, spots).Select(i => new TrackSpot(RingMarkKind.Voted, i * 750, 75)).ToArray(),
            };

    private static SessionView View(ItemView item) => Views.MainView() with
    {
        Finished = new[] { new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, new[] { item }) },
    };

    private static (WindowHarness, ListenTrack) Block(int spots)
    {
        var h = new WindowHarness();
        h.Show(View(Damaged(spots)));
        return (h, h.Window.Main.DamagedDiscs[0].Tracks[0]);
    }

    // @spec UI-632
    [Fact]
    public void A_block_is_folded_at_first_and_makes_no_player_until_pressed()
    {
        var (_, track) = Block(25);

        Assert.False(track.Fold.IsOpen);
        Assert.Empty(track.Fold.Players);
        Assert.Null(track.Fold.MoreText);

        track.Fold.Toggle();
        Assert.True(track.Fold.IsOpen);
        Assert.NotEmpty(track.Fold.Players);

        track.Fold.Toggle();
        Assert.Empty(track.Fold.Players);
    }

    // @spec UI-633
    [Fact]
    public void An_open_block_shows_ten_sections_and_ten_more_on_each_press()
    {
        var (_, track) = Block(25);
        track.Fold.Toggle();

        Assert.Equal(track.RatedSections.Take(10), track.Fold.Players);
        Assert.Equal("Show more (15 left)", track.Fold.MoreText);

        var first = track.Fold.Players[0];
        track.Fold.ShowMore();
        Assert.Equal(20, track.Fold.Players.Count);
        Assert.Same(first, track.Fold.Players[0]);

        track.Fold.ShowMore();
        Assert.Equal(track.RatedSections, track.Fold.Players);
        Assert.Null(track.Fold.MoreText);
    }

    // @spec UI-634
    [Fact]
    public void What_is_open_and_shown_stays_from_view_to_view()
    {
        var (h, track) = Block(25);
        track.Fold.Toggle();
        track.Fold.ShowMore();

        h.Show(View(Damaged(25) with { Title = "Renamed" }));
        var after = h.Window.Main.DamagedDiscs[0].Tracks[0];

        Assert.True(after.Fold.IsOpen);
        Assert.Equal(20, after.Fold.Players.Count);
    }

    // @spec UI-511, UI-633
    [Fact]
    public void A_row_is_folded_at_first_and_shows_ten_sections_when_opened()
    {
        var h = new WindowHarness();
        h.Show(View(Damaged(25)));
        var row = h.Window.Main.FinishedDiscs[0].Tracks[0];

        Assert.False(row.IsOpen);
        Assert.Empty(row.Players);

        row.ToggleOpen();
        Assert.Equal(10, row.Players.Count);
        Assert.Equal("Show more (15 left)", row.MoreText);

        row.ShowMore();
        h.Show(View(Damaged(25)));
        Assert.Equal(20, row.Players.Count);
        Assert.Equal("Show more (5 left)", row.MoreText);
    }

    // @spec UI-635
    [Fact]
    public void The_last_discs_selected_track_offers_twenty_play_buttons_at_first()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            LastDisc = new LastDiscView(
                new FinishedEntry(Views.Disc, "Corwin Addy – Half Past Harvest", DateTimeOffset.UnixEpoch, new[] { Damaged(25) }),
                null, new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 1, 0, 0, null),
                new SpeedHistory(Array.Empty<SpeedSample>(), null, DateTimeOffset.UnixEpoch)),
        });
        var disc = h.Window.Main.LastDisc!.Disc;
        disc.SelectedTrack = disc.Tracks[0];
        var row = disc.Tracks[0];

        Assert.Equal(20, row.ClipsUnder.Count);
        Assert.Equal("Show more (5 left)", row.MoreClipsText);

        row.ShowMoreClips();
        Assert.Equal(25, row.ClipsUnder.Count);
        Assert.Null(row.MoreClipsText);
    }
}
