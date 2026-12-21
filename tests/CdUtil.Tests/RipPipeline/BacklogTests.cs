using CdUtil.Core.Contracts;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The backlog and free-space limits.</summary>
public class BacklogTests
{
    private const long GB = 1_000_000_000;

    private static string PcmOf(DiscIdentity disc, int track) => $@"{Fakes.FakeSystemInfo.Data}\work\{disc.Value}\track{track:00}.pcm";

    /// <summary>A disc with working audio of this size waiting in this state.</summary>
    private static void Backlog(RipRig rig, string disc, long bytes, ItemState state = ItemState.Read)
    {
        var id = new DiscIdentity(disc);
        rig.PutRecord(id, false, Item(1, state));
        rig.Fs.SeedSparse(PcmOf(id, 1), bytes);
    }

    private static Task Wait(RipRig rig) => rig.Working.WaitUntilReadingMayProceedAsync(Disc, CancellationToken.None);

    // @spec RIP-100
    [Fact]
    public async Task Pauses_reading_while_waiting_working_files_across_discs_exceed_4_GB()
    {
        var rig = new RipRig();
        Backlog(rig, "one", 5 * GB / 2);
        Backlog(rig, "two", 5 * GB / 2);

        var waiting = Wait(rig);
        await rig.Settle();

        Assert.False(waiting.IsCompleted);
        Assert.Equal(WaitingReason.WaitingForEncoding, Assert.Single(rig.Events.PauseReasons));
    }

    // @spec RIP-100
    [Fact]
    public async Task Does_not_pause_while_the_backlog_is_within_4_GB()
    {
        var rig = new RipRig();
        Backlog(rig, "one", 7 * GB / 2);

        await rig.Finish(Wait(rig));

        Assert.Empty(rig.Events.PauseReasons);
    }

    // @spec RIP-100
    [Fact]
    public async Task Reads_nothing_from_the_drive_while_the_backlog_is_over_the_limit()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        Backlog(rig, "other", 5 * GB);

        var reading = rig.Read();
        await rig.Settle();
        Assert.Empty(rig.Drive.Reads);
        Assert.Contains(WaitingReason.WaitingForEncoding, rig.Events.PauseReasons);

        rig.Fs.DeleteFile(PcmOf(new DiscIdentity("other"), 1));
        rig.PutRecord(new DiscIdentity("other"), false, Item(1, ItemState.Placed));
        await rig.Finish(reading);
        Assert.NotEmpty(rig.Drive.Reads);
    }

    // @spec RIP-101
    [Fact]
    public async Task Leaves_failed_tracks_audio_out_of_the_backlog()
    {
        var rig = new RipRig();
        Backlog(rig, "failed", 5 * GB, ItemState.Failed);

        await rig.Finish(Wait(rig));

        Assert.Empty(rig.Events.PauseReasons);
    }

    // @spec RIP-101
    [Fact]
    public async Task Leaves_audio_held_for_the_save_folder_out_of_the_backlog()
    {
        var rig = new RipRig();
        Backlog(rig, "held", 5 * GB);
        rig.Working.SetHeld(new ItemRef(new DiscIdentity("held"), PartKind.AudioTracks, 1, null), true);

        await rig.Finish(Wait(rig));

        Assert.Empty(rig.Events.PauseReasons);
    }

    // @spec RIP-102
    [Fact]
    public async Task Pauses_reading_while_local_free_space_is_under_2_GB()
    {
        var rig = new RipRig();
        rig.Fs.SetFreeBytes('C', 1 * GB);

        var waiting = Wait(rig);
        await rig.Settle();

        Assert.False(waiting.IsCompleted);
        Assert.Equal(WaitingReason.LocalDiskNearlyFull, Assert.Single(rig.Events.PauseReasons));
    }

    // @spec RIP-103
    [Fact]
    public async Task Resumes_by_itself_once_both_limits_are_met_again()
    {
        var rig = new RipRig();
        rig.Fs.SetFreeBytes('C', 1 * GB);
        Backlog(rig, "one", 5 * GB);
        var waiting = Wait(rig);
        await rig.Settle();

        rig.Fs.SetFreeBytes('C', 3 * GB);
        rig.Fs.RaiseVolumesChanged();
        await rig.Settle();
        Assert.False(waiting.IsCompleted);

        rig.Fs.DeleteFile(PcmOf(new DiscIdentity("one"), 1));
        rig.PutRecord(new DiscIdentity("one"), false, Item(1, ItemState.Placed));
        await rig.Finish(waiting);

        Assert.NotEmpty(rig.Events.Of("Resumed"));
    }
}
