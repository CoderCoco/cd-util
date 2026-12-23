using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.DriveAccess.Fakes;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>When a disc was inserted is given by date and time.</summary>
public class InsertedTimeTests
{
    private static DateTimeOffset At(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    // @spec UI-546
    [Theory]
    [InlineData(2026, 12, 23, 13, 6, "Dec 23, 1:06 pm")]
    [InlineData(2026, 1, 2, 0, 0, "Jan 2, 12:00 am")]
    [InlineData(2025, 12, 23, 13, 6, "Dec 23, 2025, 1:06 pm")]
    public void The_date_is_given_with_the_time_and_the_year_where_it_is_another(
        int year, int month, int day, int hour, int minute, string shown) =>
        Assert.Equal(shown, TimeText.Moment(At(year, month, day, hour, minute), At(2026, 12, 24, 9, 0)));

    // @spec UI-040, UI-041, UI-546
    [Fact]
    public void The_naming_question_gives_the_date_and_the_time()
    {
        // The clock is at 1 January 2026.
        var h = new WindowHarness(new FakeClock());
        var asked = Views.Question() with { Origin = NamingQuestionOrigin.Other, Inserted = At(2026, 12, 21, 15, 42) };

        Assert.Equal("The disc inserted Dec 21, 3:42 pm", h.Ask(asked).FirstLine);
        Assert.EndsWith(
            "· inserted Dec 21, 2025, 3:42 pm",
            h.Ask(asked with { Origin = NamingQuestionOrigin.DiscJustCameOut, Inserted = At(2025, 12, 21, 15, 42) }).Summary);
    }
}
