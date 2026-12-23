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
    [InlineData(38, "Reading at 38x (6.4 MB/s)")]
    [InlineData(37.5, "Reading at 38x (6.3 MB/s)")]
    [InlineData(38.4, "Reading at 38x (6.5 MB/s)")]
    public void With_neither_figure_known_only_the_rounded_speed_is_shown(double current, string expected) =>
        Assert.Equal(expected, Line(new ReadSpeed(current, null, null)));

    // @spec UI-090
    [Fact]
    public void The_maximum_for_the_loaded_disc_follows_the_speed() =>
        Assert.Equal("Reading at 38x (6.4 MB/s) · this disc up to 40x", Line(new ReadSpeed(38.2, 39.6, null)));

    // @spec UI-109
    [Theory]
    [InlineData(10.0, "Reading at 2x (345 KB/s) · this disc up to 10x · drive up to 48x")]
    [InlineData(null, "Reading at 2x (345 KB/s) · drive up to 48x")]
    public void The_drives_best_follows_the_part_for_the_disc(double? maximum, string expected) =>
        Assert.Equal(expected, Line(new ReadSpeed(2, maximum, null, 47.9)));

    // @spec UI-091
    [Theory]
    [InlineData(SlowReadReason.RereadingDamagedSpot, "re-reading a damaged spot")]
    [InlineData(SlowReadReason.SlowedAfterReadProblem, "slowed down after a read problem on this disc")]
    [InlineData(SlowReadReason.DriveLimitedForDisc, "the drive has limited its speed for this disc")]
    [InlineData(SlowReadReason.DriveChoosing, "the drive is choosing this speed")]
    public void With_a_reason_the_line_ends_with_it(SlowReadReason reason, string text) =>
        Assert.Equal("Reading at 4x (689 KB/s) · this disc up to 48x — " + text, Line(new ReadSpeed(4, 48, reason)));

    // @spec UI-090, UI-091, UI-109
    [Fact]
    public void The_line_with_every_part() =>
        Assert.Equal(
            "Reading at 2x (345 KB/s) · this disc up to 10x · drive up to 48x — re-reading a damaged spot",
            Line(new ReadSpeed(2, 10, SlowReadReason.RereadingDamagedSpot, 48)));

    // @spec UI-091, UI-109
    [Fact]
    public void A_reason_is_shown_when_only_the_drives_best_is_known() =>
        Assert.Equal(
            "Reading at 4x (689 KB/s) · drive up to 48x — the drive is choosing this speed",
            Line(new ReadSpeed(4, null, SlowReadReason.DriveChoosing, 48)));

    // @spec UI-092
    [Theory]
    [InlineData(0.4, null, "Reading at under 1x (69 KB/s)")]
    [InlineData(0.0, 48.0, "Reading at under 1x (0 KB/s) · this disc up to 48x")]
    [InlineData(0.5, null, "Reading at 1x (86 KB/s)")]
    public void A_speed_under_half_is_written_as_under_1x(double current, double? maximum, string expected) =>
        Assert.Equal(expected, Line(new ReadSpeed(current, maximum, null)));

    // @spec UI-091, UI-092
    [Fact]
    public void A_speed_under_half_keeps_its_reason() =>
        Assert.Equal(
            "Reading at under 1x (34 KB/s) · this disc up to 48x — re-reading a damaged spot",
            Line(new ReadSpeed(0.2, 48, SlowReadReason.RereadingDamagedSpot)));

    // @spec UI-089, UI-090, UI-109
    [Fact]
    public void Speeds_are_written_the_same_in_every_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        try
        {
            Assert.Equal("Reading at 38x (6.4 MB/s) · this disc up to 48x · drive up to 52x", Line(new ReadSpeed(38, 48, null, 52)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // @spec UI-139
    [Fact]
    public void A_drive_struggling_at_a_spot_ends_the_line()
    {
        var h = new WindowHarness();

        Show(h, new ReadSpeed(0, null, SlowReadReason.StrugglingToReadSpot));

        Assert.Equal("Reading at under 1x (0 KB/s) — the drive is struggling to read a spot", h.Window.Main.ReadSpeedLine);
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

    // @spec UI-219
    [Fact]
    public void The_audio_read_follows_the_speed_in_bytes()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with
            {
                Speed = new ReadSpeed(38, 40, null),
                Figures = new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, null,
                    AudioBytesRead: 432_013_312, AudioBytesTotal: 736_100_000),
            },
        });

        Assert.Equal("Reading at 38x (6.4 MB/s) · 412 of 702 MB read · this disc up to 40x", h.Window.Main.ReadSpeedLine);
    }

    // @spec UI-248
    [Fact]
    public void While_the_disc_is_checked_the_line_gives_the_audio_read_again()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Read)) with
            {
                Speed = new ReadSpeed(38, 40, null),
                Figures = new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, null,
                    AudioBytesRead: 736_100_000, AudioBytesTotal: 736_100_000) { AudioBytesReadAgain = 125_900_000 },
            },
        });

        Assert.Equal("Reading at 38x (6.4 MB/s) · 120 MB read again · this disc up to 40x", h.Window.Main.ReadSpeedLine);
    }
}
