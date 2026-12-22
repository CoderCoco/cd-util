using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord;

public class LookupFailureRecordTests
{
    // The cause is what a question opened after a restart is worded from.
    // @spec NAME-109, UI-159
    [Fact]
    public async Task The_cause_of_a_lookup_without_an_answer_comes_back_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 0, verifyOn: true), CancellationToken.None);
        var cause = new LookupFailure(LookupFailureCause.SiteError, 503);

        await store.UpdateAsync(
            Sample.DiscA,
            e => e with { Parts = e.Parts.Select(p => p with { Naming = p.Naming with { Failure = cause } }).ToList() },
            CancellationToken.None);

        Assert.Equal(cause, (await world.StartAppAsync()).Get(Sample.DiscA)!.Parts[0].Naming.Failure);
    }
}
