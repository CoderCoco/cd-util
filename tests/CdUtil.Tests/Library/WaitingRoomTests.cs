using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

/// <summary>Library's answer to whether a disc's files waiting to be placed have room.</summary>
public class WaitingRoomTests : LibraryTestBase
{
    private Task<bool> HasRoom(DiscIdentity disc) => Sut.HasRoomForWaitingFilesAsync(disc, Save, CancellationToken.None);

    // @spec LIB-079, LIB-078
    [Fact]
    public async Task A_disc_with_nothing_waiting_has_room_however_full_the_volume()
    {
        var disc = SeedAudioDisc("disc-a", 1);
        Fs.SetFreeBytes('E', 0);

        Assert.True(await HasRoom(disc));
    }

    // @spec LIB-079, LIB-078
    [Fact]
    public async Task A_disc_with_a_placement_held_for_a_full_volume_has_no_room_until_room_returns()
    {
        var held = SeedAudioDisc("disc-a", 1);
        var other = SeedAudioDisc("disc-b", 1);
        Fs.SetFreeBytes('E', 0);
        var placed = await PlaceTrack(held, 1, AudioFormat.Mp3);
        Assert.Equal(LibraryErrorKind.SaveFull, placed.Error!.Kind);

        Assert.False(await HasRoom(held));
        Assert.True(await HasRoom(other));

        Fs.SetFreeBytes('E', 50 * Gb);

        Assert.True(await HasRoom(held));
    }

    // @spec LIB-079, LIB-078
    [Fact]
    public async Task A_disc_whose_held_placement_has_since_been_made_has_room()
    {
        var disc = SeedAudioDisc("disc-a", 1);
        Fs.SetFreeBytes('E', 0);
        await PlaceTrack(disc, 1, AudioFormat.Mp3);
        Fs.SetFreeBytes('E', 50 * Gb);
        var placed = await PlaceTrack(disc, 1, AudioFormat.Mp3);
        Assert.Null(placed.Error);

        Fs.SetFreeBytes('E', 0);

        Assert.True(await HasRoom(disc));
    }
}
