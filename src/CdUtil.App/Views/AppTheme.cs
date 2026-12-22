using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace CdUtil.App.Views;

/// <summary>The light or dark look, following the Windows app setting as it was at startup.</summary>
// @spec UI-141
public static class AppTheme
{
    private static bool? _dark;
    private static ResourceDictionary? _palette;

    /// <summary>Dark only when Windows says apps do not use the light theme.</summary>
    public static bool IsDark(object? appsUseLightTheme) => appsUseLightTheme is 0;

    /// <summary>Read once, when first asked. Setting it is for rendering the other look.</summary>
    public static bool Dark
    {
        get => _dark ??= IsDark(ReadSetting());
        set
        {
            _dark = value;
            _palette = null;
        }
    }

    public static Uri Source => new(
        $"/CdUtil.App;component/Views/Themes/{(Dark ? "Dark" : "Light")}.xaml", UriKind.Relative);

    /// <summary>A brush of the theme, for code that cannot use a resource reference.</summary>
    public static Brush Brush(string key)
    {
        _palette ??= (ResourceDictionary)Application.LoadComponent(Source);
        var brush = (Brush)_palette[key];

        // Frozen, so drawing code may use it from whichever thread it is on.
        if (brush.CanFreeze)
        {
            brush.Freeze();
        }

        return brush;
    }

    private static object? ReadSetting()
    {
        try
        {
            return Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", null);
        }
        catch (Exception error) when (error is SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Gives a window the dark title bar in the dark look, and rounded corners.</summary>
    public static void Frame(Window window) => window.SourceInitialized += (_, _) =>
    {
        const int UseImmersiveDarkMode = 20;
        const int CornerPreference = 33;
        var handle = new WindowInteropHelper(window).Handle;
        var dark = Dark ? 1 : 0;
        var round = 2;

        // Windows that does not know an attribute returns an error, which changes nothing.
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(handle, CornerPreference, ref round, sizeof(int));
    };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

/// <summary>The brushes of the current look, merged into a view's resources.</summary>
public sealed class ThemeResources : ResourceDictionary
{
    public ThemeResources()
    {
        // Registers pack URIs when no application has been made.
        _ = Application.ResourceAssembly;
        MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(AppTheme.Source));
    }
}
