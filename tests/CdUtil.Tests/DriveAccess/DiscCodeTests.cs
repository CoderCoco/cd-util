using CdUtil.Core.Contracts;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class DiscCodeTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec DRIVE-070
    [Fact]
    public async Task The_barcode_and_the_tracks_ISRC_are_read()
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.CatalogNumber = "0743215587240";
        device.Isrc = "USRC19800412";

        var codes = await drive.ReadDiscCodesAsync(2, None);

        Assert.Equal(new DiscCodes(new DiscCode(true, "0743215587240"), new DiscCode(true, "USRC19800412"), 2), codes);
        Assert.Equal(2, device.RequestsOf(DeviceOp.ReadIsrc).Single().Count);
    }

    // @spec DRIVE-070
    [Fact]
    public async Task A_disc_without_codes_is_answered_with_none()
    {
        var (_, _, drive) = Ops.HealthyDriveWithFile();

        var codes = await drive.ReadDiscCodesAsync(1, None);

        Assert.Equal(new DiscCode(true, null), codes.Barcode);
        Assert.Equal(new DiscCode(true, null), codes.Isrc);
    }

    // @spec DRIVE-071
    [Fact]
    public async Task A_refused_request_leaves_that_code_unanswered_and_probes_nothing()
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.Isrc = "USRC19800412";
        device.FailNext(DeviceOp.ReadCatalog, Win32.IoDevice);

        var codes = await drive.ReadDiscCodesAsync(1, None);

        Assert.Equal(new DiscCode(false, null), codes.Barcode);
        Assert.Equal(new DiscCode(true, "USRC19800412"), codes.Isrc);
        Assert.Empty(device.RequestsOf(DeviceOp.ReadFullToc));
    }

    // @spec DRIVE-071
    [Fact]
    public async Task A_drive_that_is_gone_leaves_both_unanswered()
    {
        var (_, device, drive) = Ops.HealthyDriveWithFile();
        device.Attached = false;

        var codes = await drive.ReadDiscCodesAsync(1, None);

        Assert.False(codes.Barcode.Answered);
        Assert.False(codes.Isrc.Answered);
    }

    // @spec DRIVE-072
    [Fact]
    public async Task A_barcode_request_that_hangs_is_given_up_after_10_seconds_and_no_ISRC_is_asked_for()
    {
        var (rig, device, drive) = Ops.HealthyDriveWithFile();
        device.HangNext(DeviceOp.ReadCatalog);

        var pending = drive.ReadDiscCodesAsync(1, None);
        await TestWait.UntilAsync(() => device.Hung.Count == 1, "the request reached the device");
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(10));
        var codes = await TestWait.ResultAsync(pending, "the hung request was given up");

        Assert.True(device.Hung[0].Cancelled);
        Assert.False(codes.Barcode.Answered);
        Assert.False(codes.Isrc.Answered);
        Assert.Empty(device.RequestsOf(DeviceOp.ReadIsrc));
    }
}
