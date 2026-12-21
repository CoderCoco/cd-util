using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;

namespace CdUtil.Tests.DiscRecord;

public class DamagedOrNewerTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    /// <summary>Three discs on disc: A (reading), B (finished), C (file disc, reading).</summary>
    private static async Task<World> WorldWithThreeDiscsAsync()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB), None);
        await store.CreateAsync(Sample.NewDisc(Sample.DiscC, tracks: 0, files: 2), None);
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Placed);
        world.Diagnostics.Lines.Clear();
        return world;
    }

    private static byte[] Damaged(World world, string path, string how)
    {
        var good = world.Fs.ReadAllBytes(path);
        return how switch
        {
            "empty" => Array.Empty<byte>(),
            "cut short" => good.AsSpan(0, good.Length / 2).ToArray(),
            "not json" => Encoding.UTF8.GetBytes("this is not a record {{{"),
            "no schema version" => WithoutSchemaVersion(good),
            _ => throw new ArgumentOutOfRangeException(nameof(how)),
        };
    }

    private static byte[] WithoutSchemaVersion(byte[] record)
    {
        var root = JsonNode.Parse(record)!.AsObject();
        Assert.True(root.Remove(DiscRecordStore.SchemaVersionPropertyName), "The record file has no schema version.");
        return JsonSerializer.SerializeToUtf8Bytes(root);
    }

    // @spec REC-030, REC-040
    [Theory]
    [InlineData("empty")]
    [InlineData("cut short")]
    [InlineData("not json")]
    [InlineData("no schema version")]
    public async Task A_record_file_that_cannot_be_parsed_is_renamed_unreadable_logged_and_its_disc_is_unknown(string how)
    {
        var world = await WorldWithThreeDiscsAsync();
        var path = world.RecordFileOf(Sample.DiscA);
        var damaged = Damaged(world, path, how);
        world.Fs.WriteAllBytes(path, damaged);

        var store = await world.StartAppAsync();

        Assert.False(world.Fs.FileExists(path));
        Assert.True(world.Fs.FileExists(path + ".unreadable"));
        Assert.Equal(damaged, world.Fs.ReadAllBytes(path + ".unreadable"));
        Assert.Contains(world.Diagnostics.Lines, l => l.Disc == Sample.DiscA || l.Message.Contains(Sample.DiscA.Value, StringComparison.Ordinal));
        Assert.Null(store.Get(Sample.DiscA));
        Assert.False(store.IsFromNewerVersion(Sample.DiscA));
        Assert.DoesNotContain(Sample.DiscA.Value, store.GetReading().Identities());
    }

    // @spec REC-030
    [Fact]
    public async Task A_disc_whose_record_was_unreadable_is_started_as_a_new_disc_and_stays_known_afterwards()
    {
        var world = await WorldWithThreeDiscsAsync();
        var path = world.RecordFileOf(Sample.DiscA);
        world.Fs.WriteAllBytes(path, Encoding.UTF8.GetBytes("{ \"half\": "));
        var store = await world.StartAppAsync();
        world.Working.DeletedDiscs.Clear();

        var created = await store.CreateAsync(Sample.NewDisc(Sample.DiscA, firstInserted: Sample.Inserted.AddDays(30)), None);

        Assert.Equal(DiscState.Reading, created.State);
        var restarted = await world.StartAppAsync();
        Sample.AssertSameContent(created, restarted.Get(Sample.DiscA));
        Assert.True(world.Fs.FileExists(path + ".unreadable"));
        Assert.Empty(world.Working.DeletedDiscs);
    }

    // @spec REC-031
    [Fact]
    public async Task The_working_files_of_a_disc_whose_record_cannot_be_parsed_are_deleted()
    {
        var world = await WorldWithThreeDiscsAsync();
        world.Fs.WriteAllBytes(world.RecordFileOf(Sample.DiscA), Encoding.UTF8.GetBytes("this is not a record {{{"));
        Assert.Empty(world.Working.DeletedDiscs);

        await world.StartAppAsync();

        Assert.Equal(new[] { Sample.DiscA }, world.Working.DeletedDiscs);
    }

    // @spec REC-032
    [Fact]
    public async Task A_record_file_of_a_newer_schema_and_its_working_files_are_left_unchanged()
    {
        var world = await WorldWithThreeDiscsAsync();
        var path = world.RecordFileOf(Sample.DiscA);
        var newer = world.SetSchemaVersionOnDisk(Sample.DiscA, DiscRecordStore.CurrentSchemaVersion + 1);
        var workFile = world.Working.GetDiscFolder(Sample.DiscA) + @"\track01.pcm";
        world.Fs.WriteAllBytes(workFile, new byte[] { 1, 2, 3, 4 });
        var opsBefore = world.Fs.Ops.Count;

        var store = await world.StartAppAsync();
        await store.SetItemStatesAsync(Sample.DiscC, PartKind.AudioFiles, ItemState.Read, ItemState.Pending);
        await world.StartAppAsync();

        Assert.Equal(newer, world.Fs.ReadAllBytes(path));
        Assert.False(world.Fs.FileExists(path + ".unreadable"));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, world.Fs.ReadAllBytes(workFile));
        Assert.Empty(world.Working.DeletedDiscs);
        Assert.DoesNotContain(
            world.Fs.Ops.Skip(opsBefore),
            o => string.Equals(o.Path, path, StringComparison.OrdinalIgnoreCase) || string.Equals(o.Destination, path, StringComparison.OrdinalIgnoreCase));
    }

    // @spec REC-033
    [Fact]
    public async Task A_disc_whose_record_has_a_newer_schema_is_reported_as_handled_by_a_newer_version_and_has_no_entry()
    {
        var world = await WorldWithThreeDiscsAsync();
        world.SetSchemaVersionOnDisk(Sample.DiscA, DiscRecordStore.CurrentSchemaVersion + 1);

        var store = await world.StartAppAsync();

        Assert.True(store.IsFromNewerVersion(Sample.DiscA));
        Assert.Null(store.Get(Sample.DiscA));
        Assert.DoesNotContain(Sample.DiscA.Value, store.GetReading().Identities());

        // Only that disc: a disc of this version and a disc never seen are not reported so.
        Assert.False(store.IsFromNewerVersion(Sample.DiscB));
        Assert.False(store.IsFromNewerVersion(Sample.DiscD));
    }

    // @spec REC-034
    [Fact]
    public async Task An_unparseable_record_and_a_newer_record_do_not_stop_the_other_discs_loading()
    {
        var world = await WorldWithThreeDiscsAsync();
        var before = await world.StartAppAsync();
        var b = before.Get(Sample.DiscB);
        await before.CreateAsync(Sample.NewDisc(Sample.DiscD), None);
        var d = await before.SetItemStatesAsync(Sample.DiscD, PartKind.AudioTracks, ItemState.Read, ItemState.Read, ItemState.Placed);
        world.Fs.WriteAllBytes(world.RecordFileOf(Sample.DiscA), Encoding.UTF8.GetBytes("this is not a record {{{"));
        world.SetSchemaVersionOnDisk(Sample.DiscC, DiscRecordStore.CurrentSchemaVersion + 1);

        var store = await world.StartAppAsync();

        Assert.NotNull(b);
        Sample.AssertSameContent(b, store.Get(Sample.DiscB));
        Sample.AssertSameContent(d, store.Get(Sample.DiscD));
        Assert.Equal(new[] { Sample.DiscB.Value }, store.GetFinished().Identities());
        Assert.Equal(new[] { Sample.DiscD.Value }, store.GetWithItemsRead().Identities());
        Assert.Null(store.Get(Sample.DiscA));
        Assert.Null(store.Get(Sample.DiscC));
        Assert.True(store.IsFromNewerVersion(Sample.DiscC));
        Assert.Equal(new[] { Sample.DiscA }, world.Working.DeletedDiscs);
    }
}
