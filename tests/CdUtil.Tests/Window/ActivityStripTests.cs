using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class ActivityStripTests
{
    private static readonly DateTimeOffset Time =
        new(new DateTime(2026, 12, 22, 0, 14, 29, DateTimeKind.Local));

    private static void Show(WindowHarness h, params TimedActivity[] activities) =>
        h.Show(Views.MainView() with { Activities = activities });

    private static string Line(Activity activity)
    {
        var h = new WindowHarness();
        Show(h, new TimedActivity(Time, activity));
        var line = Assert.Single(h.Window.Main.ActivityLines);
        Assert.StartsWith("00:14:29  ", line);
        return line["00:14:29  ".Length..];
    }

    // @spec UI-099
    [Fact]
    public void Entries_are_shown_newest_first_each_with_its_time_and_follow_the_list()
    {
        var h = new WindowHarness();
        var older = new TimedActivity(Time, new Activity(ActivityKind.TrackSaved, 4));
        var newer = new TimedActivity(Time.AddMinutes(1), new Activity(ActivityKind.TrackSaved, 5));

        Show(h, newer, older);
        Assert.Equal(new[] { "00:15:29  Track 5: saved", "00:14:29  Track 4: saved" }, h.Window.Main.ActivityLines);

        Show(h);
        Assert.Empty(h.Window.Main.ActivityLines);
    }

    // @spec UI-110
    [Fact]
    public void The_read_speed_line_is_the_first_line_of_the_strip_above_the_entries()
    {
        var h = new WindowHarness();
        var entry = new TimedActivity(Time, new Activity(ActivityKind.TrackSaved, 4));
        void ShowSpeed(ReadSpeed? speed, params TimedActivity[] activities) => h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with { Speed = speed },
            Activities = activities,
        });

        ShowSpeed(new ReadSpeed(38, 40, null), entry);
        Assert.Equal(new[] { "Reading at 38x (6.4 MB/s) · this disc up to 40x", "00:14:29  Track 4: saved" }, h.Window.Main.ActivityLines);
        Assert.Equal("Reading at 38x (6.4 MB/s) · this disc up to 40x", h.Window.Main.ReadSpeedLine);

        ShowSpeed(new ReadSpeed(12, null, null));
        Assert.Equal(new[] { "Reading at 12x (2.0 MB/s)" }, h.Window.Main.ActivityLines);

        ShowSpeed(null, entry);
        Assert.Equal(new[] { "00:14:29  Track 4: saved" }, h.Window.Main.ActivityLines);
    }

    // @spec UI-099
    [Fact]
    public void A_time_given_in_another_offset_is_shown_in_local_time()
    {
        var h = new WindowHarness();

        Show(h, new TimedActivity(Time.ToOffset(Time.Offset + TimeSpan.FromHours(3)), new Activity(ActivityKind.TrackSaved, 1)));

        Assert.Equal(new[] { "00:14:29  Track 1: saved" }, h.Window.Main.ActivityLines);
    }

    // @spec UI-099, UI-130
    [Fact]
    public void Times_and_positions_are_written_the_same_in_every_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        try
        {
            Assert.Equal(
                "Track 5: the two reads didn't match at 2:54.0 — reading that spot again",
                Line(new Activity(ActivityKind.PassesDiffer, 5, 13050)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // @spec UI-100
    [Theory]
    [InlineData(ReadPass.First, "Track 3: reading")]
    [InlineData(ReadPass.Second, "Track 3: checking it against the first read")]
    public void A_pass_starting(ReadPass pass, string expected) =>
        Assert.Equal(expected, Line(new Activity(ActivityKind.PassStarted, 3, Pass: pass)));

    // @spec UI-102
    [Theory]
    [InlineData(1, "1 extra read")]
    [InlineData(6, "6 extra reads")]
    public void A_settled_spot(int reads, string words) =>
        Assert.Equal(
            $"Track 5: the spot at 2:54.0 now matches (took {words})",
            Line(new Activity(ActivityKind.SpotSettled, 5, 13050, reads)));

    // @spec UI-101, UI-104
    [Theory]
    [InlineData(ActivityKind.PassesDiffer, "Track 5: the two reads didn't match at 2:54.0 — reading that spot again")]
    [InlineData(ActivityKind.UnreadableRetrying, "Track 5: couldn't read the spot at 2:54.0 — trying again")]
    [InlineData(ActivityKind.RegionSkipped, "Track 5: couldn't read the spot at 2:54.0 — skipped, marked for you to check")]
    public void Trouble_at_a_spot(ActivityKind kind, string expected) =>
        Assert.Equal(expected, Line(new Activity(kind, 5, 13050)));

    // @spec UI-103
    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public void A_recorded_disagreement_says_how_many_reads_it_was_pieced_together_from(int reads) =>
        Assert.Equal(
            $"Track 5: no two reads matched at 2:54.0 — pieced together from {reads} reads, marked for you to check",
            Line(new Activity(ActivityKind.DisagreementRecorded, 5, 13050, VotedReads: reads)));

    // @spec UI-151
    [Theory]
    [InlineData(ReadSpeedLevel.Eight, false, "Slowed the drive down to 8x after a read problem")]
    [InlineData(ReadSpeedLevel.Four, false, "Slowed the drive down to 4x after a read problem")]
    [InlineData(ReadSpeedLevel.Eight, true, "Back up to 8x after clean reading")]
    [InlineData(ReadSpeedLevel.DriveOwn, true, "Back to full speed after clean reading")]
    public void A_change_of_read_speed(ReadSpeedLevel level, bool up, string expected) =>
        Assert.Equal(expected, Line(new Activity(ActivityKind.SpeedChanged, SpeedLevel: level, SteppedUp: up)));

    // @spec UI-107
    [Theory]
    [InlineData(ActivityKind.DriveStoppedResponding, "The CD drive stopped responding — waiting for it")]
    [InlineData(ActivityKind.DriveBack, "The CD drive is back — carrying on")]
    public void About_the_drive(ActivityKind kind, string expected) =>
        Assert.Equal(expected, Line(new Activity(kind)));

    // @spec UI-106
    [Theory]
    [InlineData(OutputFormats.Both, "Track 2: read, converting to MP3 and FLAC")]
    [InlineData(OutputFormats.Mp3, "Track 2: read, converting to MP3")]
    [InlineData(OutputFormats.Flac, "Track 2: read, converting to FLAC")]
    public void A_track_read(OutputFormats formats, string expected) =>
        Assert.Equal(expected, Line(new Activity(ActivityKind.TrackRead, 2, Formats: formats)));

    // @spec UI-106
    [Fact]
    public void A_track_saved() => Assert.Equal("Track 2: saved", Line(new Activity(ActivityKind.TrackSaved, 2)));

    // @spec UI-137
    [Fact]
    public void A_spot_read_after_failed_attempts() =>
        Assert.Equal(
            "Track 5: got the spot at 2:54.0 on try 3",
            Line(new Activity(ActivityKind.SpotRead, 5, 13050, Attempt: 3)));

    // @spec UI-138
    [Fact]
    public void A_re_read_starting_has_no_entry_of_its_own()
    {
        var h = new WindowHarness();

        Show(
            h,
            new TimedActivity(Time, new Activity(ActivityKind.ReReadStarting, 5, 13050, Attempt: 1, AttemptLimit: 8)),
            new TimedActivity(Time, new Activity(ActivityKind.TrackSaved, 4)));

        Assert.Equal(new[] { "00:14:29  Track 4: saved" }, h.Window.Main.ActivityLines);
    }

    // @spec UI-130
    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(7, "0:00.0")]
    [InlineData(8, "0:00.1")]
    [InlineData(74, "0:00.9")]
    [InlineData(75, "0:01.0")]
    [InlineData(4499, "0:59.9")]
    [InlineData(4500, "1:00.0")]
    [InlineData(283500, "63:00.0")]
    public void A_position_is_minutes_seconds_and_tenths_rounded_down(int sectors, string time) =>
        Assert.Equal(
            $"Track 1: couldn't read the spot at {time} — trying again",
            Line(new Activity(ActivityKind.UnreadableRetrying, 1, sectors)));
}
