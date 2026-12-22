using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class RepairRecordTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-054
    [Theory]
    [InlineData(ReadStage.FirstRead, 0, true)]
    [InlineData(ReadStage.Rounds, 3, false)]
    public async Task The_stage_round_and_repair_setting_are_kept_over_a_restart(ReadStage stage, int round, bool repairOn)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true) with { RepairOn = repairOn }, None);

        await store.UpdateAsync(Sample.DiscA, e => e with { Stage = stage, Round = round }, None);

        var entry = (await world.StartAppAsync()).Get(Sample.DiscA)!;
        Assert.Equal((stage, round, repairOn), (entry.Stage!.Value, entry.Round, entry.RepairOn));
    }

    // @spec REC-054
    [Fact]
    public async Task An_entry_stored_without_the_repair_setting_reads_as_on()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true) with { RepairOn = false }, None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        root["entry"]!.AsObject().Remove("repairOn");
        root["entry"]!.AsObject().Remove("stage");
        root["entry"]!.AsObject().Remove("round");
        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        var entry = (await world.StartAppAsync()).Get(Sample.DiscA)!;

        Assert.True(entry.RepairOn);
        Assert.Null(entry.Stage);
        Assert.Equal(0, entry.Round);
    }

    // @spec REC-055
    [Fact]
    public async Task Whether_an_item_is_still_checked_and_how_it_was_rebuilt_are_kept_over_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var places = new[] { new RecoveredRegion(75, 3), new RecoveredRegion(900, 1) };
        var rebuilt = new RebuiltInfo(7, 1234, places, 0.999);

        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select((i, n) => n == 0 ? i with { StillChecking = true } : i with { Rebuilt = rebuilt }).ToList(),
            }).ToList(),
        }, None);

        var items = (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items;

        Assert.True(items[0].StillChecking);
        Assert.Null(items[0].Rebuilt);
        Assert.False(items[1].StillChecking);
        var kept = items[1].Rebuilt!;
        Assert.Equal((7, 1234L, 0.999), (kept.Rips, kept.SamplesChanged, kept.ShareAsRead));
        Assert.Equal(places, kept.Places);
    }
}
