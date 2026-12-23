using CdUtil.Core.Contracts;

namespace CdUtil.Core.DriveAccess;

/// <summary>The operations of one optical drive, selected by drive key and last known letter.</summary>
public sealed class OpticalDrive : IOpticalDrive
{
    private const int SectorBytes = 2352;
    private const int MaxSectorsPerRequest = 26;

    // The read error recovery page: page code, length, recovery bits, read retry count.
    private const int RetryCountAt = 3;

    private const int ErrorInvalidData = 13;
    private const int ErrorReadFault = 30;
    private const int ErrorDeviceNotConnected = 1167;

    private readonly DeviceAccess _access;
    private readonly IDiagnostics _diagnostics;
    private readonly char? _lastKnownLetter;
    private readonly object _gate = new();
    private (string DevicePath, IOpticalDeviceHandle Handle)? _open;

    public OpticalDrive(IOpticalDeviceLayer deviceLayer, IClock clock, IDiagnostics diagnostics, DriveKey driveKey, char? lastKnownLetter)
        : this(new DeviceAccess(deviceLayer, clock), diagnostics, driveKey, lastKnownLetter)
    {
    }

    internal OpticalDrive(DeviceAccess access, IDiagnostics diagnostics, DriveKey driveKey, char? lastKnownLetter)
    {
        _access = access;
        _diagnostics = diagnostics;
        DriveKey = driveKey;
        _lastKnownLetter = lastKnownLetter;
    }

    public DriveKey DriveKey { get; }

