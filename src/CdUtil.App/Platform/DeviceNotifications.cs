using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CdUtil.App.Platform;

/// <summary>
/// One WM_DEVICECHANGE arrival or removal. <see cref="IsVolume"/> is a volume (a drive letter or
/// the media in one); otherwise it is a CD-ROM device, named by <see cref="DevicePath"/>.
/// </summary>
public sealed record DeviceChange(bool Arrived, bool IsVolume, string? DevicePath);

/// <summary>
/// A hidden window on a thread of its own that receives WM_DEVICECHANGE. It is top-level, not
/// message-only, because the volume messages for inserted and removed discs are broadcasts, which
/// message-only windows never receive.
/// </summary>
public sealed class DeviceNotifications : IDisposable
{
    public static readonly Guid CdRomInterface = new("53f56308-b6bf-11d0-94f2-00a0c91efb8b");

    private const uint WmDestroy = 0x0002;
    private const uint WmClose = 0x0010;
    private const uint WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DevTypeVolume = 2;
    private const int DevTypeDeviceInterface = 5;
    private const int InterfaceFilterSize = 32;
    private const int InterfaceNameOffset = 28;

    private static readonly Lazy<DeviceNotifications> SharedInstance = new(() => new DeviceNotifications());

    private delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public nint Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public string? MenuName;
        public string ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string className, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Message message, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Message message);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint RegisterDeviceNotificationW(nint recipient, nint filter, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterDeviceNotification(nint registration);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);

    private readonly WindowProcedure _procedure;
    private readonly Thread _thread;
    private Exception? _failure;
    private int _disposed;

    public DeviceNotifications()
    {
        _procedure = Handle;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Device notifications" };
        _thread.Start();
        ready.Wait();
        if (_failure is not null)
        {
            throw new InvalidOperationException("The device notification window could not be created.", _failure);
        }
    }

    /// <summary>The instance the adapters share unless given one; lives as long as the app.</summary>
    public static DeviceNotifications Shared => SharedInstance.Value;

    public nint WindowHandle { get; private set; }

    /// <summary>Raised on a pool thread.</summary>
    public event Action<DeviceChange>? Changed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            PostMessageW(WindowHandle, WmClose, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private void Run(ManualResetEventSlim ready)
    {
        var instance = GetModuleHandleW(null);
        var name = "CdUtil.DeviceNotifications." + Guid.NewGuid().ToString("N");
        nint registration = 0;
        try
        {
            var windowClass = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
                Instance = instance,
                ClassName = name,
            };
            if (RegisterClassExW(ref windowClass) == 0)
            {
                throw new Win32Exception();
            }

            WindowHandle = CreateWindowExW(0, name, "", 0, 0, 0, 0, 0, 0, 0, instance, 0);
            if (WindowHandle == 0)
            {
                throw new Win32Exception();
            }

            registration = Register(WindowHandle);
        }
        catch (Exception error)
        {
            _failure = error;
            return;
        }
        finally
        {
            ready.Set();
        }

        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            DispatchMessageW(ref message);
        }

        if (registration != 0)
        {
            UnregisterDeviceNotification(registration);
        }

        UnregisterClassW(name, instance);
        GC.KeepAlive(_procedure);
    }

    /// <summary>Asks for CD-ROM device interface arrival and removal (DEV_BROADCAST_DEVICEINTERFACE).</summary>
    private static nint Register(nint window)
    {
        var filter = Marshal.AllocHGlobal(InterfaceFilterSize);
        try
        {
            Marshal.Copy(new byte[InterfaceFilterSize], 0, filter, InterfaceFilterSize);
            Marshal.WriteInt32(filter, 0, InterfaceFilterSize);
            Marshal.WriteInt32(filter, 4, DevTypeDeviceInterface);
            Marshal.Copy(CdRomInterface.ToByteArray(), 0, filter + 12, 16);
            var registration = RegisterDeviceNotificationW(window, filter, 0);
            return registration != 0 ? registration : throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(filter);
        }
    }

    private nint Handle(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WmDeviceChange:
                if (wParam is DbtDeviceArrival or DbtDeviceRemoveComplete && lParam != 0)
                {
                    Publish(wParam == DbtDeviceArrival, lParam);
                }

                return 1;
            case WmClose:
                DestroyWindow(window);
                return 0;
            case WmDestroy:
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProcW(window, message, wParam, lParam);
        }
    }

    private void Publish(bool arrived, nint header)
    {
        var type = Marshal.ReadInt32(header, 4);
        if (type is not (DevTypeVolume or DevTypeDeviceInterface))
        {
            return;
        }

        var path = type == DevTypeDeviceInterface && Marshal.ReadInt32(header, 0) > InterfaceNameOffset
            ? Marshal.PtrToStringUni(header + InterfaceNameOffset)
            : null;
        var change = new DeviceChange(arrived, type == DevTypeVolume, path);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Changed?.Invoke(change);
            }
            catch (Exception)
            {
                // A subscriber that throws must not take the app down.
            }
        });
    }
}
