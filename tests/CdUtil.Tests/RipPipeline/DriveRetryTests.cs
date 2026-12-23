using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Holding the drive to few retries of its own while a disc is read.</summary>
public class DriveRetryTests
{
    private const int Bad = 790;

    // @spec RIP-227
    [Fact]
    public async Task With_no_limit_named_the_drive_is_never_asked()
    {
        var rig = new RipRig().Insert(verify: true, 1560);

        await rig.ReadToEnd();

        Assert.Empty(rig.Drive.RetryRequests);
    }

    // @spec RIP-228, RIP-229
    [Fact]
    public async Task A_named_limit_is_set_before_the_first_read_and_given_up_after_the_last()
    {
        var rig = new RipRig { DriveRetries = 1 }.Insert(verify: true, 1560);

        await rig.ReadToEnd();

        Assert.Equal(new int?[] { 1, null }, rig.Drive.RetryRequests.Select(r => r.Retries));
        Assert.True(rig.Drive.RetryRequests[0].Seq < rig.Drive.Reads[0].Seq);
        Assert.True(rig.Drive.RetryRequests[1].Seq > rig.Drive.Reads[^1].Seq);
    }

    // @spec RIP-229
    [Fact]
    public async Task The_drive_is_given_its_count_back_when_reading_stops_for_good()
    {
        var rig = new RipRig { DriveRetries = 1 }.Insert(verify: true, 1560);
        rig.Drive.FailSector(Bad, DriveFailureKind.MediaGone, toRead: 1);
        rig.Guard.Outcomes.Enqueue(PresenceOutcome.Superseded);

        await rig.Read();

        Assert.Null(rig.Drive.RetryRequests[^1].Retries);
    }

    // @spec RIP-230
    [Fact]
    public async Task The_limit_is_asked_for_again_when_the_disc_is_back_after_a_drop()
    {
        var rig = new RipRig { DriveRetries = 1 }.Insert(verify: false, 1560);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(new int?[] { 1, 1, null }, rig.Drive.RetryRequests.Select(r => r.Retries));
    }

    // @spec RIP-231
    [Theory]
    [InlineData(1, true, 3_000, false)]
    [InlineData(1, true, 2_900, true)]
    [InlineData(1, false, 3_000, true)]
    [InlineData(null, true, 3_000, true)]
    public async Task While_the_drive_is_held_to_few_retries_3_seconds_is_a_slow_failure(
        int? retries, bool takes, int milliseconds, bool readBySector)
    {
        var rig = new RipRig { DriveRetries = retries }.Insert(verify: false, 3900);
        rig.Drive.TakesRetryLimit = takes;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.UnreadableDuration = (_, _) => TimeSpan.FromMilliseconds(milliseconds);
        var context = rig.Context();

        // The test does not move the clock, so a read takes exactly what the drive is scripted to.
        await rig.Read(context).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(readBySector, rig.Drive.Reads.Any(r => r.Count == 1));
    }
}
