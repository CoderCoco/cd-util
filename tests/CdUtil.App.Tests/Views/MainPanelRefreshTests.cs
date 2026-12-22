using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

public class MainPanelRefreshTests
{
    // @spec UI-136
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)] // the dashboard's times move on by themselves
    [InlineData(false, false, false)]
    public void The_panel_refreshes_every_second_while_a_disc_is_processed_or_it_is_wide(bool wide, bool processing, bool refreshes) =>
        Assert.Equal(refreshes, MainPanel.RefreshesEverySecond(wide, processing));
}
