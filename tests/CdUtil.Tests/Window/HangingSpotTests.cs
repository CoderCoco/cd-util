using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class HangingSpotTests
{
    private static MainViewModel Showing(int seconds, bool leftIfStuck)
    {
        var start = DateTimeOffset.UnixEpoch;
        var step = new CurrentStep(StepKind.ReReading, 3, 3000, 2, 8, start, start.AddSeconds(seconds))
        {
            LeftIfStuck = leftIfStuck,
        };
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album") with { Step = step } });
        return h.Window.Main;
    }

    // @spec UI-134, UI-266
    [Fact]
    public void A_re_read_that_goes_quiet_in_the_rounds_is_said_to_be_stuck()
    {
        var stuck = Showing(20, leftIfStuck: true);

        Assert.Equal("Stuck on a damaged spot", stuck.Step!.Headline);
        Assert.Equal("Moves on if it can't get through, and comes back later if it has a try left.", stuck.Step.Next);
        Assert.True(stuck.CurrentStepNeedsAttention);
        Assert.Equal("Re-reading a damaged spot", Showing(10, leftIfStuck: true).Step!.Headline);
        Assert.Equal("Re-reading a damaged spot", Showing(20, leftIfStuck: false).Step!.Headline);
        Assert.False(Showing(20, leftIfStuck: false).CurrentStepNeedsAttention);
    }
}
