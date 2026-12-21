using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

public class LogTests
{
    private readonly Harness _h = new();

    // @spec DIAG-001
    [Fact]
    public void Writes_the_log_as_plain_text_under_logs_in_the_local_data_folder()
    {
        _h.Sut.Log(LogLevel.Info, "Session", null, "MESSAGE-MARKER-001");

        Assert.Equal(_h.ExpectedLogFolder, _h.Sut.LogFolder.TrimEnd('\\'), ignoreCase: true);
        var file = Assert.Single(_h.LogFiles());
        Assert.Contains("MESSAGE-MARKER-001", _h.Fs.ReadAllText(file));
    }

    // @spec DIAG-001
    [Fact]
    public void Each_logged_line_carries_the_component_the_disc_identity_and_the_message()
    {
        _h.Sut.Log(LogLevel.Info, "RipPipelineComponentX", Harness.DiscA, "MESSAGE-MARKER-002 track 3 read");

        var line = Assert.Single(_h.LogLines(), l => l.Contains("MESSAGE-MARKER-002 track 3 read"));
        Assert.Contains("RipPipelineComponentX", line);
        Assert.Contains(Harness.DiscA.Value, line);
    }

    // @spec DIAG-001
    [Fact]
    public void A_line_about_no_disc_carries_the_component_and_the_message()
    {
        _h.Sut.Log(LogLevel.Info, "DriveAccessComponentX", null, "MESSAGE-MARKER-003");

        var line = Assert.Single(_h.LogLines(), l => l.Contains("MESSAGE-MARKER-003"));
        Assert.Contains("DriveAccessComponentX", line);
    }

    // @spec DIAG-001
    [Fact]
    public void Each_call_adds_one_line_after_the_lines_before_it()
    {
        _h.Sut.Log(LogLevel.Info, "Session", null, "ORDER-MARKER-FIRST");
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "ORDER-MARKER-SECOND");
        _h.Sut.Log(LogLevel.Warning, "Naming", Harness.DiscA, "ORDER-MARKER-THIRD");

