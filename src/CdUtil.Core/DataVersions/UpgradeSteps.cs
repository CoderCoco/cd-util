using System.Text.Json.Nodes;

namespace CdUtil.Core.DataVersions;

/// <summary>
/// The upgrade steps. Each works on a file's JSON alone, in place. A step that nobody needs any more
/// is deleted from here, and <see cref="DataVersion.Oldest"/> raised.
/// </summary>
internal static class UpgradeSteps
{
    private const int RenameSectors = 750;

    // @spec DATA-030, DATA-031, DATA-034
    public static void RecordTo2(JsonObject file)
    {
        var entry = Object(file, "entry");
        SetIfMissing(entry, "outputFormats", "Both");
        SetIfMissing(entry, "compareOn", true);
        SetIfMissing(entry, "repairOn", true);
        var finished = Text(entry["state"]) == "Finished";

        foreach (var item in Objects(entry["parts"]).SelectMany(part => Objects(part["items"])))
        {
            foreach (var heard in Objects(item["heard"]))
            {
                if (heard["rating"] is null && True(heard["fine"]))
                {
                    heard["rating"] = 1;
                }
            }

            var mark = item["mark"] as JsonObject;
            if (mark is not null && mark["label"] is null)
            {
                mark["label"] = mark["sectors"]!.GetValue<int>() >= RenameSectors ? " (SONG DAMAGED)" : "";
            }

            var ripped = item["trackNumber"] is not null && item["libraryFiles"] is JsonArray { Count: > 0 }
                || item["trackNumber"] is not null && Text(item["state"]) == "Placed";
            var labelled = mark is not null
                || item["heard"] is JsonArray { Count: > 0 }
                || item["flaggedRegions"] is JsonArray { Count: > 0 };
            if (finished && ripped && labelled)
            {
                if (mark is null)
                {
                    item["mark"] = mark = new JsonObject { ["sectors"] = 0, ["label"] = "" };
                }

                mark["pending"] = true;
            }
        }
    }

    // @spec DATA-032
    public static void SettingsTo2(JsonObject file)
    {
        foreach (var name in new[] { "Drive", "DriveLetter", "SaveFolder", "DriveReadRetries" })
        {
            SetIfMissing(file, name, null);
        }

        SetIfMissing(file, "SaveVolumeSerialNumber", 0);
        foreach (var name in new[] { "Verify", "EjectWhenRead", "CompareWithOtherRips", "LabelDamagedTracks", "Repair" })
        {
            SetIfMissing(file, name, true);
        }

        // Naming neither format is naming none, which is both.
        if (file["OutputFormats"] is null || file["OutputFormats"]!.GetValue<int>() == 0)
        {
            file["OutputFormats"] = 3;
        }
    }

    // @spec DATA-035
    public static void CheckpointTo2(JsonObject file)
    {
        if (True(file["SpeedReduced"]))
        {
            file["SpeedLevel"] = (int)Contracts.ReadSpeedLevel.Four;
        }

        file.Remove("SpeedReduced");
    }

    private static void SetIfMissing(JsonObject target, string name, JsonNode? value)
    {
        if (!target.ContainsKey(name))
        {
            target[name] = value;
        }
    }

    private static JsonObject Object(JsonObject parent, string name)
        => parent[name] as JsonObject ?? throw new InvalidDataException($"There is no {name}.");

    private static IEnumerable<JsonObject> Objects(JsonNode? array)
        => array is JsonArray list ? list.OfType<JsonObject>() : Enumerable.Empty<JsonObject>();

    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool True(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
}
