using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class HangingSpotTests
{
    private static string Line(int seconds, bool leftIfStuck)
    {
        var start = DateTimeOffset.UnixEpoch;
        var step = new CurrentStep(StepKind.ReReading, 3, 3000, 2, 8, start, start.AddSeconds(seconds))
        {
            LeftIfStuck = leftIfStuck,
        };
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album") with { Step = step } });
        return h.Window.Main.CurrentStepLine!;
    }

    // @spec UI-262
    [Fact]
    public void A_re_read_that_goes_quiet_in_the_rounds_is_said_to_be_hanging()
    {
        Assert.Contains("hanging on the spot", Line(20, leftIfStuck: true));
        Assert.Contains("comes back to it later", Line(20, leftIfStuck: true));
        Assert.DoesNotContain("hanging", Line(10, leftIfStuck: true));
        Assert.DoesNotContain("hanging", Line(20, leftIfStuck: false));
    }
}
