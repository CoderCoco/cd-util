using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Reading again a disc that already has library files.</summary>
public class RereadTests
{
    private static readonly FlaggedRegion Old = new(FlaggedRegionKind.Unchecked, 26, 26, false);

    /// <summary>A finished disc whose second track is flagged.</summary>
    private static RipRig Finished(bool verify, params FlaggedRegion[] regions)
    {
        var rig = new RipRig().Tracks(1300, 1300);
        rig.PutRecord(verify, Item(1, ItemState.Placed), Item(2, ItemState.Placed, regions.Length == 0 ? new[] { Old } : regions));
        return rig;
    }

    private static void AssertUnchanged(RipRig rig, params FlaggedRegion[] regions)
    {
        Assert.Equal(regions, rig.Regions(2));
        Assert.Equal(Item(2, ItemState.Placed).LibraryFiles, rig.ItemOf(2).LibraryFiles);
    }

    // @spec RIP-120
    [Theory]
    [InlineData(ReadMode.RipAgain)]
    [InlineData(ReadMode.TryThoseAgain)]
    public async Task Leaves_library_files_and_regions_alone_while_reading_again(ReadMode mode)
    {
        var rig = Finished(verify: false);
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start >= 1300 + 520 ? hold.Task : null;

        var reading = rig.Read(rig.Context(mode));
        await rig.Until(() => rig.ReadsCovering(1300 + 500).Count > 0, "track 2 to be part read");
        await rig.Settle();

        AssertUnchanged(rig, Old);
        Assert.DoesNotContain(rig.Library.Attempts, a => a.Track == 2);
        Assert.NotEmpty(rig.Fs.FilesUnder(DiscFolder));
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-120
    [Fact]
    public async Task Reads_into_a_candidate_separate_from_a_tracks_kept_working_audio()
    {
        var rig = new RipRig().Tracks(1300);
        rig.PutRecord(false, Item(1, ItemState.Failed) with
        {
            LibraryFiles = new[] { new LibraryFile(LibraryTree.Mp3, FakeLibrary.PathFor(1, AudioFormat.Mp3)) },
        });
        var kept = Enumerable.Repeat((byte)7, 1300 * Sector).ToArray();
        rig.Fs.Seed(Pcm(1), kept);
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start >= 520 ? hold.Task : null;

        var reading = rig.Read(rig.Context(ReadMode.RipAgain));
        await rig.Until(() => rig.ReadsCovering(500).Count > 0, "the track to be part read");
        await rig.Settle();

        Assert.Equal(kept, rig.Fs.ReadAllBytes(Pcm(1)));
        Assert.Contains(rig.Fs.FilesUnder(DiscFolder), p => !string.Equals(p, Pcm(1), StringComparison.OrdinalIgnoreCase));
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-121
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reads_only_the_flagged_tracks_and_reads_them_twice(bool discVerify)
    {
        var rig = Finished(discVerify);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));

        Assert.All(Enumerable.Range(0, 1300), s => Assert.Equal(0, rig.Drive.SectorReadCount(s)));
        Assert.All(Enumerable.Range(1300, 1300), s => Assert.Equal(2, rig.Drive.SectorReadCount(s)));
    }

    // @spec RIP-122
    [Fact]
    public async Task Replaces_files_and_regions_when_the_candidate_has_less_flagged()
    {
        var rig = Finished(verify: true);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));
        await rig.Until(() => rig.Regions(2).Count == 0, "the regions to be replaced");

        Assert.Equal(1, rig.Library.Placements(2, AudioFormat.Mp3));
        Assert.Equal(1, rig.Library.Placements(2, AudioFormat.Flac));
        Assert.Equal(Truth(1300, 1300), rig.Audio(2));
        Assert.True(rig.ItemOf(2).Checked);
    }

    // @spec RIP-122
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Discards_a_candidate_whose_flagged_length_is_not_less(int badSectorsNow)
    {
        var old = new FlaggedRegion(FlaggedRegionKind.Unreadable, 620, 1, false);
        var rig = Finished(true, old);
        for (var i = 0; i < badSectorsNow; i++) rig.Drive.FailSector(1300 + 620 + i, DriveFailureKind.Unreadable);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));
        await rig.Settle();

        Assert.NotEmpty(rig.Drive.Reads);
        Assert.Empty(rig.Library.Attempts);
        AssertUnchanged(rig, old);
        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
    }

    // @spec RIP-123
    [Fact]
    public async Task Ripping_again_replaces_each_track_only_once_its_candidate_is_encoded_and_placed()
    {
        var rig = Finished(verify: false);
        var hold = new TaskCompletionSource();
        rig.Library.Gate = _ => hold.Task;

        await rig.Finish(rig.Read(rig.Context(ReadMode.RipAgain)));
        await rig.Settle();
        AssertUnchanged(rig, Old);

        hold.SetResult();
        await rig.Until(() => rig.Regions(2).Count == 0, "the regions to be replaced");
        foreach (var track in new[] { 1, 2 })
        {
            Assert.Equal(1, rig.Library.Placements(track, AudioFormat.Mp3));
            Assert.Equal(1, rig.Library.Placements(track, AudioFormat.Flac));
        }
        Assert.Equal(Truth(1300, 1300), rig.Audio(2));
    }

    // @spec RIP-124
    [Theory]
    [InlineData(PresenceOutcome.Superseded)]
    [InlineData(PresenceOutcome.GaveUp)]
    [InlineData(PresenceOutcome.Cancelled)]
    public async Task Deletes_candidates_when_the_guard_stops_a_re_read(PresenceOutcome outcome)
    {
        var rig = Finished(verify: false);
        rig.Drive.FailSector(1300 + 620, DriveFailureKind.DriveGone);
        rig.Guard.Outcomes.Enqueue(outcome);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));
        await rig.Settle();

        Assert.Single(rig.Guard.Waits);
        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
        Assert.Empty(rig.Library.Attempts);
        AssertUnchanged(rig, Old);
    }

    // @spec RIP-124
    [Fact]
    public async Task Deletes_candidates_when_the_app_closes_during_a_re_read()
    {
        var rig = Finished(verify: false);
        var never = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start >= 1300 + 520 ? never.Task : null;
        using var closing = new CancellationTokenSource();

        var reading = rig.Read(rig.Context(ReadMode.TryThoseAgain), closing.Token);
        await rig.Until(() => rig.ReadsCovering(1300 + 500).Count > 0, "track 2 to be part read");
        closing.Cancel();
        try
        {
            await rig.Finish(reading);
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
        AssertUnchanged(rig, Old);
    }
}
