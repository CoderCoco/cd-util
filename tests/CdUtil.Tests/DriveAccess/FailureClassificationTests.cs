using CdUtil.Core.Contracts;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class FailureClassificationTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    /// <summary>ERROR_DEV_NOT_EXIST: a code the health check fails with that no failing operation in these tests uses.</summary>
    private const int HealthCheckErrorCode = 55;

    public static TheoryData<DeviceOp> AllOperations => new()
    {
        DeviceOp.ReadRawAudio,
        DeviceOp.ReadFile,
        DeviceOp.ReadFullToc,
        DeviceOp.ReadCdTextPacks,
        DeviceOp.SetSpeed,
        DeviceOp.Eject,
        DeviceOp.ReadVolumeInfo,
        DeviceOp.ListDirectory,
    };

    public static TheoryData<DeviceOp> Reads => new() { DeviceOp.ReadRawAudio, DeviceOp.ReadFile };

    public static TheoryData<DeviceOp> OtherOperations => new()
    {
        DeviceOp.ReadFullToc,
        DeviceOp.ReadCdTextPacks,
        DeviceOp.SetSpeed,
        DeviceOp.Eject,
        DeviceOp.ReadVolumeInfo,
        DeviceOp.ListDirectory,
    };

    // @spec DRIVE-040
    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task A_failure_with_the_drive_no_longer_attached_is_drive_gone(DeviceOp op)
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(op, Win32.IoDevice, asItFails: () => rig.Layer.Detach(device));

        var failure = await Ops.RunAsync(drive, op);

        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.DriveGone, failure!.Kind);
        Assert.Equal(DriveProbeResult.DriveNotAttached, failure.ProbeResult);
    }

    // @spec DRIVE-040
    [Fact]
    public async Task An_operation_on_a_drive_that_is_not_attached_is_drive_gone()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', "SN-0001");
        var drives = rig.CreateDrives();

        var result = await drives.Open(new DriveKey("SN-9999"), 'F').ReadAudioAsync(0, 1, None);

        Assert.NotNull(result.Failure);
        Assert.Equal(DriveFailureKind.DriveGone, result.Failure!.Kind);
        Assert.Equal(DriveProbeResult.DriveNotAttached, result.Failure.ProbeResult);
    }

    // @spec DRIVE-049
    [Fact]
    public async Task An_operation_on_a_drive_that_is_not_attached_fails_with_Windows_error_1167()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', "SN-0001");
        var drives = rig.CreateDrives();

        var result = await drives.Open(new DriveKey("SN-9999"), 'F').ReadAudioAsync(0, 1, None);

        Assert.Equal(1167, result.Failure!.WindowsErrorCode);
    }

    // @spec DRIVE-041
    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task A_failure_with_the_drive_attached_but_holding_no_disc_is_media_gone(DeviceOp op)
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(op, Win32.IoDevice, asItFails: () => device.MediaPresent = false);

        var failure = await Ops.RunAsync(drive, op);

        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.MediaGone, failure!.Kind);
        Assert.Equal(DriveProbeResult.NoMedia, failure.ProbeResult);
    }

    // @spec DRIVE-042
    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task A_failure_followed_by_a_failed_health_check_is_unresponsive(DeviceOp op)
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(op, Win32.IoDevice);
        device.FailAlways(DeviceOp.ReadFullToc, HealthCheckErrorCode);

        var failure = await Ops.RunAsync(drive, op);

        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.Unresponsive, failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckFailed, failure.ProbeResult);
    }

    // @spec DRIVE-042
    [Fact]
    public async Task A_failure_followed_by_a_health_check_that_never_answers_is_unresponsive()
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(DeviceOp.ReadRawAudio, Win32.IoDevice);
        device.HangAlways(DeviceOp.ReadFullToc);

        var pending = drive.ReadAudioAsync(500, 10, None);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the health check reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(10));
        var result = await TestWait.ResultAsync(pending, "the hung health check was given up");

        Assert.NotNull(result.Failure);
        Assert.Equal(DriveFailureKind.Unresponsive, result.Failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckFailed, result.Failure.ProbeResult);
    }

    // @spec DRIVE-043
    [Theory]
    [MemberData(nameof(Reads))]
    public async Task A_failed_read_followed_by_a_successful_health_check_is_unreadable(DeviceOp op)
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(op, Win32.Crc);

        var failure = await Ops.RunAsync(drive, op);

        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.Unreadable, failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckSucceeded, failure.ProbeResult);
        Assert.NotEmpty(device.RequestsOf(DeviceOp.ReadFullToc));
    }

    // @spec DRIVE-044
    [Theory]
    [MemberData(nameof(OtherOperations))]
    public async Task A_failed_operation_other_than_a_read_followed_by_a_successful_health_check_is_failed(DeviceOp op)
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.FailNext(op, Win32.IoDevice);

        var failure = await Ops.RunAsync(drive, op);

        Assert.NotNull(failure);
        Assert.Equal(DriveFailureKind.Failed, failure!.Kind);
        Assert.Equal(DriveProbeResult.HealthCheckSucceeded, failure.ProbeResult);
    }

    // @spec DRIVE-045
    [Theory]
    [InlineData(Win32.NotReady)]
    [InlineData(Win32.Crc)]
    [InlineData(Win32.IoDevice)]
    [InlineData(Win32.DeviceNotConnected)]
    public async Task The_same_probed_state_gives_the_same_classification_whatever_the_windows_error_code(int errorCode)
    {
        var (_, healthyDevice, healthyDrive) = Ops.HealthyDriveWithFile();
        healthyDevice.FailNext(DeviceOp.ReadRawAudio, errorCode);
        var (goneRig, goneDevice, goneDrive) = Ops.HealthyDriveWithFile();
        goneDevice.FailNext(DeviceOp.ReadRawAudio, errorCode, asItFails: () => goneRig.Layer.Detach(goneDevice));

        var onHealthyDrive = await healthyDrive.ReadAudioAsync(500, 10, None);
        var onGoneDrive = await goneDrive.ReadAudioAsync(500, 10, None);

        Assert.Equal(DriveFailureKind.Unreadable, onHealthyDrive.Failure!.Kind);
        Assert.Equal(DriveFailureKind.DriveGone, onGoneDrive.Failure!.Kind);
    }

    // @spec DRIVE-045
    [Fact]
    public async Task One_windows_error_code_gives_each_classification_according_to_the_probed_state()
    {
        const int code = Win32.NotReady;
        var (goneRig, goneDevice, goneDrive) = Ops.HealthyDriveWithFile();
        goneDevice.FailNext(DeviceOp.ReadRawAudio, code, asItFails: () => goneRig.Layer.Detach(goneDevice));
        var (_, emptyDevice, emptyDrive) = Ops.HealthyDriveWithFile();
        emptyDevice.FailNext(DeviceOp.ReadRawAudio, code, asItFails: () => emptyDevice.MediaPresent = false);
        var (_, hungDevice, hungDrive) = Ops.HealthyDriveWithFile();
        hungDevice.FailNext(DeviceOp.ReadRawAudio, code);
        hungDevice.FailAlways(DeviceOp.ReadFullToc, code);
        var (_, scratchedDevice, scratchedDrive) = Ops.HealthyDriveWithFile();
        scratchedDevice.FailNext(DeviceOp.ReadRawAudio, code);
        var (_, refusingDevice, refusingDrive) = Ops.HealthyDriveWithFile();
        refusingDevice.FailNext(DeviceOp.Eject, code);

        var gone = await goneDrive.ReadAudioAsync(500, 10, None);
        var empty = await emptyDrive.ReadAudioAsync(500, 10, None);
        var hung = await hungDrive.ReadAudioAsync(500, 10, None);
        var scratched = await scratchedDrive.ReadAudioAsync(500, 10, None);
        var refused = await refusingDrive.EjectAsync(None);

        Assert.Equal(DriveFailureKind.DriveGone, gone.Failure!.Kind);
        Assert.Equal(DriveFailureKind.MediaGone, empty.Failure!.Kind);
        Assert.Equal(DriveFailureKind.Unresponsive, hung.Failure!.Kind);
        Assert.Equal(DriveFailureKind.Unreadable, scratched.Failure!.Kind);
        Assert.Equal(DriveFailureKind.Failed, refused!.Kind);
    }

    // @spec DRIVE-045
    [Fact]
    public async Task The_probe_sees_the_state_right_after_the_failure_not_the_state_before_it()
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        var before = await drive.ReadAudioAsync(0, 1, None);
        device.FailNext(DeviceOp.ReadRawAudio, Win32.IoDevice, asItFails: () => device.MediaPresent = false);

        var failed = await drive.ReadAudioAsync(500, 10, None);

        Assert.Null(before.Failure);
        Assert.Equal(DriveFailureKind.MediaGone, failed.Failure!.Kind);
        Assert.Equal(DriveProbeResult.NoMedia, failed.Failure.ProbeResult);
    }

    // @spec DRIVE-046
    [Theory]
    [InlineData(Win32.NotReady)]
    [InlineData(Win32.Crc)]
    [InlineData(Win32.IoDevice)]
    [InlineData(Win32.DeviceNotConnected)]
    public async Task Every_failure_carries_the_original_windows_error_code_and_the_probe_result(int errorCode)
    {
        var (goneRig, goneDevice, goneDrive) = Ops.HealthyDriveWithFile();
        goneDevice.FailNext(DeviceOp.ReadFile, errorCode, asItFails: () => goneRig.Layer.Detach(goneDevice));
        var (_, emptyDevice, emptyDrive) = Ops.HealthyDriveWithFile();
        emptyDevice.FailNext(DeviceOp.ReadCdTextPacks, errorCode, asItFails: () => emptyDevice.MediaPresent = false);
        var (_, hungDevice, hungDrive) = Ops.HealthyDriveWithFile();
        hungDevice.FailNext(DeviceOp.ReadRawAudio, errorCode);
        hungDevice.FailAlways(DeviceOp.ReadFullToc, HealthCheckErrorCode);
        var (_, scratchedDevice, scratchedDrive) = Ops.HealthyDriveWithFile();
        scratchedDevice.FailNext(DeviceOp.ReadRawAudio, errorCode);
        var (_, refusingDevice, refusingDrive) = Ops.HealthyDriveWithFile();
        refusingDevice.FailNext(DeviceOp.Eject, errorCode);

        var gone = (await goneDrive.ReadFileAsync(Ops.FilePath, 0, 100, None)).Failure;
        var empty = (await emptyDrive.ReadCdTextAsync(None)).Failure;
        var hung = (await hungDrive.ReadAudioAsync(500, 10, None)).Failure;
        var scratched = (await scratchedDrive.ReadAudioAsync(500, 10, None)).Failure;
        var refused = await refusingDrive.EjectAsync(None);

        Assert.Equal(new DriveFailure(DriveFailureKind.DriveGone, errorCode, DriveProbeResult.DriveNotAttached), gone);
        Assert.Equal(new DriveFailure(DriveFailureKind.MediaGone, errorCode, DriveProbeResult.NoMedia), empty);
        Assert.Equal(new DriveFailure(DriveFailureKind.Unresponsive, errorCode, DriveProbeResult.HealthCheckFailed), hung);
        Assert.Equal(new DriveFailure(DriveFailureKind.Unreadable, errorCode, DriveProbeResult.HealthCheckSucceeded), scratched);
        Assert.Equal(new DriveFailure(DriveFailureKind.Failed, errorCode, DriveProbeResult.HealthCheckSucceeded), refused);
    }
}
