using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;

namespace CdUtil.Tests.DriveAccess.Fakes;

public enum DeviceOp
{
    ReadFullToc,
    ReadCdTextPacks,
    ReadRawAudio,
    SetSpeed,
    GetMaxReadSpeed,
    GetBestReadSpeed,
    Eject,
    ReadVolumeInfo,
    ListDirectory,
    ReadFile,
    ReadCatalog,
    ReadIsrc,
    ReadRecoveryPage,
    WriteRecoveryPage,
}

/// <summary>One request a fake device received.</summary>
public sealed record DeviceRequest(DeviceOp Op, int HandleId, int StartSector = 0, int SectorCount = 0, string Path = "", long Offset = 0, int Count = 0, int KbPerSec = 0);

/// <summary>A request the fake device is sitting on, as a hung drive would.</summary>
public sealed class HungRequest
{
    public HungRequest(DeviceOp op) => Op = op;

    public DeviceOp Op { get; }

    public volatile bool Cancelled;
}

/// <summary>Windows error codes the fakes and tests use.</summary>
public static class Win32
{
    public const int InvalidHandle = 6;
    public const int NotReady = 21;
    public const int Crc = 23;
    public const int OperationAborted = 995;
    public const int IoDevice = 1117;
    public const int DeviceNotConnected = 1167;
}

/// <summary>
/// A fake optical drive: its descriptor strings, its disc, and a script of requests that fail
/// or hang. The test changes it at any time, as the real world would.
/// </summary>
public sealed class FakeDevice
{
    private readonly object _gate = new();
    private readonly List<DeviceRequest> _requests = new();
    private readonly List<HungRequest> _hung = new();
    private readonly Dictionary<DeviceOp, Queue<Step>> _script = new();
    private readonly Dictionary<DeviceOp, Step> _always = new();

    public FakeDevice(char letter, string vendor, string product, string firmware, string? serial)
    {
        Letter = letter;
        Vendor = vendor;
        Product = product;
        Firmware = firmware;
        Serial = serial;
        DevicePath = $@"\\?\fake-cdrom#{Guid.NewGuid():N}";
    }

    public string DevicePath { get; }
    public char Letter { get; set; }
    public string Vendor { get; }
    public string Product { get; }
    public string Firmware { get; }
    public string? Serial { get; }
    public volatile bool Attached = true;
    public volatile bool MediaPresent = true;
    public int Generation;
    public int HandlesOpened;

    public byte[] FullToc { get; set; } = FullTocBuilder.SimpleAudioDisc();
    public byte[] CdTextPacks { get; set; } = Array.Empty<byte>();
    public string? CatalogNumber { get; set; }
    public string? Isrc { get; set; }
    public bool SpeedAccepted { get; set; } = true;
    /// <summary>The fastest speed the drive states, or null when it does not say.</summary>
    public int? MaxReadSpeed { get; set; }
    /// <summary>What the drive's capabilities record says; by default it names no speed.</summary>
    public BestReadSpeedAnswer BestReadSpeed { get; set; } = new(null, "the drive did not say");
    // The read error recovery page: page code, length, recovery bits, read retry count.
    public byte ReadRetries { get; set; } = 20;
    public byte DefaultReadRetries { get; set; } = 20;
    public bool RetriesChangeable { get; set; } = true;
    public bool HasRecoveryPage { get; set; } = true;

    /// <summary>Takes a new page and keeps the count it had, as some drives do.</summary>
    public bool IgnoresRecoveryPage { get; set; }

    public string? RefusesRecoveryPage { get; set; }
    public List<byte[]> PagesWritten { get; } = new();

    public ModePageAnswer RecoveryPage(ModePageValues values)
    {
        if (!HasRecoveryPage) return new ModePageAnswer(null, "the drive answered SCSI status 0x02, sense 5/24/00");
        var retries = values switch
        {
            ModePageValues.Changeable => RetriesChangeable ? (byte)0xFF : (byte)0,
            ModePageValues.Default => DefaultReadRetries,
            _ => ReadRetries,
        };
        var bits = values == ModePageValues.Changeable ? (byte)0 : (byte)0xC0;
        return new ModePageAnswer(new byte[] { 0x81, 0x0A, bits, retries, 0, 0, 0, 0, 5, 0, 0, 0 }, null);
    }

    public string? TakeRecoveryPage(byte[] page)
    {
        PagesWritten.Add(page.ToArray());
        if (RefusesRecoveryPage is { } why) return why;
        if (!IgnoresRecoveryPage) ReadRetries = page[3];
        return null;
    }

    public VolumeInfo? Volume { get; set; } = new VolumeInfo("CDFS", "Audio CD", 0x1234ABCD, 0);
    public Dictionary<string, List<DeviceDirectoryEntry>> Directories { get; } = new(StringComparer.OrdinalIgnoreCase) { [""] = new() };
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DeviceRequest> Requests
    {
        get { lock (_gate) { return _requests.ToArray(); } }
    }

    public IReadOnlyList<DeviceRequest> RequestsOf(DeviceOp op) => Requests.Where(r => r.Op == op).ToArray();

