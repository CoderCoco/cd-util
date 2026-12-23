using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Comparing a finished track with other rips while the next one is being read.</summary>
public class CheckWhileReadingTests
{
    private const int Length = 40;

    private static RipRig Rig(int tracks = 3)
        => new RipRig { Compare = true }.Insert(true, Enumerable.Repeat(Length, tracks).ToArray());

    private static TaskCompletionSource Held() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static bool Read(RipRig rig, int sector) => rig.Drive.SectorReadCount(sector) > 0;

    private static async Task AssertRightAsync(RipRig rig, RipRig? before = null)
    {
        await rig.Until(() => Enumerable.Range(1, 3).All(t => rig.ItemOf(t).State == ItemState.Placed), "the tracks to be placed");
        for (var t = 1; t <= 3; t++)
        {
            // A track placed before the restart is in the library as it was then.
            var by = before is null || rig.Library.Files.ContainsKey((t, AudioFormat.Flac)) ? rig : before;
            Assert.Equal(RipRig.Truth((t - 1) * Length, Length), by.Audio(t));
            Assert.Equal(new TrackVerdict(TrackVerdictKind.Matches, 12), rig.ItemOf(t).Verdict);
            Assert.True(rig.ItemOf(t).Checked);
            Assert.False(rig.ItemOf(t).StillChecking);
        }
    }

    // @spec RIP-241, RIP-185, RIP-186
    [Fact]
    public async Task The_next_track_is_read_while_the_finished_one_is_compared()
    {
        var rig = Rig();
        var hold = Held();
        rig.RipCheck.Hold = t => t == 1 ? hold.Task : null;
        var reading = rig.Read();

        await rig.Until(() => Read(rig, 3 * Length - 1), "the last track to be read");

        // Saved, and not taken as checked before the verdict is in.
        Assert.NotEqual(ItemState.Reading, rig.ItemOf(1).State);
        Assert.Null(rig.ItemOf(1).Verdict);
        Assert.False(rig.ItemOf(1).Checked);
        Assert.True(rig.ItemOf(1).StillChecking);

        hold.SetResult();
        await rig.Finish(reading);
        await AssertRightAsync(rig);
        // Its match still saves it the second read, though the file the next track's start came in is gone.
        Assert.All(Enumerable.Range(10, 3 * Length - 22), s => Assert.Single(rig.ReadsCovering(s)));
        Assert.Equal(new int?[] { 1, 2, 3 }, rig.Events.Activities.Where(a => a.Kind == ActivityKind.MatchedOtherRips).Select(a => a.TrackNumber));
    }

    // @spec RIP-242, RIP-243
    [Fact]
    public async Task The_second_read_waits_for_every_comparison_and_they_are_made_one_at_a_time()
    {
        var rig = Rig(5);
        rig.RipCheck.Verdicts[4] = new TrackVerdict(TrackVerdictKind.Differs);
        var hold = Held();
        rig.RipCheck.Hold = _ => hold.Task;
        var reading = rig.Read();

        await rig.Until(() => Read(rig, 5 * Length - 1), "the disc to be read");
        await rig.Settle();

        Assert.False(reading.IsCompleted);
        Assert.All(Enumerable.Range(0, 5 * Length), s => Assert.Single(rig.ReadsCovering(s)));
        Assert.Equal(new[] { 1 }, rig.RipCheck.Started);

        hold.SetResult();
        await rig.Finish(reading);
        Assert.Equal(1, rig.RipCheck.MostAtOnce);
        // Only the one that differs is read again throughout.
        Assert.Equal(2, rig.ReadsCovering(3 * Length + 20).Count);
        Assert.Single(rig.ReadsCovering(2 * Length + 20));
        Assert.Equal(TrackVerdictKind.Differs, rig.ItemOf(4).Verdict!.Kind);
    }

    // @spec RIP-245
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public async Task Closing_or_ejecting_during_a_comparison_stops_at_once_and_loses_only_the_comparison(int compared, int readTo)
    {
        var rig = Rig();
        var hold = Held();
        var drive = Held();
        rig.RipCheck.Hold = t => t == compared ? hold.Task : null;
        rig.Drive.Gate = (start, _) => start >= readTo * Length + 10 ? drive.Task : null;
        using var cancel = new CancellationTokenSource();
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => rig.RipCheck.Started.Contains(compared) && Read(rig, readTo * Length - 1), "both to be under way");
        await rig.Settle();

        cancel.Cancel();

        await rig.Until(() => reading.IsCompleted, "reading to stop while the comparison is held");
        hold.SetResult();
        await rig.Settle();
        Assert.Null(rig.ItemOf(compared).Verdict);
        Assert.False(rig.ItemOf(compared).Checked);

