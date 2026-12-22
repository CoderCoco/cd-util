using CdUtil.Core.Contracts;
using CdUtil.Tests.Library.Fakes;

namespace CdUtil.Tests.Library;

public class SaveFolderTests : LibraryTestBase
{
    private static readonly string[] Titles = { "Girls & Boys", "Tracy Jacks" };

    private const string TrackPath = @"MP3\Blur\Parklife\01 - Girls & Boys.mp3";

    private DiscIdentity ParklifeDisc() => SeedAudioDisc("d1", 2, Named("Blur", "Parklife", Titles));

    private Task<bool> Reachable(SaveFolder? save = null) => Sut.IsReachableAsync(save ?? Save, CancellationToken.None);

    private Task<LibraryError?> Rewrite(DiscIdentity disc) =>
        Sut.RewriteFileAsync(disc, TrackPath, (_, _) => Task.CompletedTask, CancellationToken.None);

    // @spec LIB-070
    [Fact]
    public async Task Tells_save_folders_with_the_same_path_apart_by_their_volume_serial_number()
    {
        Assert.True(await Reachable(new SaveFolder(@"E:\Music", SaveSerial)));
        Assert.False(await Reachable(new SaveFolder(@"E:\Music", 0x0000BEEF)));
    }

    // @spec LIB-071
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task Is_reachable_only_when_the_volume_is_attached_and_the_folder_exists(bool attached, bool folderExists, bool expected)
    {
        var save = folderExists ? Save : new SaveFolder(@"E:\Nowhere", SaveSerial);
        if (!attached)
        {
            Fs.DetachVolume('E');
        }

        Assert.Equal(expected, await Reachable(save));
        Assert.Equal(expected, (await Sut.GetSpaceAsync(save, OutputFormats.Both, CancellationToken.None)).Reachable);
    }

