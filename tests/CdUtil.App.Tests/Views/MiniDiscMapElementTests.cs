using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Views;

public class MiniDiscMapElementTests
{
    // @spec UI-206
    [Fact]
    public void A_second_change_within_a_second_waits_for_the_second_to_pass()
    {
        DiscMapStatus[] first = { DiscMapStatus.NotRead };
        DiscMapStatus[] second = { DiscMapStatus.ReadOnce };
        DiscMapStatus[] third = { DiscMapStatus.Agreed };
        IReadOnlyList<DiscMapStatus>? atOnce = null, held = null, later = null;
        var thread = new Thread(() =>
        {
            var element = new MiniDiscMapElement { Bands = first };
            atOnce = element.Shown;
            element.Bands = second;
            element.Bands = third;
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
