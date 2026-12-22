using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The small disc map of the dashboard: the disc as concentric bands.</summary>
public class MiniDiscMapTests
{
    private const int Total = 300_000;

    private static DiscMap Map(params (int Start, DiscMapStatus Status)[] runs) => new(
        new[] { new DiscMapTrack(1, 0) },
        runs.Select(r => new DiscMapRun(r.Start, r.Status)).ToArray(),
        Total);

    // The sector at a radius, as the spiral places it.
    private static int SectorAtRadius(double radius) =>
        (int)(Total * DiscMapGeometry.ShareAt(new MapPoint(0, -radius))!.Value);

    // @spec UI-203
    [Fact]
    public void A_band_holds_the_sectors_the_spiral_puts_at_its_radius()
    {
        var half = SectorAtRadius(0.6);

        var bands = DiscMapGeometry.Bands(Map((0, DiscMapStatus.Agreed), (half, DiscMapStatus.NotRead)), 8);

        // Eight bands of 0.1 from 0.2 to 1: the first four lie inside 0.6.
        Assert.Equal(8, bands.Count);
        Assert.All(bands.Take(4), b => Assert.Equal(DiscMapStatus.Agreed, b));
        Assert.All(bands.Skip(5), b => Assert.Equal(DiscMapStatus.NotRead, b));
    }

    // @spec UI-204
    [Theory]
    [InlineData(DiscMapStatus.NotRead, DiscMapStatus.Agreed)]
    [InlineData(DiscMapStatus.Agreed, DiscMapStatus.ReadOnce)]
    [InlineData(DiscMapStatus.ReadOnce, DiscMapStatus.MatchedOnReread)]
    [InlineData(DiscMapStatus.Voted, DiscMapStatus.Silence)]
    public void A_band_of_several_statuses_takes_the_later_in_order(DiscMapStatus under, DiscMapStatus over)
    {
        foreach (var (first, second) in new[] { (under, over), (over, under) })
        {
            var bands = DiscMapGeometry.Bands(Map((0, first), (Total / 2, second)), 1);

            Assert.Equal(over, bands.Single());
        }
    }

    // @spec UI-204
    [Fact]
    public void A_single_bad_sector_colours_its_band()
    {
        var bands = DiscMapGeometry.Bands(
            Map((0, DiscMapStatus.Agreed), (100_000, DiscMapStatus.Voted), (100_001, DiscMapStatus.Agreed)), 40);

        Assert.Single(bands, b => b == DiscMapStatus.Voted);
    }

    private static SessionView Reading(DiscMap? map) => Views.MainView() with
    {
        DiscBeingRead = true,
        Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with { Map = map },
    };

    // @spec UI-201, UI-202
    [Fact]
    public void The_bands_are_given_only_while_there_is_a_map()
    {
        var h = new WindowHarness();
        h.Show(Reading(null));
        Assert.Null(h.Window.Main.DiscMapBands);

        h.Show(Reading(Map((0, DiscMapStatus.Agreed))));
        Assert.Equal(DiscMapGeometry.OverviewBands, h.Window.Main.DiscMapBands!.Count);

        h.Show(Views.MainView());
        Assert.Null(h.Window.Main.DiscMapBands);
    }

    // @spec UI-206
    [Fact]
    public void The_bands_change_only_when_a_band_changes_colour()
    {
        var h = new WindowHarness();
        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (150_000, DiscMapStatus.NotRead))));
        var changed = 0;
        h.Window.Main.PropertyChanged += (_, e) => changed += e.PropertyName == nameof(MainViewModel.DiscMapBands) ? 1 : 0;

        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (150_001, DiscMapStatus.NotRead))));
        Assert.Equal(0, changed);

        h.Show(Reading(Map((0, DiscMapStatus.ReadOnce), (250_000, DiscMapStatus.NotRead))));
        Assert.Equal(1, changed);
    }
}
