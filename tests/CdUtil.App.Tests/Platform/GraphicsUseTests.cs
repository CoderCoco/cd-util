using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class GraphicsUseTests
{
    // @spec UI-562
    [Fact]
    public void The_busiest_kind_of_engine_is_the_figure()
    {
        Assert.Equal(30, GraphicsUse.Busiest(
        [
            ("pid_1_luid_a_phys_0_eng_0_engtype_3D", 10),
            ("pid_1_luid_b_phys_0_eng_0_engtype_3D", 20),
            ("pid_1_luid_a_phys_0_eng_1_engtype_Copy", 25),
        ]));
        Assert.Equal(0, GraphicsUse.Busiest([]));
    }

    // @spec UI-562
    [Fact]
    public void This_process_can_be_read_where_Windows_counts_the_graphics_card()
    {
        using var use = GraphicsUse.Open(Environment.ProcessId);

        if (use is not null)
        {
            Assert.InRange(use.Percent() ?? 0, 0, 100);
        }
    }
}
