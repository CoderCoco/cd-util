using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Encoding, placement, failures and the two milestones.</summary>
public class EncodingTests
{
    private static readonly NamingResult Named = new(
        "Artist", "Album", 1999, 1, 1, new[] { new NamedTrack(1, "Song", "Artist") }, null, NamingSource.Online, "release-1");

    private static readonly AudioFormat[] Both = { AudioFormat.Mp3, AudioFormat.Flac };

    private static async Task<RipRig> FailedAfterPlacingOneFile()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        // Whichever file is placed first succeeds; the other one keeps failing.
        AudioFormat? first = null;
        rig.Library.Failure = r => r.Format == (first ??= r.Format) ? null : LibraryErrorKind.Other;
        await rig.ReadToEnd();
        return rig;
    }

    // @spec RIP-080
    [Fact]
    public async Task Queues_a_track_for_encoding_without_waiting_for_the_next_track()
    {
        var rig = new RipRig().Insert(verify: false, 60, 60);
        var hold = new TaskCompletionSource();
        rig.Drive.Gate = (start, _) => start >= 60 ? hold.Task : null;

        var reading = rig.Read();
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "track 1 to be placed");
        Assert.False(reading.IsCompleted);

        hold.SetResult();
        await rig.Finish(reading);
    }

    // @spec RIP-081
    [Theory]
    [InlineData(8, 4)]
    [InlineData(5, 2)]
    [InlineData(1, 1)]
    public async Task Runs_as_many_background_workers_as_half_the_processors_and_at_least_one(int processors, int workers)
    {
        var rig = new RipRig();
        rig.System.LogicalProcessorCount = processors;
        var release = new SemaphoreSlim(0);
        var running = 0;
        var most = 0;
        var done = 0;
        var gate = new object();

        for (var i = 0; i < 6; i++)
            rig.Working.QueueBackgroundWork(Disc, async ct =>
            {
                lock (gate) most = Math.Max(most, ++running);
                await release.WaitAsync(ct);
                lock (gate) { running--; done++; }
            });

        await rig.Until(() => { lock (gate) return running >= workers; }, "the workers to fill");
        await rig.Settle();
        for (var i = 1; i <= 6; i++)
        {
            release.Release();
            await rig.Until(() => { lock (gate) return done >= i; }, "a job to finish");
        }
        Assert.Equal(workers, most);
    }

    // @spec RIP-082
    [Fact]
    public async Task Keeps_reading_while_earlier_tracks_are_being_encoded()
    {
        var rig = new RipRig().Insert(verify: true, 60, 60, 60);
        var hold = new TaskCompletionSource();
        rig.Flac.Gate = () => hold.Task;

        var result = await rig.Finish(rig.Read());

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.Equal(2, rig.Drive.SectorReadCount(179));
        Assert.Empty(rig.Library.Attempts);
        hold.SetResult();
    }

    // @spec RIP-083
    [Fact]
    public async Task Produces_a_FLAC_and_an_MP3_from_each_tracks_working_audio()
    {
        var rig = new RipRig().Insert(verify: false, 60);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, 60), rig.Audio(1));
        Assert.Equal(FakeMp3Encoder.Expected(60 * Sector), rig.Library.Files[(1, AudioFormat.Mp3)]);
    }

    // @spec RIP-084
    [Fact]
    public async Task Decodes_the_FLAC_to_compare_it_with_the_working_audio()
    {
        var rig = new RipRig().Insert(verify: false, 60);

        await rig.ReadToEnd();

        Assert.Equal(1, rig.Flac.Decodes);
    }

    // @spec RIP-085
    [Fact]
    public async Task A_FLAC_that_decodes_differently_fails_the_attempt()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        rig.Flac.CorruptDecode = _ => true;

        await rig.ReadToEnd();

        Assert.Equal(ItemState.Failed, rig.ItemOf(1).State);
        Assert.Empty(rig.Library.Files);
        Assert.True(rig.Fs.FileExists(Pcm(1)));
    }

    // @spec RIP-086
    [Fact]
    public async Task Tags_and_places_both_files_marks_the_track_placed_and_then_deletes_the_working_files()
    {
        var rig = new RipRig().Insert(verify: false, 60);

        await rig.ReadToEnd();
        await rig.Until(() => !rig.Fs.FileExists(Pcm(1)), "the working audio to be deleted");

        Assert.Equal(2, rig.Naming.Tagged.Count);
        Assert.Equal(Both, rig.Library.Attempts.Select(a => a.Format).OrderBy(f => f));
        Assert.Equal(ItemState.Placed, rig.ItemOf(1).State);
        Assert.Equal(
            new[] { LibraryTree.Mp3, LibraryTree.Flac },
            rig.ItemOf(1).LibraryFiles.Select(f => f.Tree).OrderBy(t => t));
        var placed = rig.Record.Updates.First(u => u.Entry.Parts[0].Items[0].State == ItemState.Placed).Seq;
        var deleted = rig.Fs.Ops.Single(o => o.Kind == "DeleteFile" && o.Path == Pcm(1)).Seq;
        Assert.True(rig.Library.Attempts.Max(a => a.Seq) < placed);
        Assert.True(placed < deleted);
    }

    // @spec RIP-092
    [Fact]
    public async Task Tags_with_the_naming_result_current_at_the_moment_of_placement()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        var hold = new TaskCompletionSource();
        rig.Library.Gate = _ => hold.Task;

        await rig.Finish(rig.Read());
        await rig.Until(() => rig.Flac.Encodes == 1 && rig.Mp3.Encodes == 1, "encoding");
        rig.Library.CurrentNaming = Named; // the name arrives after encoding
        hold.SetResult();
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "placement");

        Assert.Equal(2, rig.Naming.Tagged.Count);
        Assert.All(rig.Naming.Tagged, t => Assert.Same(Named, t.Result));
        Assert.All(rig.Naming.Tagged, t => Assert.True(t.DuringPlacement));
    }

    // @spec RIP-125
    [Fact]
    public async Task Reports_a_part_that_becomes_complete_while_no_read_is_running_through_the_pipeline_events()
    {
        var rig = new RipRig().Tracks(60);
        rig.PutRecord(false, Item(1, ItemState.Read));
        rig.Fs.Seed(Pcm(1), Truth(0, 60));

        await rig.Finish(rig.Pipeline.QueueUnplacedAsync(CancellationToken.None));
        await rig.Until(() => rig.Events.Of("PartComplete").Count > 0, "the part to be reported complete");
        await rig.Settle();

        var report = Assert.Single(rig.Events.Of("PartComplete"));
        Assert.Equal((Disc, PartKind.AudioTracks), ((DiscIdentity, PartKind))report.Data!);
        Assert.Equal(ItemState.Placed, rig.ItemOf(1).State);
    }

    // @spec RIP-087
    [Fact]
    public async Task On_start_queues_read_tracks_and_not_failed_ones()
    {
        var rig = new RipRig().Tracks(60, 60);
        rig.PutRecord(false, Item(1, ItemState.Read), Item(2, ItemState.Failed));
        rig.Fs.Seed(Pcm(1), Truth(0, 60));
        rig.Fs.Seed(Pcm(2), Truth(60, 60));

        await rig.Finish(rig.Pipeline.QueueUnplacedAsync(CancellationToken.None));
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "track 1 to be placed");
        await rig.Settle();

        Assert.DoesNotContain(rig.Library.Attempts, a => a.Track == 2);
        Assert.Equal(ItemState.Failed, rig.ItemOf(2).State);
        Assert.Empty(rig.Drive.Reads);
    }

    // @spec RIP-088
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone)]
    [InlineData(LibraryErrorKind.SaveFull)]
    public async Task Holds_a_track_while_the_save_folder_is_gone_or_full_and_places_it_later(LibraryErrorKind kind)
    {
        var rig = new RipRig().Insert(verify: false, 60);
        rig.Library.Failure = _ => kind;

        await rig.Finish(rig.Read());
        await rig.Until(() => rig.Events.Of("Held").Count > 0, "the track to be held");
        await rig.Settle();
        Assert.Equal(kind, rig.Events.Of("Held")[0].Data);
        Assert.Equal(ItemState.Read, rig.ItemOf(1).State);
        Assert.Empty(rig.Events.Of("Failed"));
        Assert.True(rig.Fs.FileExists(Pcm(1)));

        rig.Library.Failure = null;
        if (kind == LibraryErrorKind.SaveGone) rig.Library.RaiseReachable(Save);
        else rig.Library.RaiseFreeSpaceIncreased(Save);

        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "placement after the folder is back");
        Assert.NotEmpty(rig.Events.Of("PlacementResumed"));
    }

    // @spec RIP-089
    [Theory]
    [InlineData(LibraryErrorKind.Other)]
    [InlineData(LibraryErrorKind.PathTooLong)]
    public async Task Retries_a_failed_placement_twice_then_marks_the_track_failed(LibraryErrorKind kind)
    {
        var rig = new RipRig().Insert(verify: false, 60);
        rig.Library.Failure = _ => kind;

        await rig.ReadToEnd();

        var perFormat = rig.Library.Attempts.GroupBy(a => a.Format).Select(g => g.Count()).ToList();
        Assert.Equal(3, perFormat.Max());
        Assert.Equal(1, rig.Flac.Encodes); // only the step that failed is retried
        Assert.Equal(ItemState.Failed, rig.ItemOf(1).State);
        Assert.Single(rig.Events.Of("Failed"));
        Assert.True(rig.Fs.FileExists(Pcm(1)));
    }

    // @spec RIP-089
    [Fact]
    public async Task Retries_a_failed_encode_twice_then_marks_the_track_failed()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        rig.Mp3.Fail = true;

        await rig.ReadToEnd();

        Assert.Equal(3, rig.Mp3.Encodes);
        Assert.Equal(ItemState.Failed, rig.ItemOf(1).State);
        Assert.Equal(Truth(0, 60), rig.Fs.ReadAllBytes(Pcm(1)));
    }

    // @spec RIP-093
    [Fact]
    public async Task Leaves_the_one_placed_file_in_the_library_when_the_track_fails()
    {
        var rig = await FailedAfterPlacingOneFile();

        Assert.Equal(ItemState.Failed, rig.ItemOf(1).State);
        var (_, format) = Assert.Single(rig.Library.Files.Keys);
        var tree = format == AudioFormat.Mp3 ? LibraryTree.Mp3 : LibraryTree.Flac;
        Assert.Equal(tree, Assert.Single(rig.ItemOf(1).LibraryFiles).Tree);
    }

    // @spec RIP-094
    [Fact]
    public async Task Trying_again_places_every_file_from_the_kept_audio()
    {
        var rig = await FailedAfterPlacingOneFile();
        rig.Library.Failure = null;

        await rig.Finish(rig.Pipeline.TryFailedAgainAsync(Disc, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "the retried track to be placed");

        Assert.Equal(Truth(0, 60), rig.Audio(1));
        Assert.Equal(2, rig.ItemOf(1).LibraryFiles.Count);
    }

    // A replacement that failed leaves the earlier file in the library and the newer audio kept.
    // @spec RIP-094
    [Fact]
    public async Task Trying_again_replaces_a_file_that_holds_earlier_audio()
    {
        var rig = new RipRig().Insert(verify: false, 60);
        await rig.ReadToEnd();
        rig.Fs.Seed(Pcm(1), Truth(60, 60));
        await rig.Record.UpdateAsync(
            Disc,
            e => e with { Parts = new[] { e.Parts[0] with { Items = new[] { e.Parts[0].Items[0] with { State = ItemState.Failed } } } } },
            CancellationToken.None);

        await rig.Finish(rig.Pipeline.TryFailedAgainAsync(Disc, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "the retried track to be placed");

        Assert.Equal(Truth(60, 60), rig.Audio(1));
        Assert.False(rig.ItemOf(1).LibraryFilesOutdated);
    }

    // @spec RIP-250
    [Fact]
    public async Task Trying_one_track_again_leaves_the_other_failed_ones()
    {
        var rig = new RipRig().Insert(verify: false, 60, 60);
        rig.Library.Failure = _ => LibraryErrorKind.Other;
        await rig.ReadToEnd();
        rig.Library.Failure = null;

        await rig.Finish(rig.Pipeline.TryFailedTrackAgainAsync(Disc, 2, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(2).State == ItemState.Placed, "track 2 to be placed");

        Assert.Equal(ItemState.Failed, rig.ItemOf(1).State);
    }

    // @spec RIP-095
    [Fact]
    public async Task Stops_reading_with_an_error_when_the_working_audio_cannot_be_written()
    {
        var rig = new RipRig().Insert(verify: false, 1040, 60);
        rig.Drive.ReadDuration = TimeSpan.FromSeconds(2);
        rig.Fs.WriteFailure = (path, length) => path == Pcm(1) && length >= 520 * Sector ? FileFailureKind.Other : null;

        var result = await rig.Finish(rig.Read());

        Assert.Equal(PartReadEnd.StoppedByError, result.End);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.True(rig.Fs.FileExists(State(1)));
        Assert.True(rig.Fs.FileExists(Pcm(1)));
        Assert.All(rig.Drive.Reads, r => Assert.True(r.Start <= 520));
    }

    // @spec RIP-090
    [Fact]
    public async Task Reports_the_part_read_once_every_track_is_read_or_unreadable()
    {
        var rig = new RipRig().Insert(verify: false, 1300, 52);
        foreach (var s in Enumerable.Range(1300, 52)) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);
        var hold = new TaskCompletionSource();
        rig.Flac.Gate = () => hold.Task;

        var result = await rig.Finish(rig.Read());

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.Equal(ItemState.Read, rig.ItemOf(1).State);
        Assert.Equal(ItemState.Unreadable, rig.ItemOf(2).State);
        hold.SetResult();
    }

    // @spec RIP-091
    [Fact]
    public async Task Reports_the_part_complete_only_when_every_track_is_placed_unreadable_or_failed()
    {
        var rig = new RipRig().Insert(verify: false, 1300, 52, 60);
        foreach (var s in Enumerable.Range(1300, 52)) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);
        rig.Library.Failure = r => r.TrackNumber == 3 ? LibraryErrorKind.Other : null;
        var hold = new TaskCompletionSource();
        rig.Library.Gate = r => r.TrackNumber == 1 ? hold.Task : null;
        var context = rig.Context();

        await rig.Finish(rig.Read(context));
        await rig.Until(() => rig.ItemOf(3).State == ItemState.Failed, "track 3 to fail");
        await rig.Settle();
        Assert.Equal(0, context.PartCompleteReports);

        hold.SetResult();
        await rig.Until(() => context.PartCompleteReports > 0, "part complete");
        await rig.Settle();
        Assert.Equal(1, context.PartCompleteReports);
    }
}