    public IReadOnlyList<HungRequest> Hung
    {
        get { lock (_gate) { return _hung.ToArray(); } }
    }

    /// <summary>The next request of this kind fails with the code; <paramref name="asItFails"/> runs first (e.g. the drive drops).</summary>
    public void FailNext(DeviceOp op, int errorCode, Action? asItFails = null) => Enqueue(op, new Step(errorCode, false, asItFails));

    /// <summary>The next request of this kind never answers until it is cancelled.</summary>
    public void HangNext(DeviceOp op) => Enqueue(op, new Step(0, true, null));

    public void FailAlways(DeviceOp op, int errorCode)
    {
        lock (_gate) { _always[op] = new Step(errorCode, false, null); }
    }

    public void HangAlways(DeviceOp op)
    {
        lock (_gate) { _always[op] = new Step(0, true, null); }
    }

    /// <summary>The bytes this fake stores for one audio sector: distinct per sector and per position.</summary>
    public static byte[] AudioSector(int sector)
    {
        var bytes = new byte[2352];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)((sector * 31) + (i * 7) + (sector >> 8));
        }

        return bytes;
    }

    public static byte[] AudioSectors(int startSector, int count)
    {
        var bytes = new byte[count * 2352];
        for (var i = 0; i < count; i++)
        {
            AudioSector(startSector + i).CopyTo(bytes, i * 2352);
        }

        return bytes;
    }

    internal Task<DeviceResult<T>> RunAsync<T>(DeviceRequest request, bool handleValid, CancellationToken cancellationToken, Func<DeviceResult<T>> normal)
    {
        Step? step = null;
        lock (_gate)
        {
            _requests.Add(request);
            if (handleValid)
            {
                if (_script.TryGetValue(request.Op, out var queue) && queue.Count > 0)
                {
                    step = queue.Dequeue();
                }
                else if (_always.TryGetValue(request.Op, out var always))
                {
                    step = always;
                }
            }
        }

        if (!handleValid)
        {
            return Task.FromResult(new DeviceResult<T>(Win32.InvalidHandle, default));
        }

        if (step is null)
        {
            return Task.FromResult(normal());
        }

        if (!step.Hang)
        {
            step.AsItFails?.Invoke();
            return Task.FromResult(new DeviceResult<T>(step.ErrorCode, default));
        }

        var hung = new HungRequest(request.Op);
        lock (_gate) { _hung.Add(hung); }
        var completion = new TaskCompletionSource<DeviceResult<T>>();
        cancellationToken.Register(() =>
        {
            hung.Cancelled = true;
            completion.TrySetResult(new DeviceResult<T>(Win32.OperationAborted, default));
        });
        return completion.Task;
    }

    private void Enqueue(DeviceOp op, Step step)
    {
        lock (_gate)
        {
            if (!_script.TryGetValue(op, out var queue))
            {
                _script[op] = queue = new Queue<Step>();
            }

            queue.Enqueue(step);
        }
    }

    private sealed record Step(int ErrorCode, bool Hang, Action? AsItFails);
}

/// <summary>The fake Windows device layer: the set of attached fake drives and the change notification.</summary>
public sealed class FakeDeviceLayer : IOpticalDeviceLayer
{
    private readonly object _gate = new();
    private readonly List<FakeDevice> _devices = new();
    private int _nextHandleId;

    public event EventHandler? DeviceChangeNotified;

    public int EnumerateCalls;

    public FakeDevice Attach(FakeDevice device)
    {
        lock (_gate)
        {
            if (!_devices.Contains(device))
            {
                _devices.Add(device);
            }
        }

        device.Attached = true;
        return device;
    }

    /// <summary>The drive disappears from Windows; every handle open on it goes stale.</summary>
    public void Detach(FakeDevice device)
    {
        device.Attached = false;
        Interlocked.Increment(ref device.Generation);
    }

    public void Reattach(FakeDevice device, char letter)
    {
        device.Letter = letter;
        Attach(device);
    }

    /// <summary>Delivers a Windows device-change message.</summary>
    public void NotifyChange() => DeviceChangeNotified?.Invoke(this, EventArgs.Empty);

