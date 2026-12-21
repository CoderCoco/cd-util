using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Unreadable answers the drive takes 10 seconds or longer to give.</summary>
public class SlowFailureTests
{
    // Chunks of a track starting at sector 0: 2600..2625, 2626..2651, 2652..2677, ...
    private const int BadChunk = 2600;
    private const int Bad = 2620;
    private const int NextBad = 2640;

    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(10);

    // ---- helpers ----

    /// <summary>
    /// Reads the disc without the test moving the clock, so that the only time that passes is the time the
    /// scripted drive takes, and a read's duration is exact.
    /// </summary>
    private static async Task ReadOnSteadyClock(RipRig rig)
    {
        var context = rig.Context();
        await rig.Read(context).WaitAsync(TimeSpan.FromSeconds(60));
        for (var i = 0; context.PartCompleteReports == 0; i++)
        {
            Assert.True(i < 20_000, "Timed out waiting for part complete");
            await Task.Delay(1);
        }
    }

    private static void EveryFailureIsSlow(RipRig rig) => rig.Drive.UnreadableDuration = (_, _) => Slow;

    private static void FailSlowly(RipRig rig, params int[] sectors)
    {
        foreach (var s in sectors) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);
        EveryFailureIsSlow(rig);
    }

    private static int[] Range(int from, int to) => Enumerable.Range(from, to - from).ToArray();

    /// <summary>The sectors of track 1 that regions of one kind cover.</summary>
    private static int[] Covered(RipRig rig, FlaggedRegionKind kind)
        => rig.Regions(1).Where(r => r.Kind == kind).SelectMany(r => Enumerable.Range(r.StartSector, r.LengthSectors))
            .OrderBy(s => s).ToArray();

    private static void AssertNeverRead(RipRig rig, int from, int to)
        => Assert.DoesNotContain(rig.Drive.Reads, r => r.Overlaps(from, to - from));

    private static void AssertReadElsewhereBetween(RipRig rig, AudioRead first, AudioRead second)
        => Assert.Contains(rig.Drive.Reads, r => r.Seq > first.Seq && r.Seq < second.Seq && r.Succeeded && !r.Overlaps(BadChunk, Chunk));

    // ---- one further attempt ----

    // @spec RIP-126
    [Theory]
    [InlineData(10_000)]
    [InlineData(50_000)]
    public async Task A_slow_failure_gets_one_further_attempt_after_a_read_elsewhere_and_no_single_sector_reads(int milliseconds)
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.UnreadableDuration = (_, _) => TimeSpan.FromMilliseconds(milliseconds);

        await ReadOnSteadyClock(rig);

        var attempts = rig.ReadsCovering(Bad);
        Assert.Equal(2, attempts.Count);
        Assert.All(attempts, r => Assert.Equal((BadChunk, Chunk), (r.Start, r.Count)));
        AssertReadElsewhereBetween(rig, attempts[0], attempts[1]);
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Count == 1 && r.Overlaps(BadChunk, Chunk));
    }

    // @spec RIP-126
    [Fact]
    public async Task A_success_on_the_one_further_attempt_stores_the_audio_normally()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        var attempts = rig.ReadsCovering(Bad);
        Assert.Equal(2, attempts.Count);
        AssertReadElsewhereBetween(rig, attempts[0], attempts[1]);
        Assert.Empty(rig.Regions(1));
        Assert.Equal(Truth(0, 3900), rig.Audio(1));
    }

    // @spec RIP-126
    [Fact]
    public async Task A_slow_failure_after_quick_ones_leaves_only_one_further_attempt()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        var failures = 0;
        rig.Drive.UnreadableDuration = (_, _) => ++failures == 3 ? Slow : TimeSpan.Zero;

        await ReadOnSteadyClock(rig);

        Assert.Equal(4, rig.ReadsCovering(Bad).Count);
        Assert.Equal(Range(BadChunk, BadChunk + Chunk), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-126
    [Fact]
    public async Task A_slow_failure_on_the_8th_retry_still_gets_one_further_attempt()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        var failures = 0;
        rig.Drive.UnreadableDuration = (_, _) => ++failures == 9 ? Slow : TimeSpan.Zero;

        await ReadOnSteadyClock(rig);

        Assert.Equal(10, rig.ReadsCovering(Bad).Count);
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Count == 1 && r.Overlaps(BadChunk, Chunk));
        Assert.Equal(Range(BadChunk, BadChunk + Chunk), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // ---- giving a chunk up ----

    // @spec RIP-127
    [Fact]
    public async Task A_first_pass_chunk_given_up_is_stored_as_silence_and_one_unreadable_region()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        FailSlowly(rig, Bad);

        await ReadOnSteadyClock(rig);

        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, BadChunk, Chunk, false), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 3900, Range(BadChunk, BadChunk + Chunk)), rig.Audio(1));
        // The audio is declared unreadable only after a read elsewhere has succeeded since the failure.
        var last = rig.ReadsCovering(Bad)[^1];
        var next = rig.Drive.Reads.First(r => r.Seq > last.Seq);
        Assert.True(next.Succeeded && next.End <= BadChunk, $"the read after the last attempt was {next.Start}..{next.End}");
    }

    // @spec RIP-127
    [Fact]
    public async Task A_chunk_is_given_up_when_the_further_attempt_fails_quickly()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        var failures = 0;
        rig.Drive.UnreadableDuration = (_, _) => ++failures == 1 ? Slow : TimeSpan.Zero;

        await ReadOnSteadyClock(rig);

        Assert.Equal(2, rig.ReadsCovering(Bad).Count);
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, BadChunk, Chunk, false), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-128
    [Fact]
    public async Task A_second_pass_chunk_given_up_keeps_the_first_pass_audio_and_is_unchecked()
    {
        var rig = new RipRig().Insert(verify: true, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 2);
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        Assert.Equal(3, rig.ReadsCovering(Bad).Count); // one in the first pass, two in the second
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unchecked, BadChunk, Chunk, false), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 3900), rig.Audio(1));
    }

    // @spec RIP-026, RIP-128
    [Fact]
    public async Task Silence_that_fails_slowly_again_in_the_second_pass_is_left_after_two_attempts()
    {
        var rig = new RipRig().Insert(verify: true, 3900);
        FailSlowly(rig, Range(BadChunk, BadChunk + Chunk));

        await ReadOnSteadyClock(rig);

        var attempts = rig.Drive.Reads.Where(r => r.Overlaps(BadChunk, Chunk)).ToList();
        Assert.Equal(4, attempts.Count); // two in each pass
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, BadChunk, Chunk, false), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 3900, Range(BadChunk, BadChunk + Chunk)), rig.Audio(1));
    }

    // ---- skipping ----

    // @spec RIP-129
    [Fact]
    public async Task Two_chunks_given_up_in_a_row_skip_the_next_second_without_reading_it()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        FailSlowly(rig, Bad, NextBad);

        await ReadOnSteadyClock(rig);

        AssertNeverRead(rig, 2652, 2727);
        Assert.Contains(rig.Drive.Reads, r => r.Start == 2727 && r.Succeeded);
        Assert.Equal(Range(2600, 2727), Covered(rig, FlaggedRegionKind.Unreadable));
        Assert.Equal(Truth(0, 3900, Range(2600, 2727)), rig.Audio(1));
    }

    // @spec RIP-129
    [Fact]
    public async Task Two_chunks_given_up_with_a_good_chunk_between_them_do_not_skip()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        FailSlowly(rig, Bad, 2660); // chunks 2600 and 2652

        await ReadOnSteadyClock(rig);

        Assert.Equal(
            Range(2600, 2626).Concat(Range(2652, 2678)).ToArray(),
            Covered(rig, FlaggedRegionKind.Unreadable));
        Assert.Single(rig.ReadsCovering(2678));
    }

    // @spec RIP-129
    [Fact]
    public async Task A_skip_in_the_second_pass_keeps_the_first_pass_audio_and_is_unchecked()
    {
        var rig = new RipRig().Insert(verify: true, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 2);
        rig.Drive.FailSector(NextBad, DriveFailureKind.Unreadable, fromRead: 2);
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        // Read by the first pass, and not again.
        foreach (var sector in Range(2652, 2727)) Assert.Equal(1, rig.Drive.SectorReadCount(sector));
        Assert.Equal(Range(2600, 2727), Covered(rig, FlaggedRegionKind.Unchecked));
        Assert.Empty(Covered(rig, FlaggedRegionKind.Unreadable));
        Assert.Equal(Truth(0, 3900), rig.Audio(1));
    }

    // @spec RIP-130
    [Fact]
    public async Task Each_skip_followed_at_once_by_a_given_up_chunk_is_twice_as_long_up_to_30_seconds()
    {
        const int badTo = 9659;
        var rig = new RipRig().Insert(verify: false, 13_000);
        rig.Drive.Intercept = (start, count) =>
            start < badTo && BadChunk < start + count ? DriveFailureKind.Unreadable : null;
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        // Skips of 75 (after two chunks), then 150, 300, 600, 1200, 2250 and 2250 sectors.
        Assert.Equal(
            new[] { 2600, 2626, 2727, 2903, 3229, 3855, 5081, 7357, 9633 },
            rig.Drive.Reads.Where(r => !r.Succeeded).Select(r => r.Start).Distinct().ToArray());
        Assert.Contains(rig.Drive.Reads, r => r.Start == 11_909 && r.Succeeded);
        AssertNeverRead(rig, 9659, 11_909);
        Assert.Equal(Range(2600, 11_909), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-130
    [Fact]
    public async Task A_skip_for_slow_failures_never_passes_the_end_of_the_track()
    {
        var rig = new RipRig().Insert(verify: false, 2800, 520);
        rig.Drive.Intercept = (start, count) =>
            start < 2800 && BadChunk < start + count ? DriveFailureKind.Unreadable : null;
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        // 75 sectors from 2652, then chunk 2727, then 47 of the 150 sectors due.
        AssertNeverRead(rig, 2652, 2727);
        AssertNeverRead(rig, 2753, 2800);
        Assert.Equal(Range(2600, 2800), Covered(rig, FlaggedRegionKind.Unreadable));
        Assert.Equal(Truth(0, 2800, Range(2600, 2800)), rig.Audio(1));
        Assert.Equal(Truth(2800, 520), rig.Audio(2));
    }

    // @spec RIP-131
    [Fact]
    public async Task After_10_seconds_without_a_slow_failure_the_next_skip_is_1_second_again()
    {
        // The first skip ends at 2727; chunks 3507 and 3533 come after 780 clean sectors.
        var rig = new RipRig().Insert(verify: false, 4500);
        FailSlowly(rig, Bad, NextBad, 3510, 3540);

        await ReadOnSteadyClock(rig);

        Assert.Equal(
            Range(2600, 2727).Concat(Range(3507, 3634)).ToArray(),
            Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-131, RIP-135
    [Fact]
    public async Task Before_10_seconds_without_a_slow_failure_the_next_skip_is_still_doubled()
    {
        // The first skip ends at 2727; chunks 2779 and 2805 come after only 52 clean sectors.
        var rig = new RipRig().Insert(verify: false, 4500);
        FailSlowly(rig, Bad, NextBad, 2790, 2815);

        await ReadOnSteadyClock(rig);

        Assert.Equal(
            Range(2600, 2727).Concat(Range(2779, 2981)).ToArray(),
            Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-132
    [Theory]
    [InlineData(false, FlaggedRegionKind.Unreadable)]
    [InlineData(true, FlaggedRegionKind.Unchecked)]
    public async Task Regions_from_slow_failures_are_not_marked_skipped_for_drops(bool secondPass, FlaggedRegionKind kind)
    {
        var rig = new RipRig().Insert(verify: secondPass, 3900);
        var from = secondPass ? 2 : 1;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: from);
        rig.Drive.FailSector(NextBad, DriveFailureKind.Unreadable, fromRead: from);
        EveryFailureIsSlow(rig);

        await ReadOnSteadyClock(rig);

        Assert.Equal(Range(2600, 2727), Covered(rig, kind)); // both given-up chunks and the skip
        Assert.All(rig.Regions(1), r => Assert.False(r.SkippedForDrops));
    }

    // ---- quick failures and single sectors ----

    // @spec RIP-133
    [Fact]
    public async Task Failures_reported_in_under_10_seconds_keep_the_full_retry_and_single_sector_rules()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.UnreadableDuration = (_, _) => Slow - TimeSpan.FromMilliseconds(1);

        await ReadOnSteadyClock(rig);

        Assert.Equal(9, rig.Drive.Reads.Count(r => r.Start == BadChunk && r.Count == Chunk));
        Assert.Equal(2, rig.Drive.Reads.Count(r => r.Start == Bad && r.Count == 1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, Bad, 1, false), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-134
    [Fact]
    public async Task A_slow_single_sector_attempt_gives_up_that_sector_and_the_rest_of_the_chunk()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.UnreadableDuration = (_, count) => count == 1 ? Slow : TimeSpan.Zero;

        await ReadOnSteadyClock(rig);

        var slow = Assert.Single(rig.Drive.Reads, r => r.Start == Bad && r.Count == 1);
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Seq > slow.Seq && r.Overlaps(BadChunk, Chunk));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, Bad, 6, false), Assert.Single(rig.Regions(1)));
        Assert.Equal(Truth(0, 3900, Range(Bad, BadChunk + Chunk)), rig.Audio(1));
    }

    // @spec RIP-134
    [Fact]
    public async Task A_chunk_ended_by_a_slow_single_sector_attempt_counts_as_given_up()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.FailSector(NextBad, DriveFailureKind.Unreadable);
        // Chunk 2600 fails quickly until its sectors are read one at a time; chunk 2626 fails slowly at once.
        rig.Drive.UnreadableDuration = (start, count) => count == 1 || start == 2626 ? Slow : TimeSpan.Zero;

        await ReadOnSteadyClock(rig);

        AssertNeverRead(rig, 2652, 2727);
        Assert.Equal(Range(Bad, 2727), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // ---- what is kept, and what is separate ----

    /// <summary>
    /// Reads through a single drop at <paramref name="dropAt"/>. With a restart the app stops there and a new one
    /// carries on from disk; without, the drive comes back and the same read carries on.
    /// </summary>
    private static async Task<RipRig> ReadThroughADrop(int length, int dropAt, bool restart, params int[] bad)
    {
        var first = new RipRig().Insert(verify: false, length);
        FailSlowly(first, bad);
        first.Drive.FailSector(dropAt, DriveFailureKind.DriveGone, toRead: 1);
        if (!restart)
        {
            await first.ReadToEnd();
            Assert.Single(first.Guard.Waits);
            return first;
        }

        first.Guard.Outcomes.Enqueue(PresenceOutcome.GaveUp);
        await first.Finish(first.Read());
        var rig = first.Restart();
        FailSlowly(rig, bad);
        await ReadOnSteadyClock(rig);
        return rig;
    }

    // @spec RIP-136
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_count_of_chunks_given_up_in_a_row_is_kept_across_a_drop_and_a_restart(bool restart)
    {
        var rig = await ReadThroughADrop(3900, dropAt: 2630, restart, Bad, NextBad);

        Assert.Equal(Range(2600, 2727), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-136
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_length_of_the_last_skip_is_kept_across_a_drop_and_a_restart(bool restart)
    {
        var rig = await ReadThroughADrop(3900, dropAt: 2730, restart, Bad, NextBad, 2740);

        Assert.Equal(Range(2600, 2903), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-136
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_audio_passed_since_the_last_skip_is_kept_across_a_drop_and_a_restart(bool restart)
    {
        // 520 clean sectors before the drop and 260 after it: 10 seconds only if both are counted.
        var rig = await ReadThroughADrop(4500, dropAt: 3250, restart, Bad, NextBad, 3510, 3540);

        Assert.Equal(
            Range(2600, 2727).Concat(Range(3507, 3634)).ToArray(),
            Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-137
    [Fact]
    public async Task A_skip_for_slow_failures_is_not_lengthened_by_an_earlier_skip_for_drops()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        FailSlowly(rig, 860, 885); // chunks 855 and 881, straight after the skip for drops
        rig.Drive.Intercept = (start, count) => start <= 790 && 790 < start + count ? DriveFailureKind.DriveGone : null;

        await ReadOnSteadyClock(rig);

        Assert.Equal(Range(780, 982), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-137
    [Fact]
    public async Task A_skip_for_slow_failures_does_not_make_a_later_drop_skip()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        FailSlowly(rig, Bad, NextBad);
        rig.Drive.FailSector(2800, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        Assert.All(rig.Regions(1), r => Assert.False(r.SkippedForDrops));
        Assert.Equal(Range(2600, 2727), Covered(rig, FlaggedRegionKind.Unreadable));
    }

    // @spec RIP-138
    [Fact]
    public async Task Chunks_given_up_at_the_end_of_one_track_and_the_start_of_the_next_do_not_skip()
    {
        var rig = new RipRig().Insert(verify: false, 2626, 1300);
        FailSlowly(rig, Bad, 2630);

        await ReadOnSteadyClock(rig);

        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, 0, Chunk, false), Assert.Single(rig.Regions(2)));
    }

    // @spec RIP-138
    [Fact]
    public async Task The_first_skip_of_each_track_is_1_second()
    {
        var rig = new RipRig().Insert(verify: false, 2727, 1300);
        FailSlowly(rig, Bad, NextBad, 2730, 2760);

        await ReadOnSteadyClock(rig);

        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, 0, 127, false), Assert.Single(rig.Regions(2)));
    }
}
