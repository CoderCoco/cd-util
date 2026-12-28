using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

public class GenreLineTests
{
    private static readonly DateTimeOffset Next = new(2026, 12, 27, 23, 45, 0, TimeSpan.FromHours(-5));

    // @spec UI-598
    [Fact]
    public void The_full_update_gives_each_piece_its_own_row()
    {
        Assert.Null(GenreLine.Of(null, driveReachable: true));
        var status = GenreLine.Of(new GenreProgress(12, 43, null, "The Hits", 5, 18, 215, 610), driveReachable: true)!;
        Assert.Equal("Adding genres", status.Title);
        Assert.Equal("12 of 43 CDs · 215 of 610 songs", status.Count);
        Assert.Equal("The Hits: 5 of 18 songs", status.Current);
        Assert.Null(status.Note);
        Assert.False(status.Paused);
        Assert.Equal(215.0 / 610, status.Share);
    }

    // @spec UI-601
    [Fact]
    public void The_short_form_says_only_the_discs_done()
    {
        var status = GenreLine.Of(new GenreProgress(12, 43, null, "The Hits", 5, 18, 215, 610), driveReachable: true)!;
        Assert.Equal("Adding genres · 12 of 43 CDs", status.Line);
    }

    // @spec UI-599, UI-600
    [Fact]
    public void A_pause_says_why_in_both_forms()
    {
        var why = "MusicBrainz isn't answering, trying again at " + Next.ToString("t", CultureInfo.CurrentCulture);
        var status = GenreLine.Of(new GenreProgress(5, 43, Next, SongsDone: 80, Songs: 610), driveReachable: true)!;
        Assert.Equal("Adding genres paused", status.Title);
        Assert.Null(status.Current);
        Assert.Equal(why, status.Note);
        Assert.Equal("Adding genres paused · " + why, status.Line);
        Assert.True(status.Paused);

        var away = GenreLine.Of(new GenreProgress(5, 43, Next, "The Hits", 0, 18, 80, 610), driveReachable: false)!;
        Assert.Null(away.Current);
        Assert.Equal("The songs are tagged when the music drive is back", away.Note);
        Assert.Equal("Adding genres paused · the songs are tagged when the music drive is back", away.Line);
        Assert.True(away.Paused);
    }

    // @spec UI-600
    [Fact]
    public void A_slowed_look_up_says_so_without_being_paused()
    {
        var status = GenreLine.Of(new GenreProgress(12, 43, null) { Slowed = true }, driveReachable: true)!;
        Assert.Equal("Going slower, MusicBrainz is busy", status.Note);
        Assert.Equal("Adding genres · 12 of 43 CDs · going slower", status.Line);
        Assert.False(status.Paused);
    }
}
