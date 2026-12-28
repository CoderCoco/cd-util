using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>How the window writes times and lengths.</summary>
public static class TimeText
{
    /// <summary>Minutes and seconds, as on a CD: 58:12, 74:05.</summary>
    public static string Length(TimeSpan length) =>
        string.Create(CultureInfo.InvariantCulture, $"{(long)length.TotalMinutes}:{length.Seconds:00}");

    /// <summary>A position within a track, to a tenth of a second, rounded down: 2:54.0.</summary>
    // @spec UI-130
    public static string Position(int sectors)
    {
        var tenths = sectors * 10L / 75;
        return string.Create(CultureInfo.InvariantCulture, $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}");
    }

    /// <summary>A position within a track to the second, rounded down: 1:12.</summary>
    // @spec UI-578
    public static string WholeSeconds(int sectors) => Position(sectors)[..^2];

    /// <summary>A date and time of day, Dec 23, 1:06 pm, with the year where it is not this year's.</summary>
    // @spec UI-546
    public static string Moment(DateTimeOffset time, DateTimeOffset? now) =>
        time.ToString(now?.Year == time.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture) + ", " + TimeOfDay(time);

    /// <summary>A time of day: 3:42 pm.</summary>
    public static string TimeOfDay(DateTimeOffset time) =>
        time.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
}
