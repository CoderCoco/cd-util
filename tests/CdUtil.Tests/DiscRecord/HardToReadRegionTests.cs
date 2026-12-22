using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class HardToReadRegionTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-047
    [Fact]
    public async Task Hard_to_read_regions_come_back_unchanged_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var regions = new[] { new HardToReadRegion(26, 26), new HardToReadRegion(780, 13) };

        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { HardToReadRegions = regions } : i).ToList(),
            }).ToList(),
        }, None);

        var items = (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items;
        Assert.Equal(regions, items[0].HardToReadRegions);
        Assert.Empty(items[1].HardToReadRegions);
    }

    // @spec REC-047
    [Fact]
    public async Task An_item_stored_without_hard_to_read_regions_has_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        foreach (var item in root["entry"]!["parts"]![0]!["items"]!.AsArray())
        {
            item!.AsObject().Remove("hardToReadRegions");
        }

        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        var items = (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items;

        Assert.All(items, i => Assert.NotNull(i.HardToReadRegions));
        Assert.All(items, i => Assert.Empty(i.HardToReadRegions));
    }
}
