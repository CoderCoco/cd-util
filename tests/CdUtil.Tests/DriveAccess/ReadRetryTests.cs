using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

/// <summary>Holding the drive's own retries of a bad sector down, and giving them back.</summary>
public class ReadRetryTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static (DriveRig Rig, FakeDevice Device, IOpticalDrives Drives, IOpticalDrive Drive) Rig()
    {
        var rig = new DriveRig();
        var device = rig.AttachDrive('E', "SN-0001");
        var drives = rig.CreateDrives();
        return (rig, device, drives, drives.Open(new DriveKey("SN-0001"), 'E'));
    }

    // @spec DRIVE-057, DRIVE-059
    [Fact]
    public async Task The_retry_count_is_lowered_and_nothing_else_in_the_page_is_changed()
    {
        var (_, device, _, drive) = Rig();

        Assert.True(await drive.LimitReadRetriesAsync(1, None));

        Assert.Equal(1, device.ReadRetries);
        Assert.Equal(new byte[] { 0x81, 0x0A, 0xC0, 1, 0, 0, 0, 0, 5, 0, 0, 0 }, Assert.Single(device.PagesWritten));
    }

    // @spec DRIVE-063
    [Fact]
    public async Task Restoring_gives_the_drive_the_page_it_had()
    {
        var (_, device, _, drive) = Rig();
        await drive.LimitReadRetriesAsync(1, None);

        await drive.RestoreReadRetriesAsync(None);
        await drive.RestoreReadRetriesAsync(None);

        Assert.Equal(20, device.ReadRetries);
        Assert.Equal(2, device.PagesWritten.Count);
    }

    // @spec DRIVE-063
    [Fact]
    public async Task Restoring_a_drive_that_was_not_lowered_asks_it_nothing()
    {
        var (_, device, _, drive) = Rig();

        await drive.RestoreReadRetriesAsync(None);

        Assert.Empty(device.Requests);
    }

    // @spec DRIVE-060
    [Theory]
    [InlineData("no page")]
    [InlineData("not changeable")]
    [InlineData("refused")]
    [InlineData("ignored")]
    public async Task A_drive_that_will_not_take_the_count_is_left_as_it_was(string how)
    {
        var (rig, device, _, drive) = Rig();
        device.HasRecoveryPage = how != "no page";
        device.RetriesChangeable = how != "not changeable";
        device.RefusesRecoveryPage = how == "refused" ? "the drive answered SCSI status 0x02" : null;
        device.IgnoresRecoveryPage = how == "ignored";

        Assert.False(await drive.LimitReadRetriesAsync(1, None));
        var written = device.PagesWritten.Count;
        await drive.RestoreReadRetriesAsync(None);

        Assert.Equal(20, device.ReadRetries);
        Assert.Equal(written, device.PagesWritten.Count);
        Assert.Contains(rig.Diagnostics.Lines, line => line.Contains("retr"));
    }

    // @spec DRIVE-060
    [Fact]
    public async Task A_question_Windows_refuses_leaves_the_drive_alone()
    {
        var (_, device, _, drive) = Rig();
        device.FailNext(DeviceOp.ReadRecoveryPage, 5);

        Assert.False(await drive.LimitReadRetriesAsync(1, None));

        Assert.Empty(device.PagesWritten);
    }

    // @spec DRIVE-058
    [Fact]
    public async Task A_count_already_as_low_is_not_written()
    {
        var (_, device, _, drive) = Rig();
        device.ReadRetries = device.DefaultReadRetries = 1;

        Assert.False(await drive.LimitReadRetriesAsync(1, None));

        Assert.Empty(device.PagesWritten);
    }

    // @spec DRIVE-061
    [Fact]
    public async Task A_count_left_low_by_an_earlier_run_is_put_back_to_the_drives_default()
    {
        var (_, device, _, drive) = Rig();
        device.ReadRetries = 1;

        Assert.True(await drive.LimitReadRetriesAsync(1, None));
        await drive.RestoreReadRetriesAsync(None);

        Assert.Equal(20, device.ReadRetries);
    }

    // @spec DRIVE-062
    [Fact]
    public async Task Asking_again_keeps_the_first_count_and_lowers_a_drive_that_forgot()
    {
        var (_, device, drives, drive) = Rig();
        await drive.LimitReadRetriesAsync(1, None);
        Assert.True(await drive.LimitReadRetriesAsync(1, None));
        Assert.Single(device.PagesWritten);

        device.ReadRetries = 20;
        Assert.True(await drives.Open(new DriveKey("SN-0001"), 'E').LimitReadRetriesAsync(1, None));
        Assert.Equal(1, device.ReadRetries);

        await drive.RestoreReadRetriesAsync(None);
        Assert.Equal(20, device.ReadRetries);
    }

    // @spec DRIVE-064
    [Fact]
    public async Task Drive_access_gives_every_lowered_drive_its_count_back()
    {
        var (_, device, drives, drive) = Rig();
        await drive.LimitReadRetriesAsync(1, None);

        await drives.RestoreReadRetriesAsync(None);

        Assert.Equal(20, device.ReadRetries);
    }
}
