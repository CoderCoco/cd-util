using CdUtil.Core.Contracts;

namespace CdUtil.Core.DriveAccess;

/// <summary>
/// Drive access: the drive list, selection by drive key and the presence events. Events are
/// raised one at a time, on whichever thread noticed the change. Drives and discs already there
/// when this is created raise nothing; <see cref="ListDrivesAsync"/> reports them.
/// </summary>
public sealed class OpticalDrives : IOpticalDrives
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly DeviceAccess _access;
    private readonly IClock _clock;
    private readonly IDiagnostics _diagnostics;
    private readonly SemaphoreSlim _checking = new(1, 1);

    /// <summary>The state last reported, by device path. Guarded by <see cref="_checking"/>.</summary>
    private Dictionary<string, AttachedOpticalDevice> _reported = new();

    public OpticalDrives(IOpticalDeviceLayer deviceLayer, IClock clock, IDiagnostics diagnostics)
    {
        _diagnostics = diagnostics;
        _access = new DeviceAccess(deviceLayer, clock);
        _clock = clock;

        // The baseline takes the gate first, so no later check can run ahead of it.
        _ = CheckAsync(report: false);
        deviceLayer.DeviceChangeNotified += (_, _) => _ = CheckAsync(report: true);
        _ = PollAsync();
    }

    public event EventHandler<DriveArrivedEvent>? DriveArrived;
    public event EventHandler<DriveLostEvent>? DriveLost;
    public event EventHandler<MediaArrivedEvent>? MediaArrived;
    public event EventHandler<MediaRemovedEvent>? MediaRemoved;

    // @spec DRIVE-001
    public async Task<IReadOnlyList<OpticalDriveInfo>> ListDrivesAsync(CancellationToken cancellationToken)
    {
        var devices = await _access.EnumerateAsync(cancellationToken).ConfigureAwait(false);
        return devices.Select(DeviceAccess.InfoOf).ToArray();
    }

    public async Task<OpticalDriveInfo?> FindAsync(DriveKey driveKey, char? lastKnownLetter, CancellationToken cancellationToken)
    {
        var devices = await _access.EnumerateAsync(cancellationToken).ConfigureAwait(false);
        var device = DeviceAccess.Select(devices, driveKey, lastKnownLetter);
        return device is null ? null : DeviceAccess.InfoOf(device);
    }

    public IOpticalDrive Open(DriveKey driveKey, char? lastKnownLetter)
        => new OpticalDrive(_access, _diagnostics, driveKey, lastKnownLetter);

    // @spec DRIVE-064
    public async Task RestoreReadRetriesAsync(CancellationToken cancellationToken)
    {
        foreach (var (key, was) in _access.LoweredRetries.ToArray())
        {
            await new OpticalDrive(_access, _diagnostics, key, was.Letter).RestoreReadRetriesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // @spec DRIVE-016
    private async Task PollAsync()
    {
        while (true)
        {
            await _clock.DelayAsync(PollInterval, CancellationToken.None).ConfigureAwait(false);
            try
            {
                await CheckAsync(report: true).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A failed enumeration or a throwing subscriber must not end the poll.
            }
        }
    }

    // @spec DIAG-003
    private void Logged(string what, char letter) =>
        _diagnostics.Log(LogLevel.Info, "DriveAccess", null, $"{what}: {letter}:");

    /// <summary>Compares the drives with the state last reported and raises an event per difference.</summary>
    // @spec DRIVE-010, DRIVE-011, DRIVE-012, DRIVE-013, DRIVE-014, DRIVE-015, DRIVE-017, DRIVE-047, DRIVE-050
    private async Task CheckAsync(bool report)
    {
        await _checking.WaitAsync().ConfigureAwait(false);
        try
        {
            var devices = await _access.EnumerateAsync(CancellationToken.None).ConfigureAwait(false);
            var before = _reported;
            _reported = devices.ToDictionary(d => d.DevicePath);
            if (!report)
            {
                return;
            }

            foreach (var gone in before.Values.Where(d => !_reported.ContainsKey(d.DevicePath)))
            {
                Logged("Drive lost", gone.Letter);
                DriveLost?.Invoke(this, new DriveLostEvent(DeviceAccess.KeyOf(gone), gone.Letter));
            }

            foreach (var device in devices)
            {
                var key = DeviceAccess.KeyOf(device);
                var hadMedia = false;
                if (before.TryGetValue(device.DevicePath, out var was))
                {
                    hadMedia = was.MediaPresent;
                }
                else
                {
                    Logged("Drive arrived", device.Letter);
                    DriveArrived?.Invoke(this, new DriveArrivedEvent(key, device.Letter));
                }

                if (device.MediaPresent && !hadMedia)
                {
                    Logged("Disc put in", device.Letter);
                    MediaArrived?.Invoke(this, new MediaArrivedEvent(key, device.Letter));
                }
                else if (!device.MediaPresent && hadMedia)
                {
                    Logged("Disc taken out", device.Letter);
                    MediaRemoved?.Invoke(this, new MediaRemovedEvent(key, device.Letter));
                }
            }
        }
        finally
        {
            _checking.Release();
        }
    }
}
