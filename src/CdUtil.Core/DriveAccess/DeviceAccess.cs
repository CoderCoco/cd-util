using System.Collections.Concurrent;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DriveAccess;

/// <summary>
/// The device layer as Drive access uses it: every request bounded by a timeout, the latest
/// enumeration remembered, drive keys and the selection of a drive by key.
/// </summary>
internal sealed class DeviceAccess
{
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan OtherTimeout = TimeSpan.FromSeconds(10);

    /// <summary>ERROR_SEM_TIMEOUT: the error code of a request that timed out.</summary>
    public const int TimedOut = 121;

    private readonly IOpticalDeviceLayer _layer;
    private readonly IClock _clock;
    private volatile IReadOnlyList<AttachedOpticalDevice> _lastSeen = Array.Empty<AttachedOpticalDevice>();

    /// <summary>
    /// The error recovery page each drive held before its retry count was lowered, for as long
    /// as it has not been given back.
    /// </summary>
    public ConcurrentDictionary<DriveKey, (byte[] Page, char Letter)> LoweredRetries { get; } = new();

    public DeviceAccess(IOpticalDeviceLayer layer, IClock clock)
    {
        _layer = layer;
        _clock = clock;
    }

    /// <summary>The attached optical drives. If Windows does not answer in time, the last answer it gave.</summary>
    public async Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateAsync(CancellationToken cancellationToken)
    {
        var reply = await RequestAsync(
            async token => new DeviceResult<IReadOnlyList<AttachedOpticalDevice>>(0, await _layer.EnumerateAsync(token).ConfigureAwait(false)),
            OtherTimeout,
            cancellationToken).ConfigureAwait(false);
        if (reply.Succeeded)
        {
            _lastSeen = reply.Value!;
        }

        return _lastSeen;
    }

    public Task<DeviceResult<IOpticalDeviceHandle>> OpenAsync(string devicePath, CancellationToken cancellationToken)
        => RequestAsync(
            token => _layer.OpenAsync(devicePath, token),
            OtherTimeout,
            cancellationToken,
            abandoned: late => late.Value?.Dispose());

    /// <summary>
    /// Makes one device request. A request that outlasts <paramref name="timeout"/> is cancelled
    /// and fails with error 121, without waiting for the device to acknowledge the cancellation.
    /// </summary>
    // @spec DRIVE-030, DRIVE-031, DRIVE-048
    public async Task<DeviceResult<T>> RequestAsync<T>(
        Func<CancellationToken, Task<DeviceResult<T>>> request,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action<DeviceResult<T>>? abandoned = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = request(requestCancellation.Token);
        if (!pending.IsCompleted)
        {
            using var timerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var timer = _clock.DelayAsync(timeout, timerCancellation.Token);
            await Task.WhenAny(pending, timer).ConfigureAwait(false);
            if (!pending.IsCompleted)
            {
                requestCancellation.Cancel();
                if (abandoned is not null)
                {
                    _ = pending.ContinueWith(
                        task => abandoned(task.Result),
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return new DeviceResult<T>(TimedOut, default);
            }

            timerCancellation.Cancel();
        }

        var reply = await pending.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return reply;
    }

    // @spec DRIVE-002, DRIVE-004
    public static DriveKey KeyOf(AttachedOpticalDevice device)
        => new(string.IsNullOrWhiteSpace(device.SerialNumber)
            ? $"{device.Vendor} {device.Product}"
            : device.SerialNumber);

    /// <summary>
    /// The drive a caller means by a key: the only one with it, or among several the one with the
    /// letter the caller last knew; null when there is none or they cannot be told apart.
    /// </summary>
    // @spec DRIVE-003, DRIVE-005
    public static AttachedOpticalDevice? Select(
        IReadOnlyList<AttachedOpticalDevice> devices, DriveKey driveKey, char? lastKnownLetter)
    {
        var matches = devices.Where(d => KeyOf(d) == driveKey).ToArray();
        if (matches.Length <= 1)
        {
            return matches.FirstOrDefault();
        }

        return lastKnownLetter is { } letter
            ? matches.FirstOrDefault(d => char.ToUpperInvariant(d.Letter) == char.ToUpperInvariant(letter))
            : null;
    }

    public static OpticalDriveInfo InfoOf(AttachedOpticalDevice device)
        => new(
            new DriveDetails(KeyOf(device), device.Letter, device.Vendor, device.Product, device.FirmwareRevision),
            device.MediaPresent);
}
