using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class GenreLineTests
{
    private static readonly DateTimeOffset Next = new(2026, 12, 27, 23, 45, 0, TimeSpan.FromHours(-5));

    // @spec UI-596
    [Fact]
    public void The_line_says_how_many_discs_are_done()
    {
        Assert.Null(GenreLine.Of(null, driveReachable: true));
        Assert.Equal("Adding genres · 12 of 43 CDs", GenreLine.Of(new GenreProgress(12, 43, null), driveReachable: true));
    }

    // @spec UI-597
    [Fact]
    public void The_line_says_what_it_waits_for()
    {
        Assert.Equal(
            "Adding genres · 5 of 43 CDs · MusicBrainz isn't answering, trying again at " + Next.ToString("t", CultureInfo.CurrentCulture),
            GenreLine.Of(new GenreProgress(5, 43, Next), driveReachable: true));
        Assert.Equal(
            "Adding genres · 5 of 43 CDs · the songs are tagged when the music drive is back",
            GenreLine.Of(new GenreProgress(5, 43, Next), driveReachable: false));
    }
}