    public Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref EnumerateCalls);
        lock (_gate)
        {
            IReadOnlyList<AttachedOpticalDevice> list = _devices
                .Where(d => d.Attached)
                .Select(d => new AttachedOpticalDevice(d.DevicePath, d.Letter, d.Vendor, d.Product, d.Firmware, d.Serial, d.MediaPresent))
                .ToArray();
            return Task.FromResult(list);
        }
    }

    public Task<DeviceResult<IOpticalDeviceHandle>> OpenAsync(string devicePath, CancellationToken cancellationToken)
    {
        FakeDevice? device;
        lock (_gate)
        {
            device = _devices.FirstOrDefault(d => d.Attached && d.DevicePath == devicePath);
        }

        if (device is null)
        {
            return Task.FromResult(new DeviceResult<IOpticalDeviceHandle>(Win32.DeviceNotConnected, null));
        }

        Interlocked.Increment(ref device.HandlesOpened);
        IOpticalDeviceHandle handle = new FakeHandle(device, Interlocked.Increment(ref _nextHandleId));
        return Task.FromResult(new DeviceResult<IOpticalDeviceHandle>(0, handle));
    }

    private sealed class FakeHandle : IOpticalDeviceHandle
    {
        private readonly FakeDevice _device;
        private readonly int _id;
        private readonly int _generation;
        private volatile bool _disposed;

        public FakeHandle(FakeDevice device, int id)
        {
            _device = device;
            _id = id;
            _generation = Volatile.Read(ref device.Generation);
        }

        public bool IsValid => !_disposed && _device.Attached && _generation == Volatile.Read(ref _device.Generation);

        public void Dispose() => _disposed = true;

        public Task<DeviceResult<byte[]>> ReadFullTocAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadFullToc, _id), IsValid, cancellationToken,
                () => NeedsMedia(() => _device.FullToc));

        public Task<DeviceResult<byte[]>> ReadCdTextPacksAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadCdTextPacks, _id), IsValid, cancellationToken,
                () => NeedsMedia(() => _device.CdTextPacks));

        public Task<DeviceResult<byte[]>> ReadRawAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadRawAudio, _id, StartSector: startSector, SectorCount: sectorCount), IsValid, cancellationToken,
                () => NeedsMedia(() => FakeDevice.AudioSectors(startSector, sectorCount)));

        public Task<DeviceResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.SetSpeed, _id, KbPerSec: kbPerSec), IsValid, cancellationToken,
                () => new DeviceResult<bool>(0, _device.SpeedAccepted));

        public Task<DeviceResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.GetMaxReadSpeed, _id), IsValid, cancellationToken,
                () => new DeviceResult<int?>(0, _device.MaxReadSpeed));

        public Task<DeviceResult<BestReadSpeedAnswer>> GetBestReadSpeedAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.GetBestReadSpeed, _id), IsValid, cancellationToken,
                () => new DeviceResult<BestReadSpeedAnswer>(0, _device.BestReadSpeed));

        public Task<DeviceResult<ModePageAnswer>> ReadErrorRecoveryPageAsync(ModePageValues values, CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadRecoveryPage, _id), IsValid, cancellationToken,
                () => new DeviceResult<ModePageAnswer>(0, _device.RecoveryPage(values)));

        public Task<DeviceResult<string?>> WriteErrorRecoveryPageAsync(byte[] page, CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.WriteRecoveryPage, _id), IsValid, cancellationToken,
                () => new DeviceResult<string?>(0, _device.TakeRecoveryPage(page)));

        public Task<DeviceResult<string?>> ReadMediaCatalogNumberAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadCatalog, _id), IsValid, cancellationToken,
                () => new DeviceResult<string?>(0, _device.CatalogNumber));

        public Task<DeviceResult<string?>> ReadTrackIsrcAsync(int trackNumber, CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadIsrc, _id, Count: trackNumber), IsValid, cancellationToken,
                () => new DeviceResult<string?>(0, _device.Isrc));

        public async Task<int> EjectAsync(CancellationToken cancellationToken)
        {
            var result = await _device.RunAsync(new DeviceRequest(DeviceOp.Eject, _id), IsValid, cancellationToken,
                () => new DeviceResult<bool>(0, true));
            return result.ErrorCode;
        }

        public Task<DeviceResult<VolumeInfo?>> ReadVolumeInfoAsync(CancellationToken cancellationToken) =>
            _device.RunAsync(new DeviceRequest(DeviceOp.ReadVolumeInfo, _id), IsValid, cancellationToken,
                () => new DeviceResult<VolumeInfo?>(0, _device.Volume));

        public Task<DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>> ListDirectoryAsync(string relativeDirectory, CancellationToken cancellationToken)
        {
            var key = relativeDirectory.Trim('\\');
            return _device.RunAsync(new DeviceRequest(DeviceOp.ListDirectory, _id, Path: key), IsValid, cancellationToken,
                () => _device.Directories.TryGetValue(key, out var entries)
                    ? new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(0, entries.ToArray())
                    : new DeviceResult<IReadOnlyList<DeviceDirectoryEntry>>(3, null));
        }

        public Task<DeviceResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
        {
            var key = relativePath.TrimStart('\\');
            return _device.RunAsync(new DeviceRequest(DeviceOp.ReadFile, _id, Path: key, Offset: offset, Count: count), IsValid, cancellationToken,
                () => _device.Files.TryGetValue(key, out var content) && offset + count <= content.Length
                    ? new DeviceResult<byte[]>(0, content.AsSpan((int)offset, count).ToArray())
                    : new DeviceResult<byte[]>(2, null));
        }

        private DeviceResult<byte[]> NeedsMedia(Func<byte[]> read) =>
            _device.MediaPresent ? new DeviceResult<byte[]>(0, read()) : new DeviceResult<byte[]>(Win32.NotReady, null);
    }
}
