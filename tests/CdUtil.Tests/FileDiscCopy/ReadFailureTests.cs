using CdUtil.Core.Contracts;
using static CdUtil.Core.Contracts.DriveFailureKind;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Unreadable reads, drops, stopping and resuming.</summary>
public sealed class ReadFailureTests
{
    private static DriveFailureKind[] Times(DriveFailureKind kind, int count)
        => Enumerable.Repeat(kind, count).ToArray();

    /// <summary>A small file a.mp3 and a big file b.mp3 that follows it, then c.mp3.</summary>
    private static CopyWorld ThreeFiles()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3", Big);
        w.AddAudio("c.mp3");
        w.SeedRecord();
        return w;
    }

    // @spec COPY-015
    [Fact]
    public async Task Retries_the_same_unreadable_read_request_up_to_8_times()
    {
        var w = ThreeFiles();
        var rule = w.Drive.FailSameRequest("b.mp3", Midway, Times(Unreadable, 8));

        await w.ReadAsync();

        var attempts = w.Drive.ReadsOf("b.mp3").Where(r => r.Offset == rule.BoundOffset).ToList();
        Assert.Equal(9, attempts.Count);
        Assert.Single(attempts.Select(r => r.Count).Distinct());
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-015
    [Fact]
    public async Task Starts_the_retry_count_afresh_for_each_read_request()
    {
        var w = ThreeFiles();
        var first = w.Drive.FailSameRequest("b.mp3", 0, Times(Unreadable, 8));
        var later = w.Drive.FailSameRequest("b.mp3", Midway, Times(Unreadable, 8));

        await w.ReadAsync();

        Assert.Equal(0, first.Remaining);
        Assert.Equal(0, later.Remaining);
        Assert.Equal(ItemState.Read, w.State("b.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-016
    [Fact]
    public async Task Gives_up_on_a_file_still_unreadable_after_8_retries_and_copies_the_next()
    {
        var w = ThreeFiles();
        var rule = w.Drive.FailSameRequest("b.mp3", Midway, Times(Unreadable, 20));

        await w.ReadAsync();

        Assert.Equal(9, w.Drive.ReadsOf("b.mp3").Count(r => r.Offset == rule.BoundOffset));
        Assert.Equal(ItemState.Unreadable, w.State("b.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("c.mp3"));
    }

    // @spec COPY-017
    [Fact]
    public async Task Never_places_an_unreadable_file_even_after_a_restart()
    {
        var w = ThreeFiles();
        w.Drive.FailSameRequest("b.mp3", Midway, Times(Unreadable, 20));

        await w.ReadAndSettleAsync();
        var restarted = w.Fork();
        await restarted.Copier.QueueUnplacedAsync(CancellationToken.None);
        await restarted.SettleAsync();

        Assert.Empty(w.Library.CallsFor("b.mp3"));
        Assert.Empty(restarted.Library.CallsFor("b.mp3"));
        Assert.Single(w.Library.CallsFor("c.mp3"));
    }

    // @spec COPY-018
    [Fact]
    public async Task Checkpoints_waits_on_the_guard_and_continues_from_the_checkpointed_byte()
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, MediaGone);
        CopyWorld? crashedWhileWaiting = null;
        var readsWhenWaiting = 0;
        w.Guard.OnWait = () =>
        {
            readsWhenWaiting = w.Drive.Reads.Count;
            crashedWhileWaiting = w.Fork();
        };

        await w.ReadAsync();

        Assert.Equal(1, w.Guard.WaitCalls);
        var failed = w.Drive.Reads[readsWhenWaiting - 1];
        Assert.Equal(MediaGone, failed.Failure);
        Assert.Equal(failed.Offset, w.Drive.Reads[readsWhenWaiting].Offset);
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));

        await crashedWhileWaiting!.ReadAsync();
        Assert.Equal(failed.Offset, crashedWhileWaiting.Drive.ReadsOf("b.mp3")[0].Offset);
        Assert.True(crashedWhileWaiting.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-018
    [Theory]
    [InlineData(DriveGone)]
    [InlineData(MediaGone)]
    [InlineData(Unresponsive)]
    public async Task Treats_every_form_of_drop_by_waiting_on_the_guard(DriveFailureKind drop)
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, drop);

        await w.ReadAsync();

        Assert.Equal(1, w.Guard.WaitCalls);
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-019
    [Fact]
    public async Task Does_not_count_a_drop_toward_the_8_retries()
    {
        var w = ThreeFiles();
        var script = Times(Unreadable, 4)
            .Append(DriveGone)
            .Concat(Times(Unreadable, 4))
            .Append(DriveGone)
            .ToArray();
        var rule = w.Drive.FailSameRequest("b.mp3", Midway, script);

        await w.ReadAsync();

        Assert.Equal(0, rule.Remaining);
        Assert.Equal(ItemState.Read, w.State("b.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-020
    [Fact]
    public async Task Gives_up_on_a_file_after_3_drops_and_copies_the_next()
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, Times(DriveGone, 3));

        await w.ReadAsync();

        Assert.Equal(ItemState.Unreadable, w.State("b.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("c.mp3"));
    }

    // @spec COPY-020
    [Fact]
    public async Task Keeps_the_drop_count_across_a_restart()
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, Times(DriveGone, 2));
        w.Guard.Outcomes.Enqueue(PresenceOutcome.Returned);
        w.Guard.Outcomes.Enqueue(PresenceOutcome.Cancelled);
        await w.ReadAsync();

        var restarted = w.Fork();
        restarted.Drive.FailNextReads("b.mp3", Midway, DriveGone);
        await restarted.ReadAsync();

        Assert.Equal(ItemState.Unreadable, restarted.State("b.mp3"));
        Assert.False(restarted.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.True(restarted.WorkingFolderHoldsCopyOf("c.mp3"));
    }

    // @spec COPY-020
    [Fact]
    public async Task Keeps_the_drop_count_across_a_recopy_after_a_hash_mismatch()
    {
        var w = ThreeFiles();
        w.CorruptReadBack("b.mp3", copies: 1);
        var drops = 0;
        w.Drive.FailWhen = (path, offset, _) =>
        {
            if (path != "b.mp3" || offset < Midway)
            {
                return null;
            }

            // Two drops in the first copy, the third in the second.
            var allowed = w.Drive.CopiesStarted("b.mp3") == 1 ? 2 : 3;
            if (drops >= allowed)
            {
                return null;
            }

            drops++;
            return DriveGone;
        };

        await w.ReadAsync();

        Assert.Equal(3, drops);
        Assert.Equal(ItemState.Unreadable, w.State("b.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
    }

    // @spec COPY-058
    [Fact]
    public async Task Keeps_the_hash_mismatch_count_across_a_restart()
    {
        var w = ThreeFiles();
        w.CorruptReadBack("b.mp3", copies: 100);
        // Stop part way through the third copy, after two mismatches.
        w.Drive.FailWhen = (path, offset, _) =>
            path == "b.mp3" && offset >= Midway && w.Drive.CopiesStarted("b.mp3") == 3 ? MediaGone : null;
        w.Guard.Outcomes.Enqueue(PresenceOutcome.Superseded);
        await w.ReadAsync();
        Assert.Equal(3, w.Drive.CopiesStarted("b.mp3"));

        var restarted = w.Fork();
        restarted.CorruptReadBack("b.mp3", copies: 100);
        await restarted.ReadAsync();

        Assert.Equal(0, restarted.Drive.CopiesStarted("b.mp3"));
        Assert.Equal(ItemState.Unreadable, restarted.State("b.mp3"));
    }

    // @spec COPY-021
    [Theory]
    [InlineData(PresenceOutcome.Superseded, PartReadEnd.Superseded)]
    [InlineData(PresenceOutcome.Cancelled, PartReadEnd.Cancelled)]
    [InlineData(PresenceOutcome.GaveUp, PartReadEnd.GaveUp)]
    public async Task Stops_reading_and_keeps_its_work_when_the_guard_does_not_return_the_disc(
        PresenceOutcome outcome,
        PartReadEnd end)
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, MediaGone);
        w.Guard.Outcomes.Enqueue(outcome);

        var result = await w.ReadAsync();

        Assert.Equal(end, result.End);
        Assert.Equal(MediaGone, w.Drive.Reads[^1].Failure);
        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
        Assert.True(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.Contains(w.State("b.mp3"), new[] { ItemState.Pending, ItemState.Reading });
        Assert.Equal(ItemState.Pending, w.State("c.mp3"));
    }

    // @spec COPY-023
    [Fact]
    public async Task Reads_no_file_already_recorded_as_read_placed_or_unreadable()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.AddAudio("c.mp3");
        w.AddAudio("d.mp3");
        w.SeedRecord(path => path switch
        {
            "a.mp3" => ItemState.Read,
            "b.mp3" => ItemState.Placed,
            "c.mp3" => ItemState.Unreadable,
            _ => ItemState.Pending,
        });

        await w.ReadAsync();

        Assert.Equal(new[] { "d.mp3" }, w.Drive.PathsRead());
    }

    // @spec COPY-023
    [Fact]
    public async Task Continues_a_file_being_read_from_its_checkpoint()
    {
        var w = ThreeFiles();
        w.Drive.FailNextReads("b.mp3", Midway, DriveGone);
        w.Guard.Outcomes.Enqueue(PresenceOutcome.Superseded);
        await w.ReadAsync();
        var stoppedAt = w.Drive.Reads[^1].Offset;

        var later = w.Fork();
        await later.ReadAsync();

        Assert.Equal(new[] { "b.mp3", "c.mp3" }, later.Drive.PathsRead());
        Assert.Equal(stoppedAt, later.Drive.ReadsOf("b.mp3")[0].Offset);
        Assert.True(later.WorkingFolderHoldsCopyOf("b.mp3"));
    }
}
