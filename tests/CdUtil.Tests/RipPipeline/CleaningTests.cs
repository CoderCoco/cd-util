using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline;

public class CleaningTests
{
    private const int Chunk = RipRig.Chunk;
    private const int Length = 4 * Chunk;

    private static RipRig Rig(int tracks = 3, bool compare = false)
        => new RipRig { Compare = compare, AsksToClean = true }.Insert(true, Enumerable.Repeat(Length, tracks).ToArray());

    private static CleaningAsk? Ask(RipRig rig) => rig.Record.Get(RipRig.Disc)!.Cleaning;

    private static int ReadsOfTrack(RipRig rig, int track) => rig.ReadsCovering((track - 1) * Length + Chunk).Count;

    // @spec RIP-220, RIP-222
    [Fact]
    public async Task A_disc_with_audio_that_would_not_read_is_set_aside_once_every_track_is_saved()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);

        var result = await rig.Finish(rig.Read());

        Assert.Equal(PartReadEnd.SetAsideToClean, result.End);
        Assert.Equal(new[] { 2 }, Ask(rig)!.Unreadable);
        Assert.True(Ask(rig)!.Answered);
        // Every track was read once, and none a second time.
        Assert.Equal(1, ReadsOfTrack(rig, 3));
    }

    // @spec RIP-222
    [Fact]
    public async Task The_cleaned_disc_has_its_damaged_tracks_read_afresh_and_is_not_asked_about_again()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        await rig.Finish(rig.Read());
        rig.Drive.ClearRules();
        var third = ReadsOfTrack(rig, 1);

        await rig.ReadToEnd();

        Assert.Empty(rig.Regions(2));
        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));
        // Track 1 had nothing wrong: it only got its second read.
        Assert.Equal(third + 1, ReadsOfTrack(rig, 1));
    }

    // @spec RIP-252
    [Fact]
    public async Task A_save_of_the_dirty_read_finishing_late_does_not_lose_the_clean_one()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        var placing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Library.Gate = request =>
        {
            if (request.TrackNumber != 2 || request.Format != AudioFormat.Mp3 || placing.Task.IsCompleted) return null;
            placing.SetResult();
            return release.Task;
        };
        await rig.Finish(rig.Read());
        await rig.Finish(placing.Task);
        rig.Drive.ClearRules();
        var reads = ReadsOfTrack(rig, 2);

        var context = rig.Context();
        var reading = rig.Read(context);
        await rig.Settle();
        // The track is not read again while its old audio is still being saved.
        Assert.Equal(reads, ReadsOfTrack(rig, 2));
        release.SetResult();
        await rig.Finish(reading);
        await rig.Until(() => context.PartCompleteReports > 0, "part complete");

        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));
    }

    // @spec RIP-252
    [Fact]
    public async Task A_dirty_read_still_waiting_for_the_save_folder_does_not_hold_up_the_clean_one()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        rig.Library.Failure = _ => LibraryErrorKind.SaveGone;
        await rig.Finish(rig.Read());
        await rig.Settle();
        rig.Drive.ClearRules();
        rig.Library.Failure = null;

        var context = rig.Context();
        await rig.Finish(rig.Read(context));
        // The folder comes back only now, after the disc was read without waiting for it.
        rig.Library.RaiseReachable(RipRig.Save);
        await rig.Until(() => context.PartCompleteReports > 0, "part complete");

        Assert.Equal(RipRig.Truth(Length, Length), rig.Audio(2));
    }

    // @spec RIP-223
    [Fact]
    public async Task A_new_read_that_loses_more_of_a_track_is_dropped_for_the_earlier_one()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        await rig.Finish(rig.Read());
        rig.Drive.ClearRules();
        for (var s = Length; s < 2 * Length; s++) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // All but the chunk that would not read the first time is as it was then.
        Assert.Equal(RipRig.Truth(Length, Length)[(2 * Chunk * RipRig.Sector)..], rig.Audio(2)[(2 * Chunk * RipRig.Sector)..]);
    }

    // @spec RIP-218, RIP-220
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    public async Task Tracks_that_differ_ask_for_cleaning_only_beside_tracks_that_match(int differing, bool asks)
    {
        var rig = Rig(compare: true);
        foreach (var t in new[] { 1, 2, 3 })
        {
            rig.RipCheck.Verdicts[t] = t <= differing
                ? new TrackVerdict(TrackVerdictKind.Differs)
                : new TrackVerdict(TrackVerdictKind.Matches, 5);
        }

        var result = await rig.Finish(rig.Read());

        Assert.Equal(asks ? PartReadEnd.SetAsideToClean : PartReadEnd.PartRead, result.End);
    }

    // @spec RIP-219
    [Fact]
    public async Task A_struggling_first_read_offers_the_cleaning_before_it_ends()
    {
        var rig = Rig();
        foreach (var track in new[] { 0, 1, 2 }) rig.Drive.FailSector(track * Length + 1, DriveFailureKind.Unreadable);
        var offersBeforeTheLastChunk = 0;

        var result = await rig.Finish(rig.Read());

        offersBeforeTheLastChunk = rig.Events.CleaningOffers.Count;
        Assert.Equal(1, offersBeforeTheLastChunk);
        Assert.Equal(PartReadEnd.SetAsideToClean, result.End);
    }

    // @spec RIP-219
    [Fact]
    public async Task One_bad_place_is_not_struggling()
    {
        var rig = Rig();
        rig.Drive.FailSector(1, DriveFailureKind.Unreadable);

        await rig.Finish(rig.Read());

        Assert.Empty(rig.Events.CleaningOffers);
    }

    // @spec RIP-221
    [Fact]
    public async Task A_disc_whose_request_was_turned_down_is_read_to_the_end()
    {
        var rig = Rig();
        rig.Drive.FailSector(Length + 1, DriveFailureKind.Unreadable);
        await rig.Record.UpdateAsync(
            RipRig.Disc, e => e with { Cleaning = new CleaningAsk(true, Array.Empty<int>(), Array.Empty<int>()) },
            CancellationToken.None);

        var result = await rig.ReadToEnd();

        Assert.Equal(PartReadEnd.PartRead, result.End);
    }
}
