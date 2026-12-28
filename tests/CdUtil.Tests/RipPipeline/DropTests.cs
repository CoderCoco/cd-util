using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Drops, the presence guard and skipping after repeated drops.</summary>
public class DropTests
{
    // Track 1 starts at sector 0; chunk 780..806 lies inside the second 10-second stretch.
    private const int Bad = 790;
    private const int BadChunk = 780;

    private static void DropReadsTouching(RipRig rig, int from, int to)
        => rig.Drive.Intercept = (start, count) => start < to && from < start + count ? DriveFailureKind.DriveGone : null;

    private static int Skipped(RipRig rig, int track) => rig.Regions(track).Where(r => r.SkippedForDrops).Sum(r => r.LengthSectors);

    // @spec RIP-070
    [Theory]
    [InlineData(DriveFailureKind.DriveGone, WaitingReason.DriveDisconnected)]
    [InlineData(DriveFailureKind.MediaGone, WaitingReason.DiscRemoved)]
    [InlineData(DriveFailureKind.Unresponsive, WaitingReason.DriveNotResponding)]
    public async Task On_a_drop_checkpoints_says_what_it_is_waiting_for_and_waits_on_the_guard(DriveFailureKind kind, WaitingReason reason)
    {
        var rig = new RipRig().Insert(verify: false, 1560);
        rig.Drive.FailSector(Bad, kind, toRead: 1);

        await rig.ReadToEnd();

        var dropped = rig.ReadsCovering(Bad)[0];
        var wait = Assert.Single(rig.Guard.Waits);
        Assert.Contains(rig.Fs.Ops, o => o.Kind == "Move" && o.Path2 == State(1) && o.Seq > dropped.Seq && o.Seq < wait);
        var paused = Assert.Single(rig.Events.Of("Paused"));
        Assert.Equal(reason, paused.Data);
        Assert.True(paused.Seq > dropped.Seq && paused.Seq < wait);
    }

    // @spec RIP-071
    [Fact]
    public async Task A_drop_does_not_flag_the_track()
    {
        var rig = new RipRig().Insert(verify: true, 1560);
        rig.Drive.FailSector(Bad, DriveFailureKind.MediaGone, toRead: 2);

        await rig.ReadToEnd();

        Assert.Empty(rig.Regions(1));
        Assert.Empty(rig.Events.Of("Flagged"));
        Assert.True(rig.ItemOf(1).Checked);
    }

