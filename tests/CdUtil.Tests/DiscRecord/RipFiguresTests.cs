using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class RipFiguresTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-049
    [Fact]
    public async Task Rip_figures_come_back_unchanged_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var figures = new RipFigures(TimeSpan.FromSeconds(4000.5), TimeSpan.FromSeconds(73.25), 41, 3, 1234.625, 167);

        await store.UpdateAsync(Sample.DiscA, e => e with { RipFigures = figures }, None);

        Assert.Equal(figures, (await world.StartAppAsync()).Get(Sample.DiscA)!.RipFigures);
    }

    // @spec REC-050
    [Fact]
    public async Task A_record_saved_without_rip_figures_has_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        root["entry"]!.AsObject().Remove("ripFigures");
        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        Assert.Null((await world.StartAppAsync()).Get(Sample.DiscA)!.RipFigures);
    }
}
