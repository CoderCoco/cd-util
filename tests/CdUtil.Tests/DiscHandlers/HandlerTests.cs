using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;
using CdUtil.Tests.DiscHandlers.Fakes;

namespace CdUtil.Tests.DiscHandlers;

public class HandlerTests
{
    private const string VideoReason = "No music found: this looks like a video disc";
    private const string NoMusicReason = "No music found on this disc";
    private const string UnreadableReason = "The drive could not read this disc at all";
    private const string UnrecognisedReason = "Unrecognised disc layout";

    private static async Task<DiscDescription> Describe(FakeDisc disc)
    {
        var harness = new Harness();
        return (await harness.DescribeAsync(harness.Create(), disc)).Description;
    }

    private static void AssertOneLineReason(HandlerInspection inspection)
    {
        Assert.False(string.IsNullOrWhiteSpace(inspection.Reason));
        Assert.DoesNotContain('\n', inspection.Reason);
    }

    private static AudioCdHandler CdHandler() => new(new FakeRipPipeline());

    private static AudioFileDiscHandler FileHandler() => new(new FakeFileDiscCopy());

    // @spec DISC-020, DISC-021
    [Fact]
    public void Every_handler_inspects_every_disc_in_registry_order() => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var log = new List<string>();
        var service = harness.Create(
            new FakeHandler("C", PartKind.AudioTracks, claims: true, log),
            new FakeHandler("A", PartKind.AudioFiles, claims: false, log),
            new FakeHandler("B", PartKind.AudioFiles, claims: true, log));

        var arrived = await harness.DescribeAsync(service, Discs.ExampleAudioCd());

