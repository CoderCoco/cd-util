using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

/// <summary>The drive's own best read speed, from its capabilities record.</summary>
public class BestReadSpeedTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static (DriveRig Rig, FakeDevice Device, IOpticalDrive Drive) Rig(int? kbPerSec = 8467, bool media = true)
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.BestReadSpeed = new BestReadSpeedAnswer(kbPerSec, null);
        device.MediaPresent = media;
        return (rig, device, drive);
    }

    private static void AssertNotKnown(DriveResult<int?> result, DriveRig rig, string why)
    {
        Assert.Null(result.Failure);
        Assert.Null(result.Value);
        Assert.Contains(rig.Diagnostics.Lines, line => line.Contains("best read speed not known") && line.Contains(why));
    }

    // @spec DRIVE-053
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_best_read_speed_is_the_one_in_the_capabilities_record_with_or_without_a_disc(bool media)
    {
        var (_, device, drive) = Rig(media: media);

        var result = await drive.GetBestReadSpeedAsync(None);

        Assert.Null(result.Failure);
        Assert.Equal(8467, result.Value);
    }

    // @spec DRIVE-055
    [Fact]
    public async Task The_capabilities_question_is_the_only_request_made_for_it()
    {
        var (_, device, drive) = Rig();

        await drive.GetBestReadSpeedAsync(None);

        Assert.Equal(DeviceOp.GetBestReadSpeed, Assert.Single(device.Requests).Op);
    }

    // @spec DRIVE-054
    [Fact]
    public async Task An_answer_that_names_no_speed_is_not_known_and_its_reason_is_logged()
    {
        var (rig, device, drive) = Rig();
        device.BestReadSpeed = new BestReadSpeedAnswer(null, "SCSI status 0x02");

        AssertNotKnown(await drive.GetBestReadSpeedAsync(None), rig, "SCSI status 0x02");
    }

    // @spec DRIVE-054
    [Fact]
    public async Task A_stated_speed_of_zero_is_not_known()
    {
        var (rig, _, drive) = Rig(kbPerSec: 0);

        AssertNotKnown(await drive.GetBestReadSpeedAsync(None), rig, "zero");
    }

    // @spec DRIVE-054
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_question_is_not_known_with_or_without_a_disc(bool media)
    {
        var (rig, device, drive) = Rig(media: media);
        device.FailNext(DeviceOp.GetBestReadSpeed, 5);

        AssertNotKnown(await drive.GetBestReadSpeedAsync(None), rig, "Windows error 5");
    }

    // @spec DRIVE-054
    [Fact]
    public async Task A_question_not_answered_within_10_seconds_is_not_known()
    {
        var (rig, device, drive) = Rig();
        device.HangNext(DeviceOp.GetBestReadSpeed);

        var pending = drive.GetBestReadSpeedAsync(None);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the request reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(10));
        var result = await TestWait.ResultAsync(pending, "the hung question was given up");

        AssertNotKnown(result, rig, "Windows error 121");
    }

    // @spec DRIVE-054, DRIVE-040
    [Fact]
    public async Task A_drive_that_is_no_longer_attached_is_still_a_failure()
    {
        var (rig, device, drive) = Rig();
        rig.Layer.Detach(device);

        var result = await drive.GetBestReadSpeedAsync(None);

        Assert.Equal(DriveFailureKind.DriveGone, result.Failure?.Kind);
    }
}
