using CdUtil.Core.Contracts;
using CdUtil.Tests.Library.Fakes;

namespace CdUtil.Tests.Library;

public class WritingTests : LibraryTestBase
{
    private static readonly string[] Titles = { "Girls & Boys", "Tracy Jacks", "End of a Century" };

    private const string TrackPath = @"MP3\Blur\Parklife\01 - Girls & Boys.mp3";

    private DiscIdentity ParklifeDisc() => SeedAudioDisc("d1", 3, Named("Blur", "Parklife", Titles));

    // @spec LIB-040
    [Fact]
    public async Task Writes_a_part_file_in_the_destination_folder_flushes_renames_and_then_records_it()
    {
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("audio"));

        Assert.Null(result.Error);
        var final = Abs(TrackPath);
        var move = Journal.FindIndex(e => e.Op == FakeFileSystem.OpMove && e.Path2 == final);
        Assert.True(move >= 0, "Expected a rename to the final name");
        var part = Journal[move].Path;
        Assert.Equal(final + ".part", part);
        var open = Journal.FindIndex(e => e.Op == FakeFileSystem.OpOpenWrite && e.Path == part);
        var flush = Journal.FindLastIndex(e => e.Op == FakeFileSystem.OpFlush && e.Path == part);
        var record = Journal.FindIndex(e => e.Op == FakeDiscRecordStore.OpRecord && e.Path2!.Contains(TrackPath));
        Assert.True(open >= 0 && open < flush, "Expected the .part file to be written, then flushed");
        Assert.True(flush < move, "Expected the flush before the rename");
        Assert.True(move < record, "Expected the path to be recorded after the rename");
        Assert.DoesNotContain(Journal, e => e.Op == FakeFileSystem.OpOpenWrite && e.Path == final);
        Assert.Equal(Bytes("audio"), Fs.ReadAllBytes(final));
    }

    // @spec LIB-041
    [Theory]
    [InlineData(FakeFileSystem.OpWrite)]
    [InlineData(FakeFileSystem.OpFlush)]
    [InlineData(FakeFileSystem.OpMove)]
    public async Task Leaves_nothing_under_the_final_name_when_placing_fails_part_way(string failingOp)
    {
        var disc = ParklifeDisc();
        Fs.FailWhen = (op, _) => op == failingOp ? FileFailureKind.Other : null;

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.Null(result.Placed);
        Assert.False(Fs.HasFile(Abs(TrackPath)));
        Assert.Empty(TrackItem(disc, 1).LibraryFiles);
    }

    // @spec LIB-041
    [Fact]
    public async Task Keeps_the_previous_file_whole_when_replacing_it_fails_part_way()
    {
        var disc = ParklifeDisc();
        var final = SeedPlaced(disc, LibraryTree.Mp3, TrackPath, 1, Bytes("the good first version"));
        Fs.FailWhen = (op, _) => op == FakeFileSystem.OpWrite ? FileFailureKind.Other : null;

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("second version"));

        Assert.Null(result.Placed);
        Assert.Equal(Bytes("the good first version"), Fs.ReadAllBytes(final));
    }

    // @spec LIB-001, LIB-042
    [Fact]
    public async Task Rewrites_a_file_by_changing_a_part_copy_and_renaming_it_over_the_original()
    {
        var disc = ParklifeDisc();
        var final = SeedPlaced(disc, LibraryTree.Mp3, TrackPath, 1, Bytes("old tags"));
        string? given = null;
        byte[]? copied = null;
        byte[]? originalDuringChange = null;

        var error = await Sut.RewriteFileAsync(
            disc,
            TrackPath,
            (copy, _) =>
            {
                given = copy;
                copied = Fs.ReadAllBytes(copy);
                Fs.SeedFile(copy, Bytes("new tags"));
                originalDuringChange = Fs.ReadAllBytes(final);
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Null(error);
        Assert.NotNull(given);
        Assert.Equal(final + ".part", given);
        Assert.Equal(Bytes("old tags"), copied);
        Assert.Equal(Bytes("old tags"), originalDuringChange);
        Assert.Equal(Bytes("new tags"), Fs.ReadAllBytes(final));
        Assert.False(Fs.HasFile(given!));
        Assert.Contains(Journal, e => e.Op == FakeFileSystem.OpMove && e.Path == given && e.Path2 == final);
    }

    // @spec LIB-043
    [Fact]
    public async Task Deletes_every_part_file_in_the_save_folder_at_start()
    {
        SeedDisc("old", trackCount: 1, state: DiscState.Finished);
        var stale = new[]
        {
            Abs(@"MP3\A\B\01 - x.mp3.part"),
            Abs(@"FLAC\A\B\Disc 2\01 - x.flac.part"),
            Abs(@"Other\A\B\x.ogg.part"),
            Abs(@"Discs\LABEL\deep\er\x.wma.part"),
        };
        foreach (var path in stale)
        {
            Fs.SeedFile(path, Bytes("half"));
        }

        Fs.SeedFile(Abs(@"MP3\A\B\01 - x.mp3"), Bytes("whole"));

        await Sut.StartAsync(CancellationToken.None);

        Assert.All(stale, p => Assert.False(Fs.HasFile(p), p));
        Assert.True(Fs.HasFile(Abs(@"MP3\A\B\01 - x.mp3")));
    }

    // @spec LIB-043
    [Fact]
    public async Task Deletes_part_files_before_announcing_that_the_save_folder_is_reachable()
    {
        SeedDisc("old", trackCount: 1, state: DiscState.Finished);
        var stale = Abs(@"MP3\A\B\01 - x.mp3.part");
        Fs.SeedFile(stale, Bytes("half"));
        Fs.DetachVolume('E');
        var staleWhenAnnounced = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Sut.SaveFolderReachable += (_, _) => staleWhenAnnounced.TrySetResult(Fs.HasFile(stale));
        await Sut.StartAsync(CancellationToken.None);
        Assert.False(await Sut.IsReachableAsync(Save, CancellationToken.None));

        Fs.AttachVolume('E', SaveSerial, "MUSIC", 100 * Gb);
        Fs.RaiseVolumesChanged();

        Assert.False(await staleWhenAnnounced.Task.WaitAsync(Guard));
    }

    // @spec LIB-043
    [Fact]
    public async Task Deletes_part_files_before_accepting_a_write_to_a_save_folder_that_came_back()
    {
        var disc = ParklifeDisc();
        var stale = Abs(@"MP3\A\B\01 - x.mp3.part");
        Fs.SeedFile(stale, Bytes("half"));
        Fs.DetachVolume('E');
        await Sut.StartAsync(CancellationToken.None);

        Fs.AttachVolume('E', SaveSerial, "MUSIC", 100 * Gb);
        Fs.RaiseVolumesChanged();
        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.Null(result.Error);
        Assert.False(Fs.HasFile(stale));
        var deleted = Journal.FindIndex(e => e.Op == FakeFileSystem.OpDelete && e.Path == stale);
        var firstWrite = Journal.FindIndex(e => e.Op == FakeFileSystem.OpOpenWrite && FakeFileSystem.IsUnder(e.Path, Save.Path));
        Assert.True(deleted >= 0 && deleted < firstWrite, "Expected the stale .part to go before any new write");
    }
}
