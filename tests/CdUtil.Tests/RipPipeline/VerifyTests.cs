using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Disagreements and trouble in the second pass, and slowing down.</summary>
public class VerifyTests
{
    // Long enough that 2 MB can be read from somewhere other than the chunk under test.
    private const int Long = 2000;
    private const int Bad = 540;
    private const int BadChunk = 520;

    private static List<AudioRead> ChunkReads(RipRig rig) => rig.Drive.Reads.Where(r => r.Covers(Bad)).ToList();

    // @spec RIP-021
    [Fact]
    public async Task Stores_the_bytes_two_reads_agree_on_when_the_passes_differ()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 1);

        await rig.ReadToEnd();

        Assert.Equal(ScriptedDrive.SectorBytes(Bad, 1), SectorOf(rig.Audio(1), Bad));
        Assert.Equal(3, ChunkReads(rig).Count);
        Assert.Empty(rig.Regions(1));
    }

    // @spec RIP-021
    [Fact]
    public async Task Counts_the_first_pass_copy_as_a_read_even_when_the_matching_read_is_not_consecutive()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 2);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Equal(4, ChunkReads(rig).Count);
    }

    // @spec RIP-022
    [Fact]
    public async Task Reads_at_least_2_MB_from_elsewhere_before_each_re_read()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad, 3, 2);

        await rig.ReadToEnd();

        var reads = ChunkReads(rig);
        Assert.Equal(4, reads.Count);
        for (var reread = 2; reread < reads.Count; reread++)
        {
            var between = rig.Drive.Reads.Where(r => r.Seq > reads[reread - 1].Seq && r.Seq < reads[reread].Seq).ToList();
            var elsewhere = between.Where(r => !r.Overlaps(BadChunk, Chunk)).Sum(r => (long)r.Count * Sector);
            Assert.True(elsewhere >= 2_000_000, $"only {elsewhere} bytes read before re-read {reread - 1}");
        }
    }

    // @spec RIP-210
    [Fact]
    public async Task A_spot_long_passed_by_the_second_read_is_re_read_with_nothing_read_first()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad + Chunk, 2, 1);

        await rig.ReadToEnd();

        // The second read ends far beyond both spots, and each re-read is far enough from the last.
        var reads = rig.Drive.Reads;
        var lastOfSecondRead = reads.FindLastIndex(r => r.Start + r.Count == Long);
        // Each spot with its short run-up and the little read past it, and nothing else.
        Assert.Equal(
            new[] { BadChunk - 8, BadChunk, BadChunk + Chunk, BadChunk + Chunk - 8, BadChunk + Chunk, BadChunk + 2 * Chunk },
            reads.Skip(lastOfSecondRead + 1).Select(r => r.Start).ToArray());
    }

    // @spec RIP-022, RIP-210
    [Fact]
    public async Task A_spot_the_second_read_has_only_just_passed_has_2_MB_read_elsewhere_first()
    {
        const int Near = Long - 20;
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySectorOnRead(Near, 2, 1);

        await rig.ReadToEnd();

        var reads = rig.Drive.Reads.Where(r => r.Covers(Near)).ToList();
        Assert.Equal(3, reads.Count);
        var between = rig.Drive.Reads.Where(r => r.Seq > reads[1].Seq && r.Seq < reads[2].Seq);
        Assert.True(between.Sum(r => (long)r.Count * Sector) >= 2_000_000);
    }

    // @spec RIP-211, RIP-212
    [Theory]
    [InlineData(DriveFailureKind.Unresponsive)]
    [InlineData(DriveFailureKind.Unreadable)]
    public async Task A_spot_that_hangs_the_drive_is_read_again_only_when_the_others_have_had_their_rounds(DriveFailureKind kind)
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.UnreadableDuration = (_, _) => TimeSpan.FromSeconds(15);
        // Neither settles, so neither is read except as its own re-read.
        rig.Drive.VarySector(Bad, fromRead: 2);
        rig.Drive.VarySector(Bad + Chunk, fromRead: 2);
        rig.Drive.FailSector(Bad, kind, fromRead: 3, toRead: 3);

        await rig.ReadToEnd();

        var hung = rig.Drive.Reads.Where(r => r.Covers(Bad)).ToList();
        var other = rig.Drive.Reads.Where(r => r.Covers(Bad + Chunk)).ToList();
        // The first read, the second read and the failed re-read; then the other spot has all 8 rounds.
        Assert.Equal(kind, hung[2].Failure);
        Assert.True(hung[3].Seq > other[9].Seq);
    }

    // @spec RIP-211, RIP-212
    [Fact]
    public async Task A_spot_stays_set_aside_after_a_restart()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad, fromRead: 2);
        rig.Drive.VarySector(Bad + Chunk, fromRead: 2);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unresponsive, fromRead: 3, toRead: 3);
        rig.Guard.Outcomes.Enqueue(PresenceOutcome.GaveUp);
        await rig.Finish(rig.Read());

        var next = rig.Restart();
        // Read numbers start again on a new drive, so the bytes are made to differ from the first run's.
        next.Drive.Content = (sector, read) =>
            sector is Bad or Bad + Chunk ? ScriptedDrive.SectorBytes(sector, 100 + read) : null;
        await next.ReadToEnd();

        var hung = next.Drive.Reads.Where(r => r.Covers(Bad)).ToList();
        var other = next.Drive.Reads.Where(r => r.Covers(Bad + Chunk)).ToList();
        Assert.True(hung[0].Seq > other[7].Seq);
    }

    // @spec RIP-215
    [Fact]
    public async Task The_stage_says_when_only_spots_that_stall_the_drive_are_left()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad, fromRead: 2);
        rig.Drive.VarySector(Bad + Chunk, fromRead: 2);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unresponsive, fromRead: 3, toRead: 3);

        await rig.ReadToEnd();

        var rounds = rig.Events.Stages.Where(s => s.Stage == ReadStage.Rounds).ToList();
        Assert.Contains(rounds, s => !s.OnlyStallingSpots && s.UnsettledSpots == 2);
        Assert.Contains(rounds, s => s.OnlyStallingSpots && s.UnsettledSpots == 1);
        Assert.DoesNotContain(rounds, s => s.OnlyStallingSpots && s.UnsettledSpots != 1);
        Assert.All(rounds, s => Assert.InRange(s.Round, 1, 8));
    }

    /// <summary>The true sector with one sample, chosen by the read number, got wrong.</summary>
    private static byte[] WrongInOneSample(int sector, int readNumber)
    {
        var bytes = ScriptedDrive.SectorBytes(sector);
        bytes[readNumber * 4] ^= 0xFF;
        return bytes;
    }

    // @spec RIP-023, RIP-163, RIP-164
    [Fact]
    public async Task Stores_a_vote_of_all_the_reads_when_no_two_are_identical()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.Content = (sector, n) => sector == Bad ? WrongInOneSample(sector, n) : null;

        await rig.ReadToEnd();

        // Each of the 10 reads is wrong somewhere else, so every sample is right in 9 of them.
        Assert.Equal(10, ChunkReads(rig).Count);
        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Disagreement, BadChunk, 26, false, 10), Assert.Single(rig.Regions(1)));
        Assert.False(rig.ItemOf(1).Checked);
    }

    // @spec RIP-023, RIP-164
    [Fact]
    public async Task Re_reads_that_return_no_audio_are_not_voted_on()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.Content = (sector, n) => sector == Bad ? WrongInOneSample(sector, n) : null;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 6);

        await rig.ReadToEnd();

        Assert.Equal(10, ChunkReads(rig).Count);
        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Disagreement, BadChunk, 26, false, 5), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-023, RIP-163
    [Fact]
    public async Task Takes_the_last_read_where_every_read_differs_and_records_a_disagreement_after_8_re_reads()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(Bad);

        await rig.ReadToEnd();

        // First pass, second pass and 8 re-reads; the fake's tenth read is variant 11.
        Assert.Equal(10, ChunkReads(rig).Count);
        Assert.Equal(ScriptedDrive.SectorBytes(Bad, 11), SectorOf(rig.Audio(1), Bad));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Disagreement, BadChunk, 26, false, 10), Assert.Single(rig.Regions(1)));
        Assert.False(rig.ItemOf(1).Checked);
    }

    // @spec RIP-024
    [Fact]
    public async Task Keeps_first_pass_audio_and_records_the_whole_chunk_unchecked_when_the_second_pass_cannot_read_it()
    {
        var rig = new RipRig().Insert(verify: true, 780);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 2);

        await rig.ReadToEnd();

        var reads = ChunkReads(rig);
        Assert.Equal(10, reads.Count); // one first-pass read, then the second-pass read and 8 retries
        Assert.All(reads, r => Assert.Equal(26, r.Count));
        Assert.Equal(Truth(0, 780), rig.Audio(1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unchecked, BadChunk, 26, false), Assert.Single(rig.Regions(1)));
    }

    // The first pass reads the bad sector 11 times: the chunk, 8 retries and 2 single-sector attempts.
    // @spec RIP-026
    [Theory]
    [InlineData(11)]
    [InlineData(14)]
    public async Task Replaces_silence_when_the_second_pass_gets_two_identical_reads(int failingReads)
    {
        var rig = new RipRig().Insert(verify: true, 780);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: failingReads);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, 780), rig.Audio(1));
        Assert.Empty(rig.Regions(1));
        Assert.True(rig.ItemOf(1).Checked);
    }

    // @spec RIP-026
    [Fact]
    public async Task Leaves_silence_and_region_when_the_second_pass_never_gets_two_identical_reads()
    {
        var rig = new RipRig().Insert(verify: true, 780);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 11);
        rig.Drive.VarySector(Bad, fromRead: 12);

        await rig.ReadToEnd();

        Assert.True(rig.Drive.SectorReadCount(Bad) > 11, "the second pass did not attempt the sector");
        Assert.Equal(Truth(0, 780, Bad), rig.Audio(1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, Bad, 1, false), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-050
    [Theory]
    [InlineData("drop")]
    [InlineData("disagreement")]
    [InlineData("unreadable")]
    public async Task Asks_for_a_lower_speed_only_after_trouble(string trouble)
    {
        var rig = new RipRig().Insert(verify: true, Long);
        if (trouble == "drop") rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone, toRead: 1);
        if (trouble == "disagreement") rig.Drive.VarySectorOnRead(Bad, 2, 1);
        if (trouble == "unreadable") rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        var reads = ChunkReads(rig);
        var troubled = trouble == "disagreement" ? reads[1] : reads[0];
        var lowered = rig.Drive.SpeedRequests.Where(s => s.KbPerSec != 0xFFFF).ToList();
        Assert.NotEmpty(lowered);
        Assert.Equal(1411, lowered[0].KbPerSec);
        Assert.All(lowered, s => Assert.True(s.Seq > troubled.Seq));
    }

    // @spec RIP-050
    [Fact]
    public async Task Does_not_lower_the_speed_on_a_disc_that_reads_cleanly()
    {
        var rig = new RipRig().Insert(verify: true, 260);

        await rig.ReadToEnd();

        // Only the drive's own speed: the return to it that starts every reading (RIP-178), and
        // the start of each of the two passes (RIP-179).
        Assert.Equal(new[] { 0xFFFF, 0xFFFF, 0xFFFF }, rig.Drive.SpeedRequests.Select(s => s.KbPerSec));
    }

    // @spec RIP-051
    [Fact]
    public async Task Carries_on_at_the_drives_own_speed_when_a_lower_speed_is_refused()
    {
        var rig = new RipRig().Insert(verify: false, 780);
        rig.Drive.AcceptSpeed = false;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);

        var result = await rig.ReadToEnd();

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.Contains(rig.Drive.SpeedRequests, s => s.KbPerSec == 706);
        Assert.Equal(Truth(0, 780), rig.Audio(1));
    }
}
