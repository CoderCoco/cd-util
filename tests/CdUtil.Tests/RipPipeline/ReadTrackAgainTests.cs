using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Reading one track of a disc again, on its own.</summary>
public class ReadTrackAgainTests
{
    private const int First = 1300;
    private const int Second = 1300;

    private static readonly FlaggedRegion OldFlag = new(FlaggedRegionKind.Unchecked, 26, 26, false);
    private static readonly RecoveredRegion OldRecovered = new(52, 26);
    private static readonly HardToReadRegion OldHard = new(78, 26);

    private static DiscItem Marked(DiscItem item) => item with
    {
        ReadingAgain = new TrackReadAgain(item.RecoveredRegions, item.HardToReadRegions),
    };

    private static DiscItem Troubled => Item(2, ItemState.Placed, OldFlag) with
    {
        RecoveredRegions = new[] { OldRecovered },
        HardToReadRegions = new[] { OldHard },
    };

    /// <summary>A finished disc whose second track is to be read again.</summary>
    private static RipRig Asked(bool verify = false, int second = Second)
    {
        var rig = new RipRig().Tracks(First, second);
        rig.PutRecord(verify, Item(1, ItemState.Placed), Marked(Troubled));
        return rig;
    }

    private static FakeContext Again(RipRig rig) => rig.Context(ReadMode.TrackAgain);

    private static void AssertAsBefore(RipRig rig)
    {
        var item = rig.ItemOf(2);
        Assert.Equal(ItemState.Placed, item.State);
        Assert.Equal(new[] { OldFlag }, item.FlaggedRegions);
        Assert.Equal(new[] { OldRecovered }, item.RecoveredRegions);
        Assert.Equal(new[] { OldHard }, item.HardToReadRegions);
        Assert.Equal(Item(2, ItemState.Placed).LibraryFiles, item.LibraryFiles);
    }

