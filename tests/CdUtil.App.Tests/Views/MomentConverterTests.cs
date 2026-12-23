using System.Globalization;
using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

/// <summary>The "inserted" time the cards and the disc map's window show.</summary>
public class MomentConverterTests
{
    // @spec UI-546
    [Fact]
    public void A_disc_inserted_today_is_given_its_date_too()
    {
        var now = new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 23)));
        var converter = new MomentConverter { Now = () => now };

        string Shown(DateTimeOffset at) => (string)converter.Convert(at, typeof(string), null, CultureInfo.InvariantCulture);

        Assert.Equal("Dec 23, 1:06 pm", Shown(now.AddHours(-4).AddMinutes(-54)));
        Assert.Equal("Dec 23, 2025, 6:00 pm", Shown(now.AddYears(-1)));
    }
}
