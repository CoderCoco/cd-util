using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Spots where the passes differed and re-reading settled them.</summary>
public class RecoveredRegionTests
{
    // Long enough that 2 MB can be read from somewhere other than the chunk under test.
    private const int Long = 2000;
    private const int Bad = 540;
    private const int BadChunk = 520;

    private static readonly RecoveredRegion Stale = new(78, 26);

    private static IReadOnlyList<RecoveredRegion> Recovered(RipRig rig, int track = 1) => rig.ItemOf(track).RecoveredRegions;

    private static DiscItem WithStale(DiscItem item) => item with { RecoveredRegions = new[] { Stale } };

    // @spec RIP-161
    [Fact]
    public async Task Records_the_chunk_as_recovered_when_two_re_reads_agree()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 1);

        await rig.ReadToEnd();

        Assert.Equal(new RecoveredRegion(BadChunk, Chunk), Assert.Single(Recovered(rig)));
        Assert.Empty(rig.Regions(1));
    }

    // @spec RIP-161
    [Fact]
    public async Task Records_it_as_soon_as_the_spot_settles_while_the_track_is_still_being_read()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 1);
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start == 1560 && rig.Drive.SectorReadCount(1560) > 0 ? hold.Task : null;

        var reading = rig.Read();
        await rig.Until(() => Recovered(rig).Count > 0, "the recovered region");

        Assert.Equal(ItemState.Reading, rig.ItemOf(1).State);
        hold.SetResult();
        await rig.Finish(reading);
        Assert.Single(Recovered(rig));
    }

    // @spec RIP-161
    [Fact]
    public async Task Records_nothing_for_a_spot_that_never_settles()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad);

        await rig.ReadToEnd();

        Assert.Empty(Recovered(rig));
    }

    // @spec RIP-162
    [Fact]
    public async Task A_track_read_for_the_first_time_has_its_old_recovered_regions_cleared()
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(false, WithStale(Item(1, ItemState.Pending)));

        await rig.ReadToEnd();

        Assert.Empty(Recovered(rig));
    }

    // @spec RIP-162
    [Theory]
    [InlineData(ReadMode.RipAgain)]
    [InlineData(ReadMode.TryThoseAgain)]
    public async Task A_track_read_again_has_its_old_recovered_regions_cleared(ReadMode mode)
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(false, WithStale(Item(1, ItemState.Placed, new FlaggedRegion(FlaggedRegionKind.Unchecked, 26, 26, false))));

        await rig.ReadToEnd(rig.Context(mode));

        Assert.Empty(Recovered(rig));
    }

    // @spec RIP-161, RIP-162
    [Fact]
    public async Task A_track_read_again_keeps_the_regions_recovered_in_the_new_read()
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(true, WithStale(Item(1, ItemState.Placed)));
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 1);

        await rig.ReadToEnd(rig.Context(ReadMode.RipAgain));

        Assert.Equal(new RecoveredRegion(BadChunk, Chunk), Assert.Single(Recovered(rig)));
    }

    // @spec RIP-162
    [Fact]
    public async Task A_disc_started_over_has_its_old_recovered_regions_cleared()
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(false, WithStale(Item(1, ItemState.Read)));

        await rig.ReadToEnd(rig.Context(ReadMode.StartOver));

        Assert.Empty(Recovered(rig));
    }

    // @spec RIP-162
    [Fact]
    public async Task A_track_resumed_part_way_keeps_its_recovered_regions()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 1);
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start == 1560 && rig.Drive.SectorReadCount(1560) > 0 ? hold.Task : null;
        _ = rig.Read();
        await rig.Until(() => rig.Drive.SectorReadCount(1560) > 0 && Recovered(rig).Count > 0, "the second pass past the spot");
        // Long enough for a checkpoint past the spot to be written.
        await rig.Settle();

        var next = rig.Restart();
        await next.ReadToEnd();

        Assert.Equal(new RecoveredRegion(BadChunk, Chunk), Assert.Single(Recovered(next)));
    }
}
