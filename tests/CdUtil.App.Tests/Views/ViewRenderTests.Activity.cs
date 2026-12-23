using CdUtil.App.Views;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

public partial class ViewRenderTests
{
    /// <summary>Five minutes of made-up use: a few downloads, a burst of writing for each track saved.</summary>
    private static ActivityHistory MadeUpActivity()
    {
        var now = DateTimeOffset.Now;
        var samples = Enumerable.Range(0, 280).Select(i => new ActivitySample(
            now.AddSeconds(-279 + i),
            6 + 3 * Math.Sin(i / 9.0) + (i % 70 < 9 ? 14 : 0),
            i % 11 == 0 ? 2.5 : 0.8,
            i is > 3 and < 9 ? 180 * 1024 : i is > 150 and < 154 ? 420 * 1024 : 0,
            i % 70 is >= 4 and < 7 ? (9 + i % 3) * 1024 * 1024 : 0)).ToArray();
        return new ActivityHistory(samples, now);
    }

    // @spec UI-560, UI-561, UI-564, UI-565
    [Fact]
    public void The_speedometer_and_the_activity_graph_are_painted_at_each_size()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                foreach (var dark in new[] { true, false })
                {
                    AppTheme.Dark = dark;
                    var look = dark ? "dark" : "light";
                    foreach (var (name, width, height) in new[] { ("narrow", 560, 1150), ("wide", 900, 1150), ("figures", 700, 1600) })
                    {
                        var root = Model(Full());
                        root.Main.ShowActivity(MadeUpActivity());
                        Assert.True(Paint($"activity-{name}-{look}", new DashboardPanel { DataContext = root.Main }, width, height));
                    }

                    var whole = Model(Full());
                    whole.Main.ShowActivity(MadeUpActivity());
                    Assert.True(Paint($"activity-window-{look}", new MainPanel { DataContext = whole.Main }, 1920, 1080));
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
