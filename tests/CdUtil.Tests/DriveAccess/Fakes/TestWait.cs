using System.Diagnostics;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>
/// Lets the component's continuations run without sleeping. The real-time limit is only a
/// guard that turns a hang into a failed test.
/// </summary>
public static class TestWait
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

    public static async Task SettleAsync()
    {
        for (var i = 0; i < 40; i++)
        {
            await Task.Yield();
        }
    }

    public static async Task UntilAsync(Func<bool> condition, string description)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > Guard)
            {
                throw new TimeoutException("Never happened: " + description);
            }

            await Task.Yield();
        }
    }

    public static async Task<T> ResultAsync<T>(Task<T> task, string description)
    {
        await UntilAsync(() => task.IsCompleted, description);
        return await task;
    }
}
