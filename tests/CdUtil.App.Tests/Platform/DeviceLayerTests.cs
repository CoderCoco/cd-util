using System.IO;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class DeviceLayerTests
{
    // @spec DRIVE-027
    [Fact]
    public void A_directory_lists_its_entries_including_hidden_ones()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.File("album"));
        File.WriteAllBytes(temp.File("a.bin"), new byte[5]);
        File.WriteAllBytes(temp.File("hidden.bin"), new byte[3]);
        File.SetAttributes(temp.File("hidden.bin"), FileAttributes.Hidden);

        var reply = VolumeFiles.ListDirectory(temp.Path, "", CancellationToken.None);

        Assert.Equal(0, reply.ErrorCode);
        Assert.Equal(
            new[] { ("a.bin", 5L, false), ("album", 0L, true), ("hidden.bin", 3L, false) },
            reply.Value!.OrderBy(e => e.Name).Select(e => (e.Name, e.SizeBytes, e.IsFolder)).ToArray());
    }

    // @spec DRIVE-027
    [Fact]
    public void A_missing_directory_is_an_error_code()
    {
        using var temp = new TempFolder();

        Assert.NotEqual(0, VolumeFiles.ListDirectory(temp.Path, "nowhere", CancellationToken.None).ErrorCode);
    }

    // @spec DRIVE-028
    [Fact]
    public void Part_of_a_file_is_read_and_the_end_cuts_it_short()
    {
        using var temp = new TempFolder();
        File.WriteAllBytes(temp.File("a.bin"), [0, 1, 2, 3, 4, 5]);

        Assert.Equal(new byte[] { 2, 3 }, VolumeFiles.ReadFile(temp.Path, "a.bin", 2, 2, CancellationToken.None).Value);
        Assert.Equal(new byte[] { 4, 5 }, VolumeFiles.ReadFile(temp.Path, "a.bin", 4, 100, CancellationToken.None).Value);
        Assert.Equal(2, VolumeFiles.ReadFile(temp.Path, "absent.bin", 0, 1, CancellationToken.None).ErrorCode);
    }

    // @spec DRIVE-026
    [Fact]
    public void Volume_information_is_what_windows_reports()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        var reply = VolumeFiles.VolumeInfo(root);

        Assert.Equal(0, reply.ErrorCode);
        Assert.Equal(new DriveInfo(root).DriveFormat, reply.Value!.FileSystem);
        Assert.Equal(new DriveInfo(root).TotalSize, reply.Value.TotalSizeBytes);
    }

    // @spec DRIVE-056
    [Fact]
    public async Task Cancelled_file_work_completes_with_an_error_code_without_waiting_for_the_call()
    {
        using var release = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();

        var pending = BlockingIo.RunAsync(
            () =>
            {
                release.Wait();
                return new CdUtil.Core.DriveAccess.DeviceResult<int>(0, 1);
            },
            cancel.Token);

        Assert.False(pending.IsCompleted);
        cancel.Cancel();
        var reply = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.Equal(995, reply.ErrorCode);
    }

    [Fact]
    public async Task Enumeration_answers_on_a_machine_with_or_without_a_drive()
    {
        using var notifications = new DeviceNotifications();
        using var layer = new WindowsOpticalDeviceLayer(notifications);

        var devices = await layer.EnumerateAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.All(devices, d => Assert.True(char.IsAsciiLetterUpper(d.Letter)));
    }

    [Fact]
    public async Task Opening_a_device_that_is_not_attached_returns_error_1167()
    {
        using var notifications = new DeviceNotifications();
        using var layer = new WindowsOpticalDeviceLayer(notifications);

        var reply = await layer.OpenAsync(@"\\?\no-such-device", CancellationToken.None);

        Assert.Equal(1167, reply.ErrorCode);
        Assert.Null(reply.Value);
    }

    [Fact(Skip = "needs an optical drive holding an audio CD")]
    public async Task Audio_cd_table_of_contents_and_sectors_are_read()
    {
        using var notifications = new DeviceNotifications();
        using var layer = new WindowsOpticalDeviceLayer(notifications);
        var device = (await layer.EnumerateAsync(CancellationToken.None)).First(d => d.MediaPresent);
        using var handle = (await layer.OpenAsync(device.DevicePath, CancellationToken.None)).Value!;

        Assert.Equal(0, (await handle.ReadFullTocAsync(CancellationToken.None)).ErrorCode);
        Assert.Equal(2 * 2352, (await handle.ReadRawAudioAsync(0, 2, CancellationToken.None)).Value!.Length);
    }
}
