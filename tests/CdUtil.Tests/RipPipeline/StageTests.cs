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

        // After the first read, the second read, eight rounds and at the finish.
        Assert.Equal(11, rig.Repair.Tries.Count);
        Assert.All(rig.Repair.Tries, t => Assert.True(t.Enabled));
    }

    // @spec RIP-199
    [Fact]
    public async Task A_repair_ends_the_reading()
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        var fix = new Correction(Length + 1, 4, 0x1234);
        rig.Repair.Answer = (_, _) => new RepairResult(RepairOutcome.Repaired, new[] { fix }, 7);

        await rig.ReadToEnd();

        Assert.Single(rig.Repair.Tries);
        for (var s = Chunk; s < 3 * Length - Chunk; s++) Assert.Single(rig.ReadsCovering(s));
        var expected = RipRig.Truth(Length, Length);
        expected[RipRig.Sector + 4] = 0x34;
        expected[RipRig.Sector + 5] = 0x12;
        Assert.Equal(expected, rig.Audio(2));
        Assert.Equal(7, rig.ItemOf(2).Rebuilt!.Rips);
        Assert.Equal(1, rig.ItemOf(2).Rebuilt!.SamplesChanged);
        Assert.Null(rig.ItemOf(1).Rebuilt);
        Assert.Empty(rig.Regions(2));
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
