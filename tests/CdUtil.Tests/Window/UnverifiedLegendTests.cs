using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>What the disc ring's legend calls green where nothing was checked.</summary>
public class UnverifiedLegendTests
{
    private static readonly DiscIdentity Disc = new("disc-one");

    private static readonly DiscRing Ring = new(
        new[] { new RingSegment(1, 1, new[] { new RingMark(0.1, 0.1, RingMarkKind.ThreeReads) }, false) }, 100, 1, 1);

    private static DiscMap Map(DiscMapStatus read) => new(
        new[] { new DiscMapTrack(1, 0) },
        new[] { new DiscMapRun(0, read), new DiscMapRun(100, DiscMapStatus.ThreeReads), new DiscMapRun(200, read) },
        1000);

    // @spec UI-189
    [Theory]
    [InlineData(DiscMapStatus.ReadNotVerified, "read, not verified")]
    [InlineData(DiscMapStatus.Agreed, "both reads agreed")]
    public void Green_is_named_for_what_was_done(DiscMapStatus read, string name)
    {
        var h = new WindowHarness();
        var entry = new FinishedEntry(
            Disc, "Blur – Parklife", new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero),
            new[] { Views.Track(1, "Song 1", ItemDisplayState.PlacedNotChecked) }, Ring, Map: Map(read));

        h.Show(Views.MainView() with
        {
            Now = Views.Now("Album", Views.Track(1, "Song 1", ItemDisplayState.PlacedNotChecked)) with { Ring = Ring, Map = Map(read) },
            Finished = new[] { entry },
        });

        Assert.Equal(new[] { name, "three reads matched" }, h.Window.Main.RingLegend.Select(l => l.Name));
        Assert.Equal(new[] { name, "three reads matched" }, h.Window.Main.FinishedDiscs[0].Legend.Select(l => l.Name));
    }

    // @spec UI-175
    [Theory]
    [InlineData(DiscMapStatus.ReadNotVerified, "hard to read, not verified")]
    [InlineData(DiscMapStatus.Agreed, "hard to read, check pending")]
    public void A_pending_spot_is_named_for_whether_a_check_is_coming(DiscMapStatus read, string name)
    {
        var ring = new DiscRing(
            new[] { new RingSegment(1, 1, new[] { new RingMark(0.1, 0.1, RingMarkKind.HardToReadPending) }, false) }, 100, 1, 1);
        var map = Map(read) with
        {
            Runs = new[] { new DiscMapRun(0, read), new DiscMapRun(100, DiscMapStatus.HardToReadPending), new DiscMapRun(200, read) },
        };
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            Now = Views.Now("Album", Views.Track(1, "Song 1", ItemDisplayState.PlacedNotChecked)) with { Ring = ring, Map = map },
        });

        DiscMapViewModel? model = null;
        h.Window.DiscMapRequested += m => model = m;
        h.Window.Main.OpenDiscMap(Views.Disc);

        Assert.Contains(name, h.Window.Main.RingLegend.Select(l => l.Name));
        Assert.Contains(name, model!.Legend.Select(l => l.Name));
    }
}
