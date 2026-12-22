using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Reading an unfinished disc again from the beginning.</summary>
public class StartOverTests
{
    private const int DriveBest = 0xFFFF;

    // @spec RIP-149
    [Fact]
    public async Task Drops_the_queued_placing_and_deletes_the_working_files_and_checkpoints()
    {
        var rig = new RipRig().Insert(false, 260, 260);
        rig.System.LogicalProcessorCount = 2; // one worker, so the second track's job stays queued
        var hold = new TaskCompletionSource();
        rig.Library.Gate = _ => hold.Task;
        await rig.Finish(rig.Read());
        await rig.Settle();
        var stale = DiscFolder + @"\track09.state";
        rig.Fs.Seed(stale, new byte[] { 1 });

        var drive = new TaskCompletionSource();
        var asked = false;
        rig.Drive.Gate = (_, _) =>
        {
            asked = true;
            return drive.Task;
        };
        var again = rig.Read(rig.Context(ReadMode.StartOver));
        hold.SetResult(); // the placing already under way is waited for
        await rig.Until(() => asked, "reading to begin again");

        Assert.False(rig.Fs.FileExists(stale));
        Assert.False(rig.Fs.FileExists(Pcm(2)));
        drive.SetResult();
        await rig.Finish(again);
        await rig.Until(() => new[] { 1, 2 }.All(t => rig.ItemOf(t).State == ItemState.Placed), "both tracks to be placed");
        await rig.Settle();
        Assert.Equal(1, rig.Library.Placements(2, AudioFormat.Mp3));
    }

    // @spec RIP-150
    [Fact]
    public async Task Reads_every_audio_track_from_its_first_sector_whatever_was_recorded()
    {
        var rig = new RipRig().Tracks(260, 260, 260);
        rig.PutRecord(false, Item(1, ItemState.Placed), Item(2, ItemState.Unreadable), Item(3, ItemState.Reading));
        rig.Fs.Seed(Pcm(3), new byte[260 * Sector]);

        await rig.ReadToEnd(rig.Context(ReadMode.StartOver));

        Assert.All(Enumerable.Range(0, 780), s => Assert.Equal(1, rig.Drive.SectorReadCount(s)));
        Assert.All(new[] { 1, 2, 3 }, t => Assert.Equal(ItemState.Placed, rig.ItemOf(t).State));
        Assert.Equal(Truth(520, 260), rig.Audio(3));
    }

    // @spec RIP-150, SES-153
    [Fact]
    public async Task Replaces_the_library_files_of_both_formats_once_the_new_read_is_placed()
    {
        var rig = new RipRig().Tracks(260);
        rig.PutRecord(false, Item(1, ItemState.Pending) with
        {
            LibraryFiles = Item(1, ItemState.Placed).LibraryFiles,
            LibraryFilesOutdated = true,
        });

        await rig.ReadToEnd(rig.Context(ReadMode.StartOver));

        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Mp3));
        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Flac));
        Assert.False(rig.ItemOf(1).LibraryFilesOutdated);
    }

    // @spec SES-153
    [Fact]
    public async Task A_restart_still_replaces_outdated_files_of_a_track_read_but_not_placed()
    {
        var rig = new RipRig().Tracks(260);
        rig.PutRecord(false, Item(1, ItemState.Read) with
        {
            LibraryFiles = Item(1, ItemState.Placed).LibraryFiles,
            LibraryFilesOutdated = true,
        });
        rig.Fs.Seed(Pcm(1), Truth(0, 260));

        await rig.Pipeline.QueueUnplacedAsync(CancellationToken.None);
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "the track to be placed");

        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Mp3));
        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Flac));
        Assert.False(rig.ItemOf(1).LibraryFilesOutdated);
    }

    // @spec RIP-151
    [Fact]
    public async Task Asks_the_drive_to_return_to_its_own_speed_and_forgets_that_it_was_lowered()
    {
        var rig = new RipRig().Tracks(260, 260);
        rig.PutRecord(false, Item(1, ItemState.Pending), Item(2, ItemState.Reading));
        rig.Fs.Seed(Pcm(2), new byte[260 * Sector]);
        rig.Fs.Seed(State(2), System.Text.Encoding.UTF8.GetBytes("{\"NextSector\":130,\"SpeedReduced\":true}"));

        await rig.ReadToEnd(rig.Context(ReadMode.StartOver));

        // One return before reading, one as each track's pass starts, and nothing lower.
        Assert.Equal(new[] { DriveBest, DriveBest, DriveBest }, rig.Drive.SpeedRequests.Select(r => r.KbPerSec));
    }
}
