using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

public class LookAgainTests
{
    private static OnlineReply<MbDiscLookup> Nothing => new(true, new MbDiscLookup(MbDiscMatch.None, Array.Empty<MbRelease>()), null);

    private static OnlineReply<MbDiscLookup> NoAnswer => new(false, null, "down", new LookupFailure(LookupFailureCause.SiteError, 503));

    private static async Task<Harness> NeedingName()
    {
        var h = new Harness();
        h.PutDisc();
        h.MusicBrainz.LookupReturns(Nothing);
        await h.Begin();
        return h;
    }

    private static Task LookAgain(Harness h) => h.Run(h.Naming.LookAgainAsync(Harness.Disc, CancellationToken.None));

    // @spec NAME-150, REC-070
    [Fact]
    public async Task An_answered_lookup_records_what_it_answered()
    {
        var h = await NeedingName();

        Assert.Equal(new DiscIdAnswer(MbDiscMatch.None, 0, 0), h.NamingOf().DiscIdAnswer);
    }

    // @spec NAME-151
    [Fact]
    public async Task Looking_again_asks_again_and_takes_the_answer()
    {
        var h = await NeedingName();

        await LookAgain(h);

        Assert.Equal(2, h.MusicBrainz.Lookups.Count);
        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
    }

    // @spec NAME-152
    [Fact]
    public async Task No_answer_leaves_a_disc_that_needs_a_name_as_it_was_with_the_cause()
    {
        var h = await NeedingName();
        h.MusicBrainz.LookupReturns(NoAnswer);

        await LookAgain(h);

        Assert.Equal(NamingStatus.NeedsName, h.NamingOf().Status);
        Assert.False(h.NamingOf().RetryDue);
        Assert.Equal(new LookupFailure(LookupFailureCause.SiteError, 503), h.NamingOf().Failure);

        // @spec NAME-150
        h.MusicBrainz.LookupReturns(Nothing);
        await LookAgain(h);
        Assert.Null(h.NamingOf().Failure);
    }

    // @spec NAME-153
    [Fact]
    public async Task A_named_disc_is_not_looked_up_again()
    {
        var h = await NeedingName();
        await h.UseAnyway("Album", "Artist");
        var before = h.MusicBrainz.Lookups.Count;

        await LookAgain(h);

        Assert.Equal(before, h.MusicBrainz.Lookups.Count);
    }
}
