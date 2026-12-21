using System.Runtime.InteropServices;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class DeviceNotificationsTests
{
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    // Broadcasts reach top-level windows only, never message-only ones.
    [Fact]
    public void The_window_is_a_hidden_top_level_window()
    {
        using var notifications = new DeviceNotifications();

        Assert.NotEqual(0, notifications.WindowHandle);
        Assert.False(IsWindowVisible(notifications.WindowHandle));
        Assert.Equal(GetDesktopWindow(), GetAncestor(notifications.WindowHandle, 1 /* GA_PARENT */));
    }

    // @spec LIB-076, DRIVE-010
    [Theory]
    [InlineData(0x8000, 2, true)]
    [InlineData(0x8004, 2, false)]
    [InlineData(0x8000, 5, true)]
    public void A_device_change_message_is_passed_on(int change, int deviceType, bool arrived)
    {
        using var notifications = new DeviceNotifications();
        using var seen = new ManualResetEventSlim();
        DeviceChange? received = null;
        notifications.Changed += c =>
        {
            received = c;
            seen.Set();
        };
        var header = Marshal.AllocHGlobal(64);
        try
        {
            for (var i = 0; i < 64; i++)
            {
                Marshal.WriteByte(header, i, 0);
            }

            Marshal.WriteInt32(header, 0, 34);
            Marshal.WriteInt32(header, 4, deviceType);
            SendMessageW(notifications.WindowHandle, 0x0219, change, header);
            Assert.True(seen.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            Marshal.FreeHGlobal(header);
        }

        Assert.Equal(arrived, received!.Arrived);
        Assert.Equal(deviceType == 2, received.IsVolume);
    }
}
