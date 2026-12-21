using CdUtil.Core.Contracts;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class DriveListTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec DRIVE-001
    [Fact]
    public async Task Lists_every_drive_with_letter_vendor_product_firmware_key_and_media_state()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', "SN-0001", "HL-DT-ST", "DVDRAM GP65NB60", "RF01").MediaPresent = true;
        rig.AttachDrive('F', "SN-0002", "ASUS", "SDRW-08D2S-U", "A803").MediaPresent = false;
        var drives = rig.CreateDrives();

        var list = await drives.ListDrivesAsync(None);

        Assert.Equal(2, list.Count);
        var e = Assert.Single(list, d => d.Details.Letter == 'E');
        Assert.Equal("HL-DT-ST", e.Details.Vendor);
        Assert.Equal("DVDRAM GP65NB60", e.Details.Product);
        Assert.Equal("RF01", e.Details.FirmwareRevision);
        Assert.Equal(new DriveKey("SN-0001"), e.Details.DriveKey);
        Assert.True(e.MediaPresent);
        var f = Assert.Single(list, d => d.Details.Letter == 'F');
        Assert.Equal("ASUS", f.Details.Vendor);
        Assert.Equal("SDRW-08D2S-U", f.Details.Product);
        Assert.Equal("A803", f.Details.FirmwareRevision);
        Assert.Equal(new DriveKey("SN-0002"), f.Details.DriveKey);
        Assert.False(f.MediaPresent);
    }

    // @spec DRIVE-001
    [Fact]
    public async Task Lists_no_drives_when_windows_reports_none()
    {
        var rig = new DriveRig();
        var drives = rig.CreateDrives();

        Assert.Empty(await drives.ListDrivesAsync(None));
    }

    // @spec DRIVE-002
    [Fact]
    public async Task Drive_key_is_the_serial_number_when_the_device_reports_one()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', "K2PG9LA1234");
        var drives = rig.CreateDrives();

        var drive = Assert.Single(await drives.ListDrivesAsync(None));

        Assert.Equal("K2PG9LA1234", drive.Details.DriveKey.Value);
    }

    // @spec DRIVE-002
    [Fact]
    public async Task Drive_key_combines_vendor_and_product_when_the_device_reports_no_serial()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', serial: null, vendor: "HL-DT-ST", product: "DVDRAM GP65NB60");
        rig.AttachDrive('F', serial: null, vendor: "HL-DT-ST", product: "BD-RE BU40N");
        rig.AttachDrive('G', serial: null, vendor: "ASUS", product: "DVDRAM GP65NB60");
        var drives = rig.CreateDrives();

        var list = await drives.ListDrivesAsync(None);
        var e = list.Single(d => d.Details.Letter == 'E').Details.DriveKey;
        var f = list.Single(d => d.Details.Letter == 'F').Details.DriveKey;
        var g = list.Single(d => d.Details.Letter == 'G').Details.DriveKey;

        Assert.Contains("HL-DT-ST", e.Value);
        Assert.Contains("DVDRAM GP65NB60", e.Value);
        Assert.NotEqual(e, f);
        Assert.NotEqual(e, g);
    }

    // @spec DRIVE-003
    [Fact]
    public async Task Two_identical_drives_without_serials_are_both_listed_under_the_same_key()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', serial: null);
        rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();

        var list = await drives.ListDrivesAsync(None);

        Assert.Equal(2, list.Count);
        Assert.Equal(list[0].Details.DriveKey, list[1].Details.DriveKey);
        Assert.Equal(new[] { 'E', 'F' }, list.Select(d => d.Details.Letter).OrderBy(c => c));
    }

    // @spec DRIVE-003
    [Theory]
    [InlineData('E')]
    [InlineData('F')]
    public async Task Finding_a_shared_key_gives_the_drive_with_the_last_known_letter(char lastKnown)
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', serial: null);
        rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();
        var key = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        var found = await drives.FindAsync(key, lastKnown, None);

        Assert.NotNull(found);
        Assert.Equal(lastKnown, found!.Details.Letter);
        Assert.Equal(key, found.Details.DriveKey);
    }

    // @spec DRIVE-003
    [Fact]
    public async Task Operations_on_a_shared_key_go_to_the_drive_with_the_last_known_letter()
    {
        var rig = new DriveRig();
        var e = rig.AttachDrive('E', serial: null);
        var f = rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();
        var key = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        var drive = drives.Open(key, 'F');
        var result = await drive.ReadAudioAsync(100, 4, None);

        Assert.Null(result.Failure);
        Assert.Equal(key, drive.DriveKey);
        Assert.NotEmpty(f.RequestsOf(DeviceOp.ReadRawAudio));
        Assert.Empty(e.Requests);
    }

    // @spec DRIVE-004
    [Fact]
    public async Task A_drive_that_comes_back_under_another_letter_keeps_its_drive_key()
    {
        var rig = new DriveRig();
        var device = rig.AttachDrive('E', serial: null);
        var drives = rig.CreateDrives();
        var before = Assert.Single(await drives.ListDrivesAsync(None));

        rig.Layer.Detach(device);
        Assert.Empty(await drives.ListDrivesAsync(None));
        rig.Layer.Reattach(device, 'H');
        var after = Assert.Single(await drives.ListDrivesAsync(None));

        Assert.Equal('E', before.Details.Letter);
        Assert.Equal('H', after.Details.Letter);
        Assert.Equal(before.Details.DriveKey, after.Details.DriveKey);
    }

    // @spec DRIVE-004
    [Fact]
    public async Task A_drive_under_a_new_letter_is_still_found_by_its_key_and_old_letter()
    {
        var rig = new DriveRig();
        var device = rig.AttachDrive('E', "SN-0001");
        var drives = rig.CreateDrives();
        rig.Layer.Detach(device);
        rig.Layer.Reattach(device, 'H');

        var found = await drives.FindAsync(new DriveKey("SN-0001"), 'E', None);

        Assert.NotNull(found);
        Assert.Equal('H', found!.Details.Letter);
        Assert.Equal(new DriveKey("SN-0001"), found.Details.DriveKey);
    }

    // @spec DRIVE-005
    [Fact]
    public async Task Finding_a_shared_key_gives_neither_drive_when_neither_has_the_last_known_letter()
    {
        var rig = new DriveRig();
        rig.AttachDrive('E', serial: null);
        rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();
        var key = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        var found = await drives.FindAsync(key, 'G', None);

        Assert.Null(found);
        Assert.Equal(2, (await drives.ListDrivesAsync(None)).Count);
    }

    // @spec DRIVE-005
    [Fact]
    public async Task Operations_on_a_shared_key_with_no_matching_letter_report_the_drive_as_not_attached()
    {
        var rig = new DriveRig();
        var e = rig.AttachDrive('E', serial: null);
        var f = rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();
        var key = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        var result = await drives.Open(key, 'G').ReadTocAsync(None);

        Assert.NotNull(result.Failure);
        Assert.Equal(DriveFailureKind.DriveGone, result.Failure!.Kind);
        Assert.Equal(DriveProbeResult.DriveNotAttached, result.Failure.ProbeResult);
        Assert.Empty(e.Requests);
        Assert.Empty(f.Requests);
    }

    // @spec DRIVE-005
    [Fact]
    public async Task A_shared_key_with_no_last_known_letter_gives_neither_drive_and_reports_it_not_attached()
    {
        var rig = new DriveRig();
        var e = rig.AttachDrive('E', serial: null);
        var f = rig.AttachDrive('F', serial: null);
        var drives = rig.CreateDrives();
        var key = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        var found = await drives.FindAsync(key, null, None);
        var result = await drives.Open(key, null).ReadTocAsync(None);

        Assert.Null(found);
        Assert.Equal(DriveProbeResult.DriveNotAttached, result.Failure!.ProbeResult);
        Assert.Empty(e.Requests);
        Assert.Empty(f.Requests);
    }
}