        Assert.Equal(new[] { "inspect:C", "inspect:A", "inspect:B" }, log);
        Assert.Equal(
            new[]
            {
                new HandlerVerdict("C", true, "C takes this disc"),
                new HandlerVerdict("A", false, "A has no use for this disc"),
                new HandlerVerdict("B", true, "B takes this disc"),
            },
            arrived.Verdicts);
    });

    // @spec DISC-022, DISC-020
    [Fact]
    public void Inspects_a_stored_description_without_touching_the_drive() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.ExampleAudioCd());
        var harness = new Harness();
        var handler = new FakeHandler("A", PartKind.AudioTracks, claims: true);
        var service = harness.Create(handler);

        var verdicts = service.Inspect(description);

        Assert.Equal(new[] { new HandlerVerdict("A", true, "A takes this disc") }, verdicts);
        Assert.Same(description, Assert.Single(handler.Inspected));
        Assert.Empty(harness.Drive.Calls);
    });

    // @spec DISC-021
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shipped_handlers_give_a_one_line_reason_whether_they_claim_or_not(bool audio) => TestLoop.Run(async () =>
    {
        var description = await Describe(audio ? Discs.MixedDisc() : Discs.DataDisc("X", 1, Discs.File("a.txt", 1)));

        foreach (var handler in new IDiscHandler[] { CdHandler(), FileHandler() })
        {
            var inspection = handler.Inspect(description);
            Assert.Equal(audio, inspection.Claimed);
            AssertOneLineReason(inspection);
        }
    });

    // @spec DISC-024
    [Theory]
    [InlineData(TrackType.Audio, TrackType.Audio, true)]
    [InlineData(TrackType.Data, TrackType.Audio, true)]
    [InlineData(TrackType.Audio, TrackType.Data, true)]
    [InlineData(TrackType.Data, TrackType.Data, false)]
    public void The_audio_cd_handler_claims_a_disc_with_an_audio_track(TrackType first, TrackType second, bool claimed)
    {
        var description = FakeContext.TocOnly(Discs.Toc(90000, (first, 0), (second, 30000)));

        Assert.Equal(claimed, CdHandler().Inspect(description).Claimed);
    }

    // @spec DISC-025
    [Fact]
    public void The_audio_cd_handler_processes_the_audio_tracks_part_through_the_rip_pipeline() => TestLoop.Run(async () =>
    {
        var rip = new FakeRipPipeline { Result = new PartReadResult(PartReadEnd.StoppedByError, "boom") };
        var handler = new AudioCdHandler(rip);
        var harness = new Harness();
        var context = new FakeContext(harness, FakeContext.TocOnly(Discs.MixedDisc().Toc!));

        var result = await handler.ProcessAsync(context, CancellationToken.None);

        Assert.Equal(PartKind.AudioTracks, handler.Part);
        Assert.Same(context, Assert.Single(rip.Contexts));
        Assert.Equal(rip.Result, result);
        Assert.Empty(harness.Drive.Calls);
    });

    [Fact]
    public void The_audio_file_handler_processes_the_audio_files_part_through_file_disc_copy() => TestLoop.Run(async () =>
    {
        var copy = new FakeFileDiscCopy();
        var handler = new AudioFileDiscHandler(copy);
        var context = new FakeContext(new Harness(), FakeContext.TocOnly(Discs.Toc(90000, (TrackType.Data, 0))));

        var result = await handler.ProcessAsync(context, CancellationToken.None);

        Assert.Equal(PartKind.AudioFiles, handler.Part);
        Assert.Same(context, Assert.Single(copy.Contexts));
        Assert.Equal(copy.Result, result);
    });

    // @spec DISC-026
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    [InlineData("wav")]
    [InlineData("m4a")]
    [InlineData("aac")]
    [InlineData("ogg")]
    [InlineData("opus")]
    [InlineData("wma")]
    [InlineData("aiff")]
    [InlineData("aif")]
    [InlineData("ape")]
    [InlineData("wv")]
    [InlineData("Mp3")]
    [InlineData("FLAC")]
    public void The_audio_file_handler_claims_a_disc_with_an_audio_extension(string extension) => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("X", 1, Discs.File("readme.txt", 1), Discs.File($@"dir\song.{extension}", 9), Discs.Folder("dir")));

        Assert.True(FileHandler().Inspect(description).Claimed);
    });

    // @spec DISC-026
    [Fact]
    public void The_audio_file_handler_refuses_a_disc_with_no_audio_file() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.DataDisc("X", 1, Discs.File("video.mp4", 1), Discs.File("notes.mp3.txt", 1), Discs.Folder("old.mp3")));

        Assert.False(FileHandler().Inspect(description).Claimed);
    });

    // @spec DISC-027
    [Fact]
    public void The_audio_file_handler_does_not_count_cda_stubs() => TestLoop.Run(async () =>
    {
        var description = await Describe(Discs.ExampleAudioCd());

        Assert.False(FileHandler().Inspect(description).Claimed);
    });

    // @spec DISC-028
    [Fact]
    public void Ships_the_audio_cd_handler_before_the_audio_file_handler()
    {
        var handlers = ShippedHandlers.Create(new FakeRipPipeline(), new FakeFileDiscCopy());

        Assert.Collection(handlers, h => Assert.IsType<AudioCdHandler>(h), h => Assert.IsType<AudioFileDiscHandler>(h));
    }

    // @spec DISC-028, DISC-023
    [Fact]
    public void A_disc_with_tracks_and_files_has_its_tracks_ripped_first() => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var log = new List<string>();
        var service = harness.Create(ShippedHandlers.Create(new FakeRipPipeline(log), new FakeFileDiscCopy(log)).ToArray());
        var arrived = await harness.DescribeAsync(service, Discs.MixedDisc());

        await harness.Until(service.ProcessAsync(arrived.Identity!.Value, arrived.Description, Harness.Key, ReadMode.Normal, CancellationToken.None));

        Assert.Equal(new[] { "rip", "copy" }, log);
    });

    // @spec DISC-040
    [Fact]
    public void A_disc_no_handler_claims_is_a_problem_disc_keeping_every_refusal() => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var service = harness.Create(
            new FakeHandler("A", PartKind.AudioTracks, claims: false),
            new FakeHandler("B", PartKind.AudioFiles, claims: false));

        var arrived = await harness.DescribeAsync(service, Discs.ExampleAudioCd());

        Assert.False(string.IsNullOrWhiteSpace(arrived.ProblemReason));
        Assert.Equal(
            new[] { "A has no use for this disc", "B has no use for this disc" },
            arrived.Verdicts.Select(v => v.Reason));
    });

    private static async Task<string?> ProblemReason(FakeDisc disc)
    {
        var harness = new Harness();
        var service = harness.Create(ShippedHandlers.Create(new FakeRipPipeline(), new FakeFileDiscCopy()).ToArray());
        return (await harness.DescribeAsync(service, disc)).ProblemReason;
    }

    // @spec DISC-041
    [Theory]
    [InlineData("VIDEO_TS")]
    [InlineData("BDMV")]
    public void A_video_disc_is_named_as_such(string folder) => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc("MOVIE", 1, Discs.Folder(folder), Discs.File($@"{folder}\index.bin", 5)));

        Assert.Equal(VideoReason, reason);
    });

    // @spec DISC-042
    [Fact]
    public void A_volume_with_files_but_no_music_says_so() => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc("PHOTOS", 1, Discs.File("a.jpg", 5)));

        Assert.Equal(NoMusicReason, reason);
    });

    // @spec DISC-043
    [Fact]
    public void A_disc_with_neither_contents_nor_volume_could_not_be_read() => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.Unreadable());

        Assert.Equal(UnreadableReason, reason);
    });

    // @spec DISC-044
    [Fact]
    public void Any_other_unclaimed_disc_has_an_unrecognised_layout() => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc("EMPTY", 1));

        Assert.Equal(UnrecognisedReason, reason);
    });

    // @spec DISC-041
    [Theory]
    [InlineData("video_ts")]
    [InlineData("Bdmv")]
    public void A_video_folder_counts_in_any_letter_case(string folder) => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc("MOVIE", 1, Discs.Folder(folder), Discs.File($@"{folder}\index.bin", 5)));

        Assert.Equal(VideoReason, reason);
    });

    // @spec DISC-041, DISC-042
    [Fact]
    public void A_video_folder_below_the_root_does_not_make_it_a_video_disc() => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc(
            "BACKUP", 1,
            Discs.Folder("old"),
            Discs.Folder(@"old\VIDEO_TS"),
            Discs.File(@"old\VIDEO_TS\index.bin", 5)));

        Assert.Equal(NoMusicReason, reason);
    });

    // @spec DISC-064, DISC-044
    [Fact]
    public void A_volume_with_only_folders_has_no_files() => TestLoop.Run(async () =>
    {
        var reason = await ProblemReason(Discs.DataDisc("EMPTY", 1, Discs.Folder("a"), Discs.Folder(@"a\b")));

        Assert.Equal(UnrecognisedReason, reason);
    });

    // @spec DISC-063
    [Fact]
    public void A_claimed_disc_with_no_identity_could_not_be_read() => TestLoop.Run(async () =>
    {
        var disc = Discs.DataDisc("MUSIC", 1, Discs.File("a.mp3", 100));
        disc.TocFailure = new DriveFailure(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckFailed);
        var harness = new Harness();
        var service = harness.Create(ShippedHandlers.Create(new FakeRipPipeline(), new FakeFileDiscCopy()).ToArray());

        var arrived = await harness.DescribeAsync(service, disc);

        Assert.Null(arrived.Identity);
        Assert.Contains(arrived.Verdicts, v => v.Claimed);
        Assert.Equal("Could not read this disc", arrived.ProblemReason);
    });
}
