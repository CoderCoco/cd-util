using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;
using CdUtil.Tests.DriveAccess.Fakes;

namespace CdUtil.Tests.DriveAccess;

public class OperationTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec DRIVE-020
    [Fact]
    public async Task Table_of_contents_gives_every_session_every_track_and_the_raw_bytes()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        var raw = new FullTocBuilder()
            .Session(1, firstTrack: 1, lastTrack: 3, leadOutSector: 50000)
            .Track(1, 1, 0)
            .Track(1, 2, 15000)
            .Track(1, 3, 32000)
            .NextSessionPointer(1, 61250)
            .Session(2, firstTrack: 4, lastTrack: 4, leadOutSector: 70000, data: true)
            .Track(2, 4, 61400, data: true)
            .Build();
        device.FullToc = raw;

        var result = await drive.ReadTocAsync(None);

        Assert.Null(result.Failure);
        var toc = result.Value!;
        Assert.Equal(
            new[] { new TocSession(1, 1, 3, 50000), new TocSession(2, 4, 4, 70000) },
            toc.Sessions);
        Assert.Equal(
            new[]
            {
                new TocTrack(1, 1, TrackType.Audio, 0, 15000),
                new TocTrack(2, 1, TrackType.Audio, 15000, 17000),
                new TocTrack(3, 1, TrackType.Audio, 32000, 18000),
                new TocTrack(4, 2, TrackType.Data, 61400, 8600),
            },
            toc.Tracks);
        Assert.Equal(raw, toc.RawBytes);
    }

    // @spec DRIVE-020
    [Fact]
    public async Task Table_of_contents_of_a_plain_audio_disc_has_one_session()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.FullToc = FullTocBuilder.SimpleAudioDisc();

        var result = await drive.ReadTocAsync(None);

        Assert.Null(result.Failure);
        Assert.Equal(new[] { new TocSession(1, 1, 2, 30000) }, result.Value!.Sessions);
        Assert.Equal(
            new[]
            {
                new TocTrack(1, 1, TrackType.Audio, 0, 15000),
                new TocTrack(2, 1, TrackType.Audio, 15000, 15000),
            },
            result.Value.Tracks);
        Assert.Equal(FullTocBuilder.SimpleAudioDisc(), result.Value.RawBytes);
    }

    // @spec DRIVE-021
    [Fact]
    public async Task On_disc_text_is_returned_as_the_raw_packs_undecoded()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        var packs = new byte[18 * 3];
        for (var i = 0; i < packs.Length; i++)
        {
            packs[i] = (byte)(0x80 + (i % 90));
        }

        device.CdTextPacks = packs;

        var result = await drive.ReadCdTextAsync(None);

        Assert.Null(result.Failure);
        Assert.True(result.Value!.Present);
        Assert.Equal(packs, result.Value.RawPacks);
    }

    // @spec DRIVE-021
    [Fact]
    public async Task On_disc_text_is_an_explicit_none_when_the_disc_has_no_cd_text()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.CdTextPacks = Array.Empty<byte>();

        var result = await drive.ReadCdTextAsync(None);

        Assert.Null(result.Failure);
        Assert.NotNull(result.Value);
        Assert.False(result.Value!.Present);
        Assert.Empty(result.Value.RawPacks);
    }

    // @spec DRIVE-022
    [Theory]
    [InlineData(0, 1)]
    [InlineData(4321, 10)]
    [InlineData(15000, 26)]
    public async Task Audio_read_returns_2352_bytes_per_sector_in_disc_order(int startSector, int sectorCount)
    {
        var rig = new DriveRig();
        var (_, drive) = rig.OpenSingleDrive();

        var result = await drive.ReadAudioAsync(startSector, sectorCount, None);

        Assert.Null(result.Failure);
        Assert.Equal(sectorCount * 2352, result.Value!.Length);
        Assert.Equal(FakeDevice.AudioSectors(startSector, sectorCount), result.Value);
    }

    // @spec DRIVE-023
    [Theory]
    [InlineData(27)]
    [InlineData(52)]
    [InlineData(60)]
    [InlineData(300)]
    public async Task Audio_read_of_more_than_26_sectors_is_split_into_device_requests_of_at_most_26(int sectorCount)
    {
        const int start = 1000;
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();

        var result = await drive.ReadAudioAsync(start, sectorCount, None);

        var requests = device.RequestsOf(DeviceOp.ReadRawAudio);
        Assert.True(requests.Count > 1);
        Assert.All(requests, r => Assert.InRange(r.SectorCount, 1, 26));
        var next = start;
        foreach (var request in requests)
        {
            Assert.Equal(next, request.StartSector);
            next += request.SectorCount;
        }

        Assert.Equal(start + sectorCount, next);
        Assert.Null(result.Failure);
        Assert.Equal(sectorCount * 2352, result.Value!.Length);
        Assert.Equal(FakeDevice.AudioSectors(start, sectorCount), result.Value);
    }

    // @spec DRIVE-024
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Set_speed_reports_whether_the_drive_accepted_the_speed(bool accepted)
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.SpeedAccepted = accepted;

        var result = await drive.SetSpeedAsync(1411, None);

        Assert.Null(result.Failure);
        Assert.Equal(accepted, result.Value);
        Assert.Equal(1411, Assert.Single(device.RequestsOf(DeviceOp.SetSpeed)).KbPerSec);
    }

    // @spec DRIVE-051
    [Fact]
    public async Task The_maximum_read_speed_is_the_one_the_drive_states()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.MaxReadSpeed = 4234;

        var result = await drive.GetMaxReadSpeedAsync(None);

        Assert.Null(result.Failure);
        Assert.Equal(4234, result.Value);
        Assert.Single(device.RequestsOf(DeviceOp.GetMaxReadSpeed));
    }

    // @spec DRIVE-052
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_drive_that_states_no_speed_has_no_known_maximum(int? stated)
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.MaxReadSpeed = stated;

        var result = await drive.GetMaxReadSpeedAsync(None);

        Assert.Null(result.Failure);
        Assert.Null(result.Value);
    }

    // @spec DRIVE-052
    [Fact]
    public async Task A_healthy_drive_that_fails_the_maximum_speed_question_has_no_known_maximum()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.MaxReadSpeed = 4234;
        device.FailNext(DeviceOp.GetMaxReadSpeed, Win32.IoDevice);

        var result = await drive.GetMaxReadSpeedAsync(None);

        Assert.Null(result.Failure);
        Assert.Null(result.Value);
    }

    // @spec DRIVE-051, DRIVE-040, DRIVE-041
    [Theory]
    [InlineData(true, DriveFailureKind.DriveGone)]
    [InlineData(false, DriveFailureKind.MediaGone)]
    public async Task A_drop_during_the_maximum_speed_question_is_still_a_failure(bool detach, DriveFailureKind expected)
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.FailNext(DeviceOp.GetMaxReadSpeed, Win32.NotReady, () =>
        {
            if (detach) rig.Layer.Detach(device);
            else device.MediaPresent = false;
        });

        var result = await drive.GetMaxReadSpeedAsync(None);

        Assert.Equal(expected, result.Failure?.Kind);
    }

    // @spec DRIVE-025
    [Fact]
    public async Task Eject_asks_the_drive_to_open_its_tray_and_reports_success()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();

        var failure = await drive.EjectAsync(None);

        Assert.Null(failure);
        Assert.Single(device.RequestsOf(DeviceOp.Eject));
    }

    // @spec DRIVE-025
    [Fact]
    public async Task Eject_reports_failure_when_the_drive_refuses()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.FailAlways(DeviceOp.Eject, Win32.IoDevice);

        var failure = await drive.EjectAsync(None);

        Assert.NotNull(failure);
        Assert.NotEmpty(device.RequestsOf(DeviceOp.Eject));
    }

    // @spec DRIVE-026
    [Fact]
    public async Task Volume_information_is_returned_as_windows_reports_it()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.Volume = new VolumeInfo("UDF", "MP3_MIX_2004", 0x9A3F11C2, 687_865_856);

        var result = await drive.ReadVolumeInfoAsync(None);

        Assert.Null(result.Failure);
        Assert.True(result.Value!.Mounted);
        Assert.Equal(new VolumeInfo("UDF", "MP3_MIX_2004", 0x9A3F11C2, 687_865_856), result.Value.Volume);
    }

    // @spec DRIVE-026
    [Fact]
    public async Task Volume_information_is_an_explicit_no_volume_when_windows_mounts_none()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.Volume = null;

        var result = await drive.ReadVolumeInfoAsync(None);

        Assert.Null(result.Failure);
        Assert.NotNull(result.Value);
        Assert.False(result.Value!.Mounted);
        Assert.Null(result.Value.Volume);
    }

    // @spec DRIVE-027
    [Fact]
    public async Task File_listing_gives_every_file_and_folder_with_backslash_relative_path_and_size()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.Directories[""] = new()
        {
            new DeviceDirectoryEntry("readme.txt", 120, false),
            new DeviceDirectoryEntry("Music", 0, true),
            new DeviceDirectoryEntry("Empty", 0, true),
        };
        device.Directories["Music"] = new()
        {
            new DeviceDirectoryEntry("Album One", 0, true),
            new DeviceDirectoryEntry("loose.mp3", 3_000_001, false),
        };
        device.Directories[@"Music\Album One"] = new()
        {
            new DeviceDirectoryEntry("01 - First.mp3", 4_123_456, false),
            new DeviceDirectoryEntry("02 - Second.mp3", 5_000_000, false),
        };
        device.Directories["Empty"] = new();

        var result = await drive.ListFilesAsync(None);

        Assert.Null(result.Failure);
        var entries = result.Value!;
        Assert.Equal(
            new[]
            {
                @"Empty",
                @"Music",
                @"Music\Album One",
                @"Music\Album One\01 - First.mp3",
                @"Music\Album One\02 - Second.mp3",
                @"Music\loose.mp3",
                @"readme.txt",
            },
            entries.Select(e => e.RelativePath).OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal(
            new[] { @"Empty", @"Music", @"Music\Album One" },
            entries.Where(e => e.IsFolder).Select(e => e.RelativePath).OrderBy(p => p, StringComparer.Ordinal));
        Assert.All(entries.Where(e => e.IsFolder), e => Assert.Equal(0, e.SizeBytes));
        Assert.Equal(120, entries.Single(e => e.RelativePath == "readme.txt").SizeBytes);
        Assert.Equal(3_000_001, entries.Single(e => e.RelativePath == @"Music\loose.mp3").SizeBytes);
        Assert.Equal(4_123_456, entries.Single(e => e.RelativePath == @"Music\Album One\01 - First.mp3").SizeBytes);
        Assert.Equal(5_000_000, entries.Single(e => e.RelativePath == @"Music\Album One\02 - Second.mp3").SizeBytes);
    }

    // @spec DRIVE-028
    [Fact]
    public async Task File_read_returns_the_requested_bytes_of_the_file()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        var content = new byte[5000];
        for (var i = 0; i < content.Length; i++)
        {
            content[i] = (byte)((i * 13) + (i >> 8));
        }

        device.Files[@"Music\Album One\01 - First.mp3"] = content;

        var result = await drive.ReadFileAsync(@"Music\Album One\01 - First.mp3", 1000, 2500, None);

        Assert.Null(result.Failure);
        Assert.Equal(content.AsSpan(1000, 2500).ToArray(), result.Value);
    }

    // @spec DRIVE-029
    [Fact]
    public async Task Health_check_reads_the_table_of_contents_and_reports_success()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();

        var healthy = await drive.CheckHealthAsync(None);

        Assert.True(healthy);
        Assert.NotEmpty(device.RequestsOf(DeviceOp.ReadFullToc));
    }

    // @spec DRIVE-029
    [Fact]
    public async Task Health_check_reports_failure_when_the_table_of_contents_cannot_be_read()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.FailAlways(DeviceOp.ReadFullToc, Win32.NotReady);

        var healthy = await drive.CheckHealthAsync(None);

        Assert.False(healthy);
        Assert.NotEmpty(device.RequestsOf(DeviceOp.ReadFullToc));
    }

    // @spec DRIVE-032
    [Fact]
    public async Task A_stale_handle_is_replaced_by_opening_the_drive_again_before_the_next_operation()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        var first = await drive.ReadAudioAsync(0, 2, None);
        var handlesBefore = device.HandlesOpened;

        rig.Layer.Detach(device);
        rig.Layer.Reattach(device, 'E');
        var second = await drive.ReadAudioAsync(2, 2, None);

        Assert.Null(first.Failure);
        Assert.Null(second.Failure);
        Assert.Equal(FakeDevice.AudioSectors(2, 2), second.Value);
        Assert.True(device.HandlesOpened > handlesBefore);
        var audioRequests = device.RequestsOf(DeviceOp.ReadRawAudio);
        Assert.NotEqual(audioRequests[0].HandleId, audioRequests[^1].HandleId);
    }

    // @spec DRIVE-032, DRIVE-004
    [Fact]
    public async Task An_opened_drive_keeps_working_after_it_comes_back_under_another_letter()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        var first = await drive.ReadTocAsync(None);

        rig.Layer.Detach(device);
        rig.Layer.Reattach(device, 'H');
        var second = await drive.ReadTocAsync(None);

        Assert.Null(first.Failure);
        Assert.Null(second.Failure);
        Assert.Equal(first.Value!.Tracks, second.Value!.Tracks);
    }
}
