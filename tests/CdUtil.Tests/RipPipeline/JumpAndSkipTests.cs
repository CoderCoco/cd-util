using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Jumping ahead in the track being read, and skipping the rest of it.</summary>
public class JumpAndSkipTests
{
    private const int Long = 2000;
    private const int At = 520;
    private const int After = At + Chunk;
    private const int Jump = 375;

    /// <summary>Asks, once, during the given read of the given starting sector.</summary>
    private static Func<Task> AskDuring(RipRig rig, int sector, PassRequest what, int track = 1, int read = 1, int times = 1)
    {
        var seen = 0;
        var asked = Task.CompletedTask;
        rig.Drive.BeforeRead = (start, _) =>
        {
            if (start != sector || ++seen != read) return;
            for (var i = 0; i < times; i++) asked = rig.Pipeline.PassAsync(Disc, track, what);
        };
        return () => asked;
    }

    private static int[] Range(int start, int length) => Enumerable.Range(start, length).ToArray();

    private static (FlaggedRegionKind, int, int, bool) Shape(FlaggedRegion r) => (r.Kind, r.StartSector, r.LengthSectors, r.Stalled);

    // @spec RIP-284, RIP-287
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_jump_in_the_first_read_leaves_silence_from_the_end_of_the_read_in_hand(int times)
    {
        var rig = new RipRig().Insert(verify: false, Long);
        var asked = AskDuring(rig, At, PassRequest.Jump, times: times);

        await rig.ReadToEnd();

        await rig.Finish(asked());
        var jumped = Range(After, times * Jump);
        Assert.Equal(Truth(0, Long, jumped), rig.Audio(1));
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Start < After + times * Jump && r.End > After);
        Assert.Equal((FlaggedRegionKind.Unreadable, After, times * Jump, true), Shape(Assert.Single(rig.Regions(1))));
        Assert.False(rig.ItemOf(1).Skipped);
    }

    // @spec RIP-286
    [Fact]
    public async Task A_request_naming_a_track_not_being_read_does_nothing()
    {
        var rig = new RipRig().Insert(verify: false, Long, Long);
        AskDuring(rig, At, PassRequest.Skip, track: 2);

        await rig.ReadToEnd();

        Assert.Empty(rig.Regions(1));
        Assert.Empty(rig.Regions(2));
        await rig.Finish(rig.Pipeline.PassAsync(Disc, 1, PassRequest.Skip));
    }

    // @spec RIP-291, RIP-294
    [Fact]
    public async Task A_skip_in_the_first_read_saves_the_track_with_silence_and_reads_it_no_more()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        AskDuring(rig, At, PassRequest.Skip);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, Long, Range(After, Long - After)), rig.Audio(1));
        Assert.All(rig.Drive.Reads, r => Assert.True(r.End <= After));
        Assert.Single(rig.ReadsCovering(0));
        Assert.Equal((FlaggedRegionKind.Unreadable, After, Long - After, true), Shape(Assert.Single(rig.Regions(1))));
        Assert.Equal((ItemState.Placed, true), (rig.ItemOf(1).State, rig.ItemOf(1).Skipped));
    }

    // @spec RIP-292
    [Fact]
    public async Task A_skip_before_any_audio_was_read_places_no_file()
    {
        var rig = new RipRig().Insert(verify: false, Long);
        rig.Drive.FailSector(0, DriveFailureKind.Unreadable);
        AskDuring(rig, 0, PassRequest.Skip);

        await rig.ReadToEnd();

        Assert.Equal((ItemState.Unreadable, true), (rig.ItemOf(1).State, rig.ItemOf(1).Skipped));
        Assert.False(rig.Library.Files.ContainsKey((1, AudioFormat.Flac)));
    }

    // @spec RIP-288, RIP-290
    [Fact]
    public async Task A_jump_in_the_second_read_keeps_the_audio_and_marks_it_not_checked()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        AskDuring(rig, At, PassRequest.Jump, read: 2);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Single(rig.ReadsCovering(After));
        Assert.Equal((FlaggedRegionKind.Unchecked, After, Jump, true), Shape(Assert.Single(rig.Regions(1))));
    }

    // @spec RIP-293
    [Fact]
    public async Task A_skip_in_the_second_read_keeps_the_audio_and_reads_no_more()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        AskDuring(rig, At, PassRequest.Skip, read: 2);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, Long), rig.Audio(1));
        Assert.Single(rig.ReadsCovering(Long - 1));
        Assert.Equal((FlaggedRegionKind.Unchecked, After, Jump, true), Shape(Assert.Single(rig.Regions(1))));
        Assert.True(rig.ItemOf(1).Skipped);
    }

    // @spec RIP-289, RIP-293
    [Fact]
    public async Task A_skip_while_spots_are_read_again_gives_them_up()
    {
        var rig = new RipRig().Insert(verify: true, Long);
        rig.Drive.VarySector(540);
        var asked = Task.CompletedTask;
        var during = 0;
        rig.Drive.BeforeRead = (start, count) =>
        {
            if (540 < start || 540 >= start + count || rig.Drive.Reads.Count(r => r.Covers(540)) < 3 || during > 0) return;
            during = rig.Drive.Reads.Count(r => r.Covers(540));
            asked = rig.Pipeline.PassAsync(Disc, 1, PassRequest.Skip);
        };

        await rig.ReadToEnd();

        await rig.Finish(asked);
        Assert.True(during > 0);
        Assert.Equal(during + 1, rig.ReadsCovering(540).Count);
        Assert.Contains(rig.Regions(1), r => r.StartSector <= 540 && 540 < r.StartSector + r.LengthSectors);
        Assert.True(rig.ItemOf(1).Skipped);
    }

    // @spec RIP-298
    [Fact]
    public async Task A_skipped_track_does_not_set_the_disc_aside_to_be_cleaned()
    {
        const int length = 4 * Chunk;
        var rig = new RipRig { AsksToClean = true }.Insert(true, length, length);
        rig.Drive.FailSector(length, DriveFailureKind.Unreadable);
        AskDuring(rig, length, PassRequest.Skip, track: 2);

        var result = await rig.Finish(rig.Read());

        Assert.NotEqual(PartReadEnd.SetAsideToClean, result.End);
        Assert.Null(rig.Record.Get(Disc)!.Cleaning);
    }

    // @spec RIP-285
    [Fact]
    public async Task Jumps_asked_for_while_the_drive_is_not_answering_are_added_up_and_made_before_it_is_asked_again()
    {
        var rig = new RipRig().Insert(verify: false, Long);
        rig.Drive.FailSector(At, DriveFailureKind.Unresponsive, toRead: 1);
        AskDuring(rig, At, PassRequest.Jump, times: 2);

        await rig.ReadToEnd();

        Assert.Single(rig.ReadsCovering(At));
        Assert.Equal(Truth(0, Long, Range(At, 2 * Jump)), rig.Audio(1));
    }

    // @spec RIP-295
    [Fact]
    public async Task A_skipped_retry_after_cleaning_keeps_the_earlier_read_where_that_lost_less()
    {
        const int length = 4 * Chunk;
        var rig = new RipRig { AsksToClean = true }.Insert(true, length, length);
        rig.Drive.FailSector(length + 1, DriveFailureKind.Unreadable);
        await rig.Finish(rig.Read());
        rig.Drive.ClearRules();
        AskDuring(rig, length, PassRequest.Skip, track: 2);

        await rig.ReadToEnd();

        // The earlier read lost one chunk; the skipped one would have lost all but one.
        Assert.Equal(Truth(length, length, Range(length, Chunk)), rig.Audio(2));
        Assert.True(rig.ItemOf(2).Skipped);
    }

    private static readonly FlaggedRegion OldFlag = new(FlaggedRegionKind.Unchecked, 26, 26, false);

    /// <summary>A finished disc whose second track is to be read again.</summary>
    private static RipRig Again()
    {
        var rig = new RipRig().Tracks(Long, Long);
        rig.PutRecord(false, Item(1, ItemState.Placed), Item(2, ItemState.Placed, OldFlag) with
        {
            ReadingAgain = new TrackReadAgain(Array.Empty<RecoveredRegion>(), Array.Empty<HardToReadRegion>()),
        });
        return rig;
    }

    // @spec RIP-296, RIP-297
    [Theory]
    [InlineData(PassRequest.Skip)]
    [InlineData(PassRequest.Jump)]
    public async Task A_track_read_again_keeps_its_files_when_skipped_or_jumped_into_worse(PassRequest what)
    {
        var rig = Again();
        AskDuring(rig, Long + At, what, track: 2);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TrackAgain)));
        await rig.Until(() => rig.ItemOf(2).ReadingAgain is null, "track 2 to be done with");

        Assert.Equal(new[] { OldFlag }, rig.Regions(2));
        Assert.Equal(Item(2, ItemState.Placed).LibraryFiles, rig.ItemOf(2).LibraryFiles);
        Assert.False(rig.ItemOf(2).Skipped);
        Assert.Equal(0, rig.Library.Placements(2, AudioFormat.Flac));
    }
}
