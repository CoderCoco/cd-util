using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

public class StageTests
{
    private const int Length = 104;
    private const int Chunk = RipRig.Chunk;

    private static RipRig Rig(bool verify = true, int tracks = 3, bool compare = false)
        => new RipRig { Compare = compare }.Insert(verify, Enumerable.Repeat(Length, tracks).ToArray());

    /// <summary>A first track long enough that reading elsewhere within it never reaches the second.</summary>
    private const int Long = 1000;

    private static RipRig LongFirst(bool verify = true) => new RipRig().Insert(verify, Long, Length);

    /// <summary>The read, by its place among all reads, of the nth time this sector was asked for.</summary>
    private static int Nth(RipRig rig, int sector, int n) => rig.ReadsCovering(sector)[n - 1].Index;

    // @spec RIP-010, RIP-020
    [Fact]
    public async Task Every_track_is_read_before_any_is_read_again()
    {
        var rig = Rig();

        await rig.ReadToEnd();

        var lastFirst = Enumerable.Range(0, 3 * Length).Max(s => Nth(rig, s, 1));
        Assert.True(lastFirst < Nth(rig, 0, 2));
        Assert.All(Enumerable.Range(0, 3 * Length), s => Assert.Equal(2, rig.ReadsCovering(s).Count));
    }

