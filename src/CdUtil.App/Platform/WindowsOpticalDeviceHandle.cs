using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;
using Microsoft.Win32.SafeHandles;

namespace CdUtil.App.Platform;

/// <summary>
/// A drive opened as <c>\\.\X:</c> for overlapped I/O. Disc requests go to the device; volume
/// and file requests go through the file system at the drive's letter.
/// </summary>
public sealed class WindowsOpticalDeviceHandle : IOpticalDeviceHandle
{
    private const int ErrorNoSuchDevice = 433;
    private const int ErrorDevNotExist = 55;
    private const int ErrorFileInvalid = 1006;
    private const int ErrorMediaChanged = 1110;

    private readonly SafeFileHandle _device;
    private readonly string _root;
    private volatile bool _valid = true;

    // A safe handle does not read as closed while a request still holds it.
    private volatile bool _disposed;

    internal WindowsOpticalDeviceHandle(SafeFileHandle device, string devicePath, char letter)
    {
        _device = device;
        DevicePath = devicePath;
        _root = letter + @":\";
    }

    internal string DevicePath { get; }

    public bool IsValid => _valid && !_disposed;

    // @spec DRIVE-032
    internal void Invalidate() => _valid = false;

    // @spec DRIVE-020, DRIVE-029
    public async Task<DeviceResult<byte[]>> ReadFullTocAsync(CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromReadTocEx, DeviceProtocol.FullTocRequest(), DeviceProtocol.FullTocBufferBytes, cancellationToken).ConfigureAwait(false);
        return reply.Succeeded ? new DeviceResult<byte[]>(0, DeviceProtocol.TrimFullToc(reply.Value!)) : reply;
    }

    // @spec DRIVE-021
    public async Task<DeviceResult<byte[]>> ReadCdTextPacksAsync(CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromReadTocEx, DeviceProtocol.CdTextRequest(), DeviceProtocol.CdTextBufferBytes, cancellationToken).ConfigureAwait(false);
        if (reply.Succeeded)
        {
            return new DeviceResult<byte[]>(0, DeviceProtocol.CdTextPacks(reply.Value!));
        }

        // Many drives refuse the request for a disc without CD-Text instead of answering empty.
        return DeviceProtocol.IsRefusal(reply.ErrorCode) ? new DeviceResult<byte[]>(0, []) : reply;
    }

    // @spec DRIVE-022
    public Task<DeviceResult<byte[]>> ReadRawAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken)
        => SendAsync(
            DeviceProtocol.IoctlCdromRawRead,
            DeviceProtocol.RawReadRequest(startSector, sectorCount),
            sectorCount * DeviceProtocol.AudioSectorBytes,
            cancellationToken);

    // @spec DRIVE-024
    public async Task<DeviceResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromSetSpeed, DeviceProtocol.SetSpeedRequest(kbPerSec), 0, cancellationToken).ConfigureAwait(false);
        return reply.Succeeded ? new DeviceResult<bool>(0, true)
            : DeviceProtocol.IsRefusal(reply.ErrorCode) ? new DeviceResult<bool>(0, false)
            : new DeviceResult<bool>(reply.ErrorCode, false);
    }

    // @spec DRIVE-051, DRIVE-052
    public async Task<DeviceResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromGetPerformance, DeviceProtocol.ReadPerformanceRequest(), DeviceProtocol.PerformanceBufferBytes, cancellationToken).ConfigureAwait(false);
        if (reply.Succeeded)
        {
            return new DeviceResult<int?>(0, DeviceProtocol.MaxReadSpeedKbPerSec(reply.Value!));
        }

        return DeviceProtocol.IsRefusal(reply.ErrorCode)
            ? new DeviceResult<int?>(0, null)
            : new DeviceResult<int?>(reply.ErrorCode, null);
    }

    // @spec DRIVE-053, DRIVE-054, DRIVE-055
    public Task<DeviceResult<BestReadSpeedAnswer>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
        => OnVolumeAsync(AskCapabilities, cancellationToken);

    // @spec DRIVE-055, DRIVE-057
    public Task<DeviceResult<ModePageAnswer>> ReadErrorRecoveryPageAsync(ModePageValues values, CancellationToken cancellationToken)
        => OnVolumeAsync(
            () => PassThrough(DeviceProtocol.ErrorRecoverySenseRequest(values), DeviceProtocol.ErrorRecoveryAnswer),
            cancellationToken);

    // @spec DRIVE-055, DRIVE-059
    public Task<DeviceResult<string?>> WriteErrorRecoveryPageAsync(byte[] page, CancellationToken cancellationToken)
        => OnVolumeAsync(
            () => PassThrough(DeviceProtocol.ErrorRecoverySelectRequest(page), DeviceProtocol.Refusal),
            cancellationToken);

    // @spec DRIVE-070, DRIVE-073
    public async Task<DeviceResult<string?>> ReadMediaCatalogNumberAsync(CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromReadQChannel, DeviceProtocol.MediaCatalogRequest(), DeviceProtocol.QChannelBufferBytes, cancellationToken).ConfigureAwait(false);
        return new DeviceResult<string?>(reply.ErrorCode, reply.Succeeded ? DeviceProtocol.MediaCatalogNumber(reply.Value!) : null);
    }

    // @spec DRIVE-070, DRIVE-073
    public async Task<DeviceResult<string?>> ReadTrackIsrcAsync(int trackNumber, CancellationToken cancellationToken)
    {
        var reply = await SendAsync(DeviceProtocol.IoctlCdromReadQChannel, DeviceProtocol.IsrcRequest(trackNumber), DeviceProtocol.QChannelBufferBytes, cancellationToken).ConfigureAwait(false);
        return new DeviceResult<string?>(reply.ErrorCode, reply.Succeeded ? DeviceProtocol.Isrc(reply.Value!) : null);
    }

    // @spec DRIVE-025
    public async Task<int> EjectAsync(CancellationToken cancellationToken)
        => (await SendAsync(DeviceProtocol.IoctlStorageEjectMedia, [], 0, cancellationToken).ConfigureAwait(false)).ErrorCode;

    // @spec DRIVE-026
    public Task<DeviceResult<VolumeInfo?>> ReadVolumeInfoAsync(CancellationToken cancellationToken)
        => OnVolumeAsync(() => VolumeFiles.VolumeInfo(_root), cancellationToken);

    // @spec DRIVE-027
    public Task<DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>> ListDirectoryAsync(string relativeDirectory, CancellationToken cancellationToken)
        => OnVolumeAsync(() => VolumeFiles.ListDirectory(_root, relativeDirectory, cancellationToken), cancellationToken);

    // @spec DRIVE-028
    public Task<DeviceResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
        => OnVolumeAsync(() => VolumeFiles.ReadFile(_root, relativePath, offset, count, cancellationToken), cancellationToken);

    /// <summary>Safe while requests are outstanding: they are cancelled and the handle closes after the last.</summary>
    // @spec DRIVE-056
    public void Dispose()
    {
        _disposed = true;

        // On a pool thread: cancelling may not return until the drive answers.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            OverlappedIo.Cancel(_device, 0);
            _device.Dispose();
        });
    }

    private DeviceResult<BestReadSpeedAnswer> AskCapabilities()
        => PassThrough(DeviceProtocol.ModeSensePassThroughRequest(), DeviceProtocol.PassThroughAnswer);

    /// <summary>
    /// Pass-through needs read and write access, which the handle for everything else does not
    /// have, and must be synchronous, so it has a handle of its own.
    /// </summary>
    private DeviceResult<T> PassThrough<T>(byte[] request, Func<byte[], T> answer)
    {
        using var device = NativeMethods.CreateFileW(
            $@"\\.\{_root[0]}:", NativeMethods.GenericRead | NativeMethods.GenericWrite,
            NativeMethods.ShareRead | NativeMethods.ShareWrite, 0, NativeMethods.OpenExisting, 0, 0);
        if (device.IsInvalid)
        {
            return new DeviceResult<T>(Marshal.GetLastWin32Error(), default);
        }

        var buffer = Marshal.AllocHGlobal(request.Length);
        try
        {
            Marshal.Copy(request, 0, buffer, request.Length);
            if (!NativeMethods.DeviceIoControl(device, DeviceProtocol.IoctlScsiPassThrough, buffer, request.Length, buffer, request.Length, out var returned, 0))
            {
                return new DeviceResult<T>(Marshal.GetLastWin32Error(), default);
            }

            var response = new byte[Math.Clamp(returned, 0, request.Length)];
            Marshal.Copy(buffer, response, 0, response.Length);
            return new DeviceResult<T>(0, answer(response));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private async Task<DeviceResult<byte[]>> SendAsync(uint code, byte[] input, int outputSize, CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return new DeviceResult<byte[]>(NativeMethods.ErrorInvalidHandle, null);
        }

        var reply = await OverlappedIo.DeviceIoControlAsync(_device, code, input, outputSize, cancellationToken).ConfigureAwait(false);
        Note(reply.ErrorCode);
        return reply;
    }

    private async Task<DeviceResult<T>> OnVolumeAsync<T>(Func<DeviceResult<T>> work, CancellationToken cancellationToken)
    {
        if (!IsValid)
        {
            return new DeviceResult<T>(NativeMethods.ErrorInvalidHandle, default);
        }

        DeviceResult<T> reply;
        try
        {
            reply = await BlockingIo.RunAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new DeviceResult<T>(NativeMethods.ErrorOperationAborted, default);
        }

        Note(reply.ErrorCode);
        return reply;
    }

    private void Note(int error)
    {
        if (error is NativeMethods.ErrorInvalidHandle or NativeMethods.ErrorDeviceNotConnected
            or ErrorNoSuchDevice or ErrorDevNotExist or ErrorFileInvalid or ErrorMediaChanged)
        {
            Invalidate();
        }
    }
}
