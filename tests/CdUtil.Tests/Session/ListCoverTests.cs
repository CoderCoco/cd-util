using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The cover of a disc in the lists, and the writing of one that had to wait.</summary>
public class ListCoverTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly byte[] Picture = { 1 };

    private static DiscRecordEntry Finished() => (Disc.Record() with { State = DiscState.Finished })
        .AllItems(ItemState.Placed)
        .NamingOfAllParts(Names.Confident());

    private static DiscRecordEntry Pending(DiscRecordEntry entry) => entry with
    {
        Parts = entry.Parts.Select(p => p with
        {
            PendingOperation = new PendingOperation(PendingOperationKind.Retag, p.Naming.AppliedResult!, new[] { @"FLAC\01.flac" }),
        }).ToList(),
    };

    private static SessionHarness With(DiscRecordEntry entry, CoverState state, bool gone = false)
    {
        var h = new SessionHarness();
        h.Records.Put(entry);
        h.Naming.Covers[Disc.Id] = new DiscCover(state, null, state == CoverState.Found ? Picture : null, "Parklife", "Blur");
        if (gone)
        {
            h.SaveFolderGone();
        }

        h.Start();
        return h;
    }

    // @spec SES-327
    [Fact]
    public void A_finished_entry_and_the_last_disc_carry_the_cover_standing()
    {
        var h = With(Finished(), CoverState.NotFound);

        var cover = Assert.Single(h.View.Finished).Cover!;
        Assert.Equal(CoverState.NotFound, cover.Cover.State);
        Assert.False(cover.FilesAway);
        Assert.False(cover.Waiting);
        Assert.Equal(cover, h.View.LastDisc!.Entry.Cover);
    }

    // @spec SES-327
    [Fact]
    public void A_found_cover_still_to_be_written_is_said_to_wait_and_the_folder_to_be_away()
    {
        var h = With(Pending(Finished()), CoverState.Found, gone: true);

        var cover = Assert.Single(h.View.Finished).Cover!;
        Assert.True(cover.FilesAway);
        Assert.True(cover.Waiting);
        Assert.Same(Picture, cover.Cover.Image);
    }

    // @spec SES-327
    [Fact]
    public void A_problem_of_a_recorded_disc_carries_the_cover_standing()
    {
        var h = With(Finished() with { Problem = new DiscProblem("Could not write", DateTimeOffset.UnixEpoch, null) }, CoverState.NotFound);

        Assert.Equal(CoverState.NotFound, Assert.Single(h.View.Problems).Cover!.Cover.State);
    }

    // @spec SES-328
    [Fact]
    public void A_finished_discs_folder_is_looked_at_while_a_change_waits_to_be_written()
    {
        var h = With(Pending(Finished()), CoverState.Found);
        h.Library.ReachableChecks.Clear();

        h.Advance(Interval);
        h.Advance(Interval);

        Assert.Equal(2, h.Library.ReachableChecks.Count(f => f == SessionHarness.Save));
    }

    // @spec SES-328
    [Fact]
    public void With_nothing_waiting_the_folder_is_left_alone()
    {
        var h = With(Finished(), CoverState.Found);
        h.Library.ReachableChecks.Clear();

        h.Advance(Interval);

        Assert.Empty(h.Library.ReachableChecks);
    }

    // @spec SES-329
    [Fact]
    public void The_window_is_told_once_the_waiting_changes_are_written()
    {
        var h = With(Finished(), CoverState.Found);
        var writing = h.Naming.HoldCompletePending = new TaskCompletionSource();
        h.Raise(() => h.Library.RaiseSaveFolderReachable(SessionHarness.Save));
        var changes = h.Events.ViewChanges;

        h.Raise(() => writing.SetResult());

        Assert.True(h.Events.ViewChanges > changes);
    }
}
