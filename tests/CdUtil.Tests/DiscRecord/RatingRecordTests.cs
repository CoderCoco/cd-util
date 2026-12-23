using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class RatingRecordTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<(World World, DiscItem Item)> Stored(Func<DiscItem, DiscItem> change, Action<JsonObject>? edit = null)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 1, files: 0, verifyOn: true), None);
        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(change).ToList() }).ToList(),
        }, None);
        if (edit is not null)
        {
            var path = world.RecordFileOf(Sample.DiscA);
            var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
            edit(root["entry"]!["parts"]![0]!["items"]![0]!.AsObject());
            world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));
        }

        return (world, (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Items[0]);
    }

    // @spec REC-060, REC-063
    [Fact]
    public async Task Ratings_and_pieces_are_kept_over_a_restart()
    {
        var heard = Enumerable.Range(1, 5).Select(n => HeardSection.Rated(n * 1000, 200, n)).ToArray();
        var splits = new[] { new SectionSplit(1000, 900, new[] { 1200, 1500 }) };

        var (_, item) = await Stored(i => i with { Heard = heard, Splits = splits });

        Assert.Equal(heard, item.Heard);
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, item.Heard!.Select(h => h.Rating));
        Assert.Equal(splits, item.Splits);
    }

    // What the app wrote before there were ratings.
    // @spec REC-061, REC-062, REC-063
    [Fact]
    public async Task A_record_with_verdicts_and_no_ratings_loads_as_it_was_meant()
    {
        var (_, item) = await Stored(i => i, json =>
        {
            json.Remove("splits");
            json["heard"] = JsonNode.Parse("""
                [ { "startSector": 100, "lengthSectors": 26, "fine": true },
                  { "startSector": 900, "lengthSectors": 26, "fine": false } ]
                """);
        });

        Assert.Equal(1, item.Heard![0].Rating);
        Assert.True(item.Heard[0].Fine);
        Assert.Null(item.Heard[1].Rating);
        Assert.False(item.Heard[1].Fine);
        Assert.Null(item.Splits);
    }
}
