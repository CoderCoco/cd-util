using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;

namespace CdUtil.Tests.DiscRecord;

public class QueryTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<(World World, DiscRecordStore Store)> StartAsync()
    {
        var world = new World();
        return (world, await world.StartAppAsync());
    }

    private static IEnumerable<string> Sorted(IEnumerable<DiscRecordEntry> entries) => entries.Identities().OrderBy(x => x, StringComparer.Ordinal);

    private static IEnumerable<string> Sorted(params DiscIdentity[] identities) => identities.Select(i => i.Value).OrderBy(x => x, StringComparer.Ordinal);

    // @spec REC-020
    [Fact]
    public async Task Returns_a_discs_entry_given_its_identity()
    {
        var (world, store) = await StartAsync();
        var a = await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var c = await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None);
        a = await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending);

        Sample.AssertSameContent(a, store.Get(Sample.DiscA));
        Sample.AssertSameContent(c, store.Get(Sample.DiscC));
        Assert.Equal(Sample.DiscC, store.Get(Sample.DiscC)!.Identity);
        Assert.Null(store.Get(Sample.DiscB));

        var restarted = await world.StartAppAsync();
        Sample.AssertSameContent(a, restarted.Get(Sample.DiscA));
        Assert.Null(restarted.Get(Sample.DiscB));
    }

    // @spec REC-021
    [Fact]
    public async Task Returns_all_discs_in_state_reading_saying_whether_each_is_set_aside()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None); // reading
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None); // reading, set aside
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None); // read
        await store.CreateAsync(Sample.NewDisc(Sample.DiscD), None); // finished
        await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Placed, ItemState.Read, ItemState.Reading);
        await store.UpdateAsync(Sample.DiscB, e => e with { SetAside = true }, None);
        await store.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Read, ItemState.Placed);
        await store.SetItemStatesAsync(Sample.DiscD, PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Placed);

        foreach (var s in new[] { store, await world.StartAppAsync() })
        {
            var reading = s.GetReading();
            Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted(reading));
            Assert.All(reading, e => Assert.Equal(DiscState.Reading, e.State));
            Assert.False(reading.Single(e => e.Identity == Sample.DiscA).SetAside);
            Assert.True(reading.Single(e => e.Identity == Sample.DiscB).SetAside);
        }
    }

    // @spec REC-022
    [Fact]
    public async Task Returns_all_discs_having_at_least_one_item_read()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None); // still reading, one item read
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None); // read; the read item is in the files part
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None); // nothing read yet
        await store.CreateAsync(Sample.NewDisc(Sample.DiscD), None); // finished, nothing waiting
        await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending);
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioTracks, ItemState.Placed, ItemState.Placed);
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioFiles, ItemState.Failed, ItemState.Read);
        await store.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Reading, ItemState.Pending);
        await store.SetItemStatesAsync(Sample.DiscD, PartKind.AudioTracks, ItemState.Placed, ItemState.Unreadable, ItemState.Failed);

        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted(store.GetWithItemsRead()));
        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted((await world.StartAppAsync()).GetWithItemsRead()));

        // Once its last read item is placed a disc is no longer returned.
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioFiles, ItemState.Failed, ItemState.Placed);
        Assert.Equal(Sorted(Sample.DiscA), Sorted(store.GetWithItemsRead()));
    }

    // @spec REC-023
    [Fact]
    public async Task Returns_all_discs_having_a_part_that_needs_a_name_or_awaits_an_answer()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None); // needs-name
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None); // tracks confident, files awaiting-answer
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None); // not-applicable
        await store.CreateAsync(Sample.NewDisc(Sample.DiscD), None); // still looking-up
        await store.SetNamingStatusAsync(Sample.DiscA, PartKind.AudioTracks, NamingStatus.NeedsName);
        await store.SetNamingStatusAsync(Sample.DiscB, PartKind.AudioTracks, NamingStatus.Confident);
        await store.SetNamingStatusAsync(Sample.DiscB, PartKind.AudioFiles, NamingStatus.AwaitingAnswer);
        await store.SetNamingStatusAsync(Sample.DiscC, PartKind.AudioFiles, NamingStatus.NotApplicable);

        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted(store.GetNeedingNameOrAwaitingAnswer()));
        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted((await world.StartAppAsync()).GetNeedingNameOrAwaitingAnswer()));

        // Named by the person, a disc is no longer returned.
        await store.SetNamingStatusAsync(Sample.DiscA, PartKind.AudioTracks, NamingStatus.ByPerson);
        Assert.Equal(Sorted(Sample.DiscB), Sorted(store.GetNeedingNameOrAwaitingAnswer()));
    }

    // @spec REC-024
    [Fact]
    public async Task Returns_all_discs_carrying_a_problem_together_with_the_problem_entries_of_discs_with_no_record()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None); // reading, with a problem
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None); // finished, with a problem
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None); // no problem
        var gaveUp = new DiscProblem("The drive gave up on this disc", Sample.Inserted.AddMinutes(3), World.LocalData + @"\reports\a.txt");
        var failed = new DiscProblem("1 track could not be saved", Sample.Inserted.AddMinutes(8), null);
        await store.UpdateAsync(Sample.DiscA, e => e with { Problem = gaveUp }, None);
        await store.UpdateAsync(Sample.DiscB, e => e.WithItemStates(PartKind.AudioTracks, ItemState.Placed, ItemState.Failed, ItemState.Placed) with { Problem = failed }, None);
        var noIdentity = new ProblemEntry(Sample.Inserted.AddMinutes(20), "This disc could not be identified", World.LocalData + @"\reports\c.txt", null);
        var noHandler = new ProblemEntry(Sample.Inserted.AddMinutes(30), "This disc has nothing the app can copy", null, Sample.DiscD);
        await store.AddProblemEntryAsync(noIdentity, None);
        await store.AddProblemEntryAsync(noHandler, None);

        foreach (var s in new[] { store, await world.StartAppAsync() })
        {
            var withProblem = s.GetWithProblem();
            Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted(withProblem));
            Assert.Equal(gaveUp, withProblem.Single(e => e.Identity == Sample.DiscA).Problem);
            Assert.Equal(failed, withProblem.Single(e => e.Identity == Sample.DiscB).Problem);
            Assert.Equal(new[] { noIdentity, noHandler }, s.GetProblemEntries().OrderBy(e => e.Time));
        }

        // A disc whose problem is cleared is no longer returned.
        await store.UpdateAsync(Sample.DiscA, e => e with { Problem = null }, None);
        Assert.Equal(Sorted(Sample.DiscB), Sorted(store.GetWithProblem()));
    }

    // @spec REC-025
    [Fact]
    public async Task Returns_which_disc_owns_a_leaf_folder_or_none()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None);
        await store.UpdateAsync(Sample.DiscA, e => e with { OwnedLeafFolders = new[] { @"MP3\Björk\Homogenic", @"FLAC\Björk\Homogenic" } }, None);
        await store.UpdateAsync(Sample.DiscB, e => e with { OwnedLeafFolders = new[] { @"MP3\Björk\Homogenic (2)", @"FLAC\Björk\Homogenic (2)" } }, None);

        foreach (var s in new[] { store, await world.StartAppAsync() })
        {
            Assert.Equal(Sample.DiscA, s.GetOwnerOfLeafFolder(World.Save, @"MP3\Björk\Homogenic"));
            Assert.Equal(Sample.DiscA, s.GetOwnerOfLeafFolder(World.Save, @"FLAC\Björk\Homogenic"));
            Assert.Equal(Sample.DiscB, s.GetOwnerOfLeafFolder(World.Save, @"FLAC\Björk\Homogenic (2)"));
            Assert.Null(s.GetOwnerOfLeafFolder(World.Save, @"MP3\Björk\Post"));
            Assert.Null(s.GetOwnerOfLeafFolder(World.Save, @"MP3\Björk"));
        }

        // The volume serial number and the leaf path decide, whatever their letter case.
        Assert.Equal(Sample.DiscA, store.GetOwnerOfLeafFolder(World.Save, @"mp3\björk\HOMOGENIC"));
        Assert.Equal(Sample.DiscA, store.GetOwnerOfLeafFolder(World.Save with { Path = @"F:\Music" }, @"MP3\Björk\Homogenic"));
        Assert.Null(store.GetOwnerOfLeafFolder(World.Save with { VolumeSerialNumber = 0x0000BEEF }, @"MP3\Björk\Homogenic"));

        // A folder a disc no longer owns has no owner.
        await store.UpdateAsync(Sample.DiscA, e => e with { OwnedLeafFolders = new[] { @"MP3\Björk\Homogenic" } }, None);
        Assert.Null(store.GetOwnerOfLeafFolder(World.Save, @"FLAC\Björk\Homogenic"));
        Assert.Equal(Sample.DiscA, store.GetOwnerOfLeafFolder(World.Save, @"MP3\Björk\Homogenic"));
    }

    // @spec REC-026
    [Fact]
    public async Task Returns_all_discs_having_a_pending_operation()
    {
        var (world, store) = await StartAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None); // rename pending on the tracks
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None); // retag pending on the files part only
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None); // none
        var rename = new PendingOperation(PendingOperationKind.Rename, Sample.Naming(), new[] { @"MP3\Unknown Artist\Disc 2026-03-14 09-26\01 Track 01.mp3" });
        var retag = new PendingOperation(PendingOperationKind.Retag, Sample.Naming("Mix"), new[] { @"MP3\Various Artists\Mix\01 Song.mp3" });
        await store.UpdateAsync(Sample.DiscA, e => e.WithPart(PartKind.AudioTracks, p => p with { PendingOperation = rename }), None);
        await store.UpdateAsync(Sample.DiscB, e => e.WithPart(PartKind.AudioFiles, p => p with { PendingOperation = retag }), None);

        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted(store.GetWithPendingOperation()));
        Assert.Equal(Sorted(Sample.DiscA, Sample.DiscB), Sorted((await world.StartAppAsync()).GetWithPendingOperation()));

        // A completed operation takes its disc off the list.
        await store.UpdateAsync(Sample.DiscA, e => e.WithPart(PartKind.AudioTracks, p => p with { PendingOperation = null }), None);
        Assert.Equal(Sorted(Sample.DiscB), Sorted(store.GetWithPendingOperation()));
    }

    // @spec REC-027
    [Fact]
    public async Task Returns_all_finished_discs_most_recently_inserted_first()
    {
        var (world, store) = await StartAsync();
        var t = Sample.Inserted;

        // Created out of order, and across a change of local offset.
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, firstInserted: t.AddDays(2)), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, firstInserted: t), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscD, firstInserted: t.AddDays(1).ToOffset(TimeSpan.FromHours(9))), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2, firstInserted: t.AddDays(3)), None); // newest, but not finished
        await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Placed);
        await store.SetItemStatesAsync(Sample.DiscD, PartKind.AudioTracks, ItemState.Placed, ItemState.Unreadable, ItemState.Failed);
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Placed);
        await store.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Placed, ItemState.Read);

        var expected = new[] { Sample.DiscB.Value, Sample.DiscD.Value, Sample.DiscA.Value };
        Assert.Equal(expected, store.GetFinished().Identities());
        Assert.All(store.GetFinished(), e => Assert.Equal(DiscState.Finished, e.State));
        Assert.Equal(expected, (await world.StartAppAsync()).GetFinished().Identities());

        // A disc joins the list, in its place, when its last item reaches a final state.
        await store.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Placed, ItemState.Placed);
        Assert.Equal(new[] { Sample.DiscC.Value }.Concat(expected), store.GetFinished().Identities());
    }
}
