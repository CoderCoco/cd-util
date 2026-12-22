using System.Diagnostics;
using System.Windows.Threading;
using CdUtil.App.Shell;

namespace CdUtil.App.Tests.Shell;

/// <summary>What Session hands over gives way to painting and to the person.</summary>
public class WindowContextTests
{
    // @spec UI-190
    [Fact]
    public Task What_is_handed_over_waits_for_drawing_and_input_and_keeps_its_order() => OnUiThread(async dispatcher =>
    {
        var context = new WindowContext(dispatcher);
        var order = new List<string>();

        context.Post(_ => order.Add("first"), null);
        context.Post(_ => order.Add("second"), null);
        _ = dispatcher.BeginInvoke(DispatcherPriority.Input, () => order.Add("input"));
        _ = dispatcher.BeginInvoke(DispatcherPriority.Render, () => order.Add("drawing"));
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

        Assert.Equal(new[] { "drawing", "input", "first", "second" }, order);
    });

    // @spec UI-191
    [Fact]
    public Task A_click_is_handled_within_a_tenth_of_a_second_however_much_is_handed_over() => OnUiThread(async dispatcher =>
    {
        var context = new WindowContext(dispatcher);
        using var stop = new CancellationTokenSource();
        var flood = Task.Run(async () =>
        {
            // Ten 5 ms pieces each turn of the loop, which is more than the window can keep up with.
            while (!stop.IsCancellationRequested)
            {
                for (var i = 0; i < 10; i++)
                {
                    context.Post(_ => Thread.Sleep(5), null);
                }

                await Task.Delay(1);
            }
        });
        await Task.Delay(500);

        var waited = Stopwatch.StartNew();
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
        waited.Stop();

        stop.Cancel();
        await flood;
        Assert.True(waited.ElapsedMilliseconds < 100, $"Input waited {waited.ElapsedMilliseconds} ms.");
    });

    private static Task OnUiThread(Func<Dispatcher, Task> body)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await body(dispatcher);
                    done.SetResult();
                }
                catch (Exception error)
                {
                    done.SetException(error);
                }
                finally
                {
                    // At once: what is still queued from a flood is of no use to anyone.
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }
}
