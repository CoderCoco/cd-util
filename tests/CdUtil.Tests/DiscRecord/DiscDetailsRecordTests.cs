using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class DiscDetailsRecordTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-070, REC-071, REC-072
    [Fact]
    public async Task What_the_disc_details_show_is_kept_over_a_restart_and_is_none_where_never_saved()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), None);

        var before = (await world.StartAppAsync()).Get(Sample.DiscA)!;
        Assert.Null(before.Codes);
        Assert.Null(before.RipLookupRips);
        Assert.Null(before.Parts[0].Naming.DiscIdAnswer);

        var codes = new DiscCodes(new DiscCode(true, "0743215587240"), new DiscCode(false, null), 1);
        var answer = new DiscIdAnswer(MbDiscMatch.Approximate, 3, 1);
        await (await world.StartAppAsync()).UpdateAsync(Sample.DiscA, e => e with
        {
            Codes = codes,
            RipLookupRips = 23,
            Parts = e.Parts.Select(p => p with { Naming = p.Naming with { DiscIdAnswer = answer } }).ToList(),
        }, None);

        var after = (await world.StartAppAsync()).Get(Sample.DiscA)!;
        Assert.Equal(codes, after.Codes);
        Assert.Equal(23, after.RipLookupRips);
        Assert.Equal(answer, after.Parts[0].Naming.DiscIdAnswer);
    }
}