    // @spec DRIVE-020
    public Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken)
        => RunAsync(
            async path =>
            {
                var reply = await ReadFullTocAsync(path, cancellationToken).ConfigureAwait(false);
                if (!reply.Succeeded)
                {
                    return new DeviceResult<TableOfContents>(reply.ErrorCode, null);
                }

                var toc = FullToc.Parse(reply.Value!);
                return new DeviceResult<TableOfContents>(toc is null ? ErrorInvalidData : 0, toc);
            },
            isRead: false,
            cancellationToken);

    // @spec DRIVE-021
    public Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken)
        => RunAsync(
            async path =>
            {
                var reply = await SendAsync(path, (handle, token) => handle.ReadCdTextPacksAsync(token), DeviceAccess.OtherTimeout, cancellationToken).ConfigureAwait(false);
                if (!reply.Succeeded)
                {
                    return new DeviceResult<RawCdText>(reply.ErrorCode, null);
                }

                var packs = reply.Value ?? Array.Empty<byte>();
                return new DeviceResult<RawCdText>(0, new RawCdText(packs.Length > 0, packs));
            },
            isRead: false,
            cancellationToken);

    // @spec DRIVE-022, DRIVE-023
    public Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sectorCount);
        return RunAsync(
            async path =>
            {
                var audio = new byte[checked(sectorCount * SectorBytes)];
                for (var done = 0; done < sectorCount; done += MaxSectorsPerRequest)
                {
                    var first = startSector + done;
                    var count = Math.Min(MaxSectorsPerRequest, sectorCount - done);
                    var reply = await SendAsync(path, (handle, token) => handle.ReadRawAudioAsync(first, count, token), DeviceAccess.ReadTimeout, cancellationToken).ConfigureAwait(false);
                    if (!reply.Succeeded)
                    {
                        return new DeviceResult<byte[]>(reply.ErrorCode, null);
                    }

                    if (reply.Value?.Length != count * SectorBytes)
                    {
                        return new DeviceResult<byte[]>(ErrorReadFault, null);
                    }

                    reply.Value.CopyTo(audio, done * SectorBytes);
                }

                return new DeviceResult<byte[]>(0, audio);
            },
            isRead: true,
            cancellationToken);
    }

    // @spec DRIVE-024
    public Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken)
        => RunAsync(
            path => SendAsync(path, (handle, token) => handle.SetSpeedAsync(kbPerSec, token), DeviceAccess.OtherTimeout, cancellationToken),
            isRead: false,
            cancellationToken);

    /// <summary>
    /// Changes the read retry count and nothing else, and only downwards. The recovery bits are
    /// left as they are: some of them let the drive make audio up or skip its error correction.
    /// </summary>
    // @spec DRIVE-057, DRIVE-058, DRIVE-059, DRIVE-060, DRIVE-061, DRIVE-062
    public async Task<bool> LimitReadRetriesAsync(int retries, CancellationToken cancellationToken)
    {
        var limit = (byte)Math.Clamp(retries, 0, byte.MaxValue);
        var current = await RecoveryPageAsync(ModePageValues.Current, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return false;
        }

        if (current[RetryCountAt] <= limit)
        {
            if (_access.LoweredRetries.ContainsKey(DriveKey))
            {
                return true;
            }

            // Left low by a run that ended before it could put it back: the drive's default is
            // then what it had.
            var usual = await RecoveryPageAsync(ModePageValues.Default, cancellationToken).ConfigureAwait(false);
            if (current[RetryCountAt] == limit && usual is not null && usual[RetryCountAt] > limit)
            {
                var given = (byte[])current.Clone();
                given[RetryCountAt] = usual[RetryCountAt];
                await HoldAsync(given, cancellationToken).ConfigureAwait(false);
                Log($"Drive read retries were already {limit}; the drive's usual {usual[RetryCountAt]} is put back after");
                return true;
            }

            Log($"Drive read retries are {current[RetryCountAt]} already; left alone");
            return false;
        }

        var changeable = await RecoveryPageAsync(ModePageValues.Changeable, cancellationToken).ConfigureAwait(false);
        if (changeable is null || changeable[RetryCountAt] == 0)
        {
            Log($"Drive read retries stay {current[RetryCountAt]}: the drive does not let them be changed");
            return false;
        }

        var lowered = (byte[])current.Clone();
        lowered[RetryCountAt] = limit;

        // Remembered before the write: a write that is not answered may still have been taken.
        await HoldAsync(current, cancellationToken).ConfigureAwait(false);
        var refused = await WriteRecoveryPageAsync(lowered, cancellationToken).ConfigureAwait(false);
        var held = await RecoveryPageAsync(ModePageValues.Current, cancellationToken).ConfigureAwait(false);
        if (held is not null && held[RetryCountAt] <= limit)
        {
            Log($"Drive read retries lowered from {current[RetryCountAt]} to {held[RetryCountAt]}");
            return true;
        }

        if (held is not null && held[RetryCountAt] == current[RetryCountAt])
        {
            _access.LoweredRetries.TryRemove(DriveKey, out _);
        }

        Log($"Drive read retries could not be lowered from {current[RetryCountAt]}: "
            + (refused ?? (held is null ? "the drive did not say what it holds" : $"the drive holds {held[RetryCountAt]}")));
        return false;
    }

    // @spec DRIVE-063
    public async Task RestoreReadRetriesAsync(CancellationToken cancellationToken)
    {
        if (!_access.LoweredRetries.TryGetValue(DriveKey, out var was))
        {
            return;
        }

        var refused = await WriteRecoveryPageAsync(was.Page, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            Log($"Drive read retries could not be put back to {was.Page[RetryCountAt]}: {refused}");
            return;
        }

        _access.LoweredRetries.TryRemove(DriveKey, out _);
        Log($"Drive read retries put back to {was.Page[RetryCountAt]}");
    }

    private async Task HoldAsync(byte[] page, CancellationToken cancellationToken)
    {
        var device = await FindDeviceAsync(cancellationToken).ConfigureAwait(false);
        _access.LoweredRetries[DriveKey] = (page, device?.Letter ?? _lastKnownLetter ?? default);
    }

    private async Task<byte[]?> RecoveryPageAsync(ModePageValues values, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            path => SendAsync(path, (handle, token) => handle.ReadErrorRecoveryPageAsync(values, token), DeviceAccess.OtherTimeout, cancellationToken),
            isRead: false,
            cancellationToken).ConfigureAwait(false);
        var page = result.Value?.Page;
        if (page is { Length: > RetryCountAt })
        {
            return page;
        }

        Log($"Drive read retry setting ({values.ToString().ToLowerInvariant()}) not known: "
            + (result.Failure is { } failure ? $"Windows error {failure.WindowsErrorCode}" : result.Value?.WhyUnknown ?? "the drive did not say"));
        return null;
    }

    /// <summary>Null when the drive took the page, and otherwise why not.</summary>
    private async Task<string?> WriteRecoveryPageAsync(byte[] page, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            path => SendAsync(path, (handle, token) => handle.WriteErrorRecoveryPageAsync(page, token), DeviceAccess.OtherTimeout, cancellationToken),
            isRead: false,
            cancellationToken).ConfigureAwait(false);
        return result.Failure is { } failure ? $"Windows error {failure.WindowsErrorCode}" : result.Value;
    }

    private void Log(string message) => _diagnostics.Log(LogLevel.Info, "DriveAccess", null, message);

    // @spec DRIVE-025
    public async Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            path => SendAsync(
                path,
                async (handle, token) => new DeviceResult<bool>(await handle.EjectAsync(token).ConfigureAwait(false), true),
                DeviceAccess.OtherTimeout,
                cancellationToken),
            isRead: false,
            cancellationToken).ConfigureAwait(false);
        return result.Failure;
    }

    /// <summary>
    /// Extra information only: a request refused or not answered is not classified as a drive
    /// failure and starts no probe.
    /// </summary>
    // @spec DRIVE-070, DRIVE-071, DRIVE-072
    public async Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken)
    {
        var unanswered = new DiscCode(false, null);
        var device = await FindDeviceAsync(cancellationToken).ConfigureAwait(false);
        if (device is null)
        {
            return new DiscCodes(unanswered, unanswered, isrcTrack);
        }

        var barcode = await SendAsync(device.DevicePath, (handle, token) => handle.ReadMediaCatalogNumberAsync(token), DeviceAccess.OtherTimeout, cancellationToken).ConfigureAwait(false);
        // A drive that sat on one such question is not asked the next.
        var isrc = barcode.ErrorCode == DeviceAccess.TimedOut
            ? new DeviceResult<string?>(DeviceAccess.TimedOut, null)
            : await SendAsync(device.DevicePath, (handle, token) => handle.ReadTrackIsrcAsync(isrcTrack, token), DeviceAccess.OtherTimeout, cancellationToken).ConfigureAwait(false);
        return new DiscCodes(CodeOf(barcode), CodeOf(isrc), isrcTrack);

        static DiscCode CodeOf(DeviceResult<string?> reply) => new(reply.Succeeded, reply.Succeeded ? reply.Value : null);
    }

    // @spec DRIVE-051, DRIVE-052
    public async Task<DriveResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            path => SendAsync(path, (handle, token) => handle.GetMaxReadSpeedAsync(token), DeviceAccess.OtherTimeout, cancellationToken),
            isRead: false,
            cancellationToken).ConfigureAwait(false);

        // A drive that is healthy and still fails the question has simply not answered it.
        if (result.Failure is { Kind: DriveFailureKind.Failed })
        {
            return new DriveResult<int?>(null, null);
        }

        return result.Value is <= 0 ? new DriveResult<int?>(null, null) : result;
    }

    // @spec DRIVE-053, DRIVE-054
    public async Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            path => SendAsync(path, (handle, token) => handle.GetBestReadSpeedAsync(token), DeviceAccess.OtherTimeout, cancellationToken),
            isRead: false,
            cancellationToken).ConfigureAwait(false);

        // The question does not depend on the disc, so only a missing drive is a failure.
        if (result.Failure is { Kind: DriveFailureKind.DriveGone } gone)
        {
            return new DriveResult<int?>(null, gone);
        }

        if (result.Value?.KbPerSec is > 0 and var speed)
        {
            return new DriveResult<int?>(speed, null);
        }

        var why = result.Failure is { } failure ? $"Windows error {failure.WindowsErrorCode}"
            : result.Value?.KbPerSec is not null ? "the drive states a speed of zero"
            : result.Value?.WhyUnknown ?? "the drive did not say";
        _diagnostics.Log(LogLevel.Info, "DriveAccess", null, $"Drive best read speed not known: {why}");
        return new DriveResult<int?>(null, null);
    }

    // @spec DRIVE-026
    public Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken)
        => RunAsync(
            async path =>
            {
                var reply = await SendAsync(path, (handle, token) => handle.ReadVolumeInfoAsync(token), DeviceAccess.OtherTimeout, cancellationToken).ConfigureAwait(false);
                return reply.Succeeded
                    ? new DeviceResult<VolumeRead>(0, new VolumeRead(reply.Value is not null, reply.Value))
                    : new DeviceResult<VolumeRead>(reply.ErrorCode, null);
            },
            isRead: false,
            cancellationToken);

    // @spec DRIVE-027
    public Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken)
        => RunAsync(
            async path =>
            {
                var found = new List<DriveFileEntry>();
                var directories = new Queue<string>();
                directories.Enqueue("");
                while (directories.TryDequeue(out var directory))
                {
                    var reply = await SendAsync(path, (handle, token) => handle.ListDirectoryAsync(directory, token), DeviceAccess.OtherTimeout, cancellationToken).ConfigureAwait(false);
                    if (!reply.Succeeded)
                    {
                        return new DeviceResult<IReadOnlyList<DriveFileEntry>>(reply.ErrorCode, null);
                    }

                    foreach (var entry in reply.Value!)
                    {
                        var relative = directory.Length == 0 ? entry.Name : $@"{directory}\{entry.Name}";
                        found.Add(new DriveFileEntry(relative, entry.IsFolder ? 0 : entry.SizeBytes, entry.IsFolder));
                        if (entry.IsFolder)
                        {
                            directories.Enqueue(relative);
                        }
                    }
                }

                return new DeviceResult<IReadOnlyList<DriveFileEntry>>(0, found);
            },
            isRead: false,
            cancellationToken);

    // @spec DRIVE-028
    public Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
        => RunAsync(
            path => SendAsync(path, (handle, token) => handle.ReadFileAsync(relativePath, offset, count, token), DeviceAccess.ReadTimeout, cancellationToken),
            isRead: true,
            cancellationToken);

    // @spec DRIVE-029
    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var device = await FindDeviceAsync(cancellationToken).ConfigureAwait(false);
        return device is not null
            && (await ReadFullTocAsync(device.DevicePath, cancellationToken).ConfigureAwait(false)).Succeeded;
    }

    /// <summary>Runs one operation on the selected drive and classifies its failure.</summary>
    // @spec DRIVE-046, DRIVE-049
    private async Task<DriveResult<T>> RunAsync<T>(
        Func<string, Task<DeviceResult<T>>> operation, bool isRead, CancellationToken cancellationToken)
    {
        var device = await FindDeviceAsync(cancellationToken).ConfigureAwait(false);
        if (device is null)
        {
            return new DriveResult<T>(
                default,
                new DriveFailure(DriveFailureKind.DriveGone, ErrorDeviceNotConnected, DriveProbeResult.DriveNotAttached));
        }

        var reply = await operation(device.DevicePath).ConfigureAwait(false);
        if (reply.Succeeded)
        {
            return new DriveResult<T>(reply.Value, null);
        }

        var failure = await ClassifyAsync(device.DevicePath, reply.ErrorCode, isRead, cancellationToken).ConfigureAwait(false);
        return new DriveResult<T>(default, failure);
    }

    /// <summary>
    /// Probes the drive the operation ran on. The error code is recorded but plays no part in
    /// the classification.
    /// </summary>
    // @spec DRIVE-040, DRIVE-041, DRIVE-042, DRIVE-043, DRIVE-044, DRIVE-045
    private async Task<DriveFailure> ClassifyAsync(
        string devicePath, int errorCode, bool isRead, CancellationToken cancellationToken)
    {
        var devices = await _access.EnumerateAsync(cancellationToken).ConfigureAwait(false);
        var device = devices.FirstOrDefault(d => d.DevicePath == devicePath);

        DriveFailureKind kind;
        DriveProbeResult probe;
        if (device is null)
        {
            (kind, probe) = (DriveFailureKind.DriveGone, DriveProbeResult.DriveNotAttached);
        }
        else if (!device.MediaPresent)
        {
            (kind, probe) = (DriveFailureKind.MediaGone, DriveProbeResult.NoMedia);
        }
        else if (!(await ReadFullTocAsync(devicePath, cancellationToken).ConfigureAwait(false)).Succeeded)
        {
            (kind, probe) = (DriveFailureKind.Unresponsive, DriveProbeResult.HealthCheckFailed);
        }
        else
        {
            (kind, probe) = (isRead ? DriveFailureKind.Unreadable : DriveFailureKind.Failed, DriveProbeResult.HealthCheckSucceeded);
        }

        // After anything worse than a bad spot, the next operation starts from a new handle.
        if (kind != DriveFailureKind.Unreadable)
        {
            Close();
        }

        return new DriveFailure(kind, errorCode, probe);
    }

    private async Task<AttachedOpticalDevice?> FindDeviceAsync(CancellationToken cancellationToken)
    {
        var devices = await _access.EnumerateAsync(cancellationToken).ConfigureAwait(false);
        return DeviceAccess.Select(devices, DriveKey, _lastKnownLetter);
    }

    private Task<DeviceResult<byte[]>> ReadFullTocAsync(string devicePath, CancellationToken cancellationToken)
        => SendAsync(devicePath, (handle, token) => handle.ReadFullTocAsync(token), DeviceAccess.OtherTimeout, cancellationToken);

    /// <summary>One request on the drive's handle, opening the drive first if the handle held is unusable.</summary>
    // @spec DRIVE-032
    private async Task<DeviceResult<T>> SendAsync<T>(
        string devicePath,
        Func<IOpticalDeviceHandle, CancellationToken, Task<DeviceResult<T>>> request,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        IOpticalDeviceHandle? handle = null;
        lock (_gate)
        {
            if (_open is { } open && open.DevicePath == devicePath && open.Handle.IsValid)
            {
                handle = open.Handle;
            }
        }

        if (handle is null)
        {
            Close();
            var opened = await _access.OpenAsync(devicePath, cancellationToken).ConfigureAwait(false);
            if (!opened.Succeeded)
            {
                return new DeviceResult<T>(opened.ErrorCode, default);
            }

            handle = opened.Value!;
            lock (_gate)
            {
                _open?.Handle.Dispose();
                _open = (devicePath, handle);
            }
        }

        var reply = await _access.RequestAsync(token => request(handle, token), timeout, cancellationToken).ConfigureAwait(false);
        if (reply.ErrorCode == DeviceAccess.TimedOut)
        {
            // The abandoned request may still hold this handle.
            Close();
        }

        return reply;
    }

    private void Close()
    {
        lock (_gate)
        {
            _open?.Handle.Dispose();
            _open = null;
        }
    }
}
