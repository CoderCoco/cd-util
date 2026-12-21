using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;
using CdUtil.Tests.DiscHandlers.Fakes;

namespace CdUtil.Tests.DiscHandlers;

public class DescriptionTests
{
    private static async Task<DiscDescription> Describe(FakeDisc disc)
    {
        var harness = new Harness();
        return (await harness.DescribeAsync(harness.Create(), disc)).Description;
    }

    private static DriveFailure Broken() => new(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckSucceeded);

    private static DriveFileEntry[] Numbered(int count) =>
        Enumerable.Range(0, count).Reverse().Select(i => Discs.File($"file{i:0000}.mp3", 1000 + i)).ToArray();

    // @spec DISC-001
    [Fact]
    public void Builds_one_description_with_drive_volume_contents_text_and_listing() => TestLoop.Run(async () =>
    {
        var disc = Discs.MixedDisc();

        var description = await Describe(disc);

        Assert.Equal(GatherStatus.Gathered, description.Drive.Status);
        Assert.Equal(Harness.Details, description.Drive.Value);
        Assert.Equal(disc.Volume, description.Volume.Value);
        Assert.Equal(disc.Toc!.Sessions, description.TableOfContents.Value!.Sessions);
        Assert.Equal(disc.Toc.Tracks, description.TableOfContents.Value.Tracks);
        Assert.Equal(disc.Toc.RawBytes, description.TableOfContents.Value.RawBytes);
        var text = description.OnDiscText.Value!;
        Assert.Equal(disc.CdText.RawPacks, text.RawPacks);
        Assert.Equal("Blue Train", text.Decoded.AlbumTitle);
        Assert.Equal("John Coltrane", text.Decoded.AlbumArtist);
        Assert.Contains(new DecodedCdTextTrack(2, "Moment's Notice", "John Coltrane"), text.Decoded.Tracks);
        Assert.Equal(3, description.FileListing.Value!.Entries.Count);
    });

