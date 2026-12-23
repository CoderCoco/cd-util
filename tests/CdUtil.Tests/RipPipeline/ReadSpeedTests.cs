using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The measured read speed, the drive's two speed figures and why a read is slower than them.</summary>
public class ReadSpeedTests
{
    /// <summary>24x.</summary>
    private const int FastDriveKb = 4234;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>One whole chunk a second.</summary>
    private const double ChunkASecond = 26 / 75.0;

    private static RipRig Rig(bool verify, params int[] lengths)
    {
        var rig = new RipRig().Insert(verify, lengths);
        rig.Drive.ReadDuration = Second;
        rig.Drive.MaxSpeedKbPerSec = FastDriveKb;
        return rig;
    }

    /// <summary>The speed reported with the progress report of the given chunk of a one-track disc.</summary>
    private static ReadSpeed SpeedAtChunk(RipRig rig, int chunk, ReadPass pass = ReadPass.First)
    {
        var progress = rig.Events.Of("Progress");
        var chunks = progress
            .Select((e, i) => (e.Seq, Data: ((int Track, ReadPass Pass, double Percent))e.Data!, Next: i + 1 < progress.Count ? progress[i + 1].Seq : int.MaxValue))
            .Where(e => e.Data.Pass == pass)
            .ToList();
        var at = chunks[chunk];
        return (ReadSpeed)rig.Events.Of("Speed").Single(s => s.Seq > at.Seq && s.Seq < at.Next).Data!;
    }

