using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class RegionsSoFarRecordTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-053
    [Fact]
    public async Task Regions_so_far_come_back_unchanged_after_a_restart_and_none_is_not_no_read()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 3, files: 0, verifyOn: true), None);
        var regions = new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 520, 26, false, 10) };

        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber switch
                {
                    1 => i with { RegionsSoFar = regions },
                    2 => i with { RegionsSoFar = Array.Empty<FlaggedRegion>() },
                    _ => i,
                }).ToList(),
            }).ToList(),
        }, None);

        var items = (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items;
        Assert.Equal(regions, items[0].RegionsSoFar);
        Assert.NotNull(items[1].RegionsSoFar);
        Assert.Empty(items[1].RegionsSoFar!);
        Assert.Null(items[2].RegionsSoFar);
    }
}
