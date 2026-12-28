using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class WindowPlacementTests
{
    private static readonly ScreenArea Primary = new(0, 0, 2560, 1400);
    private static readonly ScreenArea Left = new(-3840, 0, 3840, 2100);

    // @spec UI-602
    [Fact]
    public void A_window_on_any_screen_opens_where_it_was()
    {
        var saved = new WindowPlacement(-3849, -1, 1938, 2097, false);
        Assert.Equal(saved, WindowPlacement.Fit(saved, new[] { Primary, Left }));
    }

    // @spec UI-603
    [Theory]
    [InlineData(-3849, -1)]
    [InlineData(100, 5000)]
    [InlineData(100, -400)]
    [InlineData(2500, 100)]
    public void A_window_whose_title_bar_no_screen_shows_opens_in_the_middle_of_the_main_one(int left, int top)
    {
        var fitted = WindowPlacement.Fit(new WindowPlacement(left, top, 1938, 2097, true), new[] { Primary });
        Assert.Equal(new WindowPlacement((2560 - 1938) / 2, 0, 1938, 1400, true), fitted);
    }
}
