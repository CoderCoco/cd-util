namespace CdUtil.Core.Window;

/// <summary>A screen's usable area, in the screen's own pixels.</summary>
public sealed record ScreenArea(int Left, int Top, int Width, int Height);

/// <summary>Where the window stands when not maximized, and whether it is maximized.</summary>
public sealed record WindowPlacement(int Left, int Top, int Width, int Height, bool Maximized)
{
    // As much of the title bar as is needed to take hold of the window and drag it.
    private const int TitleBar = 32, HoldWidth = 100, HoldHeight = 16;

    /// <summary>
    /// The saved placement, or, where no screen shows enough of its title bar, the same size in the
    /// middle of the main screen, which comes first in <paramref name="screens"/>.
    /// </summary>
    // @spec UI-603
    public static WindowPlacement Fit(WindowPlacement saved, IReadOnlyList<ScreenArea> screens)
    {
        if (screens.Count == 0 || screens.Any(s =>
                Math.Min(saved.Left + saved.Width, s.Left + s.Width) - Math.Max(saved.Left, s.Left) >= HoldWidth
                && Math.Min(saved.Top + TitleBar, s.Top + s.Height) - Math.Max(saved.Top, s.Top) >= HoldHeight))
        {
            return saved;
        }

        var main = screens[0];
        var width = Math.Min(saved.Width, main.Width);
        var height = Math.Min(saved.Height, main.Height);
        return saved with
        {
            Left = main.Left + (main.Width - width) / 2,
            Top = main.Top + (main.Height - height) / 2,
            Width = width,
            Height = height,
        };
    }
}
