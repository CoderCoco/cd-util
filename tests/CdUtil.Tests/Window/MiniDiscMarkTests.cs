using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Where the small disc map marks the drive.</summary>
public class MiniDiscMarkTests
{
    private static readonly DiscMap Map = new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 100_000) },
        new[] { new DiscMapRun(0, DiscMapStatus.Agreed) },
        300_000);

    private static SessionView Reading(int? position, CurrentStep? step = null) => Views.MainView() with
    {
        DiscBeingRead = true,
        Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with
        {
            Map = Map,
            Step = step,
            Figures = new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, position),
        },
    };

    // @spec UI-237
    [Fact]
    public void The_small_disc_map_is_given_the_sector_the_drive_is_at()
    {
        var h = new WindowHarness();
        h.Show(Reading(150_000));
        Assert.Equal(new DiscMark(150_000, 0, 300_000), h.Window.Main.DiscMark);

        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        h.Show(Reading(150_000, new CurrentStep(StepKind.ReReading, 2, 5_000, 1, 8, now, now)));

        Assert.Equal(new DiscMark(105_000, 0, 300_000), h.Window.Main.DiscMark);
        Assert.Contains(nameof(MainViewModel.DiscMark), changed);
        Assert.DoesNotContain(nameof(MainViewModel.DiscMapOverview), changed);

        h.Show(Reading(null));
        Assert.Null(h.Window.Main.DiscMark);
    }
}