        var lines = _h.LogLines().Where(l => l.Contains("ORDER-MARKER-")).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Contains("ORDER-MARKER-FIRST", lines[0]);
        Assert.Contains("ORDER-MARKER-SECOND", lines[1]);
        Assert.Contains("ORDER-MARKER-THIRD", lines[2]);
    }

    // @spec DIAG-001
    [Fact]
    public void Each_logged_line_carries_the_time_it_was_logged()
    {
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "TIME-MARKER");
        _h.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(7) + TimeSpan.FromSeconds(3));
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "TIME-MARKER");

        var lines = _h.LogLines().Where(l => l.Contains("TIME-MARKER")).ToList();
        Assert.Equal(2, lines.Count);
        Assert.NotEqual(lines[0], lines[1]);
    }

    // @spec DIAG-001
    [Fact]
    public void Each_logged_line_carries_its_level()
    {
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "LEVEL-MARKER");
        _h.Sut.Log(LogLevel.Error, "Session", Harness.DiscA, "LEVEL-MARKER");

        var lines = _h.LogLines().Where(l => l.Contains("LEVEL-MARKER")).ToList();
        Assert.Equal(2, lines.Count);
        Assert.NotEqual(lines[0], lines[1]);
    }

    // @spec DIAG-003
    [Fact]
    public void A_drive_or_media_presence_event_handed_to_the_log_is_written_in_full()
    {
        AssertWrittenInFull(LogLevel.Info, "DriveAccess", null,
            "Media arrived in drive SERIAL-0042 (F:); drive lost: SERIAL-0099 (G:)");
    }

    // @spec DIAG-004
    [Fact]
    public void A_discs_description_summary_identity_and_handler_verdicts_handed_to_the_log_are_written_in_full()
    {
        AssertWrittenInFull(LogLevel.Info, "DiscHandlers", Harness.DiscA,
            "Disc described: 2 sessions, 3 tracks, on-disc text present, 4 files; identity IDENTITYAAA111");
        AssertWrittenInFull(LogLevel.Info, "DiscHandlers", Harness.DiscA,
            "HandlerAlpha claimed: ReasonAlpha: has two audio tracks");
        AssertWrittenInFull(LogLevel.Info, "DiscHandlers", Harness.DiscA,
            "HandlerBeta refused: ReasonBeta: no audio files found");
    }

    // @spec DIAG-005
    [Fact]
    public void A_failed_drive_operation_handed_to_the_log_is_written_with_its_error_code_probe_result_and_classification()
    {
        AssertWrittenInFull(LogLevel.Warning, "DriveAccess", Harness.DiscA,
            "ReadAudio(60000, 26) failed: Windows error 1167, probe DriveNotAttached, classified DriveGone");
    }

    // @spec DIAG-006
    [Fact]
    public void Read_retries_flagged_regions_drops_returns_and_speed_changes_handed_to_the_log_are_written_in_full()
    {
        AssertWrittenInFull(LogLevel.Info, "RipPipeline", Harness.DiscA, "Track 2 sector 1200: retry 3 of 8");
        AssertWrittenInFull(LogLevel.Warning, "RipPipeline", Harness.DiscA, "Track 2: disagreement region at sector 1200, 26 sectors");
        AssertWrittenInFull(LogLevel.Warning, "RipPipeline", Harness.DiscA, "Track 2: unchecked region at sector 4000, 52 sectors");
        AssertWrittenInFull(LogLevel.Warning, "RipPipeline", Harness.DiscA, "Track 2: unreadable region at sector 9000, 26 sectors");
        AssertWrittenInFull(LogLevel.Warning, "DiscHandlers", Harness.DiscA, "Drop: the drive is gone");
        AssertWrittenInFull(LogLevel.Info, "DiscHandlers", Harness.DiscA, "Returned from drop after 42 s");
        AssertWrittenInFull(LogLevel.Info, "RipPipeline", Harness.DiscA, "Read speed changed to 706 kB/s");
    }

    // @spec DIAG-007
    [Fact]
    public void An_online_request_and_a_naming_decision_handed_to_the_log_are_written_in_full()
    {
        AssertWrittenInFull(LogLevel.Info, "Naming", Harness.DiscA,
            "GET https://musicbrainz.org/ws/2/discid/IDENTITYAAA111?inc=artists+recordings -> 200 OK in 412 ms");
        AssertWrittenInFull(LogLevel.Info, "Naming", Harness.DiscA,
            "Named 'CandAlbumAlpha' by 'CandArtistAlpha': exact match and every release agrees");
    }

    // @spec DIAG-008
    [Fact]
    public void Library_file_changes_state_changes_and_pauses_handed_to_the_log_are_written_in_full()
    {
        AssertWrittenInFull(LogLevel.Info, "Library", Harness.DiscA, @"Placed E:\Rips\MP3\Artist\Album\01 - Title.mp3");
        AssertWrittenInFull(LogLevel.Info, "Library", Harness.DiscA, @"Renamed E:\Rips\MP3\Unknown\Disc 1 -> E:\Rips\MP3\Artist\Album");
        AssertWrittenInFull(LogLevel.Info, "Naming", Harness.DiscA, @"Retagged E:\Rips\FLAC\Artist\Album\01 - Title.flac");
        AssertWrittenInFull(LogLevel.Info, "DiscRecord", Harness.DiscA, "Disc state reading -> read; track 2 state reading -> read");
        AssertWrittenInFull(LogLevel.Info, "RipPipeline", Harness.DiscA, "Reading paused: 20 tracks are waiting to be encoded");
    }

    // @spec DIAG-009
    [Fact]
    public void An_error_handed_to_the_log_is_written_with_its_full_technical_detail()
    {
        AssertWrittenInFull(LogLevel.Error, "Library", Harness.DiscA,
            @"System.IO.IOException: The device is not ready (0x80070015) at CdUtil.Core.Library.Placer.Place(String path) in Placer.cs:line 88 ---> System.ComponentModel.Win32Exception (21)");
    }

    // @spec DIAG-002
    [Fact]
    public void Logs_app_start_with_the_app_version_and_the_settings_and_app_stop_with_the_version()
    {
        var settings = new AppSettings(new DriveKey("DRIVE-MARKER"), 'D', new SaveFolder(@"D:\SETTINGS-MARKER", 0xD00D), true, false);

        _h.Sut.LogAppStart(settings);

        Assert.Contains(_h.System.AppVersion, _h.LogText());
        Assert.Contains("SETTINGS-MARKER", _h.LogText());
        var atStart = _h.LogLines().Count;

        _h.Sut.LogAppStop();

        var stop = _h.LogLines().Skip(atStart);
        Assert.Contains(stop, l => l.Contains(_h.System.AppVersion));
    }

    // @spec DIAG-011
    [Fact]
    public void Keeps_writing_to_one_log_file_while_it_is_under_10_MB()
    {
        LogMegabytes(first: 0, count: 8);

        Assert.Single(_h.LogFiles());
    }

    // @spec DIAG-011
    [Fact]
    public void Starts_a_new_log_file_when_the_log_file_reaches_10_MB()
    {
        LogMegabytes(first: 0, count: 12);

        var files = _h.LogFiles();
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.True(
            _h.Fs.GetFileSize(f) <= 10_000_000 + OneMegabyteLineAllowance,
            $"{f} grew to {_h.Fs.GetFileSize(f)} bytes"));
        var all = string.Concat(files.Select(f => _h.Fs.ReadAllText(f)));
        Assert.Contains("ROLL-0000|", all);
        Assert.Contains("ROLL-0011|", all);
    }

    // @spec DIAG-011
    [Fact]
    public void Keeps_only_the_five_most_recent_log_files()
    {
        LogMegabytes(first: 0, count: 75);

        var files = _h.LogFiles();
        Assert.Equal(5, files.Count);
        var kept = files.Select(f => _h.Fs.ReadAllText(f)).ToList();
        Assert.Contains(kept, t => t.Contains("ROLL-0074|"));
        Assert.DoesNotContain(kept, t => t.Contains("ROLL-0000|"));

        // The five kept are the most recent: together they hold an unbroken run of lines up to the last.
        var present = Enumerable.Range(0, 75).Where(i => kept.Any(t => t.Contains($"ROLL-{i:D4}|"))).ToList();
        Assert.Equal(Enumerable.Range(present[0], 75 - present[0]), present);
        Assert.InRange(present.Count, 30, 56);
    }

    private const int OneMegabyteLineAllowance = 1_001_000;

    private static readonly string Padding = new('x', 1_000_000);

    /// <summary>Logs lines of a little over one million bytes each, marked ROLL-nnnn|.</summary>
    private void LogMegabytes(int first, int count)
    {
        for (var i = first; i < first + count; i++)
        {
            _h.Sut.Log(LogLevel.Debug, "Test", null, $"ROLL-{i:D4}|{Padding}");
        }
    }

    private void AssertWrittenInFull(LogLevel level, string component, DiscIdentity? disc, string message)
    {
        _h.Sut.Log(level, component, disc, message);

        var line = Assert.Single(_h.LogLines(), l => l.Contains(message));
        Assert.Contains(component, line);
        if (disc is { } d)
        {
            Assert.Contains(d.Value, line);
        }
    }
}
