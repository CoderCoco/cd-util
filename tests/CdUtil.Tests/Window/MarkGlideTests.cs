using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>How the disc map's mark gets from one sector to the next.</summary>
public class MarkGlideTests
{
    private static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static MarkGlide At(int sector)
    {
        var glide = new MarkGlide();
        glide.MoveTo(sector, Ms(0));
        return glide;
    }

    // @spec UI-227
    [Fact]
    public void A_move_forwards_takes_the_time_the_sector_took_to_arrive()
    {
        var glide = At(1000);

        glide.MoveTo(1200, Ms(200));

        Assert.Equal(1000, glide.At(Ms(200)));
        Assert.Equal(1100, glide.At(Ms(300))!.Value, 6);
        Assert.True(glide.Moving(Ms(300)));
        Assert.Equal(1200, glide.At(Ms(400)));
        Assert.False(glide.Moving(Ms(400)));
    }

    // @spec UI-227
    [Fact]
    public void A_move_takes_no_more_than_half_a_second()
    {
        var glide = At(1000);

        glide.MoveTo(1100, Ms(5000));

        Assert.Equal(1050, glide.At(Ms(5250))!.Value, 6);
        Assert.Equal(1100, glide.At(Ms(5500)));
    }

    // @spec UI-227
    [Fact]
    public void A_new_sector_on_the_way_is_headed_for_from_where_the_mark_is()
    {
        var glide = At(1000);
        glide.MoveTo(1200, Ms(200));

        glide.MoveTo(1300, Ms(300));

        Assert.Equal(1100, glide.At(Ms(300))!.Value, 6);
        Assert.Equal(1300, glide.At(Ms(400)));
    }

    // @spec UI-227
    [Fact]
    public void The_same_sector_again_changes_nothing()
    {
        var glide = At(1000);
        glide.MoveTo(1200, Ms(200));

        glide.MoveTo(1200, Ms(300));

        Assert.Equal(1150, glide.At(Ms(350))!.Value, 6);
    }

    // @spec UI-228
    [Theory]
    [InlineData(999)]
    [InlineData(1751)]
    public void A_move_backwards_or_a_long_way_forwards_is_made_at_once(int sector)
    {
        var glide = At(1000);

        glide.MoveTo(sector, Ms(200));

        Assert.Equal(sector, glide.At(Ms(200)));
        Assert.False(glide.Moving(Ms(200)));
    }

    // @spec UI-227, UI-228
    [Fact]
    public void With_no_sector_there_is_no_mark_and_the_next_is_shown_at_once()
    {
        var glide = At(1000);

        glide.MoveTo(null, Ms(100));
        Assert.Null(glide.At(Ms(100)));

        glide.MoveTo(1100, Ms(200));
        Assert.Equal(1100, glide.At(Ms(200)));
    }
}
