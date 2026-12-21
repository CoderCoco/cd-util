using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;
using Xunit.Sdk;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>One selected drive, a fake clock and the other collaborators, wired to the component under test.</summary>
internal sealed class Harness
{
    public static readonly DriveKey Key = new("SER-0001");

    public static readonly DriveDetails Details = new(Key, 'E', "ACME", "CDRW-5200", "1.02");

    public Harness()
    {
        Drives = new FakeOpticalDrives(Clock);
        Drive = Drives.AddDrive(Details);
    }

    public FakeClock Clock { get; } = new();

    public FakeOpticalDrives Drives { get; }

    public FakeDrive Drive { get; }

    public FakeDiscRecordStore Store { get; } = new();

    public FakeLibrary Library { get; } = new();

    public FakeDiagnostics Diagnostics { get; } = new();

    public DiscHandlerService Create(params IDiscHandler[] handlers)
        => new(Drives, Clock, Store, Library, Diagnostics, handlers);

    /// <summary>The disc goes into the drive and Session is told media arrived, now.</summary>
    public Task<ArrivedDisc?> ArriveAsync(DiscHandlerService service, FakeDisc disc)
    {
        Drives.InsertMedia(Drive, disc);
        return Until(service.MediaArrivedAsync(Key, Clock.Now, CancellationToken.None));
    }

    /// <summary>As <see cref="ArriveAsync"/>, for a disc that must be described (no guard is waiting).</summary>
    public async Task<ArrivedDisc> DescribeAsync(DiscHandlerService service, FakeDisc disc)
    {
        var arrived = await ArriveAsync(service, disc);
        Assert.NotNull(arrived);
        return arrived!;
    }

    /// <summary>The identity the component gives a disc, found by letting a fresh instance describe it.</summary>
    public static async Task<DiscIdentity> IdentityOfAsync(FakeDisc disc)
    {
        var harness = new Harness();
        var arrived = await harness.DescribeAsync(harness.Create(), disc);
        Assert.NotNull(arrived.Identity);
        return arrived.Identity!.Value;
    }

    /// <summary>Lets fake time pass, delay by delay, until the task completes; fails if it never can.</summary>
    public async Task<T> Until<T>(Task<T> task, TimeSpan? budget = null)
    {
        await UntilAsync(() => task.IsCompleted, budget);
        return await task;
    }

    /// <summary>Lets fake time pass, delay by delay, until the condition holds; fails if it never can.</summary>
    public async Task UntilAsync(Func<bool> done, TimeSpan? budget = null)
    {
        var limit = Clock.Now + (budget ?? TimeSpan.FromMinutes(30));
        while (true)
        {
            await TestLoop.SettleAsync();
            if (done())
            {
                return;
            }

            if (Clock.NextDue is not { } due)
            {
                throw new XunitException("Expected something to happen, but nothing is running and no delay is pending on the clock.");
            }

            if (due > limit)
            {
                throw new XunitException($"Expected something to happen within {budget ?? TimeSpan.FromMinutes(30)} of fake time, but it did not.");
            }

            Clock.StepToNext();
        }
    }
}
