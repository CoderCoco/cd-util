using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using CdUtil.Core.Window;

namespace CdUtil.App.Platform;

/// <summary>Keeps where the main window was left, in <c>window.json</c> of the data folder.</summary>
public sealed class WindowPlacementKeeper(string folder)
{
    private readonly string _path = Path.Combine(folder, "window.json");

    // @spec UI-602, UI-603
    public void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => Restore(window);
        // A window already hidden for closing was saved while it was still up.
        window.Closing += (_, _) => Save(window);
    }

    public void Save(Window window)
    {
        if (window.IsVisible && Current(window) is { } placement)
        {
            Write(placement);
        }
    }

    public void Write(WindowPlacement placement)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(_path, JsonSerializer.Serialize(placement));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The window opens where it was saved before; not worth stopping the close for.
        }
    }

    /// <summary>Where the window stands now; null before it has a handle.</summary>
    public static WindowPlacement? Current(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var native = new NativePlacement { Length = Marshal.SizeOf<NativePlacement>() };
        if (handle == IntPtr.Zero || !GetWindowPlacement(handle, ref native))
        {
            return null;
        }

        var at = native.Normal;
        var maximized = native.ShowCommand == ShowMaximized
            || (native.ShowCommand == ShowMinimized && (native.Flags & RestoreToMaximized) != 0);
        return new WindowPlacement(at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top, maximized);
    }

    private void Restore(Window window)
    {
        WindowPlacement? saved;
        try
        {
            saved = JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(_path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        if (saved is not { Width: > 0, Height: > 0 })
        {
            return;
        }

        var placement = WindowPlacement.Fit(saved, Screens());
        var handle = new WindowInteropHelper(window).Handle;
        var native = new NativePlacement
        {
            Length = Marshal.SizeOf<NativePlacement>(),
            ShowCommand = Hidden,
            Normal = new Rect
            {
                Left = placement.Left,
                Top = placement.Top,
                Right = placement.Left + placement.Width,
                Bottom = placement.Top + placement.Height,
            },
        };
        // Twice: arriving on a screen of another scale resizes the window, and the second puts that right.
        SetWindowPlacement(handle, ref native);
        SetWindowPlacement(handle, ref native);
        if (placement.Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    // The main screen first.
    private static List<ScreenArea> Screens()
    {
        var screens = new List<ScreenArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.Work;
                var area = new ScreenArea(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
                screens.Insert((info.Flags & PrimaryMonitor) != 0 ? 0 : screens.Count, area);
            }

            return true;
        }, IntPtr.Zero);
        return screens;
    }

    private const int Hidden = 0, ShowMinimized = 2, ShowMaximized = 3, RestoreToMaximized = 2, PrimaryMonitor = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePlacement
    {
        public int Length, Flags, ShowCommand, MinX, MinY, MaxX, MaxY;
        public Rect Normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public int Flags;
    }

    private delegate bool MonitorFound(IntPtr monitor, IntPtr context, IntPtr area, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr window, ref NativePlacement placement);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(IntPtr window, ref NativePlacement placement);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr context, IntPtr clip, MonitorFound found, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