    // @spec RIP-021, RIP-022
    [Fact]
    public async Task A_spot_is_re_read_only_after_every_track_has_had_its_second_read()
    {
        var rig = Rig();
        rig.Drive.VarySector(0, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        Assert.True(Enumerable.Range(0, 3 * Length).Max(s => Nth(rig, s, 2)) < Nth(rig, 0, 3));
        Assert.True(rig.ItemOf(1).Checked);
        Assert.Equal(RipRig.Truth(0, Length), rig.Audio(1));
    }

    // @spec RIP-021, RIP-023
    [Fact]
    public async Task Spots_are_re_read_in_turn_and_voted_after_eight_rounds()
    {
        var rig = Rig();
        rig.Drive.VarySector(0);
        rig.Drive.VarySector(2 * Length);

        await rig.ReadToEnd();

        // First read, second read, then eight rounds, each spot once in each.
        Assert.Equal(10, rig.ReadsCovering(0).Count);
        Assert.Equal(10, rig.ReadsCovering(2 * Length).Count);
        for (var round = 3; round < 10; round++)
        {
            Assert.True(Nth(rig, 0, round) < Nth(rig, 2 * Length, round));
            Assert.True(Nth(rig, 2 * Length, round) < Nth(rig, 0, round + 1));
        }
        Assert.Equal(FlaggedRegionKind.Disagreement, Assert.Single(rig.Regions(1)).Kind);
        Assert.Single(rig.Regions(3));
    }

    // @spec RIP-196, RIP-197
    [Fact]
    public async Task The_first_read_gives_up_after_one_more_attempt()
    {
        var rig = LongFirst();
        rig.Drive.FailSector(5, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        var firstOfTrack2 = Nth(rig, Long, 1);
        var before = rig.ReadsCovering(5).Where(r => r.Index < firstOfTrack2).ToList();
        Assert.Equal(2, before.Count);
        Assert.All(before, r => Assert.Equal(Chunk, r.Count));
        Assert.Contains(rig.ReadsCovering(5), r => r.Count == 1);
        Assert.Equal(FlaggedRegionKind.Unreadable, Assert.Single(rig.Regions(1)).Kind);
    }

    // @spec RIP-080, RIP-200, RIP-201
    [Fact]
    public async Task A_track_is_saved_after_its_first_read_and_replaced_once_it_is_better()
    {
        var rig = Rig();
        rig.Drive.VarySectorOnRead(0, 1, 9);
        var hold = new TaskCompletionSource();
        var second = 0;
        rig.Drive.Gate = (start, _) => start == 0 && ++second == 3 ? hold.Task : null;

        var reading = rig.Read();
        await rig.Until(() => second == 3, "the first round");
        await rig.Until(() => rig.Library.Files.ContainsKey((3, AudioFormat.Flac)), "all tracks saved");

        Assert.True(rig.ItemOf(1).StillChecking);
        Assert.NotEqual(RipRig.Truth(0, Length), rig.Audio(1));

        hold.SetResult();
        await rig.Finish(reading);
        await rig.Until(() => !rig.Fs.DirectoryExists(RipRig.DiscFolder), "the working audio to go");

        Assert.Equal(RipRig.Truth(0, Length), rig.Audio(1));
        Assert.False(rig.ItemOf(1).StillChecking);
    }

    // @spec RIP-003, RIP-189
    [Fact]
    public async Task Working_audio_is_kept_until_the_reading_ends()
    {
        var rig = Rig();
        rig.Drive.VarySector(2 * Length, fromRead: 2);
        var hold = new TaskCompletionSource();
        var seen = 0;
        rig.Drive.Gate = (start, _) => start == 2 * Length && ++seen == 3 ? hold.Task : null;

        var reading = rig.Read();
        await rig.Until(() => seen == 3, "the first round");
        await rig.Until(() => rig.Library.Files.ContainsKey((1, AudioFormat.Mp3)), "track 1 saved");

        Assert.True(rig.Fs.FileExists(RipRig.Pcm(1)));
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-030, RIP-031
    [Fact]
    public async Task With_verify_off_only_what_could_not_be_read_is_read_again()
    {
        var rig = LongFirst(verify: false);
        rig.Drive.FailSector(5, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Single(rig.ReadsCovering(Long));
        Assert.Equal(3, rig.ReadsCovering(5).Count);
        Assert.Equal(RipRig.Truth(0, Long), rig.Audio(1));
    }

    // @spec RIP-186, RIP-202
    [Fact]
    public async Task A_proven_disc_is_read_once_apart_from_its_uncovered_ends()
    {
        var rig = Rig(compare: true);

        await rig.ReadToEnd();

        // 312 sectors: the first 10 and the last 10 + 312 % 10 = 12 are not covered by any checksum.
        var total = 3 * Length;
        for (var s = Chunk; s < total - Chunk; s++) Assert.Single(rig.ReadsCovering(s));
        for (var s = 0; s < 10; s++) Assert.Equal(2, rig.ReadsCovering(s).Count);
        for (var s = total - 12; s < total; s++) Assert.Equal(2, rig.ReadsCovering(s).Count);
    }

    // @spec RIP-198
    [Fact]
    public async Task Repair_is_tried_after_each_step()
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        rig.Drive.VarySector(0);

        await rig.ReadToEnd();

        // After the second read, eight rounds and at the finish.
        Assert.Equal(10, rig.Repair.Tries.Count);
        Assert.All(rig.Repair.Tries, t => Assert.True(t.Enabled));
    }

    // @spec RIP-253
    [Fact]
    public async Task Each_repair_try_is_allowed_the_card_as_the_settings_say_when_it_starts()
    {
        var rig = Rig(compare: true);
        var allowed = true;
        rig.RepairOnCard = () => allowed;
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        rig.Drive.VarySector(0);
        rig.Repair.Answer = (n, _) =>
        {
            allowed = n % 2 == 0;
            return new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>());
        };

        await rig.ReadToEnd();

        Assert.Equal(10, rig.Repair.Tries.Count);
        Assert.Equal(Enumerable.Range(1, 10).Select(n => n % 2 == 1), rig.Repair.Tries.Select(t => t.UseCard));
    }

    // @spec RIP-253
    [Fact]
    public async Task With_nothing_said_repairs_are_not_allowed_the_card()
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        rig.Drive.VarySector(0);

        await rig.ReadToEnd();

        Assert.All(rig.Repair.Tries, t => Assert.False(t.UseCard));
    }

    // @spec RIP-199
    [Fact]
    public async Task A_repair_ends_the_reading()
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        var fix = new Correction(Length + 1, 4, 0x1234);
        rig.Repair.Answer = (_, _) => new RepairResult(RepairOutcome.Repaired, new[] { fix }, 7);
        rig.Drive.VarySector(0);

        await rig.ReadToEnd();

        Assert.Single(rig.Repair.Tries);
        // Nothing was known to be damaged, so the repair waited for the second read.
        for (var s = Chunk; s < 3 * Length - Chunk; s++) Assert.Equal(2, rig.ReadsCovering(s).Count);
        var expected = RipRig.Truth(Length, Length);
        expected[RipRig.Sector + 4] = 0x34;
        expected[RipRig.Sector + 5] = 0x12;
        Assert.Equal(expected, rig.Audio(2));
        Assert.Equal(7, rig.ItemOf(2).Rebuilt!.Rips);
        Assert.Equal(1, rig.ItemOf(2).Rebuilt!.SamplesChanged);
        Assert.Null(rig.ItemOf(1).Rebuilt);
        Assert.Empty(rig.Regions(2));
    }

