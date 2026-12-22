using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The read speed follows the reading: down a step at trouble, back up after clean audio.</summary>
public class SpeedLevelTests
{
    private const int Own = 0xFFFF;
    private const int Eight = 1411;
    private const int Four = 706;

    /// <summary>A sector of the first chunk.</summary>
    private const int Early = 10;

    private static RipRig Rig(bool verify, params int[] lengths) => new RipRig().Insert(verify, lengths);

    private static int[] Requests(RipRig rig) => rig.Drive.SpeedRequests.Select(r => r.KbPerSec).ToArray();

    private static List<Activity> Changes(RipRig rig) =>
        rig.Events.Activities.Where(a => a.Kind == ActivityKind.SpeedChanged).ToList();

    private static Activity Down(ReadSpeedLevel level) => new(ActivityKind.SpeedChanged, SpeedLevel: level);

    private static Activity Up(ReadSpeedLevel level) => new(ActivityKind.SpeedChanged, SpeedLevel: level, SteppedUp: true);

    // @spec RIP-179
    [Fact]
    public async Task Every_pass_of_every_track_starts_at_the_drives_own_speed()
    {
        var rig = Rig(verify: true, 260, 260);

        await rig.ReadToEnd();

        // The return at the start of reading (RIP-178), then two passes of two tracks.
        Assert.Equal(Enumerable.Repeat(Own, 5), Requests(rig));
        Assert.Empty(Changes(rig));
    }

    // @spec RIP-050, RIP-181
    [Theory]
    [InlineData(1)]
    [InlineData(3)] // still one step for the chunk, however often it fails
    public async Task An_unreadable_chunk_steps_down_once_and_is_retried_at_4x(int failures)
    {
        var rig = Rig(verify: false, 780);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, toRead: failures);

        await rig.ReadToEnd();

