using System.IO;
using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// Settings in <c>settings.json</c> in the local data folder, replaced in one step. A file that
/// cannot be parsed is set aside and counts as never set up; a file that cannot be read throws.
/// </summary>
// @spec SES-002, SES-012, SES-142, SES-245, SES-283
public sealed class JsonSettingsStore(string folder) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly string _path = Path.Combine(folder, "settings.json");

    private sealed record Stored(string? Drive, char? DriveLetter, string? SaveFolder, uint SaveVolumeSerialNumber, bool Verify = true, bool EjectWhenRead = true, OutputFormats OutputFormats = OutputFormats.Both,
        bool CompareWithOtherRips = true, bool LabelDamagedTracks = true, int? DriveReadRetries = null, bool Repair = true, bool RepairOnCard = true);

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
            settings.RepairOnCard);
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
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
}
