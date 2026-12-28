using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class GenreLineTests
{
    private static readonly DateTimeOffset Next = new(2026, 12, 27, 23, 45, 0, TimeSpan.FromHours(-5));

    // @spec UI-598
    [Fact]
    public void The_line_says_how_many_discs_are_done()
    {
        Assert.Null(GenreLine.Of(null, driveReachable: true));
        Assert.Equal("Adding genres · 12 of 43 CDs", GenreLine.Of(new GenreProgress(12, 43, null), driveReachable: true));
    }

    // @spec UI-598
    [Fact]
    public void The_bar_is_filled_to_the_share_of_discs_done()
    {
        Assert.Equal(0, GenreLine.Share(null));
        Assert.Equal(0.25, GenreLine.Share(new GenreProgress(3, 12, null, SongsDone: 40, Songs: 160)));
        Assert.Equal(0, GenreLine.Share(new GenreProgress(0, 0, null)));
    }

    // @spec UI-598
    [Fact]
    public void The_line_breaks_the_count_down_into_songs()
    {
        Assert.Equal(
            "Adding genres · 12 of 43 CDs · The Hits: 5 of 18 songs · 215 of 610 songs",
            GenreLine.Of(new GenreProgress(12, 43, null, "The Hits", 5, 18, 215, 610), driveReachable: true));
        Assert.Equal(
            "Adding genres · 12 of 43 CDs · 210 of 610 songs",
            GenreLine.Of(new GenreProgress(12, 43, null, SongsDone: 210, Songs: 610), driveReachable: true));
        Assert.Equal(
            "Adding genres paused · 12 of 43 CDs · the songs are tagged when the music drive is back",
            GenreLine.Of(new GenreProgress(12, 43, null, "The Hits", 0, 18, 210, 610), driveReachable: false));
    }

    // @spec UI-600
    [Fact]
    public void A_slowed_look_up_says_so_without_being_paused()
    {
        var slowed = new GenreProgress(12, 43, null) { Slowed = true };
        Assert.Equal("Adding genres · 12 of 43 CDs · going slower, MusicBrainz is busy", GenreLine.Of(slowed, driveReachable: true));
        Assert.False(GenreLine.Paused(slowed, driveReachable: true));
        Assert.True(GenreLine.Paused(new GenreProgress(12, 43, DateTimeOffset.Now), driveReachable: true));
        Assert.True(GenreLine.Paused(slowed, driveReachable: false));
        Assert.False(GenreLine.Paused(null, driveReachable: false));
    }

    // @spec UI-599
    [Fact]
    public void The_line_says_what_it_waits_for()
    {
        Assert.Equal(
            "Adding genres paused · 5 of 43 CDs · MusicBrainz isn't answering, trying again at " + Next.ToString("t", CultureInfo.CurrentCulture),
            GenreLine.Of(new GenreProgress(5, 43, Next), driveReachable: true));
        Assert.Equal(
            "Adding genres paused · 5 of 43 CDs · the songs are tagged when the music drive is back",
            GenreLine.Of(new GenreProgress(5, 43, Next), driveReachable: false));
    }
}