        // A chunk the first read cannot get is held to 4x again when it is read once more.
        Assert.Equal(
            failures < 2 ? new[] { Own, Own, Eight, Four, Eight } : new[] { Own, Own, Eight, Four, Eight, Four },
            Requests(rig));
        var held = rig.Drive.SpeedRequests[3].Seq;
        var restored = rig.Drive.SpeedRequests[4].Seq;
        var attempts = rig.ReadsCovering(Early);
        Assert.True(attempts[0].Seq < held);
        Assert.All(attempts.Skip(1), r => Assert.True(r.Seq > held));
        // The level in force is asked for again before the next chunk.
        Assert.True(restored < rig.ReadsCovering(26).Last().Seq);
        Assert.Equal(
            failures < 2 ? new[] { Down(ReadSpeedLevel.Eight) } : new[] { Down(ReadSpeedLevel.Eight), Down(ReadSpeedLevel.Four) },
            Changes(rig));
    }

    // @spec RIP-050, RIP-181
    [Fact]
    public async Task A_chunk_read_a_sector_at_a_time_stays_at_4x_until_it_is_given_up()
    {
        var rig = Rig(verify: false, 780);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // Read once more at the end, it goes down to 4x and stays there while read a sector at a time.
        Assert.Equal(new[] { Own, Own, Eight, Four, Eight, Four }, Requests(rig));
        Assert.True(rig.ReadsCovering(Early).Last().Seq > rig.Drive.SpeedRequests[^1].Seq);
    }

    // @spec RIP-050, RIP-181, RIP-182
    [Fact]
    public async Task Further_bad_chunks_step_down_to_4x_and_no_lower()
    {
        var rig = Rig(verify: false, 780);
        // Past the start, so the reads from elsewhere are of audio already read, not of these.
        foreach (var sector in new[] { 110, 136, 162 }) rig.Drive.FailSector(sector, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        // Nothing is asked for twice running: once at 4x the later chunks need no request.
        Assert.Equal(new[] { Own, Own, Eight, Four, Eight, Four }, Requests(rig));
        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight), Down(ReadSpeedLevel.Four) }, Changes(rig));
    }

    // @spec RIP-050, RIP-181, RIP-179
    [Fact]
    public async Task A_disagreement_steps_down_is_re_read_at_4x_and_the_next_pass_and_track_start_over()
    {
        var rig = Rig(verify: true, 780, 260);
        rig.Drive.VarySectorOnRead(Early, 2, 1);

        await rig.ReadToEnd();

        // Both tracks are read, then read again, and only then is the spot re-read.
        Assert.Equal(new[] { Own, Own, Own, Own, Eight, Own, Eight, Four, Eight }, Requests(rig));
        var held = rig.Drive.SpeedRequests[7].Seq;
        var restored = rig.Drive.SpeedRequests[8].Seq;
        var reads = rig.ReadsCovering(Early);
        Assert.True(reads[1].Seq < held);
        Assert.InRange(reads[^1].Seq, held, restored);
        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight) }, Changes(rig));
    }

    // @spec RIP-050, RIP-182
    [Fact]
    public async Task A_drop_steps_down_and_asks_for_the_level_once_the_disc_is_back()
    {
        var rig = Rig(verify: false, 780);
        rig.Drive.FailSector(Early, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Own, Own, Eight }, Requests(rig));
        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight) }, Changes(rig));
    }

    // @spec RIP-050
    [Fact]
    public async Task A_drop_and_an_unreadable_answer_for_one_chunk_step_down_once()
    {
        var rig = Rig(verify: false, 780);
        rig.Drive.FailSector(Early, DriveFailureKind.DriveGone, toRead: 1);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Own, Own, Eight, Four, Eight }, Requests(rig));
        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight) }, Changes(rig));
    }

    // @spec RIP-181, RIP-050
    [Fact]
    public async Task Sectors_stored_as_silence_are_tried_again_at_4x()
    {
        var rig = Rig(verify: true, 780);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // Second pass: its start, 4x before the first attempt, then the level the failures left.
        Assert.Equal(new[] { Own, Own, Eight, Four, Eight, Own, Four, Eight }, Requests(rig));
        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight), Down(ReadSpeedLevel.Eight) }, Changes(rig));
    }

    // @spec RIP-180
    [Theory]
    [InlineData(87 * 26, false)] // 86 clean chunks after the bad one, 2,236 sectors
    [InlineData(88 * 26, true)] // 87 of them, 2,262 sectors
    public async Task Steps_back_up_once_30_seconds_of_audio_have_read_cleanly(int length, bool stepsUp)
    {
        var rig = Rig(verify: false, length);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        var expected = new List<int> { Own, Own, Eight, Four, Eight };
        if (stepsUp) expected.Add(Own);
        Assert.Equal(expected, Requests(rig));
        Assert.Equal(
            stepsUp ? new[] { Down(ReadSpeedLevel.Eight), Up(ReadSpeedLevel.DriveOwn) } : new[] { Down(ReadSpeedLevel.Eight) },
            Changes(rig));
    }

    // @spec RIP-180, RIP-182
    [Fact]
    public async Task Climbs_back_a_level_at_a_time()
    {
        var rig = Rig(verify: false, 200 * 26);
        rig.Drive.FailSector(110, DriveFailureKind.Unreadable, toRead: 1);
        rig.Drive.FailSector(136, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Own, Own, Eight, Four, Eight, Four, Eight, Own }, Requests(rig));
        Assert.Equal(
            new[] { Down(ReadSpeedLevel.Eight), Down(ReadSpeedLevel.Four), Up(ReadSpeedLevel.Eight), Up(ReadSpeedLevel.DriveOwn) },
            Changes(rig));
    }

    // @spec RIP-180
    [Fact]
    public async Task A_further_problem_starts_the_clean_audio_count_again()
    {
        // Bad chunks 0 and 60: 2,236 clean sectors follow the second on a track of 147 chunks.
        var rig = Rig(verify: false, 147 * 26);
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, toRead: 1);
        rig.Drive.FailSector(60 * 26, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Down(ReadSpeedLevel.Eight), Down(ReadSpeedLevel.Four) }, Changes(rig));
    }

    // @spec RIP-051, RIP-182
    [Fact]
    public async Task A_drive_that_refuses_the_level_has_no_change_reported()
    {
        var rig = Rig(verify: false, 100 * 26);
        rig.Drive.AcceptSpeed = false;
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        Assert.Empty(Changes(rig));
    }

    // @spec RIP-144, RIP-180
    [Fact]
    public async Task The_lowered_speed_stops_being_the_reason_once_back_up()
    {
        var rig = Rig(verify: false, 100 * 26);
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(1);
        rig.Drive.MaxSpeedKbPerSec = 4234;
        rig.Drive.FailSector(Early, DriveFailureKind.Unreadable, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.SlowedAfterReadProblem, rig.Events.Speeds[10].Reason);
        Assert.Equal(SlowReadReason.DriveChoosing, rig.Events.Speeds[^1].Reason);
    }
}
