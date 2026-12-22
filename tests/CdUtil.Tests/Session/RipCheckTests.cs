using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

public class RipCheckTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");
    private static readonly RipLookupResult Found = new(RipLookupOutcome.Found);
    private static readonly TrackVerdict Matches = new(TrackVerdictKind.Matches, 7);

    private static DiscRecordEntry Compared(DiscRecordEntry e) => e with
    {
        RipLookup = Found,
        Parts = e.Parts.Select(p => p with
        {
            Items = p.Items.Select(i => i.TrackNumber == 2 ? i with { Verdict = Matches } : i).ToList(),
        }).ToList(),
    };

    // @spec SES-193
    [Fact]
    public void Comparing_is_on_by_default_and_a_change_is_remembered()
    {
        Assert.True(new AppSettings(null, null, null, true, true).CompareWithOtherRips);
        var h = SessionHarness.Started();
        Assert.True(h.View.CompareWithOtherRips);

        h.Act(() => h.Session.SetCompareWithOtherRipsAsync(false, None));

        Assert.False(h.View.CompareWithOtherRips);
        Assert.False(h.Settings.Current!.CompareWithOtherRips);
        Assert.True(h.Settings.Current!.Verify);
    }

    // @spec SES-193
    [Fact]
    public void A_change_takes_effect_from_the_next_disc()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);

        h.Act(() => h.Session.SetCompareWithOtherRipsAsync(false, None));
        Assert.True(h.Records.Get(first.Id)!.CompareOn);

        h.Named(first);
        h.ReadToEnd(first);
        h.TakeOut();
        h.Insert(second);

        Assert.True(h.Records.Get(first.Id)!.CompareOn);
        Assert.False(h.Records.Get(second.Id)!.CompareOn);
    }

    // @spec SES-194
    [Fact]
    public void The_disc_being_processed_shows_its_outcome_and_verdicts_as_they_arrive()
    {
        var h = SessionHarness.Reading(Disc);
        Assert.Null(h.View.Now!.RipLookup);
        h.Change(Disc, Compared);
        var changes = h.Events.ViewChanges;

        h.Pipeline(p => p.RipCheckChanged(Disc.Id));

        Assert.True(h.Events.ViewChanges > changes);
        Assert.Equal(Found, h.View.Now!.RipLookup);
        Assert.Equal(new[] { null, Matches, null }, h.View.Now!.Items.Select(i => i.Verdict));
    }

    // @spec SES-194
    [Fact]
    public void Each_finished_disc_shows_its_outcome_and_verdicts()
    {
        var h = SessionHarness.Reading(Disc);
        h.Named(Disc);
        h.ReadToEnd(Disc);
        h.CompleteDisc(Disc);
        h.Change(Disc, Compared);

        h.Pipeline(p => p.RipCheckChanged(Disc.Id));

        var finished = Assert.Single(h.View.Finished);
        Assert.Equal(Found, finished.RipLookup);
        Assert.Equal(new[] { null, Matches, null }, finished.Items.Select(i => i.Verdict));
    }
}