    // @spec RIP-174
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reads_that_track_alone_from_its_start_under_the_discs_verify_mode_and_places_it(bool verify)
    {
        var rig = Asked(verify);

        await rig.ReadToEnd(Again(rig));

        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start >= First));
        Assert.Equal(verify ? 2 : 1, rig.Drive.SectorReadCount(First));
        Assert.Equal(Truth(First, Second), rig.Audio(2));
        var item = rig.ItemOf(2);
        Assert.Equal((ItemState.Placed, verify), (item.State, item.Checked));
        Assert.Empty(item.FlaggedRegions);
        Assert.Empty(item.RecoveredRegions);
        Assert.Empty(item.HardToReadRegions);
        Assert.Null(item.ReadingAgain);
        Assert.Equal(1, rig.Library.Placements(2, AudioFormat.Flac));
        Assert.Equal(1, rig.Library.Placements(2, AudioFormat.Mp3));
        Assert.DoesNotContain(rig.Library.Attempts, a => a.Track == 1);
        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
    }

    // @spec RIP-174
    [Fact]
    public async Task Reads_no_other_track_of_an_unfinished_disc()
    {
        var rig = new RipRig().Tracks(First, Second);
        rig.PutRecord(false, Item(1, ItemState.Pending), Marked(Troubled));

        await rig.Finish(rig.Read(Again(rig)));
        await rig.Until(() => rig.ItemOf(2).ReadingAgain is null, "track 2 to be placed");

        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start >= First));
        Assert.Equal(ItemState.Pending, rig.ItemOf(1).State);
    }

    // @spec RIP-175
    [Fact]
    public async Task Leaves_the_library_files_until_the_new_ones_are_placed()
    {
        var rig = Asked();
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start >= First + 520 ? hold.Task : null;

        var reading = rig.Read(Again(rig));
        await rig.Until(() => rig.ReadsCovering(First + 500).Count > 0, "track 2 to be part read");
        await rig.Settle();

        Assert.Empty(rig.Library.Attempts);
        Assert.Equal(Item(2, ItemState.Placed).LibraryFiles, rig.ItemOf(2).LibraryFiles);
        Assert.Equal(new[] { OldFlag }, rig.Regions(2));
        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec SES-183
    [Fact]
    public async Task Says_nothing_of_kept_files_when_the_track_was_read()
    {
        var rig = Asked();

        await rig.ReadToEnd(Again(rig));

        Assert.Empty(rig.Events.Of("GotNothing"));
    }

    // @spec RIP-176
    [Fact]
    public async Task A_track_of_which_nothing_can_be_read_is_left_as_it_was()
    {
        var rig = Asked(second: 52);
        for (var sector = First; sector < First + 52; sector++)
            rig.Drive.FailSector(sector, DriveFailureKind.Unreadable);

        await rig.ReadToEnd(Again(rig));

        AssertAsBefore(rig);
        Assert.Null(rig.ItemOf(2).ReadingAgain);
        Assert.Empty(rig.Library.Attempts);
        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
        // Session words the ending of the reading from this (SES-183).
        Assert.Equal(2, Assert.Single(rig.Events.Of("GotNothing")).Data);
    }

    // @spec RIP-176
    [Fact]
    public async Task A_track_whose_new_files_cannot_be_placed_keeps_its_recorded_state()
    {
        var rig = Asked();
        rig.Library.Failure = _ => LibraryErrorKind.Other;

        await rig.ReadToEnd(Again(rig));

        AssertAsBefore(rig);
        Assert.Null(rig.ItemOf(2).ReadingAgain);
    }

    private static async Task Interrupt(RipRig rig, ReadMode mode)
    {
        var never = new TaskCompletionSource();
        // Time passes as it reads, so that checkpoints fall due.
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(1);
        rig.Drive.Gate = (start, _) => start >= First + 520 ? never.Task : null;
        using var closing = new CancellationTokenSource();
        var reading = rig.Read(rig.Context(mode), closing.Token);
        await rig.Until(() => rig.ReadsCovering(First + 520).Count > 0 || rig.ReadsCovering(First + 500).Count > 0, "track 2 to be part read");
        await rig.Settle();
        closing.Cancel();
        try
        {
            await rig.Finish(reading);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // @spec RIP-177
    [Theory]
    [InlineData(ReadMode.TrackAgain, ItemState.Placed)]
    [InlineData(ReadMode.Normal, ItemState.Pending)]
    public async Task An_interrupted_read_continues_from_its_checkpoint_after_a_restart(ReadMode resume, ItemState other)
    {
        var rig = new RipRig().Tracks(First, Second);
        rig.PutRecord(false, Item(1, other), Marked(Troubled));
        await Interrupt(rig, ReadMode.TrackAgain);
        Assert.NotNull(rig.ItemOf(2).ReadingAgain);
        Assert.Equal(Item(2, ItemState.Placed).LibraryFiles, rig.ItemOf(2).LibraryFiles);

        var next = rig.Restart();
        await next.Pipeline.QueueUnplacedAsync(CancellationToken.None);
        await next.Settle();
        Assert.Empty(next.Library.Attempts);

        await next.Finish(next.Read(next.Context(resume)));
        await next.Until(() => next.ItemOf(2).ReadingAgain is null, "track 2 to be placed");

        Assert.DoesNotContain(next.Drive.Reads, r => r.Covers(First));
        Assert.Equal(Truth(First, Second), next.Audio(2));
        Assert.Equal(ItemState.Placed, next.ItemOf(2).State);
    }

    // @spec RIP-177
    [Fact]
    public async Task A_track_read_again_but_not_yet_placed_is_placed_after_a_restart()
    {
        var rig = Asked();
        rig.Library.Failure = _ => LibraryErrorKind.SaveGone;
        await rig.Finish(rig.Read(Again(rig)));
        await rig.Until(() => rig.Library.Attempts.Count > 0, "a placing to be held");
        await rig.Settle();
        Assert.Equal(new[] { OldFlag }, rig.Regions(2));

        var next = rig.Restart();
        await next.Pipeline.QueueUnplacedAsync(CancellationToken.None);
        await next.Until(() => next.ItemOf(2).ReadingAgain is null, "track 2 to be placed");

        Assert.Empty(next.Drive.Reads);
        Assert.Equal(Truth(First, Second), next.Audio(2));
        Assert.Empty(next.Regions(2));
        Assert.Empty(next.Fs.FilesUnder(DiscFolder));
    }

    // @spec RIP-177
    [Fact]
    public async Task A_new_request_does_not_continue_working_files_left_from_an_earlier_one()
    {
        var rig = Asked();
        await Interrupt(rig, ReadMode.TrackAgain);
        var next = rig.Restart();
        next.PutRecord(false, Item(1, ItemState.Placed), Marked(Troubled));

        await next.ReadToEnd(Again(next));

        Assert.Equal(1, next.Drive.SectorReadCount(First));
        Assert.Equal(Truth(First, Second), next.Audio(2));
    }

    // @spec RIP-175
    [Fact]
    public async Task A_track_still_waiting_to_be_placed_keeps_the_new_read()
    {
        var rig = new RipRig().Tracks(First, Second);
        rig.PutRecord(false, Item(1, ItemState.Placed), Marked(Item(2, ItemState.Read)));
        rig.Fs.Seed(Pcm(2), new byte[Second * Sector]);

        await rig.ReadToEnd(Again(rig));
        await rig.Settle();

        Assert.Equal(Truth(First, Second), rig.Audio(2));
        Assert.Equal(ItemState.Placed, rig.ItemOf(2).State);
        Assert.Empty(rig.Fs.FilesUnder(DiscFolder));
    }

    // @spec RIP-123, RIP-177
    [Fact]
    public async Task Ripping_the_disc_again_takes_the_place_of_an_interrupted_reading_again()
    {
        var rig = Asked();

        await rig.ReadToEnd(rig.Context(ReadMode.RipAgain));
        await rig.Until(() => rig.ItemOf(2).ReadingAgain is null && rig.Library.Placements(2, AudioFormat.Mp3) == 1, "track 2 to be placed");

        Assert.Empty(rig.Regions(2));
    }
}
