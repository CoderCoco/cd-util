using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

public class RipCheckTests
{
    private const int Length = 40;

    private static RipRig Rig(bool verify = true, int tracks = 3, bool compare = true)
    {
        var rig = new RipRig { Compare = compare };
        return rig.Insert(verify, Enumerable.Repeat(Length, tracks).ToArray());
    }

    private static TrackVerdict Matches(int rips) => new(TrackVerdictKind.Matches, rips);

    private static readonly TrackVerdict Differs = new(TrackVerdictKind.Differs);
    private static readonly TrackVerdict CannotCompare = new(TrackVerdictKind.CannotCompare);

    private static TrackVerdict? VerdictOf(RipRig rig, int track) => rig.ItemOf(track).Verdict;

    private static bool[] Pcms(RipRig rig, params int[] tracks) => tracks.Select(t => rig.Fs.FileExists(RipRig.Pcm(t))).ToArray();

    private static List<Activity> Matched(RipRig rig)
        => rig.Events.Activities.Where(a => a.Kind == ActivityKind.MatchedOtherRips).ToList();

    // @spec RIP-184
    [Fact]
    public async Task Reading_is_not_held_up_by_the_lookup()
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;

        await rig.ReadToEnd();

        Assert.Equal(1, rig.RipCheck.LookUps);
        Assert.Null(rig.Record.Get(RipRig.Disc)!.RipLookup);
        Assert.Equal(2, rig.ReadsCovering(0).Count);
    }

    // @spec RIP-184
    [Fact]
    public async Task With_comparing_off_the_disc_is_not_looked_up()
    {
        var rig = Rig(compare: false);

        await rig.ReadToEnd();

        Assert.Equal(0, rig.RipCheck.LookUps);
        Assert.All(new[] { 1, 2, 3 }, t => Assert.Null(VerdictOf(rig, t)));
        Assert.Equal(new[] { false, false, false }, Pcms(rig, 1, 2, 3));
    }

    // @spec REC-072
    [Fact]
    public async Task A_found_lookup_leaves_the_count_of_its_rips_in_the_record()
    {
        var rig = Rig();
        rig.RipCheck.Entries = new[]
        {
            new RipEntry(12, 1, 5880, new uint[] { 1, 2, 3 }),
            new RipEntry(11, 2, 5880, new uint[] { 4, 5, 6 }),
        };

        await rig.ReadToEnd();

        Assert.Equal(23, rig.Record.Get(RipRig.Disc)!.RipLookupRips);
    }

    // @spec RIP-185, RIP-186
    [Fact]
    public async Task Tracks_that_match_two_rips_are_read_once()
    {
        var rig = Rig();
        rig.RipCheck.Verdicts[1] = Matches(2);

        await rig.ReadToEnd();

        // Every sector once: the ten read ahead of the next track are that track's first ten. Only
        // the disc's ends, which no checksum covers, are read again.
        Assert.All(Enumerable.Range(10, 3 * Length - 22), s => Assert.Single(rig.ReadsCovering(s)));
        Assert.All(new[] { 1, 2, 3 }, t => Assert.True(rig.ItemOf(t).Checked));
        Assert.Equal(Matches(2), VerdictOf(rig, 1));
        Assert.Equal(Matches(12), VerdictOf(rig, 2));
        Assert.Equal(new (int?, int?)[] { (1, 2), (2, 12), (3, 12) }, Matched(rig).Select(a => (a.TrackNumber, a.Rips)));
        foreach (var t in new[] { 1, 2, 3 })
            Assert.Equal(RipRig.Truth((t - 1) * Length, Length), rig.Audio(t));
        Assert.Equal(new[] { false, false, false }, Pcms(rig, 1, 2, 3));
        Assert.Equal(RipLookupOutcome.Found, rig.Record.Get(RipRig.Disc)!.RipLookup!.Outcome);
    }

    // @spec RIP-185
    [Fact]
    public async Task The_track_compared_after_its_first_pass_has_ten_sectors_of_the_next()
    {
        var rig = Rig();

        await rig.ReadToEnd();

        var first = rig.Drive.Reads.TakeWhile(r => !r.Covers(2 * Length)).ToList();
        Assert.Contains(first, r => r.Covers(Length + 9));
        // Track 2's first pass carries on after what was read ahead.
        Assert.Single(rig.ReadsCovering(Length + 9));
        Assert.Single(rig.ReadsCovering(Length + 10));
    }

    // @spec RIP-226
    [Fact]
    public async Task Finding_the_audio_of_a_long_track_asks_no_more_of_its_files_than_a_short_one()
    {
        async Task<int> CostAsync(int length)
        {
            var rig = new RipRig { Compare = true }.Insert(true, length, length, length);
            rig.RipCheck.Counting = () => rig.Fs.ExistsAsked;
            await rig.ReadToEnd();
            return rig.RipCheck.Costs.Max();
        }

        Assert.Equal(await CostAsync(Length), await CostAsync(20 * Length));
    }

    // @spec RIP-186, RIP-187
    [Theory]
    [InlineData(TrackVerdictKind.Matches, 1)]
    [InlineData(TrackVerdictKind.Differs, 0)]
    [InlineData(TrackVerdictKind.CannotCompare, 0)]
    public async Task A_track_not_matched_by_two_rips_gets_its_second_pass_and_the_verdict(TrackVerdictKind kind, int rips)
    {
        var rig = Rig();
        var verdict = new TrackVerdict(kind, rips);
        rig.RipCheck.Verdicts[1] = verdict;

        await rig.ReadToEnd();

        Assert.Equal(2, rig.ReadsCovering(0).Count);
        Assert.Equal(verdict, VerdictOf(rig, 1));
        Assert.True(rig.ItemOf(1).Checked);
        Assert.DoesNotContain(Matched(rig), a => a.TrackNumber == 1);
        // Compared after the first read; with no offset shown by then, again when a later track has
        // shown one.
        Assert.True(rig.RipCheck.Compared.Count(c => c.Track == 1) >= (kind == TrackVerdictKind.Matches ? 1 : 2));
    }

    // @spec RIP-187, RIP-189
    [Fact]
    public async Task A_track_is_said_to_differ_once_a_later_one_has_matched()
    {
        var rig = Rig();
        rig.RipCheck.Verdicts[1] = Differs;

        await rig.ReadToEnd();

        Assert.Equal(Differs, VerdictOf(rig, 1));
        Assert.Equal(new[] { false, false, false }, Pcms(rig, 1, 2, 3));
    }

    // @spec RIP-185
    [Fact]
    public async Task A_first_pass_with_silence_in_it_is_not_compared()
    {
        var rig = Rig(tracks: 2);
        rig.Drive.FailSector(5, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Single(rig.RipCheck.Compared, c => c.Track == 1);
        Assert.DoesNotContain(Matched(rig), a => a.TrackNumber == 1);
    }

    // @spec RIP-185, RIP-187
    [Fact]
    public async Task With_verify_off_each_track_is_compared_once_when_read()
    {
        var rig = Rig(verify: false);
        rig.RipCheck.Verdicts[2] = Differs;

        await rig.ReadToEnd();

        Assert.Equal(new[] { 1, 2, 3 }, rig.RipCheck.Compared.Select(c => c.Track));
        Assert.Equal(Differs, VerdictOf(rig, 2));
        Assert.Empty(Matched(rig));
        // A track two rips agree with is checked however it was read.
        Assert.Equal(new[] { true, false, true }, new[] { 1, 2, 3 }.Select(t => rig.ItemOf(t).Checked));
    }

    // @spec RIP-187
    [Fact]
    public async Task A_track_whose_neighbour_cannot_be_read_cannot_be_compared()
    {
        var rig = Rig(tracks: 2);
        for (var s = Length; s < 2 * Length; s++) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(ItemState.Unreadable, rig.ItemOf(2).State);
        Assert.NotEqual(ItemState.Unreadable, rig.ItemOf(1).State);
        // Silence stored for part of a track is compared as it stands; with no audio at all there is none.
        Assert.Equal(CannotCompare, VerdictOf(rig, 1));
        Assert.Equal(new[] { false }, Pcms(rig, 1));
    }

    // @spec RIP-188, RIP-189
    [Fact]
    public async Task Tracks_read_before_the_outcome_keep_their_audio_and_are_compared_when_it_arrives()
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;

        await rig.ReadToEnd();

        Assert.Empty(rig.RipCheck.Compared);
        Assert.Equal(new[] { true, true, true }, Pcms(rig, 1, 2, 3));
        Assert.All(Enumerable.Range(0, 3 * Length), s => Assert.Equal(2, rig.ReadsCovering(s).Count));
        rig.RipCheck.Answer(RipLookupOutcome.Found);
        await rig.Until(() => !Pcms(rig, 1, 2, 3).Contains(true), "the working audio to go");

        Assert.All(new[] { 1, 2, 3 }, t => Assert.Equal(Matches(12), VerdictOf(rig, t)));
        Assert.Equal(RipRig.Truth(0, Length), rig.RipCheck.Compared.First(c => c.Track == 1).Audio);
        Assert.NotEmpty(rig.Events.Of("RipCheckChanged"));
    }

    // @spec RIP-189
    [Theory]
    [InlineData(RipLookupOutcome.NotInDatabase)]
    [InlineData(RipLookupOutcome.NoAnswer)]
    public async Task A_lookup_that_ends_without_entries_lets_the_working_audio_go(RipLookupOutcome outcome)
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;
        await rig.ReadToEnd();

        rig.RipCheck.Answer(outcome);
        await rig.Until(() => !Pcms(rig, 1, 2, 3).Contains(true), "the working audio to go");

        Assert.All(new[] { 1, 2, 3 }, t => Assert.Equal(CannotCompare, VerdictOf(rig, t)));
        Assert.Empty(rig.RipCheck.Compared);
        Assert.Equal(outcome, rig.Record.Get(RipRig.Disc)!.RipLookup!.Outcome);
        await rig.Until(() => !rig.Fs.DirectoryExists(RipRig.DiscFolder), "the working folder to go");
    }

    // @spec RIP-189
    [Fact]
    public async Task Working_audio_is_kept_while_the_disc_is_still_being_read()
    {
        var rig = Rig();
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, count) => start + count > 2 * Length + 30 ? hold.Task : null;
        var reading = rig.Read();

        await rig.Until(() => rig.Library.Files.ContainsKey((2, AudioFormat.Mp3)), "track 2 to be placed");
        await rig.Until(() => VerdictOf(rig, 2) is not null, "track 2 to be compared");
        await rig.Settle();

        // Repair works on the whole disc, so nothing goes while it is being read.
        Assert.True(rig.Fs.FileExists(RipRig.Pcm(1)));
        Assert.True(rig.Fs.FileExists(RipRig.Pcm(2)));

        hold.SetResult();
        await rig.Finish(reading);
        await rig.Until(() => !Pcms(rig, 1, 2, 3).Contains(true), "the working audio to go");
    }

    // @spec RIP-184, RIP-188, RIP-189, RIP-190
    [Fact]
    public async Task After_a_restart_the_tracks_left_uncompared_are_compared()
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;
        await rig.ReadToEnd();

        var next = rig.Restart();
        await next.Pipeline.QueueUnplacedAsync(CancellationToken.None);

        await next.Until(() => new[] { 1, 2, 3 }.All(t => VerdictOf(next, t) is not null), "verdicts");
        await next.Until(() => !Pcms(next, 1, 2, 3).Contains(true), "the working audio to go");
        Assert.Equal(1, next.RipCheck.LookUps);
    }

    // @spec RIP-184, RIP-187
    [Fact]
    public async Task A_disc_started_over_is_looked_up_again_and_its_verdicts_go()
    {
        var rig = Rig();
        rig.RipCheck.Verdicts[1] = Differs;
        await rig.ReadToEnd();
        rig.RipCheck.Outcome = null;

        await rig.ReadToEnd(rig.Context(ReadMode.StartOver));

        Assert.Equal(2, rig.RipCheck.LookUps);
        Assert.Null(VerdictOf(rig, 1));
        Assert.Null(rig.Record.Get(RipRig.Disc)!.RipLookup);
    }

    // @spec RIP-187
    [Fact]
    public async Task A_track_read_again_is_compared_with_its_neighbours_read_for_it()
    {
        var rig = Rig();
        rig.RipCheck.Verdicts[2] = Differs;
        await rig.ReadToEnd();
        rig.RipCheck.Verdicts[2] = Matches(3);
        await rig.Record.UpdateAsync(RipRig.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 2
                    ? i with { ReadingAgain = new TrackReadAgain(i.RecoveredRegions, i.HardToReadRegions) }
                    : i).ToList(),
            }).ToList(),
        }, CancellationToken.None);
        var before = rig.Drive.Reads.Count;

        await rig.Finish(rig.Read(rig.Context(ReadMode.TrackAgain)));
        await rig.Until(() => rig.ItemOf(2).ReadingAgain is null, "the new files to be placed");

        Assert.Equal(Matches(3), VerdictOf(rig, 2));
        // One pass, since it matched, and ten sectors either side.
        Assert.Equal(Length + 20, rig.Drive.Reads.Skip(before).Sum(r => r.Count));
        await rig.Until(() => !rig.Fs.DirectoryExists(RipRig.DiscFolder), "the working folder to go");
    }

    // @spec RIP-184
    [Fact]
    public async Task A_cancelled_reading_cancels_its_lookup()
    {
        var rig = Rig();
        rig.RipCheck.Outcome = null;
        var hold = new TaskCompletionSource();
        var asked = false;
        rig.Drive.Gate = (_, _) =>
        {
            asked = true;
            return hold.Task;
        };
        using var cancel = new CancellationTokenSource();
        var reading = rig.Read(cancellationToken: cancel.Token);
        await rig.Until(() => asked, "reading to start");

        cancel.Cancel();

        await rig.Until(() => reading.IsCompleted, "reading to stop");
        Assert.True(rig.RipCheck.LookUpToken.IsCancellationRequested);
    }
}