    // @spec DISC-001
    [Fact]
    public void A_disc_without_on_disc_text_has_that_part_recorded_as_none() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.ExampleAudioCd());

        Assert.Equal(GatherStatus.Absent, description.OnDiscText.Status);
    });

    // @spec DISC-016
    [Theory]
    [InlineData(CdTextPacks.MsJis)]
    [InlineData(CdTextPacks.Korean)]
    [InlineData(CdTextPacks.MandarinChinese)]
    public void Text_in_other_character_sets_is_treated_as_absent(byte characterSet)
    {
        var bytes = new[] { new byte[] { 0x82, 0xA0 }, new byte[] { 0x82, 0xA2 } };
        var packs = CdTextPacks.Build(characterSet, doubleByte: true, bytes, bytes);

        var decoded = CdTextDecoder.Decode(packs);

        Assert.Null(decoded.AlbumTitle);
        Assert.Null(decoded.AlbumArtist);
        Assert.All(decoded.Tracks, t => Assert.True(t.Title is null && t.Artist is null));
    }

    // @spec DISC-016
    [Theory]
    [InlineData(CdTextPacks.Ascii, "Cafe Songs", "Bjorn")]
    [InlineData(CdTextPacks.Iso8859_1, "Caf\u00e9 Songs", "Bj\u00f6rn")]
    public void Ascii_and_latin_1_text_is_decoded(byte characterSet, string title, string artist)
    {
        var decoded = CdTextDecoder.Decode(CdTextPacks.SingleByte(characterSet, title, artist, (title, artist)));

        Assert.Equal(title, decoded.AlbumTitle);
        Assert.Equal(artist, decoded.AlbumArtist);
        Assert.Equal(new[] { new DecodedCdTextTrack(1, title, artist) }, decoded.Tracks);
    }

    // @spec DISC-017
    [Fact]
    public void Listing_paths_are_written_with_backslashes() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("MUSIC", 1, Discs.Folder("albums"), Discs.File(@"albums\one\a.mp3", 5)));

        var paths = description.FileListing.Value!.Entries.Select(e => e.RelativePath).ToList();
        Assert.Contains(@"albums\one\a.mp3", paths);
        Assert.DoesNotContain(paths, p => p.Contains('/'));
    });

    // @spec DISC-002
    [Theory]
    [InlineData("toc")]
    [InlineData("text")]
    [InlineData("volume")]
    [InlineData("files")]
    public void A_part_that_fails_is_recorded_with_its_error_and_the_rest_are_gathered(string broken) => TestLoop.Run(async () =>
    {
        var disc = Discs.MixedDisc();
        if (broken == "toc") disc.TocFailure = Broken();
        if (broken == "text") disc.CdTextFailure = Broken();
        if (broken == "volume") disc.VolumeFailure = Broken();
        if (broken == "files") disc.FilesFailure = Broken();

        var d = await Describe(disc);

        var parts = new Dictionary<string, (GatherStatus Status, string? Error)>
        {
            ["toc"] = (d.TableOfContents.Status, d.TableOfContents.Error),
            ["text"] = (d.OnDiscText.Status, d.OnDiscText.Error),
            ["volume"] = (d.Volume.Status, d.Volume.Error),
            ["files"] = (d.FileListing.Status, d.FileListing.Error),
        };
        Assert.Equal(GatherStatus.Failed, parts[broken].Status);
        Assert.False(string.IsNullOrWhiteSpace(parts[broken].Error));
        Assert.Equal(GatherStatus.Gathered, d.Drive.Status);
        // A volume that cannot be read takes the file listing with it.
        var affected = broken == "volume" ? new[] { "volume", "files" } : new[] { broken };
        Assert.All(parts.Where(p => !affected.Contains(p.Key)), p => Assert.Equal(GatherStatus.Gathered, p.Value.Status));
    });

    // @spec DISC-003
    [Fact]
    public void Lists_files_in_sorted_path_order_with_path_size_and_extension() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc(
            "MUSIC", 1,
            Discs.File("zeta.txt", 3),
            Discs.File(@"beta\song.mp3", 20),
            Discs.File("alpha.flac", 10),
            Discs.Folder("beta")));

        var entries = description.FileListing.Value!.Entries;
        Assert.Equal(new[] { "alpha.flac", "beta", @"beta\song.mp3", "zeta.txt" }, entries.Select(e => e.RelativePath));
        Assert.Equal(10, entries[0].SizeBytes);
        Assert.Equal(".flac", entries[0].Extension);
        Assert.True(entries[1].IsFolder);
        Assert.Equal(20, entries[2].SizeBytes);
        Assert.Equal(".mp3", entries[2].Extension);
    });

    // @spec DISC-003
    [Fact]
    public void Orders_files_by_their_lower_cased_paths() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc(
            "MUSIC", 1,
            Discs.File("Zeta.mp3", 1),
            Discs.File("alpha.mp3", 2),
            Discs.File("Beta.mp3", 3)));

        var entries = description.FileListing.Value!.Entries;
        Assert.Equal(new[] { "alpha.mp3", "Beta.mp3", "Zeta.mp3" }, entries.Select(e => e.RelativePath));
    });

    // @spec DISC-061
    [Fact]
    public void Gives_each_extension_in_lower_case_with_its_dot() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("MUSIC", 1, Discs.File("Song.MP3", 1), Discs.File("tune.FLaC", 2)));

        Assert.Equal(new[] { ".mp3", ".flac" }, description.FileListing.Value!.Entries.Select(e => e.Extension));
    });

    // @spec DISC-004, DISC-014
    [Fact]
    public void Keeps_the_first_5000_entries_in_sorted_order_and_reports_how_many_were_left_out() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("ARCHIVE", 1, Numbered(5003)));

        var listing = description.FileListing.Value!;
        Assert.Equal(5000, listing.Entries.Count);
        Assert.Equal("file0000.mp3", listing.Entries[0].RelativePath);
        Assert.Equal("file4999.mp3", listing.Entries[^1].RelativePath);
        Assert.Equal(3, listing.OmittedCount);
    });

    // @spec DISC-004, DISC-014
    [Fact]
    public void A_listing_of_exactly_5000_entries_leaves_nothing_out() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("ARCHIVE", 1, Numbered(5000)));

        Assert.Equal(5000, description.FileListing.Value!.Entries.Count);
        Assert.Equal(0, description.FileListing.Value.OmittedCount);
    });

    // @spec DISC-005
    [Fact]
    public void Marks_cda_entries_as_stubs_and_nothing_else() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("X", 1, Discs.File("Track01.cda", 44), Discs.File("song.mp3", 9)));

        var entries = description.FileListing.Value!.Entries;
        Assert.True(entries.Single(e => e.RelativePath == "Track01.cda").IsStub);
        Assert.False(entries.Single(e => e.RelativePath == "song.mp3").IsStub);
    });

    // @spec DISC-006
    [Fact]
    public void Keeps_trying_the_table_of_contents_until_the_drive_settles() => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var disc = Discs.ExampleAudioCd();
        disc.TocReadableFrom = harness.Clock.Now + TimeSpan.FromSeconds(50);

        var arrived = await harness.DescribeAsync(harness.Create(), disc);

        Assert.Equal(GatherStatus.Gathered, arrived.Description.TableOfContents.Status);
    });

    // @spec DISC-006
    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void Records_the_table_of_contents_as_failed_60_seconds_after_media_arrived(int secondsAlreadyPassed) => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var service = harness.Create();
        var disc = Discs.DataDisc("MUSIC", 1, Discs.File("a.mp3", 1));
        disc.TocFailure = Broken();
        harness.Drive.Media = disc;
        var start = harness.Clock.Now;
        var arrivedAt = start - TimeSpan.FromSeconds(secondsAlreadyPassed);

        var arrived = await harness.Until(service.MediaArrivedAsync(Harness.Key, arrivedAt, CancellationToken.None));

        Assert.Equal(GatherStatus.Failed, arrived!.Description.TableOfContents.Status);
        var waited = harness.Clock.Now - arrivedAt;
        Assert.InRange(waited, TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(70));
    });

    // @spec DISC-009
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Waits_for_windows_to_mount_the_volume(bool contentsUnreadable) => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var disc = Discs.DataDisc("MUSIC", 7, Discs.File("a.mp3", 1));
        if (contentsUnreadable) disc.TocFailure = Broken();
        disc.MountedFrom = harness.Clock.Now + TimeSpan.FromSeconds(30);

        var arrived = await harness.DescribeAsync(harness.Create(), disc);

        Assert.Equal(disc.Volume, arrived.Description.Volume.Value);
        Assert.Single(arrived.Description.FileListing.Value!.Entries);
    });

    // @spec DISC-009
    [Fact]
    public void Records_no_volume_only_after_60_seconds_without_one() => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var disc = Discs.DataDisc("MUSIC", 7);
        disc.Volume = null;
        var start = harness.Clock.Now;

        var arrived = await harness.DescribeAsync(harness.Create(), disc);

        Assert.Equal(GatherStatus.Absent, arrived.Description.Volume.Status);
        Assert.InRange(harness.Clock.Now - start, TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(70));
    });

    // @spec DISC-007
    [Theory]
    [InlineData("mixed")]
    [InlineData("failed parts")]
    [InlineData("capped")]
    public void A_serialised_description_loads_back_identical(string kind) => TestLoop.Run(async () =>
    {
        var disc = kind == "capped" ? Discs.DataDisc("Caf\u00e9 \"1\"", 0xFFFFFFFF, Numbered(5002)) : Discs.MixedDisc();
        if (kind == "failed parts")
        {
            disc.CdTextFailure = Broken();
            disc.VolumeFailure = Broken();
        }

        var original = await Describe(disc);
        var serializer = new DiscDescriptionSerializer();

        var loaded = serializer.Deserialize(serializer.Serialize(original));

        DescriptionAssert.Identical(original, loaded);
    });

    // @spec DISC-008
    [Fact]
    public void The_record_of_a_started_disc_holds_the_description_as_gathered() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.MixedDisc());
        var identity = p.Arrived.Identity!.Value;
        if (p.Harness.Store.Get(identity) is null)
        {
            await p.Harness.Store.CreateAsync(
                new NewDiscRecord(identity, p.Clock.Now, p.Arrived.Description, true, new SaveFolder(@"D:\Music", 1),
                    new[] { new NewDiscPart(PartKind.AudioTracks, new[] { new NewDiscItem(1, null) }) }),
                CancellationToken.None);
        }

        DescriptionAssert.Identical(p.Arrived.Description, p.Harness.Store.Get(identity)!.Description);
        DescriptionAssert.Identical(p.Arrived.Description, p.Handler.Context.Description);
    });
}
