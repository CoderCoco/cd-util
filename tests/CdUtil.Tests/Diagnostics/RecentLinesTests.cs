using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

public class RecentLinesTests
{
    private static Harness Logged(int count)
    {
        var h = new Harness();
        for (var i = 1; i <= count; i++)
        {
            h.Sut.Log(LogLevel.Info, "Test", i % 2 == 0 ? Harness.DiscA : null, $"line {i} end");
        }

        return h;
    }

    // @spec ASK-028
    [Fact]
    public void The_most_recent_lines_come_oldest_first()
    {
        var lines = Logged(10).Sut.RecentLines(new LogQuery(3));

        Assert.Equal(3, lines.Count);
        Assert.EndsWith("line 8 end", lines[0]);
        Assert.EndsWith("line 10 end", lines[2]);
    }

    // @spec ASK-028
    [Fact]
    public void Lines_can_be_narrowed_to_a_disc_and_a_text()
    {
        var h = Logged(30);

        var lines = h.Sut.RecentLines(new LogQuery(100, "LINE 2", Harness.DiscA.Value));

        Assert.Equal(
            new[] { "line 2 end", "line 20 end", "line 22 end", "line 24 end", "line 26 end", "line 28 end" },
            lines.Select(l => l[l.IndexOf("line ", StringComparison.Ordinal)..]));
    }

    // @spec ASK-028
    [Fact]
    public void Only_the_last_two_megabytes_are_looked_through()
    {
        var h = new Harness();
        h.Sut.Log(LogLevel.Info, "Test", null, "the oldest line");
        for (var i = 0; i < 300; i++)
        {
            h.Sut.Log(LogLevel.Info, "Test", null, new string('x', 10_000));
        }

        Assert.Empty(h.Sut.RecentLines(new LogQuery(1000, "the oldest line")));
        Assert.All(h.Sut.RecentLines(new LogQuery(1000)), l => Assert.Contains("[Test]", l));
    }

    // @spec ASK-028
    [Fact]
    public void No_log_yet_is_no_lines() => Assert.Empty(new Harness().Sut.RecentLines(new LogQuery(5)));
}
