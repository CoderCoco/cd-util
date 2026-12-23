using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>What the second read and the rounds say about each track's audio.</summary>
public class SecondReadReportTests
{
    private const int Length = 104;

    private static RipRig Rig() => new RipRig().Insert(true, Length, Length);

    // @spec RIP-249
    [Fact]
    public async Task Each_chunk_of_the_second_read_is_reported_with_the_spots_that_differ()
    {
        var rig = Rig();
        rig.Drive.VarySector(0, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        var second = rig.Events.Stages.Where(s => s.Stage == ReadStage.SecondRead).ToList();
        var first = second.First(s => s.SecondReads!.ContainsKey(1)).SecondReads![1];
        Assert.Equal(RipRig.Chunk, first.Sectors);
        Assert.Equal(0, Assert.Single(first.Unsettled).StartSector);
        Assert.All(second.Where(s => s.SecondReads!.ContainsKey(2)), s => Assert.Equal(Length, s.SecondReads![1].Sectors));
    }

    // @spec RIP-249
    [Fact]
    public async Task A_settled_spot_leaves_the_report_and_the_record()
    {
        var rig = Rig();
        rig.Drive.VarySector(0, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        Assert.Empty(rig.Events.Stages.Last(s => s.Stage == ReadStage.Rounds).SecondReads![1].Unsettled);
        Assert.Equal(Length, rig.ItemOf(1).SecondRead!.Sectors);
        Assert.Empty(rig.ItemOf(1).SecondRead!.Unsettled);
    }
}
