using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CdUtil.Core.DriveAccess;
using Microsoft.Win32.SafeHandles;

namespace CdUtil.App.Platform;

/// <summary>
/// The Windows optical device layer: SetupAPI enumeration, device-change messages and opening.
/// Each drive is queried on its own pool thread; one that does not answer in time is reported as
/// it was last seen, so a hung drive delays nothing else.
/// </summary>
// @spec DRIVE-001, DRIVE-010, DRIVE-011, DRIVE-012, DRIVE-013
public sealed class WindowsOpticalDeviceLayer : IOpticalDeviceLayer, IDisposable
{
    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceInterface = 0x10;
    private static readonly TimeSpan ProbeWait = TimeSpan.FromSeconds(3);

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData
    {
        public int Size;
        public Guid Class;
        public int Flags;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public nint Status;
        public nint Information;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, nint parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint deviceInfo, ref Guid classGuid, int index, ref InterfaceData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(nint set, ref InterfaceData data, nint detail, int detailSize, out int requiredSize, nint deviceInfo);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);

    // Gives the NTSTATUS, which tells "no disc" from "not ready yet" where Win32 does not.
    [DllImport("ntdll.dll")]
    private static extern uint NtDeviceIoControlFile(SafeFileHandle file, nint completion, nint apc, nint apcContext, ref IoStatusBlock status, uint code, nint input, int inputSize, nint output, int outputSize);

    private readonly record struct DeviceNumber(uint Type, uint Number);

    private sealed record Probe(DeviceNumber Number, string Vendor, string Product, string Revision, string? Serial, bool MediaPresent);

    private sealed class DriveState
    {
        public Probe? Last;
        public Task? Running;
    }

    private sealed class LetterState
    {
        public DeviceNumber? Number;
        public Task? Running;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, DriveState> _drives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<char, LetterState> _letters = new();
    private readonly Dictionary<string, char> _letterByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WeakReference<WindowsOpticalDeviceHandle>> _handles = new();
    private readonly DeviceNotifications _notifications;

    public WindowsOpticalDeviceLayer(DeviceNotifications? notifications = null)
    {
        _notifications = notifications ?? DeviceNotifications.Shared;
        _notifications.Changed += OnChanged;
    }

    public event EventHandler? DeviceChangeNotified;

    public async Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateAsync(CancellationToken cancellationToken)
        => await Task.Run(EnumerateCoreAsync, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);

    public async Task<DeviceResult<IOpticalDeviceHandle>> OpenAsync(string devicePath, CancellationToken cancellationToken)
    {
        char letter;
        bool known;
        lock (_gate)
        {
            known = _letterByPath.TryGetValue(devicePath, out letter);
        }

        if (!known)
        {
            await EnumerateAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                known = _letterByPath.TryGetValue(devicePath, out letter);
            }
        }

        if (!known)
        {
            return new DeviceResult<IOpticalDeviceHandle>(NativeMethods.ErrorDeviceNotConnected, null);
        }

        return await Task.Run(() =>
        {
            var device = NativeMethods.CreateFileW(
                $@"\\.\{letter}:", NativeMethods.GenericRead, NativeMethods.ShareRead | NativeMethods.ShareWrite,
                0, NativeMethods.OpenExisting, NativeMethods.FlagOverlapped, 0);
            if (device.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                device.Dispose();
                return new DeviceResult<IOpticalDeviceHandle>(error, null);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                device.Dispose();
                return new DeviceResult<IOpticalDeviceHandle>(NativeMethods.ErrorOperationAborted, null);
            }

            var handle = new WindowsOpticalDeviceHandle(device, devicePath, letter);
            lock (_gate)
            {
                _handles.RemoveAll(r => !r.TryGetTarget(out var open) || !open.IsValid);
                _handles.Add(new WeakReference<WindowsOpticalDeviceHandle>(handle));
            }

            return new DeviceResult<IOpticalDeviceHandle>(0, handle);
        }).ConfigureAwait(false);
    }

    public void Dispose() => _notifications.Changed -= OnChanged;

    private void OnChanged(DeviceChange change)
    {
        if (!change.Arrived && !change.IsVolume && change.DevicePath is { } path)
        {
            InvalidateHandles(open => string.Equals(open, path, StringComparison.OrdinalIgnoreCase));
        }

        DeviceChangeNotified?.Invoke(this, EventArgs.Empty);
    }

    private void InvalidateHandles(Func<string, bool> gone)
    {
        lock (_gate)
        {
            foreach (var reference in _handles)
            {
                if (reference.TryGetTarget(out var handle) && gone(handle.DevicePath))
                {
                    handle.Invalidate();
                }
            }
        }
    }

