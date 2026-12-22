using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class SuffixedFolderTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-043
    [Fact]
    public async Task The_suffixed_album_folder_is_returned_unchanged_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None);

        await store.UpdateAsync(Sample.DiscA, e => e with { SuffixedAlbumFolder = "Homogenic (2)" }, None);
        var restarted = await world.StartAppAsync();

        Assert.Equal("Homogenic (2)", restarted.Get(Sample.DiscA)!.SuffixedAlbumFolder);
        Assert.Null(restarted.Get(Sample.DiscB)!.SuffixedAlbumFolder);
    }

    // @spec REC-043
    [Fact]
    public async Task A_record_written_without_the_folder_loads_with_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!.AsObject();
        root["entry"]!.AsObject().Remove("suffixedAlbumFolder");
        world.Fs.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(root.ToJsonString()));

        var restarted = await world.StartAppAsync();

        var entry = restarted.Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.Null(entry.SuffixedAlbumFolder);
    }
}
