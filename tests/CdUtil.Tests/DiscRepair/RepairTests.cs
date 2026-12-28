using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRepair;

public class RepairTests
{
    private const int Level = Database.Stride * 2;

    // @spec REPAIR-010, REPAIR-014, REPAIR-015
    [Theory]
    [InlineData(20, 1)]
    [InlineData(95, 10)]
    [InlineData(20, 80)]
    public async Task Damage_within_reach_is_put_back_exactly(int sector, int count)
    {
        var rig = new RepairRig().Spoil(sector, count);

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(5, result.Rips);
        Assert.Equal(rig.Truth, rig.Corrected(result));
    }

    // @spec REPAIR-013, REPAIR-015
    [Fact]
    public async Task One_sector_beyond_reach_corrects_nothing()
    {
        var rig = new RepairRig().Spoil(20, 81);

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.Empty(result.Corrections);
    }

    // @spec REPAIR-015
    [Fact]
    public async Task Audio_that_matches_needs_nothing()
    {
        var result = await new RepairRig().Try();

        Assert.Equal(RepairOutcome.AlreadyMatches, result.Outcome);
        Assert.Empty(result.Corrections);
    }

    // @spec REPAIR-010
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(190)]
    [InlineData(202)]
    public async Task Sectors_outside_the_covered_range_are_left_alone(int sector)
    {
        var result = await new RepairRig().Spoil(sector).Try();

        Assert.Empty(result.Corrections);
    }

    private sealed class Reports : IProgress<RepairProgress>
    {
        public List<RepairProgress> All { get; } = new();

        public void Report(RepairProgress value) => All.Add(value);
    }

    // @spec REPAIR-018
    [Fact]
    public async Task A_try_says_how_far_it_has_got_and_never_falls_back()
    {
        var rig = new RepairRig().Spoil(40, 3);
        var reports = new Reports();

        var task = rig.Repair.TryAsync(rig.Lookup(false), rig, RepairRig.Folder, true, false, reports, CancellationToken.None);
        await rig.Clock.RunUntilAsync(task, TimeSpan.FromMinutes(5));

        Assert.NotEmpty(reports.All);
        Assert.All(reports.All, r => Assert.InRange(r.Share, 0, 1));
        Assert.Equal(reports.All.Select(r => r.Share).Order(), reports.All.Select(r => r.Share));
        Assert.All(reports.All, r => Assert.InRange(r.Copy, 1, r.Copies));
    }

    // @spec REPAIR-012
    [Theory]
    [InlineData(6, true)]
    [InlineData(-30, true)]
    [InlineData(6, false)]
    [InlineData(-30, false)]
    public async Task A_rip_at_another_offset_repairs_too(int offset, bool offsetKnown)
    {
        var rig = new RepairRig(offset).Spoil(40, 3);

        var result = await rig.Try(offsetKnown);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(rig.Truth, rig.Corrected(result));
    }

    // @spec REPAIR-014
    [Fact]
    public async Task A_correction_the_checksums_do_not_bear_out_is_thrown_away()
    {
        var rig = new RepairRig().Spoil(40);
        var lying = rig.Entry with { Crc32 = rig.Entry.Crc32 ^ 1 };

        var result = await rig.Repair.TryAsync(rig.Lookup(true, lying), rig, RepairRig.Folder, true, false, null, CancellationToken.None);

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.Empty(result.Corrections);
    }

    // @spec REPAIR-001
    [Theory]
    [InlineData(1, Database.Address)]
    [InlineData(5, null)]
    public async Task An_entry_of_one_rip_or_without_data_is_not_used(int confidence, string? address)
    {
        var rig = new RepairRig(confidence: confidence, address: address).Spoil(40);

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.NotAvailable, result.Outcome);
        Assert.Empty(rig.Http.Requests);
    }

    // @spec REPAIR-002
    [Theory]
    [InlineData("http://example.com/parity/1")]
    [InlineData("http://cuetools.net.example.com/1")]
    public async Task Another_host_is_never_asked(string address)
    {
        var rig = new RepairRig(address: address).Spoil(40);

        Assert.Equal(RepairOutcome.NotAvailable, (await rig.Try()).Outcome);
        Assert.Empty(rig.Http.Requests);
    }

    // @spec REPAIR-002, REPAIR-003
    [Fact]
    public async Task Data_is_asked_for_a_step_at_a_time()
    {
        var rig = new RepairRig().Spoil(20, 50);

        await rig.Try();

        Assert.All(rig.Http.Requests, r => Assert.Equal("CdUtil/1.0.0 ( https://github.com/CoderCoco/cd-util )", r.UserAgent));
        Assert.Equal(new (long, long)?[] { (0, 4 * Level - 1), (4 * Level, 8 * Level - 1), (8 * Level, 16 * Level - 1) },
            rig.Http.Requests.Select(r => r.Range));
    }

    // @spec REPAIR-003
    [Fact]
    public async Task No_more_is_asked_than_repairs()
    {
        var rig = new RepairRig().Spoil(20, 3);

        await rig.Try();

        Assert.Single(rig.Http.Requests);
    }

    // @spec REPAIR-004
    [Fact]
    public async Task Data_that_does_not_match_the_entry_is_discarded()
    {
        var rig = new RepairRig().Spoil(40);
        var other = rig.Entry with { Syndrome = Convert.ToBase64String(new byte[32]) };

        var result = await rig.Repair.TryAsync(rig.Lookup(true, other), rig, RepairRig.Folder, true, false, null, CancellationToken.None);

        Assert.Equal(RepairOutcome.NotAvailable, result.Outcome);
    }

    // @spec REPAIR-005
    [Fact]
    public async Task Data_already_held_is_not_asked_for_again()
    {
        var rig = new RepairRig().Spoil(20, 3);
        await rig.Try();
        var asked = rig.Http.Requests.Count;

        await rig.Try();

        Assert.Equal(asked, rig.Http.Requests.Count);
    }

    // @spec REPAIR-016
    [Fact]
    public async Task With_repair_off_nothing_is_asked()
    {
        var rig = new RepairRig().Spoil(40);

        Assert.Equal(RepairOutcome.NotAvailable, (await rig.Try(enabled: false)).Outcome);
        Assert.Empty(rig.Http.Requests);
    }
}
