using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

public class ProblemReportTests
{
    private const string Reason = "REASONX: no handler recognised this disc";
    private const string ErrorDetail =
        "ERRORDETAILX System.InvalidOperationException: sector map is inconsistent\r\n" +
        "   at CdUtil.Core.Pipeline.Reader.ReadChunk(Int32 start) in Reader.cs:line 120\r\n" +
        " ---> System.IO.IOException: INNERERRORX the request could not be performed";

    private readonly Harness _h = new();

    private ProblemReportRequest NoIdentityRequest(DiscDescription description, string? errorDetail = null) =>
        new(Reason, null, description, Samples.Verdicts(), errorDetail);

    /// <summary>Gives disc A a record holding this description.</summary>
    private DiscRecordEntry GiveDiscARecord(DiscDescription description)
    {
        var entry = Samples.RecordEntry(Harness.DiscA, description);
        _h.Store.Put(entry);
        return entry;
    }

    // @spec DIAG-020
    [Fact]
    public async Task Writes_one_file_under_reports_in_the_local_data_folder_named_with_the_disc_identity()
    {
        GiveDiscARecord(Samples.FullDescription());

        var path = await _h.WriteAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        Assert.Equal(_h.ExpectedReportsFolder, _h.Sut.ReportsFolder.TrimEnd('\\'), ignoreCase: true);
        var file = Assert.Single(_h.ReportFiles());
        Assert.Equal(file, path, ignoreCase: true);
        Assert.Contains(Harness.DiscA.Value, Path.GetFileName(path));
    }

    // @spec DIAG-020
    [Fact]
    public async Task Names_the_file_unknown_when_the_disc_has_no_identity()
    {
        var path = await _h.WriteAsync(NoIdentityRequest(Samples.FullDescription()));

        Assert.Single(_h.ReportFiles());
        Assert.StartsWith(_h.ExpectedReportsFolder + @"\", path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unknown", Path.GetFileName(path));
    }

    // @spec DIAG-020
    [Fact]
    public async Task Names_the_file_with_the_time_so_reports_written_at_different_times_are_separate_files()
    {
        var first = await _h.WriteAsync(NoIdentityRequest(Samples.FullDescription()));
        _h.Clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(11) + TimeSpan.FromSeconds(5));
        var second = await _h.WriteAsync(NoIdentityRequest(Samples.FullDescription()));

