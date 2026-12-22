using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class ReadSpeedLineTests
{
    private static void Show(WindowHarness h, ReadSpeed? speed) =>
        h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with { Speed = speed },
        });

    private static string? Line(ReadSpeed? speed)
    {
        var h = new WindowHarness();
        Show(h, speed);
        return h.Window.Main.ReadSpeedLine;
    }

    // @spec UI-089
    [Theory]
    [InlineData(38, "Reading at 38x")]
    [InlineData(37.5, "Reading at 38x")]
    [InlineData(38.4, "Reading at 38x")]
    public void With_no_known_maximum_only_the_rounded_speed_is_shown(double current, string expected) =>
        Assert.Equal(expected, Line(new ReadSpeed(current, null, null)));

    // @spec UI-090
    [Fact]
    public void With_a_maximum_and_no_reason_the_maximum_is_shown_beside_the_speed() =>
        Assert.Equal("Reading at 38x (drive maximum 48x)", Line(new ReadSpeed(38.2, 48, null)));

    // @spec UI-091
    [Theory]
    [InlineData(SlowReadReason.RereadingDamagedSpot, "re-reading a damaged spot")]
    [InlineData(SlowReadReason.SlowedAfterReadProblem, "slowed down after a read problem on this disc")]
    [InlineData(SlowReadReason.DriveChoosing, "the drive is choosing this speed")]
    public void With_a_reason_the_reason_is_shown(SlowReadReason reason, string text) =>
        Assert.Equal("Reading at 4x of 48x — " + text, Line(new ReadSpeed(4, 48, reason)));

    // @spec UI-092
    [Theory]
    [InlineData(0.4, null, "Reading at under 1x")]
    [InlineData(0.0, 48.0, "Reading at under 1x (drive maximum 48x)")]
    [InlineData(0.5, null, "Reading at 1x")]
    public void A_speed_under_half_is_written_as_under_1x(double current, double? maximum, string expected) =>
        Assert.Equal(expected, Line(new ReadSpeed(current, maximum, null)));

    // @spec UI-091, UI-092
    [Fact]
    public void A_speed_under_half_keeps_its_reason() =>
        Assert.Equal(
            "Reading at under 1x of 48x — re-reading a damaged spot",
            Line(new ReadSpeed(0.2, 48, SlowReadReason.RereadingDamagedSpot)));

    // @spec UI-089, UI-090
    [Fact]
    public void Speeds_are_written_the_same_in_every_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        try
        {
            Assert.Equal("Reading at 38x (drive maximum 48x)", Line(new ReadSpeed(38, 48, null)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // @spec UI-093
    [Fact]
    public void There_is_no_line_without_a_read_speed()
    {
        var h = new WindowHarness();
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Show(h, null);
        Assert.Null(h.Window.Main.ReadSpeedLine);

        Show(h, new ReadSpeed(38, null, null));
        Assert.Contains(nameof(h.Window.Main.ReadSpeedLine), changed);
        changed.Clear();

        Show(h, null);

        Assert.Null(h.Window.Main.ReadSpeedLine);
        Assert.Contains(nameof(h.Window.Main.ReadSpeedLine), changed);
    }
}
