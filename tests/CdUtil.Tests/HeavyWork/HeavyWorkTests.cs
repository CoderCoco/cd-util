using System.Collections.Concurrent;
using CdUtil.Core.Contracts;
using CdUtil.Core.HeavyWork;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.HeavyWork;

public class HeavyWorkTests
{
    private static readonly DiscIdentity Disc = new("disc-A");
    private const long Plenty = 32L << 30;

    private sealed class Probe : IResourceProbe
    {
        public long Free = Plenty;
        public TimeSpan Time;

        public ResourceUse Read() => new(Time, 40, 500L << 20, Interlocked.Read(ref Free));
    }

    private readonly CdUtil.Tests.Naming.Fakes.FakeClock _clock = new();
    private readonly Probe _probe = new();
    private readonly CdUtil.Tests.DiscRecord.Fakes.FakeDiagnostics _log = new();

    private HeavyWorkService Service(int processors) =>
        new(_clock, new FakeSystemInfo { LogicalProcessorCount = processors }, _probe, _log);

    /// <summary>Spins in parallel on the current scheduler, noting how many threads are at it at once.</summary>
    private sealed class Watch
    {
        private int _now;
        public int Most;
        public readonly ConcurrentBag<ThreadPriority> Priorities = new();

        public Task<int> Parallel(int pieces = 64) => Task.FromResult(Spin(pieces));

        private int Spin(int pieces)
        {
            System.Threading.Tasks.Parallel.For(0, pieces, new ParallelOptions { TaskScheduler = TaskScheduler.Current }, _ =>
            {
                var now = Interlocked.Increment(ref _now);
                int most;
                while (now > (most = Volatile.Read(ref Most))) Interlocked.CompareExchange(ref Most, now, most);
                Priorities.Add(Thread.CurrentThread.Priority);
                Thread.Sleep(10);
                Interlocked.Decrement(ref _now);
            });
            return pieces;
        }
    }

    // @spec HEAVY-001, HEAVY-002
    [Theory]
    [InlineData(8, 4)]
    [InlineData(5, 2)]
    [InlineData(1, 1)]
    public async Task All_jobs_together_compute_on_half_the_processors_at_below_normal(int processors, int most)
    {
        using var heavy = Service(processors);
        var watch = new Watch();

        await Task.WhenAll(
            heavy.RunAsync("one", Disc, () => watch.Parallel(), default),
            heavy.RunAsync("two", Disc, () => watch.Parallel(), default),
            heavy.RunAsync("three", Disc, () => watch.Parallel(), default)).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.InRange(watch.Most, 1, most);
        Assert.All(watch.Priorities, p => Assert.Equal(ThreadPriority.BelowNormal, p));
    }

    // @spec HEAVY-003
    [Fact]
    public async Task A_short_job_ends_while_a_long_one_runs_beside_it()
    {
        using var heavy = Service(4);
        var watch = new Watch();

        var longJob = heavy.RunAsync("long", Disc, () => watch.Parallel(600), default);
        await Task.Delay(50);
        await heavy.RunAsync("short", Disc, () => watch.Parallel(2), default).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(longJob.IsCompleted);
        await longJob;
    }

    // @spec HEAVY-010, HEAVY-011
    [Fact]
    public async Task While_memory_is_short_a_job_waits_for_the_running_one_and_then_runs()
    {
        using var heavy = Service(8);
        _probe.Free = 3L << 30;
        var release = new TaskCompletionSource();
        var started = false;

        var first = heavy.RunAsync("first", Disc, async () => { await release.Task; return 1; }, default);
        var second = heavy.RunAsync("second", Disc, () => { started = true; return Task.FromResult(2); }, default);
        _clock.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        Assert.False(started);

        release.SetResult();
        await first;
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(2, await second.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // @spec HEAVY-020
    [Fact]
    public async Task Logs_each_job_as_it_starts_and_ends()
    {
        using var heavy = Service(8);

        await heavy.RunAsync("encoding track 3", Disc, () => Task.FromResult(0), default);

        Assert.Contains(_log.Lines, l => l.Message == "Started: encoding track 3");
        Assert.Contains(_log.Lines, l => l.Message.StartsWith("Ended after ") && l.Message.EndsWith(": encoding track 3"));
    }

    // @spec HEAVY-021
    [Fact]
    public async Task Logs_resource_use_every_10_seconds_for_5_minutes_after_the_tray_is_asked()
    {
        using var heavy = Service(8);

        heavy.TrayAsked();
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(5);
            _probe.Time += TimeSpan.FromSeconds(8);
            _clock.Advance(TimeSpan.FromSeconds(10));
        }

        await Task.Delay(50);
        var lines = _log.Lines.Where(l => l.Message.StartsWith("Resources:")).ToList();
        Assert.InRange(lines.Count, 28, 31);
        Assert.Equal("Resources: processor 10%, graphics card 40%, memory 500 MB, PC free 32.0 GB, heavy work 0 running, 0 waiting", lines[1].Message);
    }
}
