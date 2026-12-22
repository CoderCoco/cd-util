using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class RipCheckRecordTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-051
    [Theory]
    [InlineData(RipLookupOutcome.Found)]
    [InlineData(RipLookupOutcome.NotInDatabase)]
    [InlineData(RipLookupOutcome.NoAnswer)]
    public async Task The_outcome_and_each_verdict_are_kept_over_a_restart(RipLookupOutcome outcome)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var result = new RipLookupResult(
            outcome, outcome == RipLookupOutcome.NoAnswer ? new LookupFailure(LookupFailureCause.SiteError, 503) : null);
        var verdicts = new[] { new TrackVerdict(TrackVerdictKind.Matches, 23), new TrackVerdict(TrackVerdictKind.Differs) };

        await store.UpdateAsync(Sample.DiscA, e => e with
        {
            RipLookup = result,
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select((i, n) => i with { Verdict = verdicts[n] }).ToList(),
            }).ToList(),
        }, None);

        var entry = (await world.StartAppAsync()).Get(Sample.DiscA)!;

        Assert.Equal(result, entry.RipLookup);
        Assert.Equal(verdicts, entry.Parts[0].Items.Select(i => i.Verdict));
    }

    // @spec REC-051, SES-193
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_record_keeps_whether_it_compares(bool compare)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true) with { CompareOn = compare }, None);

        Assert.Equal(compare, (await world.StartAppAsync()).Get(Sample.DiscA)!.CompareOn);
    }

    // @spec REC-051
    [Fact]
    public async Task A_record_written_without_them_loads_with_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        root["entry"]!.AsObject().Remove("ripLookup");
        root["entry"]!.AsObject().Remove("compareOn");
        foreach (var item in root["entry"]!["parts"]![0]!["items"]!.AsArray())
        {
            item!.AsObject().Remove("verdict");
        }

        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        var entry = (await world.StartAppAsync()).Get(Sample.DiscA)!;

        Assert.Null(entry.RipLookup);
        Assert.All(entry.Parts[0].Items, i => Assert.Null(i.Verdict));
    }
}
