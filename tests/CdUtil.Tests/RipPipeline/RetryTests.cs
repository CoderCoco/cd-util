using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Trying a repair again on a finished disc, from its saved files.</summary>
public class RetryTests
{
    private const int Length = 104;

    private static readonly FlaggedRegion Region = new(FlaggedRegionKind.Unchecked, 1, 2, false, 0);

    private static Correction Fix => new(Length + 1, 4, 0x1234);

    private static AttemptWord Guess => new(Length + 1, 4, BitConverter.ToUInt16(RipRig.Truth(Length, Length), RipRig.Sector + 4), 0x1234);

    /// <summary>
    /// A finished disc of three tracks of which the second is flagged and differs, with each track's
    /// FLAC in the library and no working audio.
    /// </summary>
    private static RipRig Finished()
    {
        var rig = new RipRig { Compare = true }.Tracks(Length, Length, Length);
        rig.RipCheck.Verdicts[2] = new TrackVerdict(TrackVerdictKind.Differs);
        var items = new[]
        {
            RipRig.Item(1, ItemState.Placed) with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 8) },
            RipRig.Item(2, ItemState.Placed, Region) with { Verdict = new TrackVerdict(TrackVerdictKind.Differs) },
            RipRig.Item(3, ItemState.Placed) with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 8) },
        };
        rig.PutRecord(true, items);
        rig.Record.Put(rig.Record.Get(RipRig.Disc)! with { State = DiscState.Finished });
        for (var track = 1; track <= 3; track++)
        {
            var flac = new byte[4 + Length * RipRig.Sector];
            "fLaC"u8.CopyTo(flac);
            RipRig.Truth((track - 1) * Length, Length).CopyTo(flac, 4);
            rig.Fs.Seed(FlacPath(track), flac);
        }
        return rig;
    }

    private static string FlacPath(int track) => $@"{RipRig.Save.Path}\{FakeLibrary.PathFor(track, AudioFormat.Flac)}";

    private static void Answer(RipRig rig, RepairResult result) => rig.Repair.Answer = (_, _) => result;

    private static RepairResult Repaired => new(RepairOutcome.Repaired, new[] { Fix }, 7);

    private static Task<RetryResult> Try(RipRig rig, IProgress<RetryProgress>? progress = null) =>
        rig.Finish(rig.Pipeline.RepairAgainAsync(RipRig.Disc, progress, CancellationToken.None));

    private sealed class Collect(List<RetryProgress> into) : IProgress<RetryProgress>
    {
        public void Report(RetryProgress value) { lock (into) into.Add(value); }
    }

    // @spec RIP-272, RIP-273
    [Fact]
    public async Task A_try_says_its_step_as_it_goes_and_how_close_it_came()
    {
        var rig = Finished();
        rig.Repair.Reports.Add(new RepairProgress(1, 1, 0.25) { Rips = 222 });
        rig.Repair.Reports.Add(new RepairProgress(1, 1, 0.75) { Rips = 222, Searching = true });
        Answer(rig, new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>()) { Mended = 11747, Columns = 11760, OnCard = true });
        var reports = new List<RetryProgress>();

        var result = await Try(rig, new Collect(reports));

        Assert.Equal((11747, 11760, true), (result.Mended, result.Columns, result.OnCard));
        var reading = reports.TakeWhile(r => r.Step == RetryStep.ReadingBack).ToList();
        Assert.Equal(new[] { 0.0, 1 / 3.0, 2 / 3.0 }, reading.Select(r => r.Share), new Near());
        Assert.Equal(
            new[] { (RetryStep.Checking, 0.25, 222), (RetryStep.Searching, 0.75, 222) },
            reports.Skip(reading.Count).Select(r => (r.Step, r.Share, r.Rips)));
    }

    private sealed class Near : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) < 1e-9;
        public int GetHashCode(double value) => 0;
    }

    private static byte[] Changed()
    {
        var audio = RipRig.Truth(Length, Length);
        BitConverter.TryWriteBytes(audio.AsSpan(RipRig.Sector + 4), (ushort)0x1234);
        return audio;
    }

    // @spec RIP-259
    [Fact]
    public async Task The_whole_disc_is_tried_from_its_saved_files_without_a_drive_read()
    {
        var rig = Finished();
        byte[]? seen = null;
        rig.Repair.Answer = (_, audio) =>
        {
            seen = new byte[3 * Length * RipRig.Sector];
            audio.Read(0, 3 * Length, seen);
            return new RepairResult(RepairOutcome.NotAvailable, Array.Empty<Correction>());
        };

        var result = await Try(rig);

        Assert.Equal(RetryOutcome.NoRepairData, result.Outcome);
        Assert.Equal(RipRig.Truth(0, 3 * Length), seen);
        Assert.Empty(rig.Drive.Reads);
        Assert.False(rig.Fs.FileExists(RipRig.DiscFolder + @"\track02.retry.pcm"));
    }

    // @spec RIP-261
    [Fact]
    public async Task A_proven_repair_has_the_corrected_tracks_saved_again_and_lifts_every_flag()
    {
        var rig = Finished();
        Answer(rig, Repaired);
        rig.Record.Put(Marked(rig.Record.Get(RipRig.Disc)!));

        var result = await Try(rig);
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "track 2 to be placed again");

        Assert.Equal((RetryOutcome.Repaired, 7), (result.Outcome, result.Rips));
        Assert.Equal(Changed(), FakeFlacEncoder.Payload(rig.Library.Files[(2, AudioFormat.Flac)]));
        Assert.False(rig.Library.Files.ContainsKey((1, AudioFormat.Flac)));
        Assert.All(new[] { 1, 2, 3 }, t => Assert.Equal(TrackVerdictKind.Matches, rig.ItemOf(t).Verdict!.Kind));
        var item = rig.ItemOf(2);
        Assert.Empty(item.FlaggedRegions);
        Assert.False(item.SoundsFine);
        Assert.Null(item.Heard);
        Assert.Equal(1, item.Rebuilt!.SamplesChanged);
        Assert.True(item.Mark!.Pending);
        Assert.NotEmpty(rig.Pipeline.AsReadFiles(RipRig.Disc, 2, item.Rebuilt)[0]);
    }

    private static DiscRecordEntry Marked(DiscRecordEntry entry) => entry with
    {
        Parts = entry.Parts.Select(p => p with
        {
            Items = p.Items.Select(i => i.TrackNumber != 2 ? i : i with
            {
                Mark = new DamageMark(2, false, "(DAMAGED)"),
                Heard = new[] { HeardSection.Rated(1, 2, 4) },
            }).ToList(),
        }).ToList(),
    };

    // @spec RIP-262
    [Fact]
    public async Task A_try_that_proves_nothing_changes_no_file_and_keeps_its_attempts()
    {
        var rig = Finished();
        Answer(rig, new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>())
        {
            Attempts = new[] { new RepairAttempt(1, new[] { Guess }) },
        });

        var result = await Try(rig);

        Assert.Equal(RetryOutcome.TooDamaged, result.Outcome);
        Assert.Equal(new[] { 2 }, result.AttemptTracks);
        Assert.Empty(rig.Library.Files);
        Assert.Equal(new[] { Region }, rig.Regions(2));
        Assert.Equal(TrackVerdictKind.Differs, rig.ItemOf(2).Verdict!.Kind);
        Assert.NotEqual("", rig.Pipeline.AttemptClip(RipRig.Disc, 2, 1, new RecoveredRegion(1, 1)));
    }

    // @spec RIP-259, RIP-262
    [Fact]
    public async Task A_chosen_attempt_is_taken_out_before_the_try_and_stays_kept_when_it_proves_nothing()
    {
        var rig = Finished();
        Answer(rig, new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>())
        {
            Attempts = new[] { new RepairAttempt(1, new[] { Guess }) },
        });
        await Try(rig);
        await rig.Finish(rig.Pipeline.UseAttemptAsync(RipRig.Disc, 2, 1, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "the attempt to be placed");
        rig.Fs.Seed(FlacPath(2), rig.Library.Files[(2, AudioFormat.Flac)]);
        var seen = new byte[Length * RipRig.Sector];
        rig.Repair.Answer = (_, audio) =>
        {
            audio.Read(Length, Length, seen);
            return new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>());
        };

        var result = await Try(rig);

        Assert.Equal(RipRig.Truth(Length, Length), seen);
        Assert.Equal(1, rig.ItemOf(2).ChosenAttempt);
        Assert.Equal(new[] { 2 }, result.AttemptTracks);
    }

    /// <summary>Has a best guess put into the second track that changes its sector 3's first sample.</summary>
    private static async Task Guessed(RipRig rig)
    {
        var task = rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, new TrackStretch(3, 2), false, GuessKind.Best, CancellationToken.None);
        await rig.Finish(task);
        Assert.Equal(1, await task);
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "the guess to be placed");
        rig.Fs.Seed(FlacPath(2), rig.Library.Files[(2, AudioFormat.Flac)]);
    }

    // @spec RIP-279
    [Fact]
    public async Task A_guess_is_taken_out_of_the_copy_before_the_try()
    {
        var rig = Finished();
        rig.Guesser = (audio, from, _, _) => audio[from * 2] = 77;
        await Guessed(rig);
        var seen = new byte[Length * RipRig.Sector];
        rig.Repair.Answer = (_, audio) =>
        {
            audio.Read(Length, Length, seen);
            return new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>());
        };

        await Try(rig);

        Assert.Equal(RipRig.Truth(Length, Length), seen);
        Assert.Single(rig.ItemOf(2).Guesses!);
    }

    // @spec RIP-279
    [Fact]
    public async Task A_proven_repair_clears_the_guesses()
    {
        var rig = Finished();
        rig.Guesser = (audio, from, _, _) => audio[from * 2] = 77;
        await Guessed(rig);
        var clip = rig.Pipeline.GuessClip(RipRig.Disc, 2, new TrackStretch(3, 2));
        Answer(rig, Repaired);

        await Try(rig);
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "track 2 to be placed again");

        Assert.Null(rig.ItemOf(2).Guesses);
        Assert.Equal(Changed(), FakeFlacEncoder.Payload(rig.Library.Files[(2, AudioFormat.Flac)]));
        Assert.False(rig.Fs.FileExists(clip));
    }

    // @spec RIP-263
    [Fact]
    public async Task A_disc_found_to_match_already_has_its_tracks_recorded_as_matching()
    {
        var rig = Finished();
        rig.RipCheck.Verdicts.Remove(2);
        Answer(rig, new RepairResult(RepairOutcome.AlreadyMatches, Array.Empty<Correction>()));

        var result = await Try(rig);

        Assert.Equal(RetryOutcome.AlreadyMatches, result.Outcome);
        Assert.Equal(TrackVerdictKind.Matches, rig.ItemOf(2).Verdict!.Kind);
        Assert.Empty(rig.Library.Files);
    }

    // @spec RIP-260
    [Theory]
    [InlineData("mp3", RetryOutcome.NoFlac, null)]
    [InlineData("missing", RetryOutcome.FlacUnread, 3)]
    [InlineData("unreadable", RetryOutcome.NoAudio, 1)]
    [InlineData("saving", RetryOutcome.FilesStillSaving, null)]
    public async Task A_disc_whose_audio_cannot_be_had_whole_is_not_tried(string fault, RetryOutcome outcome, int? track)
    {
        var rig = Finished();
        var entry = rig.Record.Get(RipRig.Disc)!;
        DiscRecordEntry Item(int number, Func<DiscItem, DiscItem> change) => entry with
        {
            Parts = entry.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == number ? change(i) : i).ToList() }).ToList(),
        };
        if (fault == "mp3") rig.Record.Put(entry with { OutputFormats = OutputFormats.Mp3 });
        if (fault == "missing") rig.Fs.DeleteFile(FlacPath(3));
        if (fault == "unreadable") rig.Record.Put(Item(1, i => i with { State = ItemState.Unreadable }));
        if (fault == "saving") rig.Record.Put(Item(1, i => i with { LibraryFilesOutdated = true }));

        var result = await Try(rig);

        Assert.Equal((outcome, track), (result.Outcome, result.Track));
        Assert.Empty(rig.Repair.Tries);
    }

    // @spec RIP-265
    [Fact]
    public async Task Files_left_outdated_by_a_closed_app_are_made_again_at_start()
    {
        var rig = Finished();
        rig.Fs.Seed(RipRig.Pcm(2), Changed());
        var entry = rig.Record.Get(RipRig.Disc)!;
        rig.Record.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 2 ? i with { LibraryFilesOutdated = true } : i).ToList(),
            }).ToList(),
        });

        await rig.Pipeline.QueueUnplacedAsync(CancellationToken.None);
        await rig.Until(() => rig.ItemOf(2) is { LibraryFilesOutdated: false }, "track 2 to be placed again");

        Assert.Equal(Changed(), FakeFlacEncoder.Payload(rig.Library.Files[(2, AudioFormat.Flac)]));
    }
}