    // @spec LIB-072
    [Fact]
    public async Task Uses_the_save_folder_at_its_new_drive_letter()
    {
        var disc = ParklifeDisc();
        Fs.DetachVolume('E');
        Fs.ReletterContent('E', 'F');
        Fs.AttachVolume('F', SaveSerial, "MUSIC", 100 * Gb);
        Fs.RaiseVolumesChanged();

        var reachable = await Reachable();
        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.True(reachable);
        Assert.Null(result.Error);
        Assert.Equal(TrackPath, result.Placed!.RelativePath);
        Assert.True(Fs.HasFile(@"F:\Music\" + TrackPath));
        Assert.False(Fs.HasFile(@"E:\Music\" + TrackPath));
    }

    // @spec LIB-073
    [Fact]
    public async Task Never_writes_to_a_different_volume_at_the_remembered_letter()
    {
        var disc = ParklifeDisc();
        Fs.DetachVolume('E');
        Fs.AttachVolume('E', 0x0000BEEF, "STRANGER", 100 * Gb);
        Fs.RaiseVolumesChanged();

        var reachable = await Reachable();
        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.False(reachable);
        Assert.Equal(LibraryErrorKind.SaveGone, result.Error!.Kind);
        Assert.Empty(ChangesUnder(@"E:\Music"));
        Assert.Empty(Fs.FilesUnder(@"E:\Music"));
    }

    // @spec LIB-074
    [Fact]
    public async Task Reports_SaveGone_for_a_placement_rewrite_or_rename_when_the_save_folder_is_away()
    {
        var disc = ParklifeDisc();
        SeedPlaced(disc, LibraryTree.Mp3, TrackPath, 1);
        Fs.DetachVolume('E');

        var placed = await PlaceTrack(disc, 2, AudioFormat.Mp3);
        var rewritten = await Rewrite(disc);
        var renamed = await Sut.RenamePartAsync(disc, PartKind.AudioTracks, Named("Blur", "Modern Life", Titles), null, CancellationToken.None);

        Assert.Equal(LibraryErrorKind.SaveGone, placed.Error!.Kind);
        Assert.Equal(LibraryErrorKind.SaveGone, rewritten!.Kind);
        Assert.Equal(LibraryErrorKind.SaveGone, renamed!.Kind);
    }

    // @spec LIB-074
    [Fact]
    public async Task Reports_SaveGone_when_the_drive_disappears_during_a_write()
    {
        var disc = ParklifeDisc();
        Fs.FailWhen = (op, _) =>
        {
            if (op != FakeFileSystem.OpWrite)
            {
                return null;
            }

            Fs.DetachVolume('E');
            return FileFailureKind.VolumeGone;
        };

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.Null(result.Placed);
        Assert.Equal(LibraryErrorKind.SaveGone, result.Error!.Kind);
    }

    // @spec LIB-074, LIB-075
    [Fact]
    public async Task Reports_any_other_write_failure_as_neither_SaveGone_nor_SaveFull()
    {
        var disc = ParklifeDisc();
        Fs.FailWhen = (op, _) => op == FakeFileSystem.OpWrite ? FileFailureKind.Other : null;

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.Equal(LibraryErrorKind.Other, result.Error!.Kind);
    }

    // @spec LIB-075
    [Fact]
    public async Task Reports_SaveFull_for_a_placement_or_rewrite_when_the_volume_is_full()
    {
        var disc = ParklifeDisc();
        var existing = SeedPlaced(disc, LibraryTree.Mp3, TrackPath, 1, Bytes("original"));
        Fs.SetFreeBytes('E', 0);

        var placed = await PlaceTrack(disc, 2, AudioFormat.Mp3);
        var rewritten = await Rewrite(disc);

        Assert.Equal(LibraryErrorKind.SaveFull, placed.Error!.Kind);
        Assert.Equal(LibraryErrorKind.SaveFull, rewritten!.Kind);
        Assert.Equal(Bytes("original"), Fs.ReadAllBytes(existing));
    }

    // @spec LIB-076
    [Theory]
    [InlineData('E')]
    [InlineData('F')]
    public async Task Raises_an_event_when_the_save_folder_becomes_reachable_again(char letterOnReturn)
    {
        var announced = new TaskCompletionSource<SaveFolder>(TaskCreationOptions.RunContinuationsAsynchronously);
        Sut.SaveFolderReachable += (_, folder) => announced.TrySetResult(folder);
        SeedDisc("old", trackCount: 1, state: DiscState.Finished);
        await Sut.StartAsync(CancellationToken.None);
        Assert.True(await Reachable());
        Fs.DetachVolume('E');
        Fs.RaiseVolumesChanged();
        Assert.False(await Reachable());

        Fs.ReletterContent('E', letterOnReturn);
        Fs.AttachVolume(letterOnReturn, SaveSerial, "MUSIC", 100 * Gb);
        Fs.RaiseVolumesChanged();

        Assert.Equal(SaveSerial, (await announced.Task.WaitAsync(Guard)).VolumeSerialNumber);
    }

    // @spec LIB-077
    [Fact]
    public async Task Raises_an_event_when_free_space_on_the_save_volume_increases()
    {
        var announced = new TaskCompletionSource<SaveFolder>(TaskCreationOptions.RunContinuationsAsynchronously);
        Sut.FreeSpaceIncreased += (_, folder) => announced.TrySetResult(folder);
        SeedDisc("old", trackCount: 1, state: DiscState.Finished);
        Fs.SetFreeBytes('E', Gb);
        await Sut.StartAsync(CancellationToken.None);
        await Sut.GetSpaceAsync(Save, OutputFormats.Both, CancellationToken.None);

        Fs.SetFreeBytes('E', 50 * Gb);

        // The specs do not say how the increase is noticed, so both routes open to Library are
        // driven: time passing on the clock, and being asked about the folder again.
        for (var second = 0; second < 600 && !announced.Task.IsCompleted; second++)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Sut.GetSpaceAsync(Save, OutputFormats.Both, CancellationToken.None);
            await Task.Yield();
        }

        Assert.Equal(Save, await announced.Task.WaitAsync(Guard));
    }

    // @spec LIB-078
    [Fact]
    public async Task While_a_placement_is_held_for_a_full_volume_checks_free_space_every_30_seconds()
    {
        var announced = new TaskCompletionSource<SaveFolder>(TaskCreationOptions.RunContinuationsAsynchronously);
        Sut.FreeSpaceIncreased += (_, folder) => announced.TrySetResult(folder);
        var disc = ParklifeDisc();
        Fs.SetFreeBytes('E', 0);
        var held = await PlaceTrack(disc, 1, AudioFormat.Mp3);
        Assert.Equal(LibraryErrorKind.SaveFull, held.Error!.Kind);

        Fs.SetFreeBytes('E', 50 * Gb);
        Clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(Save, await announced.Task.WaitAsync(Guard));
    }
}
