using CdUtil.Core.Contracts;
using CdUtil.Tests.HeavyWork.Fakes;

namespace CdUtil.Tests.RipPipeline;

public class HeavyWorkWiringTests
{
    // @spec HEAVY-001, HEAVY-002
    [Fact]
    public async Task Encoding_and_repair_tries_are_run_as_heavy_work()
    {
        var heavy = new FakeHeavyWork();
        var rig = new RipRig { Compare = true, Heavy = heavy }.Insert(true, 500, 500, 500);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        rig.Drive.VarySector(0);

        await rig.ReadToEnd();

        Assert.Contains("encoding track 1", heavy.Jobs);
        Assert.Contains("encoding track 3", heavy.Jobs);
        Assert.Equal(rig.Repair.Tries.Count, heavy.Jobs.Count(j => j == "repairing the disc"));
    }
}