    // @spec RIP-139
    [Fact]
    public async Task Reports_the_measured_speed_with_each_progress_report_as_a_multiple_of_playback()
    {
        var rig = Rig(verify: false, 260);

        await rig.ReadToEnd();

        Assert.Equal(rig.Events.Progress.Count, rig.Events.Speeds.Count);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(ChunkASecond, s.Current, 6));
    }

    // @spec RIP-139
    [Fact]
    public async Task Measures_only_the_last_5_seconds_of_reading()
    {
        var rig = Rig(verify: false, 520);
        var reads = 0;
        rig.Drive.BeforeRead = (_, _) => rig.Drive.ReadDuration = TimeSpan.FromSeconds(++reads <= 10 ? 1 : 2);

        await rig.ReadToEnd();

        Assert.Equal(ChunkASecond, SpeedAtChunk(rig, 9).Current, 6);
        // Two whole reads and half of a third fall in the window.
        Assert.Equal(13 / 75.0, SpeedAtChunk(rig, 19).Current, 6);
    }

    // @spec RIP-139
    [Fact]
    public async Task Counts_the_audio_re_read_while_retrying()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        // The window is full of reads from elsewhere and the attempts at the damaged chunk.
        Assert.InRange(SpeedAtChunk(rig, 5).Current, 0.5 * ChunkASecond, ChunkASecond);
    }

    /// <summary>The bytes of every sector the drive delivered beyond one read of a disc of this length.</summary>
    private static long BeyondOneRead(RipRig rig, int length)
        => (rig.Drive.Reads.Where(r => r.Failure is null).Sum(r => (long)r.Count) - length) * 2352;

    // @spec RIP-213, RIP-214
    [Fact]
    public async Task Reports_the_speed_after_each_read_of_the_rounds()
    {
        var rig = Rig(verify: true, 260);
        rig.Drive.VarySector(0, fromRead: 2, toRead: 2);

        await rig.ReadToEnd();

        // Both passes report once a chunk, and the rounds once a read on top of that.
        Assert.True(rig.Events.Speeds.Count > rig.Events.Progress.Count);
        Assert.All(rig.Events.Speeds.Take(10), s => Assert.Equal(0, s.ReadAgainBytes));
        Assert.Equal(BeyondOneRead(rig, 260), rig.Events.Speeds[^1].ReadAgainBytes);
    }

    // @spec RIP-213, RIP-214
    [Fact]
    public async Task Reports_the_speed_while_silent_audio_is_tried_again()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // Without verification there is one pass, so any report past its progress is from the retry.
        Assert.True(rig.Events.Speeds.Count > rig.Events.Progress.Count);
        Assert.True(rig.Events.Speeds[^1].ReadAgainBytes > 0);
    }

    // @spec RIP-140
    [Fact]
    public async Task Reports_no_speed_until_one_second_of_the_discs_reading_has_been_measured()
    {
        var rig = Rig(verify: false, 130, 390);
        rig.Drive.ReadDuration = TimeSpan.FromMilliseconds(100);

        await rig.ReadToEnd();

        // 20 chunks: the tenth completes one second of reading, and the next track does not start over.
        Assert.Equal(20, rig.Events.Progress.Count);
        Assert.Equal(11, rig.Events.Speeds.Count);
    }

    // @spec RIP-141
    [Fact]
    public async Task Leaves_the_time_reading_is_paused_out_of_the_measurement()
    {
        var rig = Rig(verify: false, 260);
        var reads = 0;
        rig.Drive.BeforeRead = (_, _) => rig.Drive.ReadDuration = ++reads == 6 ? TimeSpan.Zero : Second;
        var dropped = false;
        rig.Drive.Intercept = (start, _) =>
        {
            if (start != 130 || dropped) return null;
            dropped = true;
            return DriveFailureKind.DriveGone;
        };
        rig.Guard.OnWait = () => rig.Clock.Advance(TimeSpan.FromMinutes(10));

        await rig.ReadToEnd();

        Assert.NotEmpty(rig.Events.PauseReasons);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(ChunkASecond, s.Current, 6));
    }

    // @spec RIP-142
    [Fact]
    public async Task Asks_the_maximum_speed_once_and_reports_it_as_a_multiple_of_playback()
    {
        var rig = Rig(verify: true, 260, 260);

        await rig.ReadToEnd();

        Assert.Equal(1, rig.Drive.MaxSpeedRequests);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(FastDriveKb / 176.4, s.Maximum!.Value, 6));
    }

    // @spec RIP-178
    [Fact]
    public async Task Returns_the_drive_to_its_own_speed_before_asking_the_maximum_for_the_disc()
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.SetSpeedKbPerSec = 706;

        await rig.ReadToEnd();

        // Before the maximum is asked, and again as the pass starts (RIP-179).
        Assert.Equal(new[] { 0xFFFF, 0xFFFF }, rig.Drive.SpeedRequests.Select(r => r.KbPerSec));
        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(FastDriveKb / 176.4, s.Maximum!.Value, 6));
    }

    // @spec RIP-178, RIP-060
    [Theory]
    [InlineData("\"SpeedLevel\":1", 1411)]
    [InlineData("\"SpeedLevel\":2", 706)]
    [InlineData("\"SpeedReduced\":true", 706)] // a checkpoint that only says the speed was lowered
    public async Task Asks_for_the_level_of_a_track_continued_from_its_checkpoint(string recorded, int asked)
    {
        var rig = new RipRig().Tracks(260, 260);
        rig.Drive.MaxSpeedKbPerSec = FastDriveKb;
        rig.Drive.SetSpeedKbPerSec = 706;
        rig.PutRecord(false, RipRig.Item(1, ItemState.Pending), RipRig.Item(2, ItemState.Reading));
        rig.Fs.Seed(RipRig.Pcm(2), new byte[260 * RipRig.Sector]);
        rig.Fs.Seed(RipRig.State(2), System.Text.Encoding.UTF8.GetBytes("{\"NextSector\":130," + recorded + "}"));

        await rig.ReadToEnd();

        // The return, the start of track 1's pass, then the level track 2 was left at.
        Assert.Equal(new[] { 0xFFFF, 0xFFFF, asked }, rig.Drive.SpeedRequests.Select(r => r.KbPerSec));
        Assert.Equal(asked, rig.Drive.SetSpeedKbPerSec);
    }

    // @spec RIP-142, RIP-146
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reports_the_maximum_as_not_known_and_gives_no_reason(bool fails)
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.MaxSpeedKbPerSec = null;
        if (fails) rig.Drive.MaxSpeedFailure = DriveFailureKind.Failed;

        await rig.ReadToEnd();

        Assert.Equal(1, rig.Drive.MaxSpeedRequests);
        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s =>
        {
            Assert.Null(s.Maximum);
            Assert.Null(s.Reason);
        });
        Assert.Empty(rig.Events.PauseReasons);
    }

    // @spec RIP-143, RIP-144
    [Fact]
    public async Task Gives_re_reading_a_damaged_spot_first_and_the_lowered_speed_afterwards()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.DriveChoosing, SpeedAtChunk(rig, 4).Reason);
        Assert.Equal(SlowReadReason.RereadingDamagedSpot, SpeedAtChunk(rig, 5).Reason);
        Assert.Equal(SlowReadReason.SlowedAfterReadProblem, SpeedAtChunk(rig, 6).Reason);
    }

    // @spec RIP-143
    [Fact]
    public async Task Gives_re_reading_a_damaged_spot_when_the_two_passes_differ()
    {
        var rig = Rig(verify: true, 260);
        rig.Drive.VarySectorOnRead(130, readNumber: 2, variant: 1);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.RereadingDamagedSpot, SpeedAtChunk(rig, 5, ReadPass.Second).Reason);
        Assert.Equal(SlowReadReason.SlowedAfterReadProblem, SpeedAtChunk(rig, 6, ReadPass.Second).Reason);
    }

    // @spec RIP-145
    [Fact]
    public async Task Says_the_drive_is_choosing_the_speed_when_nothing_else_explains_it()
    {
        var rig = Rig(verify: false, 260);

        await rig.ReadToEnd();

        Assert.All(rig.Events.Speeds, s => Assert.Equal(SlowReadReason.DriveChoosing, s.Reason));
    }

    // @spec RIP-144, RIP-145
    [Fact]
    public async Task Says_the_drive_is_choosing_the_speed_when_it_refused_the_lower_one()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.AcceptSpeed = false;
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.DriveChoosing, SpeedAtChunk(rig, 6).Reason);
    }

    // @spec RIP-146, RIP-159
    [Theory]
    [InlineData(64, false)] // measured 95% of the maximum
    [InlineData(70, true)] // measured 87% of the maximum
    public async Task With_no_known_best_gives_a_reason_only_under_90_percent_of_the_maximum(int maxKb, bool expectReason)
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.MaxSpeedKbPerSec = maxKb;

        await rig.ReadToEnd();

        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(expectReason ? SlowReadReason.DriveChoosing : null, s.Reason));
    }

    // @spec RIP-142
    [Fact]
    public async Task Asks_the_best_speed_once_and_reports_it_as_a_multiple_of_playback()
    {
        var rig = Rig(verify: true, 260, 260);
        rig.Drive.BestSpeedKbPerSec = 8467;

        await rig.ReadToEnd();

        Assert.Equal(1, rig.Drive.BestSpeedRequests);
        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(8467 / 176.4, s.DriveBest!.Value, 6));
    }

    // @spec RIP-142
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reports_the_best_speed_as_not_known(bool fails)
    {
        var rig = Rig(verify: false, 260);
        if (fails) rig.Drive.BestSpeedFailure = DriveFailureKind.DriveGone;

        await rig.ReadToEnd();

        Assert.Equal(1, rig.Drive.BestSpeedRequests);
        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Null(s.DriveBest));
        Assert.Empty(rig.Events.PauseReasons);
    }

    // The measured speed is 26/75x, about 61.2 kB/s.

    // @spec RIP-146, RIP-159
    [Theory]
    [InlineData(64, false)] // measured 95% of the best
    [InlineData(70, true)] // measured 87% of the best
    public async Task The_best_speed_is_the_reference_over_the_discs_maximum(int bestKb, bool expectReason)
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.MaxSpeedKbPerSec = 8467;
        rig.Drive.BestSpeedKbPerSec = bestKb;

        await rig.ReadToEnd();

        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(expectReason, s.Reason is not null));
    }

    // @spec RIP-145, RIP-159
    [Fact]
    public async Task With_only_the_best_speed_known_it_is_the_reference()
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.MaxSpeedKbPerSec = null;
        rig.Drive.BestSpeedKbPerSec = 8467;

        await rig.ReadToEnd();

        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(SlowReadReason.DriveChoosing, s.Reason));
    }

    // @spec RIP-145, RIP-160
    [Theory]
    [InlineData(64, 100, SlowReadReason.DriveLimitedForDisc)] // disc 64% of best, read at 95% of disc
    [InlineData(70, 100, SlowReadReason.DriveChoosing)] // read at 87% of disc
    [InlineData(64, 70, SlowReadReason.DriveChoosing)] // disc 91% of best
    public async Task Says_the_drive_has_limited_its_speed_for_this_disc(int maxKb, int bestKb, SlowReadReason expected)
    {
        var rig = Rig(verify: false, 260);
        rig.Drive.MaxSpeedKbPerSec = maxKb;
        rig.Drive.BestSpeedKbPerSec = bestKb;

        await rig.ReadToEnd();

        Assert.NotEmpty(rig.Events.Speeds);
        Assert.All(rig.Events.Speeds, s => Assert.Equal(expected, s.Reason));
    }

    // @spec RIP-143, RIP-144, RIP-160
    [Fact]
    public async Task A_level_no_slower_than_the_discs_maximum_leaves_the_drives_limit_as_the_reason()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.MaxSpeedKbPerSec = 64;
        rig.Drive.BestSpeedKbPerSec = 8467;
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.DriveLimitedForDisc, SpeedAtChunk(rig, 4).Reason);
        Assert.Equal(SlowReadReason.RereadingDamagedSpot, SpeedAtChunk(rig, 5).Reason);
        Assert.Equal(SlowReadReason.DriveLimitedForDisc, SpeedAtChunk(rig, 6).Reason);
    }

    // @spec RIP-144
    [Theory]
    [InlineData(706, SlowReadReason.DriveChoosing)] // neither 8x nor 4x is below it
    [InlineData(1412, SlowReadReason.SlowedAfterReadProblem)] // just above 8x
    public async Task The_lowered_speed_is_the_reason_only_below_the_discs_maximum(int maxKb, SlowReadReason expected)
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.MaxSpeedKbPerSec = maxKb;
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(expected, SpeedAtChunk(rig, 6).Reason);
    }

    // @spec RIP-144
    [Fact]
    public async Task The_lowered_speed_is_the_reason_where_the_discs_maximum_is_not_known()
    {
        var rig = Rig(verify: false, 1300);
        rig.Drive.MaxSpeedKbPerSec = null;
        rig.Drive.BestSpeedKbPerSec = 8467;
        rig.Drive.FailSector(130, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(SlowReadReason.SlowedAfterReadProblem, SpeedAtChunk(rig, 6).Reason);
    }
}