    private async Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateCoreAsync()
    {
        var paths = InterfacePaths();
        var letters = CdRomLetters();
        InvalidateHandles(open => !paths.Contains(open, StringComparer.OrdinalIgnoreCase));

        var running = new List<Task>();
        lock (_gate)
        {
            foreach (var path in _drives.Keys.Except(paths, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                _drives.Remove(path);
                _letterByPath.Remove(path);
            }

            foreach (var letter in _letters.Keys.Except(letters).ToArray())
            {
                _letters.Remove(letter);
            }

            foreach (var path in paths)
            {
                if (!_drives.TryGetValue(path, out var state))
                {
                    _drives[path] = state = new DriveState();
                }

                if (state.Running is null or { IsCompleted: true })
                {
                    var target = state;
                    state.Running = Task.Run(() => ProbeDrive(path, target));
                }

                running.Add(state.Running);
            }

            foreach (var letter in letters)
            {
                if (!_letters.TryGetValue(letter, out var state))
                {
                    _letters[letter] = state = new LetterState();
                }

                if (state.Running is null or { IsCompleted: true })
                {
                    var target = state;
                    state.Running = Task.Run(() => ProbeLetter(letter, target));
                }

                running.Add(state.Running);
            }
        }

        await Task.WhenAny(Task.WhenAll(running), Task.Delay(ProbeWait)).ConfigureAwait(false);

        lock (_gate)
        {
            var found = new List<AttachedOpticalDevice>();
            foreach (var path in paths)
            {
                if (!_drives.TryGetValue(path, out var state) || state.Last is not { } probe)
                {
                    continue;
                }

                var letter = letters.FirstOrDefault(l => _letters.TryGetValue(l, out var s) && s.Number == probe.Number);
                if (letter == default)
                {
                    // A drive without a letter cannot be used.
                    _letterByPath.Remove(path);
                    continue;
                }

                _letterByPath[path] = letter;
                found.Add(new AttachedOpticalDevice(path, letter, probe.Vendor, probe.Product, probe.Revision, probe.Serial, probe.MediaPresent));
            }

            return found.OrderBy(d => d.Letter).ToArray();
        }
    }

    private void ProbeDrive(string path, DriveState state)
    {
        using var device = OpenForQueries(path);
        if (device.IsInvalid || Number(device) is not { } number)
        {
            return;
        }

        Probe? last;
        lock (_gate)
        {
            last = state.Last;
        }

        var (vendor, product, revision, serial) = last is null
            ? Describe(device)
            : (last.Vendor, last.Product, last.Revision, last.Serial);
        var status = default(IoStatusBlock);
        var verify = NtDeviceIoControlFile(device, 0, 0, 0, ref status, DeviceProtocol.IoctlStorageCheckVerify2, 0, 0, 0, 0);
        var probe = new Probe(number, vendor, product, revision, serial, DeviceProtocol.MediaPresent(verify, last?.MediaPresent ?? false));
        lock (_gate)
        {
            state.Last = probe;
        }
    }

    private void ProbeLetter(char letter, LetterState state)
    {
        using var device = OpenForQueries($@"\\.\{letter}:");
        var number = device.IsInvalid ? null : Number(device);
        lock (_gate)
        {
            // A letter that fails to answer keeps its drive; a letter that is gone is dropped above.
            state.Number = number ?? state.Number;
        }
    }

    /// <summary>A handle for the queries that need no read access and mount no file system.</summary>
    private static SafeFileHandle OpenForQueries(string path)
        => NativeMethods.CreateFileW(
            path, NativeMethods.FileReadAttributes, NativeMethods.ShareRead | NativeMethods.ShareWrite,
            0, NativeMethods.OpenExisting, 0, 0);

    private static DeviceNumber? Number(SafeFileHandle device)
    {
        var reply = Query(device, DeviceProtocol.IoctlStorageGetDeviceNumber, [], 12);
        return reply is { Length: >= 8 }
            ? new DeviceNumber(BinaryPrimitives.ReadUInt32LittleEndian(reply), BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(4)))
            : null;
    }

    private static (string Vendor, string Product, string Revision, string? Serial) Describe(SafeFileHandle device)
        => DeviceProtocol.ParseDescriptor(
            Query(device, DeviceProtocol.IoctlStorageQueryProperty, DeviceProtocol.DeviceDescriptorQuery(), 1024) ?? []);

    /// <summary>A synchronous device request; null when it failed.</summary>
    private static byte[]? Query(SafeFileHandle device, uint code, byte[] input, int outputSize)
    {
        var inputMemory = Marshal.AllocHGlobal(Math.Max(1, input.Length));
        var outputMemory = Marshal.AllocHGlobal(outputSize);
        try
        {
            Marshal.Copy(input, 0, inputMemory, input.Length);
            if (!NativeMethods.DeviceIoControl(device, code, input.Length == 0 ? 0 : inputMemory, input.Length, outputMemory, outputSize, out var returned, 0))
            {
                return null;
            }

            var output = new byte[returned];
            Marshal.Copy(outputMemory, output, 0, returned);
            return output;
        }
        finally
        {
            Marshal.FreeHGlobal(inputMemory);
            Marshal.FreeHGlobal(outputMemory);
        }
    }

    private static char[] CdRomLetters()
    {
        var mask = NativeMethods.GetLogicalDrives();
        return Enumerable.Range(0, 26)
            .Where(i => (mask & (1u << i)) != 0)
            .Select(i => (char)('A' + i))
            .Where(letter => NativeMethods.GetDriveTypeW(letter + @":\") == NativeMethods.DriveCdRom)
            .ToArray();
    }

    private static string[] InterfacePaths()
    {
        var classGuid = DeviceNotifications.CdRomInterface;
        var set = SetupDiGetClassDevsW(ref classGuid, null, 0, DigcfPresent | DigcfDeviceInterface);
        if (set == -1)
        {
            throw new Win32Exception();
        }

        try
        {
            var paths = new List<string>();
            var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
            for (var index = 0; SetupDiEnumDeviceInterfaces(set, 0, ref classGuid, index, ref data); index++)
            {
                SetupDiGetDeviceInterfaceDetailW(set, ref data, 0, 0, out var size, 0);
                if (size <= 4)
                {
                    continue;
                }

                var detail = Marshal.AllocHGlobal(size);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize counts the fixed part only.
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out _, 0)
                        && Marshal.PtrToStringUni(detail + 4) is { } path)
                    {
                        paths.Add(path);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }

            return paths.ToArray();
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }
}
