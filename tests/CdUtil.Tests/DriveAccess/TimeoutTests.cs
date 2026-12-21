using CdUtil.Core.Contracts;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class TimeoutTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec DRIVE-030
    [Theory]
    [InlineData(DeviceOp.ReadRawAudio)]
    [InlineData(DeviceOp.ReadFile)]
    public async Task A_read_that_hangs_is_cancelled_after_30_seconds_and_fails_as_a_read(DeviceOp op)
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangNext(op);

        var pending = Ops.RunAsync(drive, op);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the request reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(29));
        var completedEarly = pending.IsCompleted;
        var cancelledEarly = device.Hung[0].Cancelled;
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        var failure = await TestWait.ResultAsync(pending, "the hung read was given up after 30 seconds");

        Assert.False(completedEarly);
        Assert.False(cancelledEarly);
        Assert.True(device.Hung[0].Cancelled);
        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.Unreadable, failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckSucceeded, failure.ProbeResult);
    }

    // @spec DRIVE-031
    [Theory]
    [InlineData(DeviceOp.ReadFullToc)]
    [InlineData(DeviceOp.ReadCdTextPacks)]
    [InlineData(DeviceOp.SetSpeed)]
    [InlineData(DeviceOp.Eject)]
    [InlineData(DeviceOp.ReadVolumeInfo)]
    [InlineData(DeviceOp.ListDirectory)]
    public async Task A_request_other_than_a_read_that_hangs_is_cancelled_after_10_seconds_and_fails(DeviceOp op)
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangNext(op);

        var pending = Ops.RunAsync(drive, op);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the request reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(9));
        var completedEarly = pending.IsCompleted;
        var cancelledEarly = device.Hung[0].Cancelled;
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        var failure = await TestWait.ResultAsync(pending, "the hung request was given up after 10 seconds");

        Assert.False(completedEarly);
        Assert.False(cancelledEarly);
        Assert.True(device.Hung[0].Cancelled);
        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.Failed, failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckSucceeded, failure.ProbeResult);
    }

    // @spec DRIVE-048
    [Theory]
    [InlineData(DeviceOp.ReadRawAudio, 30)]
    [InlineData(DeviceOp.ReadFile, 30)]
    [InlineData(DeviceOp.ReadFullToc, 10)]
    [InlineData(DeviceOp.Eject, 10)]
    public async Task A_timed_out_request_fails_with_Windows_error_121(DeviceOp op, int seconds)
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangNext(op);

        var pending = Ops.RunAsync(drive, op);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the request reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(seconds));
        var failure = await TestWait.ResultAsync(pending, "the hung request was given up");

        Assert.Equal(121, failure!.WindowsErrorCode);
    }

    // @spec DRIVE-031, DRIVE-029
    [Fact]
    public async Task A_health_check_that_hangs_is_cancelled_after_10_seconds_and_reports_failure()
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangAlways(DeviceOp.ReadFullToc);

        var pending = drive.CheckHealthAsync(None);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the health check reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(9));
        var completedEarly = pending.IsCompleted;
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        var healthy = await TestWait.ResultAsync(pending, "the hung health check was given up after 10 seconds");

        Assert.False(completedEarly);
        Assert.True(device.Hung[0].Cancelled);
        Assert.False(healthy);
    }

    // @spec DRIVE-030, DRIVE-042
    [Fact]
    public async Task A_read_that_times_out_on_a_hung_drive_is_classified_unresponsive()
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangNext(DeviceOp.ReadRawAudio);
        device.HangAlways(DeviceOp.ReadFullToc);

        var pending = drive.ReadAudioAsync(500, 26, None);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the read reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(30));
        await TestWait.UntilAsync(() => device.Hung.Count == 2, "the health check reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(9));
        var completedEarly = pending.IsCompleted;
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        var result = await TestWait.ResultAsync(pending, "the hung health check was given up after 10 seconds");

        Assert.False(completedEarly);
        Assert.NotNull(result.Failure);
        Assert.Equal(DriveFailureKind.Unresponsive, result.Failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckFailed, result.Failure.ProbeResult);
    }
}
