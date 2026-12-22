using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Chunks the drive delivered only after calling them unreadable, and the stricter check of them.</summary>
public class HardToReadRegionTests
{
    // Long enough that 2 MB can be read from somewhere other than the chunk under test.
    private const int Long = 2000;
    private const int Bad = 540;
    private const int BadChunk = 520;

    private static readonly HardToReadRegion Stale = new(78, 26);
    private static readonly HardToReadRegion Hard = new(BadChunk, Chunk);

    private static IReadOnlyList<HardToReadRegion> HardOf(RipRig rig, int track = 1) => rig.ItemOf(track).HardToReadRegions;

    private static DiscItem WithStale(DiscItem item) => item with { HardToReadRegions = new[] { Stale } };

    /// <summary>The first read of the bad sector is unreadable; every later one succeeds.</summary>
    private static RipRig HardAtFirst(bool verify = true)
    {
        var rig = new RipRig().Insert(verify, Long);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);
        return rig;
    }

    private static int ReadsOfBad(RipRig rig) => rig.Drive.SectorReadCount(Bad);

    // @spec RIP-170
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_first_pass_chunk_read_after_being_unreadable_is_recorded_as_hard_to_read(bool verify)
    {
        var rig = HardAtFirst(verify);

        await rig.ReadToEnd();

        Assert.Equal(Hard, Assert.Single(HardOf(rig)));
        Assert.Empty(rig.Regions(1));
    }

    // @spec RIP-170
    [Fact]
    public async Task A_chunk_got_whole_only_sector_by_sector_is_hard_to_read()
    {
        var rig = new RipRig().Insert(verify: false, Long);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 9);

        await rig.ReadToEnd();

        Assert.Equal(Hard, Assert.Single(HardOf(rig)));
    }

    // @spec RIP-170, RIP-183
    [Fact]
    public async Task A_chunk_never_read_whole_is_hard_to_read_only_where_its_sectors_were_delivered()
    {
        var rig = new RipRig().Insert(verify: false, Long);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { new HardToReadRegion(BadChunk, Bad - BadChunk), new HardToReadRegion(Bad + 1, BadChunk + Chunk - Bad - 1) },
            HardOf(rig));
        var silent = Assert.Single(rig.Regions(1));
        Assert.Equal((FlaggedRegionKind.Unreadable, Bad, 1), (silent.Kind, silent.StartSector, silent.LengthSectors));
    }

    // @spec RIP-183, RIP-172
    [Fact]
    public async Task The_delivered_sectors_around_a_silent_one_are_checked_three_times()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // Each run is read by the second pass and once more, to make three with the stored copy.
        Assert.Equal(2, rig.Drive.Reads.Count(r => r.Start == BadChunk && r.Count == Bad - BadChunk));
        Assert.Equal(2, rig.Drive.Reads.Count(r => r.Start == Bad + 1 && r.Count == BadChunk + Chunk - Bad - 1));
    }

    // @spec RIP-170
    [Fact]
    public async Task A_chunk_that_is_unreadable_only_in_the_second_pass_is_not_recorded()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        Assert.Empty(HardOf(rig));
    }

    // @spec RIP-171
    [Theory]
    [InlineData(ReadMode.Normal, ItemState.Pending)]
    [InlineData(ReadMode.RipAgain, ItemState.Placed)]
    [InlineData(ReadMode.StartOver, ItemState.Read)]
    public async Task A_track_read_from_its_first_sector_has_its_old_hard_regions_cleared(ReadMode mode, ItemState state)
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(false, WithStale(Item(1, state)));

        await rig.ReadToEnd(rig.Context(mode));

        Assert.Empty(HardOf(rig));
    }

    // @spec RIP-172, RIP-173
    [Fact]
    public async Task A_hard_chunk_needs_a_third_identical_read_even_when_the_passes_agree()
    {
        var rig = HardAtFirst();

        await rig.ReadToEnd();

        // Unreadable, read at last, the second pass, and one re-read.
        Assert.Equal(4, ReadsOfBad(rig));
        Assert.Empty(rig.ItemOf(1).RecoveredRegions);
        Assert.Empty(rig.Regions(1));
        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.DoesNotContain(rig.Events.Activities, a => a.Kind is ActivityKind.PassesDiffer or ActivityKind.SpotSettled);
    }

    // @spec RIP-172
    [Fact]
    public async Task A_chunk_clear_of_hard_regions_still_needs_only_two()
    {
        var rig = HardAtFirst();

        await rig.ReadToEnd();

        // Far enough on that no read from elsewhere reaches it.
        Assert.Equal(2, rig.Drive.SectorReadCount(1900));
    }

    // @spec RIP-172
    [Fact]
    public async Task At_least_2_MB_is_read_elsewhere_before_the_re_read_of_a_hard_chunk()
    {
        var rig = HardAtFirst();

        await rig.ReadToEnd();

        var mine = rig.ReadsCovering(Bad);
        var between = rig.Drive.Reads.Where(r => r.Index > mine[^2].Index && r.Index < mine[^1].Index);
        Assert.True(between.Sum(r => (long)r.Count * Sector) >= 2_000_000);
    }

    // @spec RIP-172, RIP-173
    [Fact]
    public async Task Two_identical_reads_of_a_hard_chunk_do_not_settle_a_difference()
    {
        var rig = HardAtFirst();
        // What the first pass stored is wrong; the second pass and the first re-read agree on the truth.
        rig.Drive.VarySectorOnRead(Bad, 2, 1);

        await rig.ReadToEnd();

        // Unreadable, stored (wrong), second pass, and two re-reads.
        Assert.Equal(5, ReadsOfBad(rig));
        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Equal(new RecoveredRegion(BadChunk, Chunk), Assert.Single(rig.ItemOf(1).RecoveredRegions));
    }

    // @spec RIP-172, RIP-173
    [Fact]
    public async Task A_re_read_that_differs_makes_the_spot_recovered_once_three_agree()
    {
        var rig = HardAtFirst();
        rig.Drive.VarySectorOnRead(Bad, 4, 1);

        await rig.ReadToEnd();

        Assert.Equal(5, ReadsOfBad(rig));
        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Equal(new RecoveredRegion(BadChunk, Chunk), Assert.Single(rig.ItemOf(1).RecoveredRegions));
        Assert.Contains(rig.Events.Activities, a => a.Kind == ActivityKind.PassesDiffer);
        Assert.Contains(rig.Events.Activities, a => a.Kind == ActivityKind.SpotSettled);
    }

    // @spec RIP-172
    [Fact]
    public async Task A_hard_chunk_whose_reads_never_agree_three_times_is_voted_on()
    {
        var rig = HardAtFirst();
        // The stored copy is true; every later read differs from every other.
        rig.Drive.VarySector(Bad, fromRead: 3);

        await rig.ReadToEnd();

        var region = Assert.Single(rig.Regions(1));
        // The stored copy, the second-pass read and 8 re-reads.
        Assert.Equal((FlaggedRegionKind.Disagreement, BadChunk, Chunk, 10), (region.Kind, region.StartSector, region.LengthSectors, region.VotedReads));
    }

    // @spec RIP-171, RIP-172
    [Fact]
    public async Task A_hard_region_survives_a_restart_and_is_still_checked_three_times()
    {
        var rig = HardAtFirst();
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start == 1560 && rig.Drive.SectorReadCount(1560) == 0 ? hold.Task : null;
        _ = rig.Read();
        await rig.Until(() => HardOf(rig).Count > 0 && rig.Drive.SectorReadCount(1534) > 0, "the first pass past the spot");
        await rig.Settle();

        var next = rig.Restart();
        await next.ReadToEnd();

        Assert.Equal(Hard, Assert.Single(HardOf(next)));
        // The second pass and one re-read.
        Assert.Equal(2, next.Drive.SectorReadCount(Bad));
    }
}
