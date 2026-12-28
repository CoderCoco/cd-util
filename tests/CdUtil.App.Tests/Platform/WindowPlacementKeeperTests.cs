using System.IO;
using System.Windows;
using System.Windows.Interop;
using CdUtil.App.Platform;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Platform;

public sealed class WindowPlacementKeeperTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // The window is given a handle and never shown.
    private static void OnSta(Action act)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private Window Open()
    {
        var window = new Window { Width = 800, Height = 600 };
        new WindowPlacementKeeper(_folder).Attach(window);
        new WindowInteropHelper(window).EnsureHandle();
        return window;
    }

    // @spec UI-602
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_takes_the_place_and_size_last_saved(bool maximized) => OnSta(() =>
    {
        var saved = new WindowPlacement(120, 90, 900, 700, maximized);
        new WindowPlacementKeeper(_folder).Write(saved);

        var window = Open();

        Assert.Equal(maximized ? WindowState.Maximized : WindowState.Normal, window.WindowState);
        var now = WindowPlacementKeeper.Current(window)!;
        Assert.Equal(saved with { Maximized = false }, now with { Maximized = false });
        Assert.False(window.IsVisible);
    });

    // @spec UI-603
    [Fact]
    public void With_nothing_saved_or_readable_the_window_keeps_its_own_size() => OnSta(() =>
    {
        File.WriteAllText(Path.Combine(_folder, "window.json"), "{ not json");

        var window = Open();

        Assert.Equal((800d, 600d), (window.Width, window.Height));
    });
}
