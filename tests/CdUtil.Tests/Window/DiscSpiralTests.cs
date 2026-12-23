using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>Where on the physical disc each sector is drawn.</summary>
// @spec UI-302
public class DiscSpiralTests
{
    private const int Minute = 60 * 75;

    private static double Mm(double share) => share * DiscMapGeometry.DiscRadiusMm;

    [Fact]
    public void Audio_starts_25_mm_from_the_centre()
    {
        Assert.Equal(25, Mm(DiscSpiral.Of(0, 35 * Minute).Inner), 6);
    }

    [Fact]
    public void A_short_disc_leaves_the_outer_part_empty()
    {
        // sqrt(25^2 + 35 * 4500 * 0.00883) = 44.90
        Assert.Equal(44.90, Mm(DiscSpiral.Of(0, 35 * Minute).Outer), 2);
    }

    [Fact]
    public void A_74_minute_disc_reaches_close_to_the_edge()
    {
        Assert.InRange(Mm(DiscSpiral.Of(0, 74 * Minute).Outer), 57, 58);
    }

    [Fact]
    public void A_disc_holding_more_than_usual_ends_at_the_edge()
    {
        Assert.Equal(58, Mm(DiscSpiral.Of(0, 80 * Minute).Outer), 6);
    }

    [Fact]
    public void The_same_sector_is_at_the_same_radius_on_discs_of_different_lengths()
    {
        const int Sector = 10 * Minute;
        var shortDisc = DiscSpiral.Of(0, 20 * Minute);
        var longDisc = DiscSpiral.Of(0, 60 * Minute);

        var one = DiscMapGeometry.PointAt(shortDisc, Sector / (20d * Minute));
        var other = DiscMapGeometry.PointAt(longDisc, Sector / (60d * Minute));

        Assert.Equal(Math.Sqrt(one.X * one.X + one.Y * one.Y), Math.Sqrt(other.X * other.X + other.Y * other.Y), 9);
    }

    [Fact]
    public void Past_the_end_of_a_short_disc_there_is_no_place()
    {
        Assert.Null(DiscMapGeometry.ShareAt(DiscSpiral.Of(0, 35 * Minute), new MapPoint(0.9, 0)));
    }
}
