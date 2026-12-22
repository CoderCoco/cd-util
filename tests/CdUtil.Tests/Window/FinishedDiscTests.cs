using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>A finished disc in the finished list, and the legend of the disc ring.</summary>
public class FinishedDiscTests
{
    private static readonly DiscIdentity Disc = new("finished-one");
    private static readonly DateTimeOffset Inserted = new(2026, 12, 21, 15, 42, 0, TimeSpan.Zero);

    private static readonly FinishedFigures Took = new(new TimeSpan(1, 2, 3), TimeSpan.FromSeconds(150), 41, 2, 7.44);

    private static TrackSpot Spot(RingMarkKind kind, int startSector = 0) => new(kind, startSector, 26);

    private static ItemView Track(int number, params TrackSpot[] spots) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.PlacedChecked) with { Spots = spots };

    private static FinishedEntry Entry(FinishedFigures? figures, params ItemView[] items) =>
        new(Disc, "Blur – Parklife", Inserted, items, Figures: figures);

    private static DiscRing RingWith(bool unreadable = false, double filled = 1, params RingMarkKind[] marks) =>
        new(
            new[]
            {
                new RingSegment(1, filled, marks.Select(k => new RingMark(0.1, 0.1, k)).ToArray(), false),
                new RingSegment(1, filled, Array.Empty<RingMark>(), unreadable),
            },
            100, 2, 2);

    private static FinishedDiscViewModel Show(FinishedEntry entry)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Finished = new[] { entry } });
        return Assert.Single(h.Window.Main.FinishedDiscs);
    }

    private static (string, string, string?)[] Facts(FinishedDiscViewModel disc) =>
        disc.Facts.Select(f => (f.Label, f.Value, f.Detail)).ToArray();

    // @spec UI-154
    [Fact]
    public void The_summary_holds_the_time_speed_extra_reads_drop_outs_and_saved_sizes()
    {
        var disc = Show(Entry(Took) with { Ring = RingWith(), Mp3Bytes = 58L << 20, FlacBytes = 214L << 20 });

        Assert.Equal(
            new (string, string, string?)[]
            {
                ("Time on disc", "1:02:03", "3 min re-reading"),
                ("Average read speed", "7.4x", null),
                ("Extra reads", "41", null),
                ("Drive drop-outs", "2", null),
                ("Saved", "MP3 58 MB · FLAC 214 MB", null),
            },
            Facts(disc));
        Assert.Equal(
            new[] { RingArcKind.Track, RingArcKind.Fill, RingArcKind.Track, RingArcKind.Fill },
            disc.RingArcs.Select(a => a.Kind));
    }

    // @spec UI-154
    [Fact]
    public void Drop_outs_are_left_out_when_there_were_none()
    {
        var disc = Show(Entry(Took with { DropOuts = 0, AverageSpeed = 12, ReReading = TimeSpan.Zero }));

        Assert.DoesNotContain(disc.Facts, f => f.Label == "Drive drop-outs");
        Assert.Equal("12.0x", disc.Facts.Single(f => f.Label == "Average read speed").Value);
        Assert.Equal("0 min re-reading", disc.Facts.Single(f => f.Label == "Time on disc").Detail);
    }

    // @spec UI-155
    [Fact]
    public void A_disc_without_rip_figures_says_not_recorded()
    {
        var disc = Show(Entry(null));

        Assert.Equal(
            new (string, string, string?)[]
            {
                ("Time on disc", "not recorded", null),
                ("Average read speed", "not recorded", null),
                ("Extra reads", "not recorded", null),
            },
            Facts(disc));
    }

    // @spec UI-156
    [Fact]
    public void A_tracks_row_counts_its_spots_leaving_out_the_kinds_it_has_none_of()
    {
        var disc = Show(Entry(
            null,
            Track(1,
                Spot(RingMarkKind.MatchedOnReread), Spot(RingMarkKind.MatchedOnReread), Spot(RingMarkKind.ThreeReads),
                Spot(RingMarkKind.Voted), Spot(RingMarkKind.NotChecked), Spot(RingMarkKind.Silence)),
            Track(2, Spot(RingMarkKind.Voted), Spot(RingMarkKind.Voted)),
            Track(3, Spot(RingMarkKind.Silence)),
            Track(4)));

        Assert.Equal(
            new[]
            {
                "6 extra checks · 2 matched · 1 triple-matched · 1 voted · 1 not checked · 1 silent",
                "2 extra checks · 2 voted",
                "1 extra check · 1 silent",
                null,
            },
            disc.Tracks.Select(t => t.CountsText));
    }

    // @spec UI-175
    [Fact]
    public void A_spot_awaiting_its_check_is_named_and_left_out_of_the_counts()
    {
        var disc = Show(Entry(
            null,
            Track(1, Spot(RingMarkKind.HardToReadPending, 75 * 151), Spot(RingMarkKind.Voted, 75 * 200)),
            Track(2, Spot(RingMarkKind.HardToReadPending))) with { Ring = RingWith(false, 1, RingMarkKind.HardToReadPending) });
        disc.SelectedTrack = disc.Tracks[0];

        Assert.Equal(new[] { "1 extra check · 1 voted", null }, disc.Tracks.Select(t => t.CountsText));
        Assert.Equal(new SpotLine(RingArcKind.HardToReadPending, "2:31.0 · hard to read, check pending"), disc.Tracks[0].SpotsUnder[0]);
        Assert.Equal(new[] { "both reads agreed", "hard to read, check pending" }, disc.Legend.Select(l => l.Name));
    }

    // @spec UI-157
    [Fact]
    public void The_selected_row_alone_lists_its_spots_with_their_kinds_and_positions()
    {
        var disc = Show(Entry(
            null,
            Track(1, Spot(RingMarkKind.ThreeReads, 75 * 151), Spot(RingMarkKind.Silence, 75 * 200 + 38)),
            Track(2, Spot(RingMarkKind.Voted))));
        Assert.All(disc.Tracks, t => Assert.Empty(t.SpotsUnder));

        disc.SelectedTrack = disc.Tracks[0];

        Assert.Equal(
            new[]
            {
                new SpotLine(RingArcKind.ThreeReads, "2:31.0 · three reads matched"),
                new SpotLine(RingArcKind.Silence, "3:20.5 · silence"),
            },
            disc.Tracks[0].SpotsUnder);
        Assert.Empty(disc.Tracks[1].SpotsUnder);

        disc.SelectedTrack = disc.Tracks[1];
        Assert.Empty(disc.Tracks[0].SpotsUnder);
    }

    // @spec UI-158
    [Fact]
    public void The_summary_is_headed_by_the_totals_of_all_tracks()
    {
        var disc = Show(Entry(
            null,
            Track(1, Spot(RingMarkKind.Voted), Spot(RingMarkKind.MatchedOnReread)),
            Track(2, Spot(RingMarkKind.Voted))));

        Assert.Equal("3 extra checks · 1 matched · 2 voted", disc.TotalsText);
        Assert.Null(Show(Entry(null, Track(1))).TotalsText);
    }

    // @spec UI-153
    [Fact]
    public void The_legend_names_each_colour_on_the_ring()
    {
        var disc = Show(Entry(null) with
        {
            Ring = RingWith(false, 1, RingMarkKind.NotChecked, RingMarkKind.MatchedOnReread, RingMarkKind.ThreeReads, RingMarkKind.Voted, RingMarkKind.Silence),
        });

        Assert.Equal(
            new[] { "both reads agreed", "matched on re-read", "three reads matched", "pieced together by vote", "not checked", "silence" },
            disc.Legend.Select(l => l.Name));
    }

    // @spec UI-153
    [Fact]
    public void A_ring_with_no_spot_has_no_legend_and_colours_not_on_it_are_not_named()
    {
        Assert.Empty(Show(Entry(null) with { Ring = RingWith() }).Legend);
        Assert.Equal(
            new[] { "pieced together by vote" },
            Show(Entry(null) with { Ring = RingWith(false, 0, RingMarkKind.Voted) }).Legend.Select(l => l.Name));
        Assert.Equal(
            new[] { "both reads agreed", "silence" },
            Show(Entry(null) with { Ring = RingWith(unreadable: true) }).Legend.Select(l => l.Name));
    }

    // @spec UI-153
    [Fact]
    public void The_disc_being_read_has_a_legend_too()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { Now = Views.Now("Album", Track(1)) with { Ring = RingWith(false, 1, RingMarkKind.Voted) } });

        Assert.Equal(new[] { "both reads agreed", "pieced together by vote" }, h.Window.Main.RingLegend.Select(l => l.Name));
    }

    // @spec UI-154, UI-157
    [Fact]
    public void A_disc_shown_again_keeps_its_row_and_selection_and_takes_the_new_figures()
    {
        var h = new WindowHarness();
        var view = Views.MainView() with { Finished = new[] { Entry(null, Track(1, Spot(RingMarkKind.Voted))) } };
        h.Show(view);
        var disc = h.Window.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];
        var row = disc.Tracks[0];

        h.Show(view with { Finished = new[] { Entry(Took, Track(1, Spot(RingMarkKind.Voted))) } });

        Assert.Same(disc, h.Window.Main.FinishedDiscs[0]);
        Assert.Same(row, disc.SelectedTrack);
        Assert.Single(row.SpotsUnder);
        Assert.Equal("1:02:03", disc.Facts[0].Value);
    }

    // @spec UI-079
    [Fact]
    public void The_filter_applies_to_the_finished_discs_shown()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Finished = new[] { Entry(null) } });

        h.Window.Main.FinishedFilterText = "nothing like it";

        Assert.Empty(h.Window.Main.FinishedDiscs);
    }
}
