using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class ActivityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static ActivityReading Reading(double cpuSeconds, double? gpu = 0, long downloaded = 0, long written = 0) =>
        new(TimeSpan.FromSeconds(cpuSeconds), gpu, downloaded, written);

    // @spec UI-563
    [Fact]
    public void Running_totals_become_rates_over_the_time_between_readings()
    {
        var log = new ActivityLog(processors: 4);
        Assert.Empty(log.Add(Start, Reading(1, downloaded: 1000, written: 5000)).Samples);

        var sample = Assert.Single(log.Add(Start.AddSeconds(2), Reading(3, 12, 5096, 7048)).Samples);

        Assert.Equal(25, sample.ProcessorPercent);
        Assert.Equal(12, sample.GraphicsPercent);
        Assert.Equal(2048, sample.DownloadedPerSecond);
        Assert.Equal(1024, sample.WrittenPerSecond);
    }

    // @spec UI-562
    [Fact]
    public void Only_the_last_five_minutes_are_kept()
    {
        var log = new ActivityLog(1);
        for (var second = 0; second <= 400; second++)
        {
            log.Add(Start.AddSeconds(second), Reading(0));
        }

        var history = log.Add(Start.AddSeconds(401), Reading(0));

        Assert.Equal(Start.AddSeconds(101), history.Samples[0].Time);
    }

    private static DashboardViewModel Shown(double? gpu, long downloaded = 0, long written = 0)
    {
        var log = new ActivityLog(1);
        log.Add(Start, Reading(0, gpu));
        var model = new DashboardViewModel();
        model.ShowActivity(log.Add(Start.AddSeconds(1), Reading(0.03, gpu, downloaded, written)));
        return model;
    }

    // @spec UI-564
    [Fact]
    public void Each_line_states_its_latest_value_and_a_round_scale()
    {
        var model = Shown(gpu: 63, downloaded: 300 * 1024, written: 3 * 1024 * 1024);

        Assert.Equal(("300 KB/s", "500 KB/s", "250 KB/s"), (model.Network!.Now, model.Network.Top, model.Network.Middle));
        Assert.Equal(("3 MB/s", "5 MB/s"), (model.Writes!.Now, model.Writes.Top));
        Assert.Equal(("3%", "10%", "5%"), (model.Processor!.Now, model.Processor.Top, model.Processor.Middle));
        Assert.Equal(("63%", "100%"), (model.Graphics!.Now, model.Graphics.Top));
    }

    // @spec UI-564
    [Fact]
    public void A_graphics_card_that_cannot_be_measured_has_no_line()
    {
        Assert.Null(Shown(gpu: null).Graphics);
    }
}