    private static RipRig WithAttempts(out AttemptWord first, out AttemptWord second)
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        var truth = RipRig.Truth(Length + 1, 3);
        var a = first = new AttemptWord(Length + 1, 4, BitConverter.ToUInt16(truth, 4), 0x1234);
        var b = second = new AttemptWord(Length + 3, 8, BitConverter.ToUInt16(truth, 2 * RipRig.Sector + 8), 0x4321);
        rig.Repair.Answer = (_, _) => new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>())
        {
            Attempts = new[] { new RepairAttempt(1, new[] { a }), new RepairAttempt(2, new[] { a, b }) },
        };
        rig.Drive.VarySector(0);
        return rig;
    }

    // @spec RIP-254
    [Fact]
    public async Task The_attempts_of_a_repair_too_damaged_to_prove_are_kept_to_be_heard()
    {
        var rig = WithAttempts(out _, out _);

        await rig.ReadToEnd();

        var attempts = rig.ItemOf(2).Attempts!;
        Assert.Equal(new[] { 1, 2 }, attempts.Select(a => a.Number));
        Assert.Equal(new[] { new RecoveredRegion(1, 1) }, attempts[0].Places);
        // Sectors less than ten seconds apart are one place.
        Assert.Equal(new[] { new RecoveredRegion(1, 3) }, attempts[1].Places);
        Assert.Equal(2, attempts[1].WordsChanged);
        Assert.Null(rig.ItemOf(1).Attempts);
        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));

        var asRead = rig.Fs.ReadAllBytes(rig.Pipeline.AttemptClip(RipRig.Disc, 2, 0, new RecoveredRegion(1, 1)));
        var tried = rig.Fs.ReadAllBytes(rig.Pipeline.AttemptClip(RipRig.Disc, 2, 1, new RecoveredRegion(1, 1)));
        Assert.Equal(44 + Length * RipRig.Sector, asRead.Length);
        Assert.Equal(RipRig.Truth(Length, Length), asRead[44..]);
        Assert.Equal(new byte[] { 0x34, 0x12 }, tried[(44 + RipRig.Sector + 4)..(44 + RipRig.Sector + 6)]);
        Assert.NotEqual("", rig.Pipeline.AttemptClip(RipRig.Disc, 2, 2, new RecoveredRegion(1, 3)));
    }

    // @spec RIP-254
    [Fact]
    public async Task A_proven_track_keeps_no_attempt()
    {
        var rig = WithAttempts(out var a, out _);
        rig.RipCheck.Verdicts[1] = new TrackVerdict(TrackVerdictKind.Matches, 5);
        rig.Drive.VarySector(Length + 10);
        var stray = new AttemptWord(1, 0, BitConverter.ToUInt16(RipRig.Truth(1, 1), 0), 0x7777);
        rig.Repair.Answer = (_, _) => new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>())
        {
            Attempts = new[] { new RepairAttempt(1, new[] { stray, a }) },
        };

        await rig.ReadToEnd();

        Assert.Null(rig.ItemOf(1).Attempts);
        Assert.Equal(1, Assert.Single(rig.ItemOf(2).Attempts!).Number);
    }

    // @spec RIP-255
    [Fact]
    public async Task A_later_try_puts_away_the_attempts_of_an_earlier_one()
    {
        var rig = WithAttempts(out _, out _);
        var answer = rig.Repair.Answer;
        rig.Repair.Answer = (n, audio) => n == 1
            ? answer(n, audio)
            : new RepairResult(RepairOutcome.TooDamaged, Array.Empty<Correction>());
        rig.Drive.VarySector(Length + 50);

        await rig.ReadToEnd();

        Assert.True(rig.Repair.Tries.Count >= 2);
        Assert.Null(rig.ItemOf(2).Attempts);
        Assert.Equal("", rig.Pipeline.AttemptClip(RipRig.Disc, 2, 1, new RecoveredRegion(1, 1)));
    }

    // @spec RIP-256, RIP-257
    [Fact]
    public async Task An_attempt_chosen_by_ear_is_put_in_and_can_be_taken_out_again()
    {
        var rig = WithAttempts(out var a, out var b);
        await rig.ReadToEnd();
        var regions = rig.Regions(2);
        var verdict = rig.ItemOf(2).Verdict;

        // The working audio is gone once the disc is read, so it comes back from what was placed.
        Placed(rig, 2);
        await rig.Finish(rig.Pipeline.UseAttemptAsync(RipRig.Disc, 2, 2, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "track 2 to be placed again");

        var expected = RipRig.Truth(Length, Length);
        BitConverter.TryWriteBytes(expected.AsSpan(RipRig.Sector + 4), a.Value);
        BitConverter.TryWriteBytes(expected.AsSpan(3 * RipRig.Sector + 8), b.Value);
        Assert.Equal(expected, rig.Audio(2));
        Assert.Equal(2, rig.ItemOf(2).ChosenAttempt);
        Assert.Equal(regions, rig.Regions(2));
        Assert.Equal(verdict, rig.ItemOf(2).Verdict);

        Assert.False(rig.Fs.FileExists(RipRig.Pcm(2)));
        Placed(rig, 2);
        await rig.Finish(rig.Pipeline.UseAttemptAsync(RipRig.Disc, 2, null, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false, ChosenAttempt: null }, "track 2 to be placed as read");

        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));
    }

    private static void Placed(RipRig rig, int track) =>
        rig.Fs.Seed($@"{RipRig.Save.Path}\{FakeLibrary.PathFor(track, AudioFormat.Flac)}", rig.Library.Files[(track, AudioFormat.Flac)]);

    // @spec RIP-216
    [Fact]
    public async Task Audio_the_first_read_could_not_read_is_tried_for_repair_at_once()
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        var fix = new Correction(Length + 1, 4, 0x1234);
        var readsOfTheLastChunk = 0;
        rig.Repair.Answer = (_, _) =>
        {
            readsOfTheLastChunk = rig.ReadsCovering(3 * Length - 2 * Chunk).Count;
            return new RepairResult(RepairOutcome.Repaired, new[] { fix }, 7);
        };

        await rig.ReadToEnd();

        Assert.Single(rig.Repair.Tries);
        // It was tried before any second read.
        Assert.Equal(1, readsOfTheLastChunk);
    }

    // @spec RIP-217
    [Theory]
    [InlineData(TrackVerdictKind.Differs, 0)]
    [InlineData(TrackVerdictKind.Matches, 1)]
    public async Task No_repair_is_tried_when_the_two_reads_agree(TrackVerdictKind kind, int rips)
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(kind, rips);

        await rig.ReadToEnd();

        Assert.Empty(rig.Repair.Tries);
    }

    /// <summary>A disc as it was left when each track was finished before the next: one saved, one half checked, one not begun.</summary>
    private static RipRig LeftTrackByTrack(params FlaggedRegion[] flagged)
    {
        var rig = new RipRig { Compare = true }.Tracks(Length, Length, Length);
        rig.PutRecord(true, RipRig.Item(1, ItemState.Placed, flagged), RipRig.Item(2, ItemState.Reading), RipRig.Item(3, ItemState.Pending));
        Write(rig, $@"{RipRig.Save.Path}\{FakeLibrary.PathFor(1, AudioFormat.Flac)}", "fLaC"u8.ToArray().Concat(RipRig.Truth(0, Length)).ToArray());
        var half = new byte[Length * RipRig.Sector];
        RipRig.Truth(Length, Length).CopyTo(half, 0);
        Write(rig, RipRig.Pcm(2), half);
        Write(rig, RipRig.State(2), global::System.Text.Encoding.UTF8.GetBytes(
            $$"""{"Pass":{{(int)ReadPass.Second}},"NextSector":{{2 * Chunk}},"AnyRead":true}"""));
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        return rig;
    }

    private static void Write(RipRig rig, string path, byte[] content)
    {
        rig.Fs.CreateFolder(path[..path.LastIndexOf('\\')]);
        using var stream = rig.Fs.OpenWrite(path, WriteMode.Create);
        stream.Write(content, 0, content.Length);
    }

    // @spec RIP-205, RIP-206
    [Fact]
    public async Task A_disc_left_part_way_track_by_track_is_continued_without_reading_again_what_it_had()
    {
        var rig = LeftTrackByTrack();

        await rig.ReadToEnd();

        Assert.All(Enumerable.Range(0, Length + 2 * Chunk), s => Assert.Empty(rig.ReadsCovering(s)));
        Assert.Single(rig.ReadsCovering(Length + 2 * Chunk));
        Assert.Equal(2, rig.ReadsCovering(2 * Length).Count);
        // The reads agree, so there is nothing to mend.
        Assert.Empty(rig.Repair.Tries);
        Assert.Equal(ItemState.Placed, rig.ItemOf(1).State);
        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));
    }

    // @spec RIP-207, RIP-209
    [Fact]
    public async Task A_flagged_track_saved_before_can_be_repaired_without_being_read()
    {
        var rig = LeftTrackByTrack(new FlaggedRegion(FlaggedRegionKind.Disagreement, 5, 3, SkippedForDrops: false));
        rig.Repair.Answer = (_, _) => new RepairResult(RepairOutcome.Repaired, new[] { new Correction(5, 0, 0x1234) }, 7);

        await rig.ReadToEnd();

        Assert.All(Enumerable.Range(0, Length), s => Assert.Empty(rig.ReadsCovering(s)));
        Assert.Empty(rig.Regions(1));
        var expected = RipRig.Truth(0, Length);
        expected[5 * RipRig.Sector] = 0x34;
        expected[5 * RipRig.Sector + 1] = 0x12;
        Assert.Equal(expected, rig.Audio(1));
        var rebuilt = rig.ItemOf(1).Rebuilt!;
        Assert.All(rig.Pipeline.AsReadFiles(RipRig.Disc, 1, rebuilt), path => Assert.True(rig.Fs.FileExists(path)));
    }

    // @spec RIP-091
    [Fact]
    public async Task A_track_placed_while_its_second_read_is_being_recorded_stays_placed()
    {
        var rig = new RipRig().Insert(verify: true, 60);
        var place = new TaskCompletionSource();
        rig.Library.Gate = _ => place.Task;
        rig.Record.Changing = (now, next) =>
        {
            var before = now.Parts[0].Items[0];
            if (before is not { State: ItemState.Read, StillChecking: true } || next.Parts[0].Items[0].StillChecking) return;
            rig.Record.Changing = null;
            place.SetResult();
            Assert.True(SpinWait.SpinUntil(() => rig.ItemOf(1).State == ItemState.Placed, TimeSpan.FromSeconds(5)));
        };

        await rig.ReadToEnd();

        Assert.True(place.Task.IsCompleted);
        Assert.Equal(ItemState.Placed, rig.ItemOf(1).State);
    }

    // @spec RIP-022, RIP-210
    [Fact]
    public async Task After_a_restart_2_MB_is_read_once_and_not_before_every_spot()
    {
        const int Sectors = 2000;
        var rig = new RipRig().Insert(verify: true, Sectors);
        rig.Drive.VarySectorOnRead(540, 2, 1);
        rig.Drive.VarySectorOnRead(566, 2, 1);
        var hold = new TaskCompletionSource();
        var reached = false;
        var chunkReads = 0;
        rig.Drive.Gate = (start, _) =>
        {
            if (start != 520 || ++chunkReads < 3) return null;
            reached = true;
            return hold.Task;
        };
        using var cancel = new CancellationTokenSource();
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => reached, "the first re-read");
        cancel.Cancel();
        hold.SetResult();
        await rig.Until(() => reading.IsCompleted, "reading to stop");

        var next = rig.Restart();
        await next.ReadToEnd();

        var reads = next.Drive.Reads.ToList();
        var first = reads.FindIndex(r => r.Start == 520);
        Assert.True(reads.Take(first).Sum(r => (long)r.Count * RipRig.Sector) >= 2_000_000);
        // The first spot, the little read past it, then the second with its run-up and the same after it.
        Assert.Equal(new[] { 520, 546, 538, 546, 572 }, reads.Skip(first).Select(r => r.Start).ToArray());
    }

    // @spec RIP-187
    [Fact]
    public async Task After_a_restart_a_differing_track_is_still_told_from_one_that_cannot_be_compared()
    {
        var rig = Rig(compare: true);
        var hold = new TaskCompletionSource();
        var reached = false;
        rig.Drive.Gate = (start, _) =>
        {
            if (start < 2 * Length) return null;
            reached = true;
            return hold.Task;
        };
        using var cancel = new CancellationTokenSource();
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => reached && rig.ItemOf(1).Verdict is not null, "track 1 to match");
        cancel.Cancel();
        hold.SetResult();
        await rig.Until(() => reading.IsCompleted, "reading to stop");
        Assert.Null(rig.ItemOf(2).Verdict);

        // The offset the match showed is gone with the app.
        var next = rig.Restart();
        next.Compare = true;
        foreach (var t in new[] { 2, 3 }) next.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        await next.ReadToEnd();

        Assert.Equal(TrackVerdictKind.Differs, next.ItemOf(2).Verdict!.Kind);
        Assert.Equal(TrackVerdictKind.Differs, next.ItemOf(3).Verdict!.Kind);
    }

    // @spec RIP-203
    [Fact]
    public async Task Stopping_early_votes_what_is_unsettled()
    {
        var rig = Rig();
        rig.Drive.VarySector(0);
        var hold = new TaskCompletionSource();
        var seen = 0;
        rig.Drive.Gate = (start, _) => start == 0 && ++seen == 3 ? hold.Task : null;
        var reading = rig.Read();
        await rig.Until(() => seen == 3, "the first round");

        var ending = rig.Pipeline.EndReadingEarlyAsync(RipRig.Disc);
        hold.SetResult();
        await rig.Finish(ending);
        await rig.Finish(reading);

        Assert.InRange(rig.ReadsCovering(0).Count, 2, 3);
        Assert.Equal(FlaggedRegionKind.Disagreement, Assert.Single(rig.Regions(1)).Kind);
    }

    // @spec RIP-204
    [Fact]
    public async Task Forgetting_a_disc_part_way_flags_what_is_not_settled()
    {
        var rig = Rig();
        rig.Drive.VarySector(0);
        var hold = new TaskCompletionSource();
        var seen = 0;
        rig.Drive.Gate = (start, _) => start == 0 && ++seen == 3 ? hold.Task : null;
        using var cancel = new CancellationTokenSource();
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => seen == 3, "the first round");
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "track 1 saved");
        cancel.Cancel();
        hold.SetResult();
        await rig.Until(() => reading.IsCompleted, "reading to stop");

        await rig.Finish(rig.Pipeline.FlagUnsettledAsync(RipRig.Disc, CancellationToken.None));

        Assert.Equal(FlaggedRegionKind.Disagreement, Assert.Single(rig.Regions(1)).Kind);
        Assert.False(rig.ItemOf(1).StillChecking);
        Assert.Empty(rig.Regions(2));
    }

    // @spec RIP-060, RIP-065, RIP-066
    [Fact]
    public async Task A_restart_in_a_round_keeps_the_reads_already_made()
    {
        var rig = Rig();
        rig.Drive.VarySector(0);
        var hold = new TaskCompletionSource();
        var seen = 0;
        rig.Drive.Gate = (start, _) => start == 0 && ++seen == 6 ? hold.Task : null;
        _ = rig.Read();
        await rig.Until(() => seen == 6, "the fourth round");

        var next = rig.Restart();
        for (var read = 1; read <= 8; read++) next.Drive.VarySectorOnRead(0, read, 100 + read);
        await next.ReadToEnd();

        // Three rounds were made before the restart, so five are left.
        Assert.Equal(5, next.ReadsCovering(0).Count);
        Assert.Empty(next.ReadsCovering(Length));
        Assert.Equal(8 + 2, Assert.Single(next.Regions(1)).VotedReads);
    }
}
