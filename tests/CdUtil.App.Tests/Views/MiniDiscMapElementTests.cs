using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

public class MiniDiscMapElementTests
{
    // @spec UI-206
    [Fact]
    public void A_second_change_within_a_second_waits_for_the_second_to_pass()
    {
        DiscMapStroke[] first = { new(0, 1, DiscMapStatus.NotRead) };
        DiscMapStroke[] second = { new(0, 1, DiscMapStatus.ReadOnce) };
        DiscMapStroke[] third = { new(0, 1, DiscMapStatus.Agreed) };
        IReadOnlyList<DiscMapStroke>? atOnce = null, held = null, later = null;
        var thread = new Thread(() =>
        {
            var element = new MiniDiscMapElement { Overview = first };
            atOnce = element.Shown;
            element.Overview = second;
            element.Overview = third;
            held = element.Shown;

            var frame = new DispatcherFrame();
            var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            wait.Tick += (_, _) => { wait.Stop(); frame.Continue = false; };
            wait.Start();
            Dispatcher.PushFrame(frame);
            later = element.Shown;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Same(first, atOnce);
        Assert.Same(first, held);
        Assert.Same(third, later);
    }
}
