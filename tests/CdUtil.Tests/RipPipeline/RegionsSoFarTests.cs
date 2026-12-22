using CdUtil.Core.Contracts;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>What a read under way has set aside, before it becomes the track's flagged regions.</summary>
public class RegionsSoFarTests
{
    // Long enough that 2 MB can be read from somewhere other than the chunk under test.
    private const int Long = 2000;
    private const int Bad = 540;
    private const int BadChunk = 520;

    private static readonly FlaggedRegion Voted = new(FlaggedRegionKind.Disagreement, BadChunk, Chunk, false, 10);
    private static readonly FlaggedRegion Old = new(FlaggedRegionKind.Unchecked, 26, 26, false);

    private static IReadOnlyList<FlaggedRegion>? SoFar(RipRig rig) => rig.ItemOf(1).RegionsSoFar;

    /// <summary>Holds the read in the second pass, well past the bad chunk, until released.</summary>
    private static TaskCompletionSource HoldPastTheSpot(RipRig rig)
    {
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start == 1560 && rig.Drive.SectorReadCount(1560) > 0 ? hold.Task : null;
        return hold;
    }

    // @spec RIP-192
    [Fact]
    public async Task A_voted_chunk_is_recorded_while_its_track_is_still_being_read()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad);
        var hold = HoldPastTheSpot(rig);

        var reading = rig.Read();
        await rig.Until(() => rig.Drive.SectorReadCount(1560) > 0, "the second pass past the spot");
        await rig.Settle();

        Assert.Equal(new[] { Voted }, SoFar(rig));
        Assert.Empty(rig.Regions(1));
        Assert.Equal(ItemState.Reading, rig.ItemOf(1).State);
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-192
    [Fact]
    public async Task Silence_that_the_second_pass_recovers_is_taken_out_again()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        // Unreadable through the first pass, delivered afterwards.
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 13);
        var hold = HoldPastTheSpot(rig);

        var reading = rig.Read();
        await rig.Until(() => rig.Drive.SectorReadCount(1560) > 0, "the second pass past the spot");
        await rig.Settle();

        Assert.NotNull(SoFar(rig));
        Assert.DoesNotContain(SoFar(rig)!, r => r.Kind == FlaggedRegionKind.Unreadable);
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-193
    [Fact]
    public async Task A_resumed_read_takes_them_from_its_checkpoint()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad);
        HoldPastTheSpot(rig);
        _ = rig.Read();
        await rig.Until(() => rig.Drive.SectorReadCount(1560) > 0, "the second pass past the spot");
        await rig.Settle();

        var next = rig.Restart();
        // The record can be behind the checkpoint, or hold something the checkpoint does not.
        next.Record.Put(next.Record.Get(Disc)! with
        {
            Parts = next.Record.Get(Disc)!.Parts
                .Select(p => p with { Items = p.Items.Select(i => i with { RegionsSoFar = new[] { Old } }).ToList() })
                .ToList(),
        });
        next.Drive.VarySector(Bad);
        var hold = HoldPastTheSpot(next);
        var reading = next.Read();
        await next.Until(() => next.Drive.Reads.Count > 0, "the resumed read");
        await next.Settle();

        Assert.Equal(new[] { Voted }, SoFar(next));
        hold.SetResult();
        await next.Finish(reading);
    }

    // @spec RIP-194
    [Theory]
    [InlineData(ReadMode.RipAgain)]
    [InlineData(ReadMode.TryThoseAgain)]
    public async Task A_new_read_of_a_flagged_track_starts_with_none(ReadMode mode)
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(true, Item(1, ItemState.Placed, Old));
        var hold = HoldPastTheSpot(rig);

        var reading = rig.Read(rig.Context(mode));
        await rig.Until(() => rig.Drive.SectorReadCount(1560) > 0, "the second pass");
        await rig.Settle();

        Assert.NotNull(SoFar(rig));
        Assert.Empty(SoFar(rig)!);
        Assert.Equal(new[] { Old }, rig.Regions(1));
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-195
    [Fact]
    public async Task They_become_the_flagged_regions_when_a_first_read_ends()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Voted }, rig.Regions(1));
        Assert.Null(SoFar(rig));
    }

    // @spec RIP-195
    [Theory]
    [InlineData(ReadMode.RipAgain)]
    [InlineData(ReadMode.TryThoseAgain)]
    public async Task They_are_gone_once_a_new_read_has_been_placed_or_dropped(ReadMode mode)
    {
        var rig = new RipRig().Tracks(Long);
        rig.PutRecord(true, Item(1, ItemState.Placed, Old));
        // Worse than before, so trying again keeps the old files.
        rig.Drive.VarySector(Bad);
        rig.Drive.VarySector(Bad + Chunk);

        await rig.ReadToEnd(rig.Context(mode));
        await rig.Settle();

        Assert.Null(SoFar(rig));
    }
}