        Assert.NotEqual(Path.GetFileName(first), Path.GetFileName(second), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, _h.ReportFiles().Count);
    }

    // @spec DIAG-020
    [Fact]
    public async Task Writes_the_file_as_UTF8_text()
    {
        const string label = "Café ☃ 東京";

        var path = await _h.WriteAsync(NoIdentityRequest(Samples.FullDescription(volumeLabel: label)));

        // ReadAllText decodes strictly: bytes that are not UTF-8 throw.
        Assert.Contains(label, _h.Fs.ReadAllText(path));
    }

    // @spec DIAG-021
    [Fact]
    public async Task The_summary_holds_the_reason_the_app_version_and_the_Windows_version_ahead_of_everything_else()
    {
        var text = await _h.WriteAndReadAsync(NoIdentityRequest(Samples.FullDescription()));

        var drive = text.IndexOf("VENDORX", StringComparison.Ordinal);
        Assert.True(drive >= 0, "The report does not contain the drive vendor.");
        Assert.InRange(text.IndexOf(Reason, StringComparison.Ordinal), 0, drive);
        Assert.InRange(text.IndexOf(_h.System.AppVersion, StringComparison.Ordinal), 0, drive);
        Assert.InRange(text.IndexOf(_h.System.WindowsVersion, StringComparison.Ordinal), 0, drive);
    }

    // @spec DIAG-021
    [Fact]
    public async Task Holds_the_drive_volume_on_disc_text_file_listing_and_handler_details()
    {
        var text = await _h.WriteAndReadAsync(NoIdentityRequest(Samples.FullDescription()));

        foreach (var expected in new[]
                 {
                     "VENDORX", "PRODUCTX-DVD", "FW1.07",
                     "CDFSX", "VOLLABELX",
                     "ALBUMTITLEX", "ALBUMARTISTX", "Track One Title", "Artist A", "Zweiter Titel é",
                     "FOLDERX", @"FOLDERX\song01.mp3", @"FOLDERX\a = b; c, d (1).flac", "Track01.cda",
                     "HandlerAlpha", "ReasonAlpha: has two audio tracks",
                     "HandlerBeta", "ReasonBeta: no audio files found",
                 })
        {
            Assert.Contains(expected, text);
        }
    }

    // @spec DIAG-021
    [Fact]
    public async Task Sections_come_in_the_stated_order()
    {
        GiveDiscARecord(Samples.FullDescription());
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "LOGMARKERX disc inserted");

        var text = await _h.WriteAndReadAsync(
            new ProblemReportRequest(Reason, Harness.DiscA, Samples.FullDescription(), Samples.Verdicts(), ErrorDetail));

        AssertSectionsInOrder(text, withError: true);
    }

    // @spec DIAG-021
    [Fact]
    public async Task Holds_the_error_with_its_full_technical_detail_when_an_error_triggered_the_report()
    {
        var text = await _h.WriteAndReadAsync(NoIdentityRequest(Samples.FullDescription(), ErrorDetail));

        foreach (var line in ErrorDetail.Split("\r\n"))
        {
            Assert.Contains(line.Trim(), text);
        }
    }

    // @spec DIAG-021
    [Fact]
    public async Task Holds_the_discs_record_entry_when_one_exists()
    {
        GiveDiscARecord(Samples.FullDescription());

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        // What only the record knows: the applied name, the candidates, where the files went, the recorded problem.
        foreach (var expected in new[]
                 {
                     "AppliedArtistX", "AppliedAlbumX", "CandArtistAlpha", "CandAlbumAlpha",
                     @"MP3\AppliedArtistX\AppliedAlbumX\01 - Placed.mp3", "Track 2 could not be read",
                 })
        {
            Assert.Contains(expected, text);
        }
    }

    // @spec DIAG-021
    [Fact]
    public async Task Ends_with_the_last_300_log_lines_about_this_disc_or_no_disc_and_none_about_another_disc()
    {
        GiveDiscARecord(Samples.FullDescription());
        var kept = new List<string>();
        for (var i = 1; i <= 600; i++)
        {
            switch (i % 4)
            {
                case 0:
                    _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscB, $"OTHERDISC-{i:D4}|");
                    break;
                case 1:
                    kept.Add($"KEEP-{i:D4}|");
                    _h.Sut.Log(LogLevel.Info, "Session", null, kept[^1]);
                    break;
                default:
                    kept.Add($"KEEP-{i:D4}|");
                    _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, kept[^1]);
                    break;
            }
        }

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        Assert.Equal(450, kept.Count);
        Assert.DoesNotContain("OTHERDISC-", text);
        Assert.DoesNotContain(Harness.DiscB.Value, text);

        // 450 lines qualify, so the first 150 are too old. (Ten lines of slack at the boundary
        // allow for lines Diagnostics may log itself while writing the report.)
        Assert.All(kept.Take(150), marker => Assert.DoesNotContain(marker, text));
        Assert.All(kept.Skip(160), marker => Assert.Contains(marker, text));
        Assert.InRange(kept.Count(text.Contains), 290, 300);

        // ... in the order they were logged.
        var positions = kept.Skip(160).Select(m => text.IndexOf(m, StringComparison.Ordinal)).ToList();
        Assert.Equal(positions.OrderBy(p => p), positions);
    }

    // @spec DIAG-022
    [Fact]
    public async Task A_part_that_could_not_be_gathered_gives_its_error_in_its_own_section()
    {
        var text = await _h.WriteAndReadAsync(NoIdentityRequest(Samples.PartlyGatheredDescription()));

        Harness.AssertInOrder(
            ("drive vendor", text.IndexOf("VENDORY", StringComparison.Ordinal)),
            ("table of contents error", text.IndexOf("TOCERRORX: Windows error 21, the device is not ready", StringComparison.Ordinal)),
            ("file listing error", text.IndexOf("LISTERRORX: timed out after 60 seconds", StringComparison.Ordinal)),
            ("handlers", text.IndexOf("HandlerAlpha", StringComparison.Ordinal)));
    }

    // @spec DIAG-023
    [Fact]
    public async Task For_a_disc_with_a_record_the_disc_sections_come_from_the_description_stored_in_the_record()
    {
        var entry = GiveDiscARecord(Samples.FullDescription());

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        Assert.Contains("VENDORX", text);
        DescriptionAssert.Same(entry.Description, _h.Loader.Load(text));
    }

    // @spec DIAG-023
    [Fact]
    public async Task For_a_disc_with_a_record_the_report_is_the_same_whether_or_not_a_description_was_just_gathered()
    {
        var entry = GiveDiscARecord(Samples.FullDescription());
        var justGathered = Samples.FullDescription(vendor: "VENDORJUSTGATHERED", volumeLabel: "LABELJUSTGATHERED");

        var text = await _h.WriteAndReadAsync(
            new ProblemReportRequest(Reason, Harness.DiscA, justGathered, null, null));

        Assert.DoesNotContain("VENDORJUSTGATHERED", text);
        Assert.DoesNotContain("LABELJUSTGATHERED", text);
        DescriptionAssert.Same(entry.Description, _h.Loader.Load(text));
    }

    // @spec DIAG-024
    [Fact]
    public async Task For_a_disc_with_no_identity_the_disc_sections_come_from_the_description_just_gathered()
    {
        // A record for some other disc must play no part.
        _h.Store.Put(Samples.RecordEntry(Harness.DiscB, Samples.FullDescription(vendor: "VENDOROTHERDISC")));
        var justGathered = Samples.FullDescription(vendor: "VENDORJUSTGATHERED");

        var text = await _h.WriteAndReadAsync(NoIdentityRequest(justGathered));

        Assert.Contains("VENDORJUSTGATHERED", text);
        Assert.DoesNotContain("VENDOROTHERDISC", text);
        DescriptionAssert.Same(justGathered, _h.Loader.Load(text));
    }

    // @spec DIAG-025
    [Fact]
    public async Task Raw_table_of_contents_bytes_and_raw_text_packs_are_written_as_hexadecimal()
    {
        var text = await _h.WriteAndReadAsync(NoIdentityRequest(Samples.FullDescription()));

        Assert.True(Harness.HexIndex(text, Samples.TocRaw) >= 0, "The raw table of contents is not in the report as hexadecimal.");
        Assert.True(Harness.HexIndex(text, Samples.TextPacksRaw) >= 0, "The raw text packs are not in the report as hexadecimal.");
    }

    // @spec DIAG-025
    [Fact]
    public async Task Raw_blocks_of_different_lengths_each_load_back_byte_for_byte()
    {
        var full = Samples.FullDescription();
        var longToc = Enumerable.Range(0, 804).Select(i => (byte)(i * 7 + 3)).ToArray();
        var description = full with
        {
            TableOfContents = full.TableOfContents with { Value = full.TableOfContents.Value! with { RawBytes = longToc } },
            OnDiscText = full.OnDiscText with { Value = full.OnDiscText.Value! with { RawPacks = Array.Empty<byte>() } },
        };

        var loaded = _h.Loader.Load(await _h.WriteAndReadAsync(NoIdentityRequest(description)));

        Assert.Equal(longToc, loaded.TableOfContents.Value!.RawBytes);
        Assert.Empty(loaded.OnDiscText.Value!.RawPacks);
    }

    // @spec DIAG-027
    [Fact]
    public async Task Replaces_the_user_profile_folder_with_USERPROFILE_wherever_it_appears()
    {
        GiveDiscARecord(Samples.FullDescription()); // its save folder is C:\Users\tester\Music\Rips
        _h.Sut.Log(LogLevel.Info, "Library", Harness.DiscA, @"Placed C:\Users\tester\Music\Rips\MP3\Artist\Album\01 - Title.mp3");
        const string error = @"System.IO.IOException: access denied at Placer.Place() in C:\Users\tester\src\cd-util\Placer.cs:line 88";

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(
            @"Could not write to C:\Users\tester\Music\Rips", Harness.DiscA, null, null, error));

        Assert.DoesNotContain(@"C:\Users\tester", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Could not write to %USERPROFILE%\Music\Rips", text);
        Assert.Contains(@"Placed %USERPROFILE%\Music\Rips\MP3\Artist\Album\01 - Title.mp3", text);
        Assert.Contains(@"%USERPROFILE%\src\cd-util\Placer.cs:line 88", text);
    }

    // @spec DIAG-028
    [Fact]
    public async Task Leaves_the_cover_image_held_in_the_record_out_of_the_report()
    {
        GiveDiscARecord(Samples.FullDescription()); // its applied naming result holds Samples.CoverBytes

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        Assert.Contains("AppliedAlbumX", text); // the record entry is there
        Assert.Equal(-1, Harness.HexIndex(text, Samples.CoverBytes));
        Assert.DoesNotContain(Convert.ToBase64String(Samples.CoverBytes, 0, 6), text);
    }

    // @spec DIAG-030
    [Fact]
    public async Task Holds_what_the_app_recorded_about_the_discs_online_lookups()
    {
        GiveDiscARecord(Samples.FullDescription());
        _h.Sut.Log(LogLevel.Info, "Naming", Harness.DiscA,
            "GET https://musicbrainz.org/ws/2/discid/IDENTITYAAA111?inc=artists+recordings -> 200 OK in 412 ms");
        _h.Sut.Log(LogLevel.Warning, "Naming", Harness.DiscA,
            "GET https://coverartarchive.org/release/release-0009/front-500 -> no answer (timed out) in 10000 ms");
        _h.Sut.Log(LogLevel.Info, "Naming", Harness.DiscB,
            "GET https://musicbrainz.org/ws/2/discid/IDENTITYBBB222 -> 404 in 95 ms");

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(Reason, Harness.DiscA, null, null, null));

        // Request addresses and outcomes, for this disc only.
        Assert.Contains("https://musicbrainz.org/ws/2/discid/IDENTITYAAA111?inc=artists+recordings -> 200 OK in 412 ms", text);
        Assert.Contains("https://coverartarchive.org/release/release-0009/front-500 -> no answer (timed out)", text);
        Assert.DoesNotContain("IDENTITYBBB222", text);

        // The names found.
        foreach (var name in new[]
                 {
                     "CandArtistAlpha", "CandAlbumAlpha", "CandArtistBeta", "CandAlbumBeta",
                     "AppliedArtistX", "AppliedAlbumX", "Applied Track One", "Applied Track Two",
                 })
        {
            Assert.Contains(name, text);
        }
    }

    // @spec DIAG-029
    [Fact]
    public async Task A_report_made_on_request_for_a_disc_with_a_record_has_the_same_form_as_an_automatic_one()
    {
        var entry = GiveDiscARecord(Samples.FullDescription());
        _h.Sut.Log(LogLevel.Info, "Session", Harness.DiscA, "LOGMARKERX disc inserted");

        // On request: nothing but the reason and which disc. The disc is not in the drive.
        var path = await _h.WriteAsync(new ProblemReportRequest("REASONX: report requested", Harness.DiscA, null, null, null));
        var text = _h.Fs.ReadAllText(path);

        Assert.StartsWith(_h.ExpectedReportsFolder + @"\", path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Harness.DiscA.Value, Path.GetFileName(path));
        AssertSectionsInOrder(text, withError: false);
        Assert.Contains("ReasonAlpha: has two audio tracks", text);
        Assert.Contains("HandlerBeta", text);
        Assert.Contains("ReasonBeta: no audio files found", text);
        Assert.Contains(_h.System.AppVersion, text);
        Assert.Contains(_h.System.WindowsVersion, text);
        DescriptionAssert.Same(entry.Description, _h.Loader.Load(text));
    }

    /// <summary>The sections of DIAG-021, located by a value each one must hold, for a report on disc A with a record.</summary>
    private static void AssertSectionsInOrder(string text, bool withError)
    {
        int At(string marker) => text.IndexOf(marker, StringComparison.Ordinal);

        var markers = new List<(string, int)>
        {
            ("summary (reason)", At("REASONX")),
            ("drive (vendor)", At("VENDORX")),
            ("volume (label)", At("VOLLABELX")),
            ("table of contents, raw bytes", Harness.HexIndex(text, Samples.TocRaw)),
            ("on-disc text, decoded (album title)", At("ALBUMTITLEX")),
            ("on-disc text, raw packs", Harness.HexIndex(text, Samples.TextPacksRaw)),
            ("file listing (a path)", At(@"FOLDERX\song01.mp3")),
            ("handlers (first handler name)", At("HandlerAlpha")),
            ("record entry (a candidate)", At("CandAlbumAlpha")),
        };
        if (withError)
        {
            markers.Add(("error detail", At("ERRORDETAILX")));
        }

        markers.Add(("recent log", At("LOGMARKERX")));
        Harness.AssertInOrder(markers.ToArray());
    }
}
