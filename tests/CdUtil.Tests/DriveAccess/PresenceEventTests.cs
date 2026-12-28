using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class PresenceEventTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly DriveKey Key = new("SN-0001");

    /// <summary>Starts with no drives, so nothing the tests assert depends on what is raised at start-up.</summary>
    private static (DriveRig Rig, OpticalDrives Drives, PresenceRecorder Recorder) Start()
    {
        var rig = new DriveRig();
        var drives = rig.CreateDrives();
        return (rig, drives, new PresenceRecorder(drives));
    }

    /// <summary>Attaches a drive and waits until its arrival (and its disc's, if any) has been reported.</summary>
    private static async Task<FakeDevice> AttachAndReportAsync(DriveRig rig, PresenceRecorder recorder, bool media, char letter = 'E', string? serial = "SN-0001")
    {
        var before = recorder.All.Count;
        var device = DriveRig.NewDrive(letter, serial);
        device.MediaPresent = media;
        rig.Layer.Attach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(before + (media ? 2 : 1));
        return device;
    }

    // @spec DRIVE-010
    [Fact]
    public async Task Raises_drive_arrived_with_key_and_letter_when_a_drive_becomes_attached()
    {
        var (rig, _, recorder) = Start();

        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = false;
        rig.Layer.Attach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(1);
        await TestWait.SettleAsync();

        Assert.Equal(new object[] { new DriveArrivedEvent(Key, 'E') }, recorder.All);
    }

    // @spec DIAG-003
    [Fact]
    public async Task Drives_and_discs_coming_and_going_are_logged()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: true, letter: 'F');

        device.MediaPresent = false;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);
        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(4);

        foreach (var said in new[] { "Drive arrived", "Disc put in", "Disc taken out", "Drive lost" })
            Assert.Single(rig.Diagnostics.Lines, l => l.Contains(said) && l.Contains("F:"));
    }

    // @spec DRIVE-011
    [Fact]
    public async Task Raises_drive_lost_with_key_and_last_letter_when_a_drive_stops_being_attached()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: false, letter: 'F');

        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);

        Assert.Equal(new DriveLostEvent(Key, 'F'), recorder.All[1]);
    }

    // @spec DRIVE-011
    [Fact]
    public async Task Drive_lost_names_the_letter_of_the_one_that_left_when_two_drives_share_a_key()
    {
        var (rig, drives, recorder) = Start();
        await AttachAndReportAsync(rig, recorder, media: false, letter: 'E', serial: null);
        var f = await AttachAndReportAsync(rig, recorder, media: false, letter: 'F', serial: null);
        var sharedKey = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        rig.Layer.Detach(f);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);

        Assert.Equal(new DriveLostEvent(sharedKey, 'F'), recorder.All[2]);
    }

    // @spec DRIVE-050
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_letter_change_without_the_drive_leaving_raises_no_event(bool media)
    {
        var (rig, drives, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media);
        var before = recorder.All.Count;

        device.Letter = 'H';
        rig.Layer.NotifyChange();
        await rig.Clock.AdvanceAsync(PollInterval);
        await TestWait.SettleAsync();

        Assert.Equal('H', Assert.Single(await drives.ListDrivesAsync(None)).Details.Letter);
        Assert.Equal(before, recorder.All.Count);
    }

    // @spec DRIVE-004, DRIVE-010
    [Fact]
    public async Task A_drive_returning_under_another_letter_arrives_with_the_same_key_and_the_new_letter()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: false, letter: 'E', serial: null);
        var firstArrival = Assert.IsType<DriveArrivedEvent>(recorder.All[0]);
        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);

        rig.Layer.Reattach(device, 'H');
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);

        Assert.Equal(new DriveLostEvent(firstArrival.DriveKey, 'E'), recorder.All[1]);
        Assert.Equal(new DriveArrivedEvent(firstArrival.DriveKey, 'H'), recorder.All[2]);
    }

    // @spec DRIVE-012, DRIVE-047
    [Fact]
    public async Task Raises_media_arrived_with_key_and_letter_when_a_drive_begins_holding_a_disc()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: false);

        device.MediaPresent = true;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);

        Assert.Equal(new MediaArrivedEvent(Key, 'E'), recorder.All[1]);
    }

    // @spec DRIVE-012
    [Fact]
    public async Task Raises_media_arrived_even_when_the_table_of_contents_cannot_be_read()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: false);
        device.FailAlways(DeviceOp.ReadFullToc, Win32.IoDevice);

        device.MediaPresent = true;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);

        Assert.Equal(new MediaArrivedEvent(Key, 'E'), recorder.All[1]);
    }

    // @spec DRIVE-013, DRIVE-047
    [Fact]
    public async Task Raises_media_removed_with_key_and_letter_when_the_disc_leaves_an_attached_drive()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: true, letter: 'F');

        device.MediaPresent = false;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);
        await TestWait.SettleAsync();

        Assert.Equal(new MediaRemovedEvent(Key, 'F'), recorder.All[2]);
        Assert.Empty(recorder.Of<DriveLostEvent>());
    }

    // @spec DRIVE-047
    [Fact]
    public async Task Media_events_carry_the_letter_that_tells_two_drives_with_one_key_apart()
    {
        var (rig, drives, recorder) = Start();
        await AttachAndReportAsync(rig, recorder, media: false, letter: 'E', serial: null);
        var f = await AttachAndReportAsync(rig, recorder, media: false, letter: 'F', serial: null);
        var sharedKey = (await drives.ListDrivesAsync(None))[0].Details.DriveKey;

        f.MediaPresent = true;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);
        f.MediaPresent = false;
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(4);

        Assert.Equal(new MediaArrivedEvent(sharedKey, 'F'), recorder.All[2]);
        Assert.Equal(new MediaRemovedEvent(sharedKey, 'F'), recorder.All[3]);
    }

    // @spec DRIVE-014
    [Fact]
    public async Task A_drive_lost_while_holding_a_disc_raises_drive_lost_and_no_media_removed()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: true);

        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(6));

        Assert.Equal(new DriveLostEvent(Key, 'E'), recorder.All[2]);
        Assert.Equal(3, recorder.All.Count);
        Assert.Empty(recorder.Of<MediaRemovedEvent>());
    }

    // @spec DRIVE-015
    [Fact]
    public async Task A_drive_attached_already_holding_a_disc_raises_drive_arrived_then_media_arrived()
    {
        var (rig, _, recorder) = Start();

        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = true;
        rig.Layer.Attach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);
        await TestWait.SettleAsync();

        Assert.Equal(
            new object[] { new DriveArrivedEvent(Key, 'E'), new MediaArrivedEvent(Key, 'E') },
            recorder.All);
    }

    // @spec DRIVE-015
    [Fact]
    public async Task A_drive_returning_with_its_disc_raises_drive_arrived_then_media_arrived_again()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: true);
        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);

        rig.Layer.Reattach(device, 'E');
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(5);

        Assert.Equal(new DriveArrivedEvent(Key, 'E'), recorder.All[3]);
        Assert.Equal(new MediaArrivedEvent(Key, 'E'), recorder.All[4]);
    }

    // @spec DRIVE-016
    [Fact]
    public async Task The_two_second_poll_raises_a_drive_arrival_no_message_delivered()
    {
        var (rig, _, recorder) = Start();
        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = false;

        rig.Layer.Attach(device);
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        var afterOneSecond = recorder.All.Count;
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        await recorder.WaitForCountAsync(1);

        Assert.Equal(0, afterOneSecond);
        Assert.Equal(new DriveArrivedEvent(Key, 'E'), recorder.All[0]);
    }

    // @spec DRIVE-016
    [Fact]
    public async Task The_poll_raises_every_kind_of_presence_event_that_no_message_delivered()
    {
        var (rig, _, recorder) = Start();
        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = false;

        rig.Layer.Attach(device);
        await rig.Clock.AdvanceAsync(PollInterval);
        await recorder.WaitForCountAsync(1);
        device.MediaPresent = true;
        await rig.Clock.AdvanceAsync(PollInterval);
        await recorder.WaitForCountAsync(2);
        device.MediaPresent = false;
        await rig.Clock.AdvanceAsync(PollInterval);
        await recorder.WaitForCountAsync(3);
        rig.Layer.Detach(device);
        await rig.Clock.AdvanceAsync(PollInterval);
        await recorder.WaitForCountAsync(4);

        Assert.Equal(
            new object[]
            {
                new DriveArrivedEvent(Key, 'E'),
                new MediaArrivedEvent(Key, 'E'),
                new MediaRemovedEvent(Key, 'E'),
                new DriveLostEvent(Key, 'E'),
            },
            recorder.All);
    }

    // @spec DRIVE-016
    [Fact]
    public async Task The_poll_looks_at_the_drives_once_every_two_seconds()
    {
        var (rig, _, recorder) = Start();
        await TestWait.SettleAsync();
        var before = rig.Layer.EnumerateCalls;

        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(10, rig.Layer.EnumerateCalls - before);
        Assert.Empty(recorder.All);
    }

    // @spec DRIVE-017
    [Fact]
    public async Task A_transition_reported_from_a_message_is_not_raised_again_by_the_poll()
    {
        var (rig, _, recorder) = Start();
        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = true;

        rig.Layer.Attach(device);
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(2);
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(10));

        Assert.Single(recorder.Of<DriveArrivedEvent>());
        Assert.Single(recorder.Of<MediaArrivedEvent>());
        Assert.Equal(2, recorder.All.Count);
    }

    // @spec DRIVE-017
    [Fact]
    public async Task A_transition_reported_by_the_poll_is_not_raised_again_by_a_late_message()
    {
        var (rig, _, recorder) = Start();
        var device = DriveRig.NewDrive('E', "SN-0001");
        device.MediaPresent = true;

        rig.Layer.Attach(device);
        await rig.Clock.AdvanceAsync(PollInterval);
        await recorder.WaitForCountAsync(2);
        rig.Layer.NotifyChange();
        await TestWait.SettleAsync();
        await rig.Clock.AdvanceAsync(PollInterval);

        Assert.Single(recorder.Of<DriveArrivedEvent>());
        Assert.Single(recorder.Of<MediaArrivedEvent>());
        Assert.Equal(2, recorder.All.Count);
    }

    // @spec DRIVE-017
    [Fact]
    public async Task Several_messages_for_one_transition_raise_its_event_once()
    {
        var (rig, _, recorder) = Start();
        var device = await AttachAndReportAsync(rig, recorder, media: true);

        device.MediaPresent = false;
        rig.Layer.NotifyChange();
        rig.Layer.NotifyChange();
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(3);
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(4));
        rig.Layer.Detach(device);
        rig.Layer.NotifyChange();
        rig.Layer.NotifyChange();
        await recorder.WaitForCountAsync(4);
        await rig.Clock.AdvanceAsync(TimeSpan.FromSeconds(4));

        Assert.Single(recorder.Of<MediaRemovedEvent>());
        Assert.Single(recorder.Of<DriveLostEvent>());
        Assert.Equal(4, recorder.All.Count);
    }
}