    // @spec RIP-071
    [Fact]
    public async Task A_drop_does_not_count_toward_the_retry_limit()
    {
        var rig = new RipRig().Insert(verify: false, 1560);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 4);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, fromRead: 5, toRead: 6);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 7, toRead: 10);

        await rig.ReadToEnd();

        // 8 unreadable answers are one read and 7 retries; the 8th retry reads the whole chunk.
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Count == 1 && r.Covers(Bad));
        Assert.Empty(rig.Regions(1));
        Assert.Equal(Truth(0, 1560), rig.Audio(1));
    }

    // @spec RIP-072
    [Fact]
    public async Task Continues_from_the_checkpoint_when_the_drive_returns()
    {
        var rig = new RipRig().Insert(verify: false, 1560);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        var wait = Assert.Single(rig.Guard.Waits);
        Assert.Equal(BadChunk, rig.Drive.Reads.First(r => r.Seq > wait).Start);
        Assert.Contains(rig.Events.Of("Resumed"), e => e.Seq > wait);
        Assert.Equal(Truth(0, 1560), rig.Audio(1));
    }

    // @spec RIP-073
    [Theory]
    [InlineData(PresenceOutcome.Superseded, PartReadEnd.Superseded)]
    [InlineData(PresenceOutcome.Cancelled, PartReadEnd.Cancelled)]
    [InlineData(PresenceOutcome.GaveUp, PartReadEnd.GaveUp)]
    public async Task Stops_with_checkpoint_and_working_files_kept_when_the_guard_does_not_return(PresenceOutcome outcome, PartReadEnd end)
    {
        var rig = new RipRig().Insert(verify: false, 1560, 52);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone);
        rig.Guard.Outcomes.Enqueue(outcome);

        var result = await rig.Finish(rig.Read());

        Assert.Equal(end, result.End);
        Assert.True(rig.Fs.FileExists(Pcm(1)));
        Assert.True(rig.Fs.FileExists(State(1)));
        Assert.True(rig.Drive.Reads[^1].Seq < rig.Guard.Waits[0]);
    }

    // @spec RIP-074
    [Fact]
    public async Task Keeps_drop_counts_across_a_restart()
    {
        var first = new RipRig().Insert(verify: false, 1560);
        first.Drive.FailSector(Bad, DriveFailureKind.DriveGone);
        first.Guard.Outcomes.Enqueue(PresenceOutcome.Returned);
        first.Guard.Outcomes.Enqueue(PresenceOutcome.GaveUp);
        await first.Finish(first.Read());

        var rig = first.Restart();
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone);
        await rig.ReadToEnd();

        Assert.Single(rig.Guard.Waits);
        Assert.Equal(75, Skipped(rig, 1));
    }

    // @spec RIP-074
    [Fact]
    public async Task Measures_the_10_second_stretches_from_the_start_of_the_disc()
    {
        // Track 2 starts at sector 700. Sectors 700..726 are in the disc's first stretch and
        // sector 1570 in its third; measured from the track's start they would be neighbours.
        var rig = new RipRig().Insert(verify: false, 700, 1300);
        rig.Drive.FailSector(705, DriveFailureKind.DriveGone, toRead: 2);
        rig.Drive.FailSector(1570, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(3, rig.Guard.Waits.Count);
        Assert.Empty(rig.Regions(2));
        Assert.Equal(Truth(700, 1300), rig.Audio(2));
    }

    // @spec RIP-075
    [Fact]
    public async Task Skips_1_second_after_3_drops_in_one_stretch()
    {
        var rig = new RipRig().Insert(verify: false, 2600);
        DropReadsTouching(rig, Bad, Bad + 1);

        await rig.ReadToEnd();

        Assert.Equal(3, rig.Guard.Waits.Count);
        var region = Assert.Single(rig.Regions(1));
        Assert.Equal((BadChunk, 75, true), (region.StartSector, region.LengthSectors, region.SkippedForDrops));
        Assert.Equal(BadChunk + 75, rig.Drive.Reads.First(r => r.Seq > rig.Guard.Waits[2]).Start);
    }

    // @spec RIP-075
    [Fact]
    public async Task Skips_when_the_3_drops_are_split_between_neighbouring_stretches()
    {
        var rig = new RipRig().Insert(verify: false, 2600);
        rig.Drive.FailSector(710, DriveFailureKind.DriveGone, toRead: 2); // first stretch
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, toRead: 1); // second stretch

        await rig.ReadToEnd();

        Assert.Equal(3, rig.Guard.Waits.Count);
        Assert.Equal(75, Skipped(rig, 1));
    }

    // @spec RIP-075
    [Fact]
    public async Task Sets_the_drop_counts_back_to_zero_when_it_skips()
    {
        var rig = new RipRig().Insert(verify: false, 2600);
        DropReadsTouching(rig, Bad, Bad + 1);
        var interrupted = 0;
        rig.Guard.OnWait = () =>
        {
            // After the skip and 10 clean seconds, two drops in the neighbouring stretch.
            if (rig.Guard.Waits.Count != 3) return;
            rig.Drive.Intercept = (start, count) =>
                start <= 1700 && 1700 < start + count && interrupted < 2 && ++interrupted > 0 ? DriveFailureKind.DriveGone
                : start <= Bad && Bad < start + count ? DriveFailureKind.DriveGone
                : null;
        };

        await rig.ReadToEnd();

        Assert.Equal(5, rig.Guard.Waits.Count);
        Assert.Equal(75, Skipped(rig, 1));
    }

    // @spec RIP-069
    [Fact]
    public async Task Never_skips_past_the_end_of_the_track_being_read()
    {
        var rig = new RipRig().Insert(verify: false, 806, 520);
        DropReadsTouching(rig, Bad, Bad + 1); // the chunk 780..806 is the track's last 26 sectors

        await rig.ReadToEnd();

        var region = Assert.Single(rig.Regions(1));
        Assert.Equal((BadChunk, 26), (region.StartSector, region.LengthSectors));
        Assert.Equal(806 * Sector, rig.Audio(1).Length);
        Assert.Equal(Truth(806, 520), rig.Audio(2));
    }

    // @spec RIP-076
    [Fact]
    public async Task A_skip_in_the_first_pass_stores_silence_and_an_unreadable_region()
    {
        var rig = new RipRig().Insert(verify: false, 2600);
        DropReadsTouching(rig, Bad, Bad + 1);

        await rig.ReadToEnd();

        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, BadChunk, 75, true, Stalled: true), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 2600, Enumerable.Range(BadChunk, 75).ToArray()), rig.Audio(1));
    }

    // @spec RIP-077
    [Fact]
    public async Task A_skip_in_the_second_pass_keeps_the_first_pass_audio_and_records_it_unchecked()
    {
        var rig = new RipRig().Insert(verify: true, 2600);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, fromRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unchecked, BadChunk, 75, true, Stalled: true), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 2600), rig.Audio(1));
    }

    // @spec RIP-078
    [Theory]
    [InlineData(BadChunk + 80, 4, 75 + 150)]
    [InlineData(BadChunk + 230, 5, 75 + 150 + 300)]
    public async Task Each_further_drop_before_10_clean_seconds_skips_twice_as_much_at_once(int badTo, int drops, int skipped)
    {
        var rig = new RipRig().Insert(verify: false, 2600);
        DropReadsTouching(rig, Bad, badTo);

        await rig.ReadToEnd();

        Assert.Equal(drops, rig.Guard.Waits.Count);
        Assert.Equal(skipped, Skipped(rig, 1));
    }

    // @spec RIP-079
    [Fact]
    public async Task After_10_clean_seconds_the_next_skip_needs_3_drops_and_is_1_second_again()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.Intercept = (start, count) =>
            (start <= Bad && Bad < start + count) || (start <= 2000 && 2000 < start + count) ? DriveFailureKind.DriveGone : null;

        await rig.ReadToEnd();

        Assert.Equal(6, rig.Guard.Waits.Count);
        Assert.Equal(150, Skipped(rig, 1));
        Assert.All(rig.Regions(1), r => Assert.Equal(75, r.LengthSectors));
    }
}
