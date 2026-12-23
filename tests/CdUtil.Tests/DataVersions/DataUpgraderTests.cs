using System.Text;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;
using CdUtil.Core.DataVersions;
using CdUtil.Core.DiscRecord;
using CdUtil.Tests.DiscRecord;

namespace CdUtil.Tests.DataVersions;

public sealed class DataUpgraderTests
{
    private const string Data = World.LocalData;
    private const string Backup = Data + @"\backup\before-v2-20261223-120000";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly World _world = new();

    private static string RecordPath => World.DiscsFolder + @"\" + Sample.DiscA.Value + ".json";
    private static string WorkFolder => Data + @"\work\" + Sample.DiscA.Value;
    private const string SettingsPath = Data + @"\settings.json";

    private Task<UpgradeResult> UpgradeAsync()
        => new DataUpgrader(_world.Fs, _world.SystemInfo, _world.Diagnostics, () => Now).RunAsync(CancellationToken.None);

    private void Write(string path, string text) => _world.Fs.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

    private JsonObject Read(string path) => JsonNode.Parse(_world.Fs.ReadAllBytes(path))!.AsObject();

    /// <summary>A record as a version 1 app wrote it, with nothing it could leave out.</summary>
    private async Task<JsonObject> WriteOldRecordAsync(Action<JsonObject>? change = null)
    {
        var store = await _world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), CancellationToken.None);
        var root = Read(RecordPath);
        root["schemaVersion"] = 1;
        var entry = root["entry"]!.AsObject();
        foreach (var name in new[] { "outputFormats", "compareOn", "repairOn" })
        {
            entry.Remove(name);
        }

        change?.Invoke(entry);
        Write(RecordPath, root.ToJsonString());
        return root;
    }

    private static JsonObject Item(JsonObject entry, int index) => entry["parts"]![0]!["items"]![index]!.AsObject();

    // @spec DATA-010, DATA-030
    [Fact]
    public async Task An_old_record_is_written_out_in_full_and_loads()
    {
        await WriteOldRecordAsync(entry =>
            Item(entry, 0)["heard"] = JsonNode.Parse("""[{"startSector":0,"lengthSectors":75,"fine":true}]"""));

        var result = await UpgradeAsync();

        var root = Read(RecordPath);
        Assert.Equal(2, root["schemaVersion"]!.GetValue<int>());
        var entry = root["entry"]!.AsObject();
        Assert.Equal("Both", entry["outputFormats"]!.GetValue<string>());
        Assert.True(entry["compareOn"]!.GetValue<bool>());
        Assert.True(entry["repairOn"]!.GetValue<bool>());
        Assert.Equal(1, Item(entry, 0)["heard"]![0]!["rating"]!.GetValue<int>());
        Assert.Empty(result.FailedDiscs);
        Assert.NotNull((await _world.StartAppAsync()).Get(Sample.DiscA));
    }

    // @spec DATA-031, DATA-034
    [Theory]
    [InlineData(750, " (SONG DAMAGED)")]
    [InlineData(749, "")]
    public async Task A_mark_without_a_label_gets_one_and_the_track_is_pending(int sectors, string label)
    {
        await WriteOldRecordAsync(entry =>
        {
            entry["state"] = "Finished";
            var item = Item(entry, 0);
            item["state"] = "Placed";
            item["mark"] = JsonNode.Parse($$"""{"sectors":{{sectors}},"pending":false}""");
        });

        await UpgradeAsync();

        var mark = Item(Read(RecordPath)["entry"]!.AsObject(), 0)["mark"]!;
        Assert.Equal(label, mark["label"]!.GetValue<string>());
        Assert.True(mark["pending"]!.GetValue<bool>());
    }

    // @spec DATA-034
    [Fact]
    public async Task Only_tracks_with_something_to_label_are_made_pending()
    {
        await WriteOldRecordAsync(entry =>
        {
            entry["state"] = "Finished";
            foreach (var index in new[] { 0, 1 })
            {
                Item(entry, index)["state"] = "Placed";
            }

            Item(entry, 0)["flaggedRegions"] = JsonNode.Parse(
                """[{"kind":"Unreadable","startSector":0,"lengthSectors":10,"skippedForDrops":false}]""");
        });

        await UpgradeAsync();

        var entry = Read(RecordPath)["entry"]!.AsObject();
        Assert.True(Item(entry, 0)["mark"]!["pending"]!.GetValue<bool>());
        Assert.Null(Item(entry, 1)["mark"]);
    }

    // @spec DATA-002, DATA-032
    [Fact]
    public async Task Settings_get_every_setting_and_keep_what_they_held()
    {
        Write(SettingsPath, """{"Drive":"SN-1","Verify":false,"Unheard":7}""");

        await UpgradeAsync();

        var settings = Read(SettingsPath);
        Assert.Equal(2, settings["schemaVersion"]!.GetValue<int>());
        Assert.False(settings["Verify"]!.GetValue<bool>());
        Assert.True(settings["EjectWhenRead"]!.GetValue<bool>());
        Assert.Equal((int)OutputFormats.Both, settings["OutputFormats"]!.GetValue<int>());
        Assert.True(settings["CompareWithOtherRips"]!.GetValue<bool>());
        Assert.True(settings["LabelDamagedTracks"]!.GetValue<bool>());
        Assert.True(settings["Repair"]!.GetValue<bool>());
        Assert.True(settings.ContainsKey("DriveReadRetries"));
        Assert.Equal(7, settings["Unheard"]!.GetValue<int>());
    }

    // @spec DATA-033
    [Fact]
    public async Task A_checkpoint_naming_a_pass_on_a_disc_with_no_stage_is_removed()
    {
        await WriteOldRecordAsync();
        Write(WorkFolder + @"\track01.state", """{"Pass":1,"NextSector":100}""");
        Write(WorkFolder + @"\filestate\a.mp3.state", """{"Position":10,"PrefixHash":null,"Drops":0,"Mismatches":0}""");

        await UpgradeAsync();

        Assert.False(_world.Fs.FileExists(WorkFolder + @"\track01.state"));
        Assert.True(_world.Fs.FileExists(Backup + @"\work\" + Sample.DiscA.Value + @"\track01.state"));
        Assert.Equal(2, Read(WorkFolder + @"\filestate\a.mp3.state")["schemaVersion"]!.GetValue<int>());
    }

    // @spec DATA-030, DATA-033
    [Fact]
    public async Task A_checkpoint_of_a_disc_with_a_stage_is_kept_with_its_lowered_speed()
    {
        await WriteOldRecordAsync(entry => entry["stage"] = "FirstRead");
        Write(WorkFolder + @"\track01.state", """{"Pass":0,"NextSector":100,"SpeedReduced":true}""");

        await UpgradeAsync();

        var state = Read(WorkFolder + @"\track01.state");
        Assert.Equal(100, state["NextSector"]!.GetValue<int>());
        Assert.Equal((int)ReadSpeedLevel.Four, state["SpeedLevel"]!.GetValue<int>());
        Assert.False(state.ContainsKey("SpeedReduced"));
    }

    // @spec DATA-011, DATA-013
    [Fact]
    public async Task Originals_are_backed_up_and_an_earlier_backup_is_never_written_into()
    {
        Write(SettingsPath, """{"Verify":false}""");
        Write(Backup + @"\settings.json", "earlier");

        await UpgradeAsync();

        Assert.Equal("earlier", Encoding.UTF8.GetString(_world.Fs.ReadAllBytes(Backup + @"\settings.json")));
        Assert.Equal("""{"Verify":false}""", Encoding.UTF8.GetString(_world.Fs.ReadAllBytes(Backup + @"-2\settings.json")));
    }

    // @spec DATA-010
    [Fact]
    public async Task Current_data_is_left_as_it_is_and_nothing_is_backed_up()
    {
        const string current = """{"schemaVersion":2}""";
        Write(SettingsPath, current);

        await UpgradeAsync();

        Assert.Equal(current, Encoding.UTF8.GetString(_world.Fs.ReadAllBytes(SettingsPath)));
        Assert.DoesNotContain(_world.Fs.AllFiles, p => p.Contains(@"\backup\", StringComparison.OrdinalIgnoreCase));
    }

    // @spec DATA-012
    [Fact]
    public async Task A_failed_backup_changes_nothing()
    {
        await WriteOldRecordAsync();
        Write(SettingsPath, """{"Verify":false}""");
        // A file where the backup folder goes.
        Write(Data + @"\backup", "in the way");
        var before = _world.Fs.AllFiles.ToDictionary(p => p, p => _world.Fs.ReadAllBytes(p));

        var result = await UpgradeAsync();

        Assert.True(result.BackupFailed);
        Assert.Equal(before.Count, _world.Fs.AllFiles.Count);
        Assert.All(before, f => Assert.Equal(f.Value, _world.Fs.ReadAllBytes(f.Key)));
    }

    // @spec DATA-015, DATA-016
    [Fact]
    public async Task A_record_that_does_not_load_after_its_step_is_left_and_the_rest_upgrade()
    {
        const string broken = """{"schemaVersion":1,"entry":{"identity":{"value":"x"}}}""";
        Write(RecordPath, broken);
        Write(SettingsPath, """{"Verify":false}""");

        var result = await UpgradeAsync();

        Assert.Equal(Sample.DiscA, Assert.Single(result.FailedDiscs));
        Assert.Equal(broken, Encoding.UTF8.GetString(_world.Fs.ReadAllBytes(RecordPath)));
        Assert.Equal(2, Read(SettingsPath)["schemaVersion"]!.GetValue<int>());
        var store = await _world.StartAppAsync();
        Assert.True(store.IsNotUpgraded(Sample.DiscA));
        Assert.True(_world.Fs.FileExists(RecordPath));
    }

    // @spec DATA-019
    [Fact]
    public async Task Each_start_logs_the_files_at_each_version()
    {
        Write(SettingsPath, """{"Verify":false}""");

        await UpgradeAsync();

        Assert.Contains(_world.Diagnostics.Lines, l => l.Message.Contains("1 at version 1"));
    }
}
