using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Trying a repair again on a finished disc.</summary>
public class RepairAgainTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness With(TrackVerdictKind kind, bool soundsFine = false, bool repairOn = true)
    {
        var h = new SessionHarness();
        var record = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()).Flagged(PartKind.AudioTracks, 0);
        h.Records.Put(record with
        {
            RepairOn = repairOn,
            Parts = record.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with
                {
                    Verdict = new TrackVerdict(i.TrackNumber == 1 ? kind : TrackVerdictKind.Matches, 7),
                    SoundsFine = i.TrackNumber == 1 && soundsFine,
                }).ToList(),
            }).ToList(),
        });
        return h.Start();
    }

    // @spec SES-338
    [Theory]
    [InlineData(TrackVerdictKind.Differs, false, true, true)]
    [InlineData(TrackVerdictKind.CannotCompare, false, true, true)]
    [InlineData(TrackVerdictKind.Matches, false, true, false)]
    [InlineData(TrackVerdictKind.Differs, true, true, false)]
    [InlineData(TrackVerdictKind.Differs, false, false, false)]
    public void It_is_offered_where_a_track_is_unproven(TrackVerdictKind kind, bool soundsFine, bool repairOn, bool offered)
    {
        var h = With(kind, soundsFine, repairOn);

        Assert.Equal(offered, h.View.Finished.Single().RepairAgain is { Offered: true, CanStart: true });
    }

    // @spec SES-340
    [Fact]
    public void A_track_saved_with_its_mark_pending_has_the_disc_marked()
    {
        var h = With(TrackVerdictKind.Differs);
        var record = h.Records.Get(Disc.Id)!;
        h.Records.Put(record with
        {
            Parts = record.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { Mark = new DamageMark(2, true, "(DAMAGED)") } : i).ToList(),
            }).ToList(),
        });
        var before = h.Naming.MarkCalls.Count;

        h.Pipeline(e => e.ItemPlaced(Disc.Id, new ItemRef(Disc.Id, PartKind.AudioTracks, 1, null)));

        Assert.True(h.Naming.MarkCalls.Count > before);
    }

    // @spec SES-339
    [Fact]
    public void A_try_shows_how_far_it_is_and_then_what_came_of_it()
    {
        var h = With(TrackVerdictKind.Differs);

        h.Act(() => { _ = h.Session.RepairAgainAsync(Disc.Id, None); return Task.CompletedTask; });
        h.Act(() => { h.Rip.RepairProgress!.Report(new RetryProgress(RetryStep.ReadingBack, 0.9)); return Task.CompletedTask; });
        h.Act(() => { h.Rip.RepairProgress!.Report(new RetryProgress(RetryStep.Checking, 0.4, 222)); return Task.CompletedTask; });

        var running = h.View.Finished.Single().RepairAgain!;
        Assert.Equal((0.4, false), (running.Share, running.CanStart));
        // @spec SES-342
        Assert.Equal((RetryStep.Checking, 222, true), (running.Step, running.Rips, running.OnCard));
        h.ActExpectingRefusal(() => h.Session.RepairAgainAsync(Disc.Id, None));

        h.Act(() => { h.Rip.RepairAnswer.SetResult(new RetryResult(RetryOutcome.TooDamaged)); return Task.CompletedTask; });

        var ended = h.View.Finished.Single().RepairAgain!;
        Assert.Null(ended.Share);
        Assert.Equal(RetryOutcome.TooDamaged, ended.Result!.Outcome);
        Assert.Equal(new[] { Disc.Id }, h.Rip.RepairsTried);
    }

    // @spec SES-342
    [Fact]
    public void What_came_of_a_try_stays_until_the_disc_is_tried_again()
    {
        var h = With(TrackVerdictKind.Differs);
        h.Act(() => { _ = h.Session.RepairAgainAsync(Disc.Id, None); return Task.CompletedTask; });
        h.Act(() => { h.Rip.RepairAnswer.SetResult(new RetryResult(RetryOutcome.TooDamaged) { Mended = 5, Columns = 11760 }); return Task.CompletedTask; });
        h.Act(() => Task.CompletedTask);

        Assert.Equal(5, h.View.Finished.Single().RepairAgain!.Result!.Mended);

        h.Rip.RepairAnswer = new();
        h.Act(() => { _ = h.Session.RepairAgainAsync(Disc.Id, None); return Task.CompletedTask; });
        Assert.Null(h.View.Finished.Single().RepairAgain!.Result);
    }
}