        var next = rig.Restart();
        next.Compare = true;
        await next.ReadToEnd();
        await AssertRightAsync(next, rig);
    }

    // @spec RIP-245
    [Fact]
    public async Task A_disc_ejected_and_put_back_gets_the_verdict_of_the_comparison_that_was_under_way()
    {
        var rig = Rig();
        var hold = Held();
        rig.RipCheck.Hold = t => t == 1 ? hold.Task : null;
        rig.Drive.FailSector(Length + 30, DriveFailureKind.MediaGone, toRead: 1);
        rig.Guard.Outcomes.Enqueue(PresenceOutcome.GaveUp);

        var result = await rig.Finish(rig.Read());

        Assert.Equal(PartReadEnd.GaveUp, result.End);
        Assert.Null(rig.ItemOf(1).Verdict);
        hold.SetResult();
        await rig.Until(() => rig.ItemOf(1).Verdict is not null, "the verdict");

        await rig.ReadToEnd();
        await AssertRightAsync(rig);
        Assert.Single(rig.ReadsCovering(20));
    }

    // @spec RIP-241
    [Theory]
    [InlineData(Length)]
    [InlineData(Length + 10)]
    [InlineData(2 * Length - 1)]
    public async Task The_drive_dropping_out_during_a_comparison_does_not_disturb_it(int sector)
    {
        var rig = Rig();
        var hold = Held();
        rig.RipCheck.Hold = t => t == 1 ? hold.Task : null;
        rig.Drive.FailSector(sector, DriveFailureKind.DriveGone, toRead: 1);
        var reading = rig.Read();
        await rig.Until(() => Read(rig, 3 * Length - 1), "the last track to be read");
        hold.SetResult();

        await rig.Finish(reading);
        await AssertRightAsync(rig);
        Assert.Single(rig.ReadsCovering(20));
    }

    // @spec RIP-241, RIP-245
    [Fact]
    public async Task Stopped_at_any_read_with_a_comparison_under_way_it_ends_with_the_same_audio()
    {
        for (var at = 1; at <= 14; at++)
        {
            var rig = Rig();
            var hold = Held();
            rig.RipCheck.Hold = _ => hold.Task;
            using var cancel = new CancellationTokenSource();
            var reads = 0;
            var stop = at;
            rig.Drive.BeforeRead = (_, _) =>
            {
                if (++reads == stop) cancel.Cancel();
            };
            var reading = rig.Read(cancellationToken: cancel.Token);
            await rig.Until(() => reading.IsCompleted || reads >= Math.Min(stop, 6), "the read to be reached");
            await rig.Settle();
            cancel.Cancel();
            await rig.Until(() => reading.IsCompleted, "reading to stop");

            var next = rig.Restart();
            next.Compare = true;
            hold.SetResult();
            await next.ReadToEnd();
            await AssertRightAsync(next, rig);
        }
    }

    // @spec RIP-244
    [Fact]
    public async Task A_verdict_on_audio_that_has_since_changed_is_dropped()
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;
        // The first read of the sector is wrong and the later ones agree, so the audio changes.
        rig.Drive.VarySector(20, toRead: 1);
        rig.RipCheck.Verdicts[1] = new TrackVerdict(TrackVerdictKind.Matches, 1);
        var late = Held();
        rig.RipCheck.HoldVerdict = t => t == 1 && rig.RipCheck.Compared.Count(c => c.Track == 1) == 1 ? late.Task : null;
        var second = Held();
        var secondRead = false;
        rig.Drive.Gate = (start, count) =>
        {
            if (start > 20 || start + count <= 20 || rig.Drive.SectorReadCount(20) != 1) return null;
            secondRead = true;
            return second.Task;
        };
        var reading = rig.Read();
        await rig.Until(() => secondRead, "the second read to start");
        rig.RipCheck.Answer(RipLookupOutcome.Found);
        await rig.Until(() => rig.RipCheck.Compared.Count > 0, "the first audio to be compared");
        Assert.NotEqual(RipRig.Truth(0, Length), rig.RipCheck.Compared[0].Audio);
        rig.RipCheck.Verdicts[1] = new TrackVerdict(TrackVerdictKind.Matches, 3);

        second.SetResult();
        await rig.Until(() => rig.Drive.SectorReadCount(20) > 2, "the spot to be read again");
        await rig.Settle();
        late.SetResult();

        await rig.Finish(reading);
        await rig.Until(() => rig.ItemOf(1).Verdict is not null, "the verdict");
        Assert.Equal(new TrackVerdict(TrackVerdictKind.Matches, 3), rig.ItemOf(1).Verdict);
        Assert.Equal(RipRig.Truth(0, Length), rig.RipCheck.Compared.Last(c => c.Track == 1).Audio);
    }

    // @spec RIP-245
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_verdict_that_comes_after_the_reading_was_stopped_is_not_recorded(bool startOver)
    {
        var rig = Rig();
        var late = Held();
        rig.RipCheck.HoldVerdict = t => t == 1 ? late.Task : null;
        using var cancel = new CancellationTokenSource();
        if (startOver)
        {
            rig.Drive.FailSector(Length + 30, DriveFailureKind.MediaGone, toRead: 1);
            rig.Guard.Outcomes.Enqueue(PresenceOutcome.GaveUp);
        }
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => rig.RipCheck.Compared.Count > 0 && (reading.IsCompleted || (!startOver && Read(rig, 3 * Length - 1))), "it to be compared");
        cancel.Cancel();
        await rig.Until(() => reading.IsCompleted, "reading to stop");
        if (startOver)
        {
            rig.RipCheck.Outcome = null;
            await rig.ReadToEnd(rig.Context(ReadMode.StartOver));
        }

        late.SetResult();
        await rig.Settle();

        Assert.Null(rig.ItemOf(1).Verdict);
        Assert.DoesNotContain(rig.Events.Activities, a => a.Kind == ActivityKind.MatchedOtherRips);
    }

    // @spec RIP-241, RIP-243
    [Fact]
    public async Task A_comparison_that_fails_leaves_the_track_to_its_second_read()
    {
        var rig = Rig();
        rig.RipCheck.Hold = t => t == 1 && rig.Drive.SectorReadCount(20) == 1
            ? Task.FromException(new InvalidOperationException("broken"))
            : null;

        await rig.Finish(rig.Read());

        Assert.Equal(2, rig.ReadsCovering(20).Count);
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "track 1 to be placed");
        Assert.Equal(RipRig.Truth(0, Length), rig.Audio(1));
        Assert.True(rig.ItemOf(1).Checked);
    }
}
