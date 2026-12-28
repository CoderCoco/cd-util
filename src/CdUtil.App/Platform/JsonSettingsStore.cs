using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;
using CdUtil.Core.DataVersions;

namespace CdUtil.App.Platform;

/// <summary>
/// Settings in <c>settings.json</c> in the local data folder, replaced in one step. A file that
/// cannot be parsed is set aside and counts as never set up; a file that cannot be read throws.
/// </summary>
// @spec SES-002, SES-012, SES-142, SES-245, SES-335
public sealed class JsonSettingsStore(string folder) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly string _path = Path.Combine(folder, "settings.json");

    private sealed record Stored(string? Drive, char? DriveLetter, string? SaveFolder, uint SaveVolumeSerialNumber, bool Verify = true, bool EjectWhenRead = true, OutputFormats OutputFormats = OutputFormats.Both,
        bool CompareWithOtherRips = true, bool LabelDamagedTracks = true, int? DriveReadRetries = null, bool Repair = true, bool RepairOnCard = true)
    {
        [JsonPropertyName(DataVersion.PropertyName)]
        public int SchemaVersion { get; init; } = DataVersion.Current;

        public bool? LabelledAtLastStart { get; init; }

        /// <summary>Settings this build does not know, written back as they were.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }

    public async Task<AppSettings?> LoadAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
            Stored? stored;
            try
            {
                stored = JsonSerializer.Deserialize<Stored>(bytes, Options);
            }
            catch (JsonException)
            {
                stored = null;
            }

            if (stored is null)
            {
                File.Move(_path, _path + ".unreadable", overwrite: true);
                return null;
            }

            return new AppSettings(
                stored.Drive is { } drive ? new DriveKey(drive) : null,
                stored.DriveLetter,
                stored.SaveFolder is { } save ? new SaveFolder(save, stored.SaveVolumeSerialNumber) : null,
                stored.Verify,
                stored.EjectWhenRead,
                // Settings naming neither format count as naming none, which is both.
                (stored.OutputFormats & OutputFormats.Both) is var chosen && chosen != 0 ? chosen : OutputFormats.Both,
                stored.CompareWithOtherRips,
                stored.LabelDamagedTracks,
                stored.DriveReadRetries)
            {
                // @spec SES-216
                Repair = stored.Repair,
                RepairOnCard = stored.RepairOnCard,
                LabelledAtLastStart = stored.LabelledAtLastStart,
            };
        }
        finally
        {
            _turn.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var stored = new Stored(
            settings.Drive?.Value,
            settings.DriveLetter,
            settings.SaveFolder?.Path,
            settings.SaveFolder?.VolumeSerialNumber ?? 0,
            settings.Verify,
            settings.EjectWhenRead,
            settings.OutputFormats,
            settings.CompareWithOtherRips,
            settings.LabelDamagedTracks,
            settings.DriveReadRetries,
            settings.Repair,
            settings.RepairOnCard)
        {
            LabelledAtLastStart = settings.LabelledAtLastStart,
        };
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Settings of another data version are not this build's to write over.
            // @spec DATA-017, DATA-020
            var (version, unknown) = await ReadKeptAsync(cancellationToken).ConfigureAwait(false);
            if (version is { } found && found != DataVersion.Current)
            {
                return;
            }

            stored.Unknown = unknown;
            Directory.CreateDirectory(folder);
            var temporary = _path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, stored, Options, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>The version of the file there is, and what it holds that this build does not know.</summary>
    // @spec DATA-002, DATA-003
    private async Task<(int? Version, Dictionary<string, JsonElement>? Unknown)> ReadKeptAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return (null, null);
        }

        var bytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var versioned = document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(DataVersion.PropertyName, out _);
            var stored = JsonSerializer.Deserialize<Stored>(bytes, Options);
            return stored is null ? (null, null) : (versioned ? stored.SchemaVersion : 1, stored.Unknown);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
