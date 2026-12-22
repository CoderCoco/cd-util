using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Working files, reading order, the two Verify modes' basic shape and progress.</summary>
public class ReadingTests
{
    // @spec RIP-001
    [Fact]
    public async Task Stores_each_tracks_raw_audio_headerless_in_the_discs_working_folder()
    {
        var rig = new RipRig().Insert(verify: false, 60, 30);
        var hold = new TaskCompletionSource();
        rig.Flac.Gate = () => hold.Task;
        rig.Library.Gate = _ => hold.Task;

        await rig.Finish(rig.Read());

        Assert.Equal(Truth(0, 60), rig.Fs.ReadAllBytes(Pcm(1)));
        Assert.Equal(Truth(60, 30), rig.Fs.ReadAllBytes(Pcm(2)));
    }

    // @spec RIP-002
    [Fact]
    public async Task Writes_working_files_only_under_the_local_data_folder()
    {
        var rig = new RipRig().Insert(verify: true, 60, 30);

        await rig.ReadToEnd();

        var written = rig.Fs.Ops.Where(o => o.Kind is "OpenWrite" or "Write" or "Move").ToList();
        Assert.NotEmpty(written);
        Assert.All(written, o => Assert.StartsWith(FakeSystemInfo.Data + @"\", o.Path, StringComparison.OrdinalIgnoreCase));
    }

    // @spec RIP-003
    [Fact]
    public async Task Keeps_a_tracks_working_audio_until_both_of_its_files_are_placed()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        var hold = new TaskCompletionSource();
        rig.Library.Gate = r => r.Format == AudioFormat.Mp3 ? hold.Task : null;

        await rig.Finish(rig.Read());
        await rig.Settle();
        Assert.True(rig.Fs.FileExists(Pcm(1)));

        hold.SetResult();
        await rig.Until(() => !rig.Fs.FileExists(Pcm(1)), "the working audio to be deleted");
        Assert.False(rig.Fs.FileExists(State(1)));
        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Mp3));
        Assert.Equal(1, rig.Library.Placements(1, AudioFormat.Flac));
    }

    // @spec RIP-004
    [Fact]
    public async Task Deletes_the_discs_working_folder_once_it_is_empty()
    {
        var rig = new RipRig().Insert(verify: false, 60, 30);

        await rig.ReadToEnd();

        await rig.Until(() => !rig.Fs.DirectoryExists(DiscFolder), "the disc folder to be deleted");
    }

    // @spec RIP-010
    [Fact]
    public async Task Reads_tracks_one_at_a_time_in_track_number_order()
    {
        var rig = new RipRig().Insert(verify: true, 60, 60, 60);

        await rig.ReadToEnd();

        var tracksRead = rig.Drive.Reads.Select(r => r.Start / 60 + 1).ToList();
        // Every track read once in turn, then every track again.
        var turns = tracksRead.Where((t, i) => i == 0 || tracksRead[i - 1] != t).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 1, 2, 3 }, turns);
    }

    // @spec RIP-011
    [Fact]
    public async Task Reads_each_chunk_of_26_sectors_with_a_shorter_final_chunk()
    {
        var rig = new RipRig().Insert(verify: false, 60, 52);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { (0, 26), (26, 26), (52, 8), (60, 26), (86, 26) },
            rig.Drive.Reads.Select(r => (r.Start, r.Count)).ToArray());
    }

    // @spec RIP-014
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task Uses_the_Verify_mode_stored_with_the_disc_for_every_track(bool verify, int passes)
    {
        var rig = new RipRig().Insert(verify, 60, 60);

        await rig.ReadToEnd();

        Assert.All(Enumerable.Range(0, 120), s => Assert.Equal(passes, rig.Drive.SectorReadCount(s)));
        Assert.Equal(verify, rig.Record.Get(Disc)!.VerifyOn);
    }

    // @spec RIP-015
    [Fact]
    public async Task Does_not_read_again_tracks_already_read_placed_or_unreadable()
    {
        var rig = new RipRig().Tracks(52, 52, 52, 52);
        rig.PutRecord(false,
            Item(1, ItemState.Placed), Item(2, ItemState.Read), Item(3, ItemState.Unreadable), Item(4, ItemState.Pending));
        rig.Fs.Seed(Pcm(2), Truth(52, 52));

        await rig.Finish(rig.Read());

        Assert.NotEmpty(rig.Drive.Reads);
        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start >= 156, $"read at {r.Start}"));
    }

    // @spec RIP-020
    [Fact]
    public async Task With_Verify_on_reads_a_track_right_through_and_then_right_through_again()
    {
        var rig = new RipRig().Insert(verify: true, 78);

        await rig.ReadToEnd();

        Assert.Equal(new[] { 0, 26, 52, 0, 26, 52 }, rig.Drive.Reads.Select(r => r.Start).ToArray());
        Assert.Equal(Truth(0, 78), rig.Audio(1));
    }

    // @spec RIP-025
    [Fact]
    public async Task Marks_a_track_checked_when_the_second_pass_ends_with_no_region()
    {
        var rig = new RipRig().Insert(verify: true, 60);

        await rig.ReadToEnd();

        Assert.True(rig.ItemOf(1).Checked);
        Assert.Empty(rig.Regions(1));
    }

    // @spec RIP-030
    [Fact]
    public async Task With_Verify_off_reads_each_track_once()
    {
        var rig = new RipRig().Insert(verify: false, 78, 30);

        await rig.ReadToEnd();

        Assert.All(Enumerable.Range(0, 108), s => Assert.Equal(1, rig.Drive.SectorReadCount(s)));
        Assert.DoesNotContain(rig.Events.Progress, p => p.Pass == ReadPass.Second);
    }

    // @spec RIP-031
    [Fact]
    public async Task With_Verify_off_marks_every_track_it_reads_not_checked()
    {
        var rig = new RipRig().Insert(verify: false, 60, 60);

        await rig.ReadToEnd();

        Assert.False(rig.ItemOf(1).Checked);
        Assert.False(rig.ItemOf(2).Checked);
        Assert.Equal(ItemState.Placed, rig.ItemOf(1).State);
    }

    // @spec RIP-110
    [Fact]
    public async Task Reports_track_pass_and_percentage_while_reading()
    {
        var rig = new RipRig().Insert(verify: true, 260, 52);

        await rig.ReadToEnd();

        foreach (var track in new[] { 1, 2 })
            foreach (var pass in new[] { ReadPass.First, ReadPass.Second })
            {
                var percents = rig.Events.Progress.Where(p => p.Track == track && p.Pass == pass).Select(p => p.Percent).ToList();
                Assert.NotEmpty(percents);
                Assert.Equal(percents.OrderBy(p => p).ToList(), percents);
                Assert.All(percents, p => Assert.InRange(p, 0.0, 100.0));
                Assert.Equal(100.0, percents[^1], 3);
            }
        Assert.Contains(rig.Events.Progress, p => p.Track == 1 && p.Percent > 0 && p.Percent < 100);
    }
}
