using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;
using CdUtil.Tests.DiscRecord;

namespace CdUtil.Tests.DataVersions;

public sealed class PendingMarkTests
{
    private readonly World _world = new();

    private static DiscRecordEntry Track(DiscRecordEntry entry, Func<DiscItem, DiscItem> change) => entry with
    {
        Parts = entry.Parts.Select(p => p with { Items = p.Items.Select((i, n) => n == 0 ? change(i) : i).ToList() }).ToList(),
    };

    /// <summary>A finished disc whose first track is placed with a flagged region, with nothing pending.</summary>
    private async Task<DiscRecordStore> FinishedAsync()
    {
        var store = await _world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 1), CancellationToken.None);
        await store.UpdateAsync(
            Sample.DiscA,
            e => Track(e, i => i with
            {
                State = ItemState.Placed,
                LibraryFiles = new[] { new LibraryFile(LibraryTree.Mp3, @"MP3\A\B\01 - C.mp3") },
            }),
            CancellationToken.None);
        return store;
    }

    private static DamageMark? MarkOf(DiscRecordStore store) => store.Get(Sample.DiscA)!.Parts[0].Items[0].Mark;

    // @spec DATA-040
    [Fact]
    public async Task A_change_to_what_a_track_is_labelled_makes_its_marking_pending_in_the_same_write()
    {
        var store = await FinishedAsync();
        Assert.Null(MarkOf(store));

        await store.UpdateAsync(
            Sample.DiscA,
            e => Track(e, i => i with { Heard = new[] { HeardSection.Rated(0, 75, 4) } }),
            CancellationToken.None);

        Assert.True(MarkOf(store)!.Pending);
    }

    // @spec DATA-040
    [Fact]
    public async Task A_change_that_leaves_the_label_as_it_was_makes_nothing_pending()
    {
        var store = await FinishedAsync();

        await store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, CancellationToken.None);

        Assert.Null(MarkOf(store));
    }

    // @spec DATA-040
    [Fact]
    public async Task A_mark_that_has_been_dealt_with_stays_dealt_with()
    {
        var store = await FinishedAsync();
        await store.UpdateAsync(
            Sample.DiscA,
            e => Track(e, i => i with { Heard = new[] { HeardSection.Rated(0, 75, 4) } }),
            CancellationToken.None);

        await store.UpdateAsync(
            Sample.DiscA, e => Track(e, i => i with { Mark = null }), CancellationToken.None);

        Assert.Null(MarkOf(store));
    }
}
