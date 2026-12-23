using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>A differing spot is re-read with a run-up to it, and a little past it.</summary>
public class RunUpTests
{
    private const int Spot = 520; // the chunk holding sector Bad
    private const int Bad = 540;
    private const int After = Spot + 26;
    private static readonly int[] Leads = { 8, 26, 45, 60, 75, 8, 26, 45 };
    private static readonly int[] Tails = { 8, 14, 20, 26, 8, 14, 20, 26 };

    /// <summary>A spot whose eight re-reads all differ.</summary>
    private static RipRig Rig()
    {
        var rig = new RipRig().Insert(verify: true, 2000);
        rig.Drive.VarySector(Bad, fromRead: 2);
        return rig;
    }

    /// <summary>Where each re-read of a chunk is among the reads.</summary>
    private static List<int> ReReads(RipRig rig, int start)
        => rig.Drive.Reads.Select((r, i) => (r, i)).Where(x => x.r.Start == start && x.r.Count == 26)
            .Skip(2).Select(x => x.i).ToList();

    private static bool ReadPast(RipRig rig, int target)
        => target + 1 < rig.Drive.Reads.Count && rig.Drive.Reads[target + 1].Start == After;

    // @spec RIP-246
    [Fact]
    public async Task Each_re_read_has_its_own_run_up_and_reads_a_little_past_the_spot()
    {
        var rig = Rig();
        // What the run-up reads differently from what was stored is not kept.
        rig.Drive.VarySector(Spot - 1, fromRead: 3);

        await rig.ReadToEnd();

        var targets = ReReads(rig, Spot);
        Assert.Equal(8, targets.Count);
        for (var n = 0; n < 8; n++)
        {
            var lead = Leads[n];
            var pieces = (lead + 25) / 26;
            var before = rig.Drive.Reads.Skip(targets[n] - pieces).Take(pieces).ToList();
            Assert.Equal(Enumerable.Range(0, pieces).Select(p => (Spot - lead + p * 26, Math.Min(26, lead - p * 26))),
                before.Select(r => (r.Start, r.Count)));
            var after = rig.Drive.Reads[targets[n] + 1];
            Assert.Equal((After, Tails[n]), (after.Start, after.Count));
        }
        Assert.Equal(SectorOf(Truth(0, 2000), Spot - 1), SectorOf(rig.Audio(1), Spot - 1));
        Assert.Equal(SectorOf(Truth(0, 2000), After), SectorOf(rig.Audio(1), After));
    }

    // @spec RIP-247
    [Fact]
    public async Task The_run_up_stops_at_the_start_of_the_track()
    {
        var rig = new RipRig().Insert(verify: true, 2000);
        rig.Drive.VarySector(0, fromRead: 2);

        await rig.ReadToEnd();

        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start >= 0 && r.Succeeded));
        Assert.Equal(26, rig.Drive.Reads[ReReads(rig, 0)[0] + 1].Start);
    }

    // @spec RIP-247, RIP-248
    [Fact]
    public async Task A_spot_that_was_hard_to_read_is_read_alone()
    {
        var rig = new RipRig().Insert(verify: true, 2000);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);
        rig.Drive.VarySector(Bad, fromRead: 3);

        await rig.ReadToEnd();

        var targets = ReReads(rig, Spot);
        Assert.NotEmpty(targets);
        Assert.Equal(Array.Empty<int>(), targets.Skip(1).Select((t, i) => ReadPast(rig, t) ? i : -1).Where(i => i >= 0));
    }

    // @spec RIP-248
    [Theory]
    [InlineData(DriveFailureKind.Unreadable)]
    [InlineData(DriveFailureKind.DriveGone)]
    public async Task A_spot_whose_run_up_fails_is_read_alone_afterwards(DriveFailureKind kind)
    {
        var rig = Rig();
        var failed = 0;
        rig.Drive.Intercept = (start, count) => (start, count) == (Spot - 8, 8) && failed++ == 0 ? kind : null;

        await rig.ReadToEnd();

        Assert.Equal(1, failed);
        var targets = ReReads(rig, Spot);
        Assert.NotEmpty(targets);
        Assert.Equal(Array.Empty<int>(), targets.Skip(1).Select((t, i) => ReadPast(rig, t) ? i : -1).Where(i => i >= 0));
    }
}
