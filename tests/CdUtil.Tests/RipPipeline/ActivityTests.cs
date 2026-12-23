using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The moments of reading the pipeline reports for a person watching.</summary>
public class ActivityTests
{
    // Track 2 is tested, so that a position from the start of the track differs from the disc sector.
    private const int First = 1300;
    private const int Long = 2000;
    private const int Bad = First + 540;
    private const int BadChunk = 520;

    private static RipRig Rig(bool verify) => new RipRig().Insert(verify, First, Long);

    private static List<Activity> Of(RipRig rig, params ActivityKind[] kinds) =>
        rig.Events.Activities.Where(a => kinds.Contains(a.Kind) && !a.FurtherRetry).ToList();

    private static Activity Pass(int track, ReadPass pass) => new(ActivityKind.PassStarted, track, Pass: pass);

    private static Activity At(ActivityKind kind, int position, int? extraReads = null) => new(kind, 2, position, extraReads);

    // @spec RIP-152
    [Fact]
    public async Task Reports_each_pass_of_each_track_as_it_starts()
    {
        var rig = new RipRig().Insert(verify: true, 52, 52);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { Pass(1, ReadPass.First), Pass(2, ReadPass.First), Pass(1, ReadPass.Second), Pass(2, ReadPass.Second) },
            rig.Events.Activities);
    }

    // @spec RIP-152
    [Fact]
    public async Task Reports_only_the_first_pass_without_verify()
    {
        var rig = new RipRig().Insert(verify: false, 52);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Pass(1, ReadPass.First) }, rig.Events.Activities);
    }

    // @spec RIP-152
    [Fact]
    public async Task Reports_the_pass_again_when_it_resumes_after_the_drive_drops()
    {
        var rig = new RipRig().Insert(verify: false, 260);
        rig.Drive.FailSector(130, DriveFailureKind.DriveGone, toRead: 1);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { Pass(1, ReadPass.First), Pass(1, ReadPass.First) },
            Of(rig, ActivityKind.PassStarted));
    }

    // @spec RIP-153, RIP-154
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Reports_the_passes_differing_and_the_spot_settling(int reReads)
    {
        var rig = Rig(verify: true);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        if (reReads == 2) rig.Drive.VarySectorOnRead(Bad, 3, 2);
        rig.Drive.VarySectorOnRead(Bad, 2 + reReads, 1);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { At(ActivityKind.PassesDiffer, BadChunk), At(ActivityKind.SpotSettled, BadChunk, reReads) },
            Of(rig, ActivityKind.PassesDiffer, ActivityKind.SpotSettled, ActivityKind.DisagreementRecorded));
    }

    // @spec RIP-253
    [Fact]
    public async Task Logs_which_sectors_of_a_chunk_differ_between_the_passes()
    {
        var rig = Rig(verify: true);
        rig.Drive.VarySectorOnRead(Bad, 2, 1);
        rig.Drive.VarySectorOnRead(Bad + 2, 2, 1);
        rig.Drive.VarySectorOnRead(Bad + 3, 2, 1);

        await rig.ReadToEnd();

        Assert.Contains("Track 2: differing sectors 540,542-543", rig.Diagnostics.Messages);
    }

    // @spec RIP-155
    [Fact]
    public async Task Reports_a_recorded_disagreement()
    {
        var rig = Rig(verify: true);
        rig.Drive.VarySector(Bad);

        await rig.ReadToEnd();

        // The stored copy, the second pass's read and 8 re-reads were voted on.
        Assert.Equal(
            new[] { At(ActivityKind.PassesDiffer, BadChunk), At(ActivityKind.DisagreementRecorded, BadChunk) with { VotedReads = 10 } },
            Of(rig, ActivityKind.PassesDiffer, ActivityKind.SpotSettled, ActivityKind.DisagreementRecorded));
    }

    // @spec RIP-156
    [Fact]
    public async Task Reports_an_unreadable_chunk_being_retried_once()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 3);

        await rig.ReadToEnd();

        // The first read tries once more; reading it again at the end counts afresh.
        Assert.Equal(
            new[] { Retrying(2, 2), At(ActivityKind.RegionSkipped, BadChunk), Retrying(2, 9) },
            Of(rig, ActivityKind.UnreadableRetrying, ActivityKind.RegionSkipped));
    }

    // @spec RIP-156, RIP-157
    [Fact]
    public async Task Reports_one_unreadable_region_for_sectors_stored_as_silence_together()
    {
        var rig = Rig(verify: false);
        for (var sector = Bad; sector < Bad + 3; sector++) rig.Drive.FailSector(sector, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { Retrying(2, 2), At(ActivityKind.RegionSkipped, BadChunk), Retrying(2, 9) },
            Of(rig, ActivityKind.UnreadableRetrying, ActivityKind.RegionSkipped));
    }

    // @spec RIP-156, RIP-157
    [Fact]
    public async Task Reports_the_retry_and_the_unchecked_region_of_the_second_pass()
    {
        var rig = Rig(verify: true);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { Retrying(2, 9), At(ActivityKind.RegionSkipped, BadChunk) },
            Of(rig, ActivityKind.UnreadableRetrying, ActivityKind.RegionSkipped));
    }

    // @spec RIP-157
    [Fact]
    public async Task Reports_audio_skipped_after_repeated_drops()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.DriveGone);

        await rig.ReadToEnd();

        Assert.Equal(At(ActivityKind.RegionSkipped, BadChunk), Of(rig, ActivityKind.RegionSkipped)[0]);
    }

    // @spec RIP-158, RIP-182
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Reports_the_lower_speed_only_when_the_drive_accepts_it(bool accepts, int expected)
    {
        var rig = Rig(verify: false);
        rig.Drive.AcceptSpeed = accepts;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 2);

        await rig.ReadToEnd();

        Assert.Equal(
            Enumerable.Repeat(new Activity(ActivityKind.SpeedChanged, SpeedLevel: ReadSpeedLevel.Eight), expected),
            Of(rig, ActivityKind.SpeedChanged));
    }

    private static Activity Retrying(int attempt, int limit, bool further = false) =>
        new(ActivityKind.UnreadableRetrying, 2, BadChunk, Attempt: attempt, AttemptLimit: limit, FurtherRetry: further);

    // @spec RIP-165, RIP-156
    [Fact]
    public async Task Reports_each_retry_with_the_attempt_about_to_be_made_out_of_nine()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 5);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { Retrying(2, 9), Retrying(3, 9, further: true), Retrying(4, 9, further: true) },
            rig.Events.Activities.Where(a => a.Kind == ActivityKind.UnreadableRetrying && a.AttemptLimit == 9));
    }

    // @spec RIP-165
    [Fact]
    public async Task No_retry_is_reported_beyond_the_ninth_attempt_of_a_chunk()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(
            Enumerable.Range(2, 8),
            rig.Events.Activities.Where(a => a.Kind == ActivityKind.UnreadableRetrying && a.AttemptLimit == 9)
                .Select(a => a.Attempt!.Value));
    }

    // @spec RIP-165
    [Fact]
    public async Task A_retry_after_a_slow_failure_is_the_second_of_two()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        rig.Drive.UnreadableDuration = (_, _) => TimeSpan.FromSeconds(10);

        await rig.ReadToEnd();

        Assert.Equal(new[] { Retrying(2, 2) }, rig.Events.Activities.Where(a => a.Kind == ActivityKind.UnreadableRetrying));
    }

    // @spec RIP-166
    [Fact]
    public async Task Reports_each_re_read_as_it_starts_out_of_eight()
    {
        var rig = Rig(verify: true);
        rig.Drive.VarySector(Bad);

        await rig.ReadToEnd();

        Assert.Equal(
            Enumerable.Range(1, 8).Select(n => new Activity(ActivityKind.ReReadStarting, 2, BadChunk, Attempt: n, AttemptLimit: 8)),
            Of(rig, ActivityKind.ReReadStarting));
    }

    // @spec RIP-167
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task Reports_a_spot_read_after_failed_attempts(bool secondPass, int failures)
    {
        var rig = Rig(verify: secondPass);
        var from = secondPass ? 2 : 1;
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, fromRead: from, toRead: from + failures - 1);

        await rig.ReadToEnd();

        Assert.Equal(
            new[] { new Activity(ActivityKind.SpotRead, 2, BadChunk, Attempt: !secondPass && failures == 3 ? 2 : failures + 1) },
            Of(rig, ActivityKind.SpotRead));
    }

    // @spec RIP-167
    [Fact]
    public async Task Reports_no_spot_read_when_nothing_failed_or_the_chunk_was_never_read()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Empty(Of(rig, ActivityKind.SpotRead));
    }

    // @spec RIP-168
    [Fact]
    public async Task Reports_a_chunk_being_read_one_sector_at_a_time()
    {
        var rig = Rig(verify: false);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(new[] { At(ActivityKind.ReadingBySector, BadChunk) }, Of(rig, ActivityKind.ReadingBySector));
    }

    // @spec RIP-169
    [Fact]
    public async Task Reports_the_second_pass_trying_audio_stored_as_silence()
    {
        var rig = Rig(verify: true);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(new[] { At(ActivityKind.TryingSilenceAgain, BadChunk) }, Of(rig, ActivityKind.TryingSilenceAgain));
    }
}
