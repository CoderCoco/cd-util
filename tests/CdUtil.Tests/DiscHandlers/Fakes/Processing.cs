using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>A disc described and being processed by one fake handler, which is "reading" until the test ends it.</summary>
internal sealed class Processing
{
    private Processing()
    {
    }

    public Harness Harness { get; } = new();

    public FakeHandler Handler { get; } = new("First", PartKind.AudioTracks, claims: true);

    public DiscHandlerService Service { get; private set; } = null!;

    public ArrivedDisc Arrived { get; private set; } = null!;

    public Task<DiscReadResult> Result { get; private set; } = null!;

    public CancellationTokenSource Closing { get; } = new();

    public List<ArrivedDisc> NewDiscs { get; } = new();

    public IPresenceGuard Guard => Handler.Context.PresenceGuard;

    public FakeDrive Drive => Harness.Drive;

    public FakeClock Clock => Harness.Clock;

    public static async Task<Processing> StartAsync(FakeDisc disc)
    {
        var p = new Processing();
        p.Service = p.Harness.Create(p.Handler);
        p.Service.NewDiscArrived += (_, arrived) => p.NewDiscs.Add(arrived);
        p.Arrived = await p.Harness.DescribeAsync(p.Service, disc);
        p.Result = p.Service.ProcessAsync(p.Arrived.Identity!.Value, p.Arrived.Description, Harness.Key, ReadMode.Normal, p.Closing.Token);
        await p.Harness.UntilAsync(() => p.Handler.Started);
        return p;
    }

    /// <summary>The handler starts waiting on the guard.</summary>
    public Task<PresenceOutcome> Wait() => Guard.WaitForReturnAsync(Closing.Token);

    /// <summary>A disc goes in, and Session passes the arrival on as it does for every one.</summary>
    public Task<ArrivedDisc?> Offer(FakeDisc disc)
    {
        Harness.Drives.InsertMedia(Drive, disc);
        return Service.MediaArrivedAsync(Harness.Key, Clock.Now, CancellationToken.None);
    }

    public void Eject() => Harness.Drives.RemoveMedia(Drive);
}
