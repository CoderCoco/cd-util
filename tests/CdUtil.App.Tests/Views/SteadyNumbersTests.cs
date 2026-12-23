using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

/// <summary>Lines of the window keep their words in place as their numbers change.</summary>
public class SteadyNumbersTests
{
    /// <summary>The width of the text as the window's panels set it: their font, with digits all one width.</summary>
    private static double Width(string text)
    {
        var width = 0.0;
        var thread = new Thread(() =>
        {
            var block = new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 14 };
            Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width = block.DesiredSize.Width;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return width;
    }

    // @spec UI-276
    [Fact]
    public void Every_digit_and_the_space_standing_in_for_one_are_as_wide_as_each_other()
    {
        foreach (var digit in "123456789\u2007")
        {
            Assert.Equal(Width("0000"), Width(new string(digit, 4)), 3);
        }
    }

    // @spec UI-276
    [Theory]
    [InlineData("Reading at 9x (1.5 MB/s) · 9 of 439 MB read", "Reading at 31x (5.2 MB/s) · 363 of 439 MB read")]
    [InlineData("Reading at 4x (689 KB/s) · 7 MB read again", "Reading at 12x (706 KB/s) · 120 MB read again")]
    [InlineData("Reading every track — 9 of 11", "Reading every track — 10 of 11")]
    [InlineData("Second read — 9 of 11 tracks left", "Second read — 10 of 11 tracks left")]
    [InlineData("Re-reading 9 spots — round 3 of up to 8", "Re-reading 37 spots — round 3 of up to 8")]
    [InlineData("about 9 min left", "about 12 min left")]
    [InlineData("8 saved · 1 converting · 0 waiting", "10 saved · 1 converting · 0 waiting")]
    [InlineData("This run: 0 discs, 0 h 4 min", "This run: 0 discs, 0 h 14 min")]
    public void A_line_is_as_wide_whichever_numbers_it_shows(string small, string large) =>
        Assert.Equal(Width(SteadyNumbers.Pad(small)), Width(SteadyNumbers.Pad(large)), 3);

    // @spec UI-276
    [Fact]
    public void Numbers_that_name_things_are_left_as_they_are()
    {
        const string Line = "Track 9: matches 432 other rips";

        Assert.Equal(Line, SteadyNumbers.Pad(Line));
    }
}
