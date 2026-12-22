using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class StartOverTests : LibraryTestBase
{
    private static readonly PartKind[] Tracks = { PartKind.AudioTracks };

    // @spec SES-150, LIB-063
    [Fact]
    public async Task Room_to_start_a_disc_over_does_not_count_that_discs_own_reservation()
    {
        var disc = new DiscIdentity("a");
        Sut.Reserve(disc, Save, 2 * Gb);
        Sut.Reserve(new DiscIdentity("other"), Save, 3 * Gb);

        var check = await Sut.CheckRoomToStartOverAsync(disc, Save, AudioCd(1), Tracks, OutputFormats.Both, CancellationToken.None);

        Assert.Equal(97 * Gb, check.FreeBytes);
        Assert.Equal(95 * Gb, await FreeAfterReservations());
    }

    // @spec LIB-064, LIB-068
    [Fact]
    public async Task Files_that_are_to_be_replaced_do_not_shrink_the_reservation_recomputed_at_start()
    {
        var disc = SeedDisc("d", trackCount: 1, state: DiscState.Reading);
        Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Mp3, @"MP3\A\d\01 - t.mp3", 1), 10 * Mb);
        await Store.UpdateAsync(
            disc,
            e => e with { Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { LibraryFilesOutdated = true }).ToList() }).ToList() },
            CancellationToken.None);
        var needed = (await Sut.CheckRoomAsync(Save, Store.Get(disc)!.Description, Tracks, OutputFormats.Both, CancellationToken.None)).NeededBytes;
        var free = Fs.GetFreeBytes('E');

        await Sut.StartAsync(CancellationToken.None);

        Assert.Equal(free - needed, await FreeAfterReservations());
    }
}
