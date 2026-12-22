using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Checkpoints and resuming from them.</summary>
public class CheckpointTests
{
    private static List<FsOp> Checkpoints(RipRig rig, int track)
        => rig.Fs.Ops.Where(o => o.Kind == "Move" && string.Equals(o.Path2, State(track), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Runs a rip and returns what would be on disk had the app died just before read number
    /// <paramref name="read"/>, along with that read's starting sector.
    /// </summary>
    private static async Task<(RipRig Restarted, int Start)> CrashBeforeRead(RipRig rig, int read)
    {
        RipRig? restarted = null;
        var at = 0;
        var n = 0;
        rig.Drive.BeforeRead = (start, _) =>
        {
            if (++n != read) return;
            restarted = rig.Restart();
            at = start;
        };
        await rig.ReadToEnd();
        Assert.NotNull(restarted);
        return (restarted!, at);
    }

    // @spec RIP-060
    [Fact]
    public async Task Writes_a_checkpoint_at_least_every_5_seconds_while_reading()
    {
        var rig = new RipRig().Insert(verify: true, 1040);
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(1);

        await rig.Read();

        var times = new List<DateTimeOffset> { rig.Drive.Reads[0].Time - TimeSpan.FromSeconds(1) };
        times.AddRange(Checkpoints(rig, 1).Select(c => c.Time));
        times.Add(rig.Drive.Reads[^1].Time);
        for (var i = 1; i < times.Count; i++)
            Assert.True(times[i] - times[i - 1] <= TimeSpan.FromSeconds(5), $"gap of {times[i] - times[i - 1]}");
    }

    // @spec RIP-061
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Writes_a_checkpoint_as_soon_as_a_region_is_recorded(bool disagreement)
    {
        // The clock never moves, so no checkpoint is due by time.
        var rig = new RipRig().Insert(verify: disagreement, 2600);
        if (disagreement) rig.Drive.VarySector(540);
        else rig.Drive.FailSector(540, DriveFailureKind.Unreadable);

        await rig.Read();

        if (disagreement)
        {
            // The vote is made at the last re-read.
            var last = rig.ReadsCovering(540)[^1];
            Assert.Contains(Checkpoints(rig, 1), c => c.Seq > last.Seq);
            return;
        }

        // Silence is recorded at the first read's second attempt.
        var lastBad = rig.ReadsCovering(540)[1];
        var nextForward = rig.Drive.Reads.First(r => r.Seq > lastBad.Seq && r.Covers(546));
        Assert.Contains(Checkpoints(rig, 1), c => c.Seq > lastBad.Seq && c.Seq < nextForward.Seq);
    }

    // @spec RIP-062
    [Fact]
    public async Task Flushes_the_working_audio_to_disk_before_writing_a_checkpoint()
    {
        var rig = new RipRig().Insert(verify: false, 780);
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(2);

        await rig.Read();

        var checkpoints = Checkpoints(rig, 1);
        Assert.NotEmpty(checkpoints);
        foreach (var checkpoint in checkpoints)
        {
            var before = rig.Fs.Ops.Where(o => o.Seq < checkpoint.Seq && string.Equals(o.Path, Pcm(1), StringComparison.OrdinalIgnoreCase)).ToList();
            var lastWrite = before.LastOrDefault(o => o.Kind == "Write");
            Assert.Contains(before, o => o.Kind == "FlushToDevice" && o.Seq > (lastWrite?.Seq ?? 0));
        }
    }

    // @spec RIP-063
    [Fact]
    public async Task Replaces_the_checkpoint_file_atomically()
    {
        var rig = new RipRig().Insert(verify: false, 780);
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(2);

        await rig.Read();

        Assert.True(Checkpoints(rig, 1).Count > 1);
        Assert.DoesNotContain(rig.Fs.Ops, o => o.Kind is "OpenWrite" or "Write" or "SetLength"
            && string.Equals(o.Path, State(1), StringComparison.OrdinalIgnoreCase));
    }

    // @spec RIP-064, RIP-015
    [Fact]
    public async Task Resuming_in_the_first_pass_truncates_to_the_checkpoint_and_continues_from_there()
    {
        var first = new RipRig().Insert(verify: false, 1040);
        first.Drive.ReadDuration = TimeSpan.FromSeconds(1);
        var (rig, crashedAt) = await CrashBeforeRead(first, read: 20);
        // Audio written past the checkpoint, which the resumed rip must discard.
        var junk = rig.Fs.ReadAllBytes(Pcm(1)).Concat(Enumerable.Repeat((byte)0xEE, 30 * Sector)).ToArray();
        rig.Fs.Seed(Pcm(1), junk);

        await rig.ReadToEnd();

        var resumeAt = rig.Drive.Reads[0].Start;
        Assert.InRange(resumeAt, crashedAt - 5 * Chunk, crashedAt);
        Assert.True(resumeAt > 0);
        Assert.Contains(rig.Fs.Ops, o => o.Kind == "SetLength" && string.Equals(o.Path, Pcm(1), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Truth(0, 1040), rig.Audio(1));
    }

    // @spec RIP-065, RIP-066
    [Fact]
    public async Task Resuming_in_the_second_pass_keeps_the_full_audio_and_does_not_revisit_earlier_chunks()
    {
        var first = new RipRig().Insert(verify: true, 1040);
        first.Drive.ReadDuration = TimeSpan.FromSeconds(1);
        var (rig, crashedAt) = await CrashBeforeRead(first, read: 40 + 20);
        long lengthAtFirstRead = 0;
        rig.Drive.BeforeRead = (_, _) => { if (rig.Drive.Reads.Count == 0) lengthAtFirstRead = rig.Fs.GetFileSize(Pcm(1)); };

        await rig.ReadToEnd();

        Assert.Equal(1040L * Sector, lengthAtFirstRead);
        var resumeAt = rig.Drive.Reads[0].Start;
        Assert.InRange(resumeAt, crashedAt - 5 * Chunk, crashedAt);
        Assert.True(resumeAt > 0);
        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start >= resumeAt));
        Assert.All(Enumerable.Range(resumeAt, 1040 - resumeAt), s => Assert.Equal(1, rig.Drive.SectorReadCount(s)));
        Assert.True(rig.ItemOf(1).Checked);
    }

    // @spec RIP-066
    [Fact]
    public async Task After_a_resume_the_stored_copy_counts_as_one_read_of_each_remaining_chunk()
    {
        var first = new RipRig().Insert(verify: true, 2600);
        first.Drive.ReadDuration = TimeSpan.FromSeconds(1);
        var (rig, _) = await CrashBeforeRead(first, read: 100 + 20);
        // The first read after the resume differs from the stored copy; the next agrees with it.
        rig.Drive.VarySectorOnRead(1050, 1, 1);

        await rig.ReadToEnd();

        Assert.Equal(2, rig.Drive.SectorReadCount(1050));
        // The track was saved after its first read, and nothing has changed it since.
        Assert.Equal(Truth(0, 2600), (rig.Library.Files.ContainsKey((1, AudioFormat.Flac)) ? rig : first).Audio(1));
        Assert.Empty(rig.Regions(1));
    }

    // @spec RIP-067
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_rip_interrupted_at_any_point_ends_with_the_same_audio(bool verify)
    {
        const int bad = 620;
        RipRig Build()
        {
            var r = new RipRig().Insert(verify, 1040, 520);
            r.Drive.ReadDuration = TimeSpan.FromSeconds(1);
            r.Drive.FailSector(bad, DriveFailureKind.Unreadable);
            return r;
        }

        var reference = Build();
        await reference.ReadToEnd();
        var total = reference.Drive.Reads.Count;

        for (var read = 1; read <= total; read += 7)
        {
            var (rig, _) = await CrashBeforeRead(Build(), read);
            rig.Drive.FailSector(bad, DriveFailureKind.Unreadable);
            // A file already placed before the crash is in the old library, not the new one.
            var done = rig.Record.Get(Disc)!.Parts[0].Items
                .Where(i => i.LibraryFiles.Any(f => f.Tree == LibraryTree.Flac))
                .Select(i => i.TrackNumber!.Value).ToList();

            // As at app start: tracks already read are queued for encoding.
            await rig.Finish(rig.Pipeline.QueueUnplacedAsync(CancellationToken.None));
            await rig.ReadToEnd();

            if (!done.Contains(1)) Assert.Equal(Truth(0, 1040, bad), rig.Audio(1));
            if (!done.Contains(2)) Assert.Equal(Truth(1040, 520), rig.Audio(2));
        }
    }

    // @spec RIP-060
    [Fact]
    public async Task A_checkpoint_keeps_the_regions_recorded_so_far()
    {
        var first = new RipRig().Insert(verify: false, 2600);
        first.Drive.FailSector(540, DriveFailureKind.Unreadable);
        RipRig? restarted = null;
        first.Drive.BeforeRead = (start, _) => { if (start >= 1040 && restarted is null) restarted = first.Restart(); };
        await first.ReadToEnd();
        var rig = restarted!;

        rig.Drive.FailSector(540, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // The first read does not go back to it; it is asked for again once the whole disc is read.
        Assert.DoesNotContain(rig.Drive.Reads.TakeWhile(r => !r.Covers(2599)), r => r.Covers(540));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, 540, 1, false), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-060, RIP-164
    [Fact]
    public async Task A_checkpoint_keeps_the_number_of_reads_voted_on()
    {
        var first = new RipRig().Insert(verify: true, 2600);
        first.Drive.VarySector(540);
        // Time passes, so checkpoints are written as the second read goes on.
        first.Drive.ReadDuration = TimeSpan.FromSeconds(2);
        RipRig? restarted = null;
        first.Drive.BeforeRead = (start, _) =>
        {
            // Well past the voted chunk in the second pass.
            if (restarted is null && start == 1560 && first.Drive.SectorReadCount(1560) == 1)
                restarted = first.Restart();
        };
        await first.ReadToEnd();
        var rig = restarted!;

        for (var read = 1; read <= 8; read++) rig.Drive.VarySectorOnRead(540, read, 100 + read);

        await rig.ReadToEnd();

        // The reads made before the restart still count.
        Assert.InRange(rig.Drive.SectorReadCount(540), 1, 8);
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Disagreement, 520, 26, false, 10), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-060
    [Fact]
    public async Task A_checkpoint_keeps_the_read_speed_level()
    {
        var first = new RipRig().Insert(verify: false, 2600);
        first.Drive.FailSector(540, DriveFailureKind.Unreadable, toRead: 1);
        first.Drive.ReadDuration = TimeSpan.FromSeconds(2);
        RipRig? restarted = null;
        first.Drive.BeforeRead = (start, _) => { if (start >= 1560 && restarted is null) restarted = first.Restart(); };
        await first.ReadToEnd();
        var rig = restarted!;

        await rig.ReadToEnd();

        // One step down, and too little read cleanly since to step back up.
        Assert.Equal(new[] { 1411 }, rig.Drive.SpeedRequests.Select(s => s.KbPerSec).Where(k => k != 0xFFFF));
    }
}
