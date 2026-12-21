using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;
using CdUtil.Tests.DiscHandlers.Fakes;

namespace CdUtil.Tests.DiscHandlers;

public class PartsTests
{
    private sealed class Run
    {
        public Harness Harness { get; } = new();
        public FakeHandler First { get; } = new("First", PartKind.AudioTracks, claims: true);
        public FakeHandler Second { get; } = new("Second", PartKind.AudioFiles, claims: true);
        public DiscIdentity Identity { get; private set; }
        public Task<DiscReadResult> Result { get; private set; } = null!;
        public List<DiscIdentity> Completed { get; } = new();

        public static async Task<Run> StartAsync()
        {
            var run = new Run();
            var service = run.Harness.Create(run.First, run.Second);
            service.DiscComplete += (_, disc) => run.Completed.Add(disc);
            var arrived = await run.Harness.DescribeAsync(service, Discs.MixedDisc());
            run.Identity = arrived.Identity!.Value;
            run.Result = service.ProcessAsync(run.Identity, arrived.Description, Harness.Key, ReadMode.Normal, CancellationToken.None);
            await run.Harness.UntilAsync(() => run.First.Started);
            return run;
        }

        public async Task End(FakeHandler handler, PartReadEnd end, string? error = null)
        {
            handler.Reading.SetResult(new PartReadResult(end, error));
            await TestLoop.SettleAsync();
        }
    }

    // @spec DISC-023, DISC-032
    [Fact]
    public void Starts_the_next_handler_only_once_the_one_before_has_read_its_part() => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();
        Assert.False(run.Second.Started);

        await run.End(run.First, PartReadEnd.PartRead);

        Assert.True(run.Second.Started);
    });

    // @spec DISC-030
    [Fact]
    public void Reading_is_complete_when_every_claiming_handler_has_read_its_part() => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();
        await run.End(run.First, PartReadEnd.PartRead);
        Assert.False(run.Result.IsCompleted);

        await run.End(run.Second, PartReadEnd.PartRead);

        Assert.Equal(new DiscReadResult(DiscReadEnd.ReadingComplete, null), await run.Harness.Until(run.Result));
    });

    // @spec DISC-031
    [Fact]
    public void The_disc_is_complete_when_every_claiming_handler_has_reported_its_part_complete() => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();
        await run.End(run.First, PartReadEnd.PartRead);
        await run.End(run.Second, PartReadEnd.PartRead);
        await run.Harness.Until(run.Result);
        run.Harness.Drives.RemoveMedia(run.Harness.Drive);

        run.Second.Context.ReportPartComplete();
        await TestLoop.SettleAsync();
        Assert.Empty(run.Completed);

        run.First.Context.ReportPartComplete();
        await TestLoop.SettleAsync();

        Assert.Equal(new[] { run.Identity }, run.Completed);
    });

    // @spec DISC-033
    [Fact]
    public void After_an_error_the_remaining_handlers_run_and_the_problem_is_reported_afterwards() => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();

        await run.End(run.First, PartReadEnd.StoppedByError, "the tracks could not be read");

        Assert.True(run.Second.Started);
        Assert.False(run.Result.IsCompleted);
        await run.End(run.Second, PartReadEnd.PartRead);
        var result = await run.Harness.Until(run.Result);
        Assert.Equal(DiscReadEnd.Problem, result.End);
        Assert.False(string.IsNullOrWhiteSpace(result.ProblemReason));
    });

    // @spec DISC-034
    [Theory]
    [InlineData(PartReadEnd.Superseded, DiscReadEnd.Superseded)]
    [InlineData(PartReadEnd.Cancelled, DiscReadEnd.Cancelled)]
    [InlineData(PartReadEnd.GaveUp, DiscReadEnd.GaveUp)]
    public void A_superseded_cancelled_or_given_up_disc_runs_no_further_handlers(PartReadEnd end, DiscReadEnd expected) => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();

        await run.End(run.First, end);

        Assert.Equal(expected, (await run.Harness.Until(run.Result)).End);
        Assert.False(run.Second.Started);
        Assert.Empty(run.Completed);
    });

    // @spec DISC-065
    [Theory]
    [InlineData(PartReadEnd.Superseded, DiscReadEnd.Superseded)]
    [InlineData(PartReadEnd.Cancelled, DiscReadEnd.Cancelled)]
    [InlineData(PartReadEnd.GaveUp, DiscReadEnd.GaveUp)]
    public void An_error_followed_by_a_stopped_handler_ends_as_stopped_and_still_reports_the_error(PartReadEnd end, DiscReadEnd expected) => TestLoop.Run(async () =>
    {
        var run = await Run.StartAsync();
        await run.End(run.First, PartReadEnd.StoppedByError, "the tracks could not be read");

        await run.End(run.Second, end);

        var result = await run.Harness.Until(run.Result);
        Assert.Equal(expected, result.End);
        Assert.False(string.IsNullOrWhiteSpace(result.ProblemReason));
        Assert.Empty(run.Completed);
    });
}
