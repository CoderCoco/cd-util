using System.Text.Json;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;
using CdUtil.Tests.DiscRecord.Fakes;

namespace CdUtil.Tests.DiscRecord;

public class StorageTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-001
    [Fact]
    public async Task Stores_one_json_file_per_disc_named_by_identity_under_discs_in_the_local_data_folder()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None);
        await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending);

        foreach (var identity in new[] { Sample.DiscA, Sample.DiscC })
        {
            var path = world.RecordFileOf(identity); // exactly one file named by the identity
            Assert.StartsWith(World.LocalData + @"\discs\", path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(identity.Value + ".json", Path.GetFileName(path));
            using var json = JsonDocument.Parse(world.Fs.ReadAllBytes(path));
            Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
        }
    }

    // @spec REC-002
    [Fact]
    public async Task Writes_nothing_outside_the_local_data_folder()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.UpdateAsync(Sample.DiscA, e => e with { OwnedLeafFolders = new[] { @"MP3\Björk\Homogenic" } }, None);
        await store.AddProblemEntryAsync(new ProblemEntry(Sample.Inserted, "No handler claims this disc", null, null), None);

        Assert.NotEmpty(world.Fs.Ops);
        Assert.All(world.Fs.Ops, op =>
        {
            Assert.StartsWith(World.LocalData + @"\", op.Path + @"\", StringComparison.OrdinalIgnoreCase);
            if (op.Destination is not null)
            {
                Assert.StartsWith(World.LocalData + @"\", op.Destination, StringComparison.OrdinalIgnoreCase);
            }
        });
        Assert.All(world.Fs.AllFiles, p => Assert.StartsWith(World.LocalData + @"\", p, StringComparison.OrdinalIgnoreCase));
    }

    // @spec REC-003
    [Fact]
    public async Task A_change_is_written_to_a_temporary_file_in_the_same_folder_flushed_and_renamed_over_the_previous_file()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var recordPath = world.RecordFileOf(Sample.DiscA);
        var opsBefore = world.Fs.Ops.Count;

        await store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, None);

        var ops = world.Fs.Ops.Skip(opsBefore).ToList();
        var rename = Assert.Single(ops, o => o.Kind == FsOpKind.MoveFile);
        Assert.Equal(recordPath, rename.Destination, ignoreCase: true);
        Assert.True(rename.Replace);
        var tempPath = rename.Path;
        Assert.NotEqual(recordPath, tempPath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(World.DiscsFolder, Path.GetDirectoryName(tempPath), ignoreCase: true);

        // The record file itself is never opened for writing; the new content goes to the temporary file.
        Assert.DoesNotContain(ops, o => o.Kind is FsOpKind.OpenWrite or FsOpKind.Write or FsOpKind.SetLength && string.Equals(o.Path, recordPath, StringComparison.OrdinalIgnoreCase));
        var lastWrite = ops.FindLastIndex(o => o.Kind is FsOpKind.Write or FsOpKind.SetLength);
        var flush = ops.FindLastIndex(o => o.Kind == FsOpKind.FlushToDevice);
        var renameAt = ops.IndexOf(rename);
        Assert.True(lastWrite >= 0, "Nothing was written.");
        Assert.Equal(tempPath, ops[lastWrite].Path, ignoreCase: true);
        Assert.True(flush > lastWrite, "The temporary file was not flushed to the device after its last write.");
        Assert.Equal(tempPath, ops[flush].Path, ignoreCase: true);
        Assert.True(renameAt > flush, "The rename came before the flush.");

        // Afterwards only the record file remains, holding the new content.
        Assert.False(world.Fs.FileExists(tempPath));
        var restarted = await world.StartAppAsync();
        Assert.True(restarted.Get(Sample.DiscA)!.SetAside);
    }

    // @spec REC-004
    [Theory]
    [InlineData(false)] // the app stops
    [InlineData(true)] // the computer stops: bytes not flushed to the device are lost
    public async Task A_stop_at_any_point_of_a_write_leaves_the_previous_or_the_new_version_in_full(bool powerLoss)
    {
        static async Task<(World World, DiscRecordStore Store, DiscRecordEntry Previous)> ArrangeAsync()
        {
            var world = new World();
            var store = await world.StartAppAsync();
            await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
            await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None);
            var previous = await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending);
            return (world, store, previous);
        }

        static DiscRecordEntry Change(DiscRecordEntry e)
            => e.WithItemStates(PartKind.AudioTracks, ItemState.Placed, ItemState.Read, ItemState.Reading)
                .WithPart(PartKind.AudioTracks, p => p with { Naming = new PartNaming(NamingStatus.Confident, Sample.Naming(), Array.Empty<NamingCandidate>(), false) })
                with { OwnedLeafFolders = new[] { @"MP3\Björk\Homogenic", @"FLAC\Björk\Homogenic" } };

        // An undisturbed run tells how many changes to the file system one update makes.
        var clean = await ArrangeAsync();
        var opsBefore = clean.World.Fs.Ops.Count;
        var next = await clean.Store.UpdateAsync(Sample.DiscA, Change, None);
        var changes = clean.World.Fs.Ops.Count - opsBefore;
        Assert.True(changes > 0, "The update changed nothing on disk.");
        var previousContent = Sample.Content(clean.Previous);
        var nextContent = Sample.Content(next);
        Assert.NotEqual(previousContent, nextContent);
        var otherDisc = Sample.Content(clean.Store.Get(Sample.DiscB));

        for (var stopAt = 1; stopAt <= changes; stopAt++)
        {
            var (world, store, _) = await ArrangeAsync();
            world.Fs.StopAtChange(stopAt);

            await StoppedMidwayAsync(() => store.UpdateAsync(Sample.DiscA, Change, None));
            Assert.True(world.Fs.Stopped, $"The update did not reach change {stopAt}.");

            world.Fs.Restart(powerLoss);
            var restarted = await world.StartAppAsync();
            var found = Sample.Content(restarted.Get(Sample.DiscA));
            Assert.True(
                found == previousContent || found == nextContent,
                $"After a stop at change {stopAt} of {changes} the record is neither the previous nor the new version:\n{found}");
            Assert.Equal(otherDisc, Sample.Content(restarted.Get(Sample.DiscB)));
            Assert.False(restarted.IsFromNewerVersion(Sample.DiscA));
            Assert.Empty(world.Working.DeletedDiscs);
        }
    }

    // @spec REC-004
    [Fact]
    public async Task After_an_interrupted_write_the_disc_can_be_changed_again()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        world.Fs.StopAtChange(2);
        await StoppedMidwayAsync(() => store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, None));
        Assert.True(world.Fs.Stopped);
        world.Fs.Restart(powerLoss: true);

        var restarted = await world.StartAppAsync();
        await restarted.UpdateAsync(Sample.DiscA, e => e with { OwnedLeafFolders = new[] { @"MP3\Unknown Artist\Disc 2026-03-14 09-26" } }, None);

        var again = await world.StartAppAsync();
        Assert.Equal(new[] { @"MP3\Unknown Artist\Disc 2026-03-14 09-26" }, again.Get(Sample.DiscA)!.OwnedLeafFolders);
    }

    /// <summary>Runs an operation the file system stops partway; whatever it throws dies with the app.</summary>
    internal static async Task StoppedMidwayAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (NotImplementedException)
        {
            throw;
        }
        catch (Exception)
        {
        }
    }

    // @spec REC-005
    [Fact]
    public async Task Every_record_file_carries_the_schema_version()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 1), None);
        await store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, None);

        foreach (var identity in new[] { Sample.DiscA, Sample.DiscC })
        {
            using var json = JsonDocument.Parse(world.Fs.ReadAllBytes(world.RecordFileOf(identity)));
            Assert.True(json.RootElement.TryGetProperty(DiscRecordStore.SchemaVersionPropertyName, out var version), "No schema version in the record file.");
            Assert.Equal(DiscRecordStore.CurrentSchemaVersion, version.GetInt32());
        }
    }

    // @spec REC-037
    [Fact]
    public async Task A_temporary_file_left_over_from_a_write_is_deleted_at_load_and_its_content_ignored()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var recordPath = world.RecordFileOf(Sample.DiscA);
        var previous = world.Fs.ReadAllBytes(recordPath);
        var opsBefore = world.Fs.Ops.Count;
        await store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, None);
        var tempPath = Assert.Single(world.Fs.Ops.Skip(opsBefore), o => o.Kind == FsOpKind.MoveFile).Path;
        var newer = world.Fs.ReadAllBytes(recordPath);
        world.Fs.WriteAllBytes(recordPath, previous);
        world.Fs.WriteAllBytes(tempPath, newer);

        var restarted = await world.StartAppAsync();

        Assert.False(world.Fs.FileExists(tempPath));
        Assert.False(restarted.Get(Sample.DiscA)!.SetAside);
    }

    // @spec REC-038
    [Fact]
    public async Task Creating_an_entry_for_a_disc_that_already_has_one_throws()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        var first = await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 1), None));

        Sample.AssertSameContent(first, store.Get(Sample.DiscA));
    }

    // @spec REC-039
    [Fact]
    public async Task Updating_the_entry_of_an_unknown_disc_throws()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, None));

        Assert.Null(store.Get(Sample.DiscA));
    }

    // @spec REC-007
    [Fact]
    public async Task At_start_every_discs_entry_is_loaded_into_memory()
    {
        var world = new World();
        var first = await world.StartAppAsync();
        var a = await first.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var b = await first.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None);
        var c = await first.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 3), None);
        c = await first.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Placed, ItemState.Unreadable, ItemState.Failed);

        var restarted = await world.StartAppAsync();

        // Everything is answered from memory: the disk is not needed after loading.
        world.Fs.Unavailable = true;
        Sample.AssertSameContent(a, restarted.Get(Sample.DiscA));
        Sample.AssertSameContent(b, restarted.Get(Sample.DiscB));
        Sample.AssertSameContent(c, restarted.Get(Sample.DiscC));
        Assert.Equal(new[] { Sample.DiscA.Value, Sample.DiscB.Value }.OrderBy(x => x), restarted.GetReading().Identities().OrderBy(x => x));
        Assert.Equal(new[] { Sample.DiscC.Value }, restarted.GetFinished().Identities());
    }

    // @spec REC-007
    [Fact]
    public async Task A_first_start_with_no_records_loads_nothing()
    {
        var world = new World();

        var store = await world.StartAppAsync();

        Assert.Null(store.Get(Sample.DiscA));
        Assert.Empty(store.GetReading());
        Assert.Empty(store.GetFinished());
        Assert.Empty(store.GetProblemEntries());
    }
}
