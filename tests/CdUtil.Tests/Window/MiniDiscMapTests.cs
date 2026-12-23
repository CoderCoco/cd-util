using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The small disc map of the dashboard: rings of audio with the spots as arcs.</summary>
public class MiniDiscMapTests
{
    private const int Total = 300_000;

    private static DiscMap Map(params (int Start, DiscMapStatus Status)[] runs) => new(
        new[] { new DiscMapTrack(1, 0) },
        runs.Select(r => new DiscMapRun(r.Start, r.Status)).ToArray(),
        Total);

    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, Total);

    private static double Turns(double sector) => DiscMapGeometry.TurnsAt(Spiral, sector / Total);

    // @spec UI-203
    [Fact]
    public void The_audio_is_given_as_rings_that_meet_where_the_spiral_puts_the_change()
    {
        var rings = DiscMapGeometry.Overview(Map((0, DiscMapStatus.Agreed), (150_000, DiscMapStatus.NotRead)));

        Assert.Equal(new[] { DiscMapStatus.Agreed, DiscMapStatus.NotRead }, rings.Select(r => r.Status));
        Assert.Equal(0, rings[0].From, 6);
        Assert.Equal(rings[0].To, rings[1].From);
        Assert.InRange(DiscMapGeometry.TurnsAt(Spiral, rings[0].To), Turns(150_000) - 0.02, Turns(150_000) + 0.02);
        Assert.Equal(1, rings[1].To, 6);
    }

    // @spec UI-204
    [Fact]
    public void Each_spot_is_an_arc_of_its_own_where_the_spiral_puts_it()
    {
        var strokes = DiscMapGeometry.Overview(Map(
            (0, DiscMapStatus.ReadOnce), (100_000, DiscMapStatus.MatchedOnReread), (100_026, DiscMapStatus.ReadOnce),
            (110_000, DiscMapStatus.Unsettled), (110_026, DiscMapStatus.ReadOnce)));

        // The ring under them is whole.
        Assert.Equal(DiscMapStatus.ReadOnce, strokes[0].Status);
        Assert.Equal(1, strokes[0].To, 6);
        Assert.Equal(new[] { DiscMapStatus.Unsettled, DiscMapStatus.MatchedOnReread }, strokes.Skip(1).Select(s => s.Status));
        foreach (var (arc, sector) in strokes.Skip(1).Zip(new[] { 110_000, 100_000 }))
        {
            var (from, to) = (DiscMapGeometry.TurnsAt(Spiral, arc.From), DiscMapGeometry.TurnsAt(Spiral, arc.To));
            Assert.InRange(Turns(sector), from - 1e-6, to + 1e-6);
            Assert.InRange(to - from, 1.0 / 36 - 1e-6, 2.0 / 36 + 1e-6);
        }
    }
    private static SessionView Reading(DiscMap? map) => Views.MainView() with
    {
        DiscBeingRead = true,
        Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with { Map = map },
    };

    // @spec UI-201, UI-202
    [Fact]
    public void The_small_map_is_given_only_while_there_is_a_map()
    {
        var h = new WindowHarness();
        h.Show(Reading(null));
        Assert.Null(h.Window.Main.DiscMapOverview);

        h.Show(Reading(Map((0, DiscMapStatus.Agreed))));
        Assert.Single(h.Window.Main.DiscMapOverview!);

        h.Show(Views.MainView());
        Assert.Null(h.Window.Main.DiscMapOverview);
    }

    // @spec UI-206
    [Fact]
    public void The_small_map_changes_only_when_its_picture_would()
    {
        var h = new WindowHarness();
        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (150_100, DiscMapStatus.NotRead))));
        var changed = 0;
        h.Window.Main.PropertyChanged += (_, e) => changed += e.PropertyName == nameof(MainViewModel.DiscMapOverview) ? 1 : 0;

        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (150_101, DiscMapStatus.NotRead))));
        Assert.Equal(0, changed);

        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (250_000, DiscMapStatus.NotRead))));
        Assert.Equal(1, changed);
    }
}
