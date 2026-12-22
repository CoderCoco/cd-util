using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class ReadTrackAgainTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-048, RIP-177
    [Fact]
    public async Task A_track_being_read_again_is_still_known_as_such_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var marker = new TrackReadAgain(
            new[] { new RecoveredRegion(26, 26) },
            new[] { new HardToReadRegion(52, 26) },
            Started: true,
            new ReadAgainResult(new[] { new FlaggedRegion(FlaggedRegionKind.Unchecked, 78, 26, false) }, true));

        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { ReadingAgain = marker } : i).ToList(),
            }).ToList(),
        }, None);

        var items = (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items;
        var read = items[0].ReadingAgain!;
        Assert.Equal(marker.RecoveredRegions, read.RecoveredRegions);
        Assert.Equal(marker.HardToReadRegions, read.HardToReadRegions);
        Assert.True(read.Started);
        Assert.Equal(marker.Result!.FlaggedRegions, read.Result!.FlaggedRegions);
        Assert.True(read.Result.Checked);
        Assert.Null(items[1].ReadingAgain);
    }
}
