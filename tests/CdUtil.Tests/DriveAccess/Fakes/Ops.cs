using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>Runs the drive operation that issues a given kind of device request, and gives its failure or null.</summary>
public static class Ops
{
    public const string FilePath = @"Music\a.mp3";

    private static readonly CancellationToken None = CancellationToken.None;

    public static Task<DriveFailure?> RunAsync(IOpticalDrive drive, DeviceOp op) => op switch
    {
        DeviceOp.ReadRawAudio => FailureOf(drive.ReadAudioAsync(500, 26, None)),
        DeviceOp.ReadFile => FailureOf(drive.ReadFileAsync(FilePath, 0, 100, None)),
        DeviceOp.ReadFullToc => FailureOf(drive.ReadTocAsync(None)),
        DeviceOp.ReadCdTextPacks => FailureOf(drive.ReadCdTextAsync(None)),
        DeviceOp.SetSpeed => FailureOf(drive.SetSpeedAsync(706, None)),
        DeviceOp.Eject => drive.EjectAsync(None),
        DeviceOp.ReadVolumeInfo => FailureOf(drive.ReadVolumeInfoAsync(None)),
        DeviceOp.ListDirectory => FailureOf(drive.ListFilesAsync(None)),
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };

    /// <summary>One attached drive holding a disc with one file on it, opened by key.</summary>
    public static (DriveRig Rig, FakeDevice Device, IOpticalDrive Drive) HealthyDriveWithFile()
    {
        var rig = new DriveRig();
        var (device, drive) = rig.OpenSingleDrive();
        device.Files[FilePath] = new byte[1000];
        return (rig, device, drive);
    }

    private static async Task<DriveFailure?> FailureOf<T>(Task<DriveResult<T>> operation) => (await operation).Failure;
}
