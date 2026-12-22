using System.Text.Json;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRecord;

/// <summary>The content of one <c>discs\&lt;identity&gt;.json</c>.</summary>
internal sealed record RecordFile(int SchemaVersion, DiscRecordEntry Entry);

/// <summary>The content of <c>problems.json</c>.</summary>
internal sealed record ProblemsFile(int SchemaVersion, IReadOnlyList<ProblemEntry> Entries);

/// <summary>The JSON form of the disc record's files.</summary>
internal static class RecordJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    public static byte[] Serialize<T>(T file) => JsonSerializer.SerializeToUtf8Bytes(file, Options);

    /// <summary>
    /// The schema version of a file's content. Throws <see cref="JsonException"/> when the
    /// content is not a JSON object with a whole-number schema version.
    /// </summary>
    // @spec REC-040
    public static long ReadSchemaVersion(byte[] content)
    {
        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(DiscRecordStore.SchemaVersionPropertyName, out var version)
            && version.ValueKind == JsonValueKind.Number
            && version.TryGetInt64(out var number))
        {
            return number;
        }

        throw new JsonException("The file has no schema version.");
    }

    /// <summary>Reads an entry of the current schema; throws <see cref="JsonException"/> when it is incomplete.</summary>
    // @spec REC-045, REC-046, REC-047
    public static DiscRecordEntry DeserializeEntry(byte[] content)
    {
        var entry = JsonSerializer.Deserialize<RecordFile>(content, Options)?.Entry;
        if (entry is not
            {
                Identity.Value.Length: > 0,
                Description: not null,
                Parts: not null,
                SaveFolder.Path: not null,
                OwnedLeafFolders: not null,
            }
            || entry.Parts.Any(p => p is not { Items: not null, Naming.Candidates: not null } || p.Items.Any(i => i is null)))
        {
            throw new JsonException("The record is incomplete.");
        }

        return entry;
    }

    public static IReadOnlyList<ProblemEntry> DeserializeProblems(byte[] content)
    {
        var entries = JsonSerializer.Deserialize<ProblemsFile>(content, Options)?.Entries;
        if (entries is null || entries.Any(e => e?.Reason is null))
        {
            throw new JsonException("The list of problems is incomplete.");
        }

        return entries;
    }
}
