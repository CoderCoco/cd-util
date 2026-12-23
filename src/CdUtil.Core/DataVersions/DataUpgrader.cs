using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;
using CdUtil.Core.FileDiscCopy;
using CdUtil.Core.RipPipeline;

namespace CdUtil.Core.DataVersions;

/// <summary>
/// What an upgrade could not do. <see cref="FailedDiscs"/> have a file left as it was.
/// <see cref="Retired"/> are files older than any step the app still has.
/// </summary>
public sealed record UpgradeResult(
    bool BackupFailed,
    bool SettingsFailed,
    IReadOnlyList<DiscIdentity> FailedDiscs,
    IReadOnlyList<string> Retired)
{
    public static readonly UpgradeResult Nothing = new(false, false, Array.Empty<DiscIdentity>(), Array.Empty<string>());
}

public interface IDataUpgrade
{
    /// <summary>Brings every saved file to the current data version, before anything else reads it.</summary>
    Task<UpgradeResult> RunAsync(CancellationToken cancellationToken);
}

// @spec DATA-010, DATA-011, DATA-012, DATA-013, DATA-014, DATA-015, DATA-016, DATA-017, DATA-018, DATA-019, DATA-021, DATA-033
public sealed class DataUpgrader(IFileSystem files, ISystemInfo systemInfo, IDiagnostics diagnostics, Func<DateTimeOffset> now)
    : IDataUpgrade
{
    private const string Component = "DataVersions";
    private const string SettingsFileName = "settings.json";
    private const string WorkFolderName = "work";

    private enum Kind
    {
        Checkpoint,
        Record,
        Problems,
        Settings,
    }

    private sealed record Saved(string Path, Kind Kind, DiscIdentity? Disc, JsonObject Content, long Version);

    public async Task<UpgradeResult> RunAsync(CancellationToken cancellationToken)
    {
        var root = systemInfo.LocalDataFolder;
        var saved = Find(root, cancellationToken);
        foreach (var version in saved.GroupBy(f => f.Version).OrderBy(g => g.Key))
        {
            diagnostics.Log(LogLevel.Info, Component, null, $"Saved data: {version.Count()} at version {version.Key}.");
        }

        var retired = saved.Where(f => f.Version < DataVersion.Oldest).ToList();
        foreach (var file in retired)
        {
            diagnostics.Log(LogLevel.Warning, Component, file.Disc,
                $"{file.Path} is too old to upgrade; open it with the data-v{DataVersion.Oldest} build first.");
        }

        var due = saved.Where(f => f.Version >= DataVersion.Oldest && f.Version < DataVersion.Current).ToList();
        if (due.Count == 0)
        {
            return UpgradeResult.Nothing with { Retired = retired.Select(f => f.Path).ToList() };
        }

        try
        {
            await BackUpAsync(root, due, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            diagnostics.Log(LogLevel.Error, Component, null, $"Nothing was upgraded: the data could not be backed up: {error.Message}");
            return UpgradeResult.Nothing with { BackupFailed = true };
        }

        // Read before any record changes: which discs had no stage.
        var stageless = saved
            .Where(f => f.Kind == Kind.Record && f.Content["entry"] is JsonObject entry && entry["stage"] is null)
            .Select(f => f.Disc!.Value)
            .ToHashSet();

        var failed = new HashSet<DiscIdentity>(retired.Where(f => f.Disc is not null).Select(f => f.Disc!.Value));
        var settingsFailed = false;
        var upgraded = 0;
        foreach (var file in due.OrderBy(f => f.Kind))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.Disc is { } disc && failed.Contains(disc))
            {
                continue;
            }

            try
            {
                if (file.Kind == Kind.Checkpoint && file.Content.ContainsKey("Pass") && stageless.Contains(file.Disc!.Value))
                {
                    files.DeleteFile(file.Path);
                }
                else
                {
                    var content = Upgrade(file);
                    await ReplaceAsync(file.Path, content, cancellationToken).ConfigureAwait(false);
                }

                upgraded++;
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                diagnostics.Log(LogLevel.Error, Component, file.Disc, $"{file.Path} could not be upgraded and is left as it was: {error.Message}");
                if (file.Disc is { } owner)
                {
                    failed.Add(owner);
                }

                settingsFailed |= file.Kind == Kind.Settings;
            }
        }

        diagnostics.Log(LogLevel.Info, Component, null, $"Upgraded {upgraded} of {due.Count} saved files to version {DataVersion.Current}.");
        return new UpgradeResult(false, settingsFailed, failed.ToList(), retired.Select(f => f.Path).ToList());
    }

    /// <summary>Every saved file that can be read as JSON; the rest are their owners' to deal with.</summary>
    private List<Saved> Find(string root, CancellationToken cancellationToken)
    {
        var found = new List<Saved>();

        void Add(string path, Kind kind, DiscIdentity? disc)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var stream = files.OpenRead(path);
                if (JsonNode.Parse(stream) is not JsonObject content)
                {
                    return;
                }

                long version;
                if (content[DataVersion.PropertyName] is JsonValue value && value.TryGetValue<long>(out var number))
                {
                    version = number;
                }
                else if (kind is Kind.Settings or Kind.Checkpoint && !content.ContainsKey(DataVersion.PropertyName))
                {
                    version = 1;
                }
                else
                {
                    return;
                }

                found.Add(new Saved(path, kind, disc, content, version));
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                diagnostics.Log(LogLevel.Warning, Component, disc, $"{path} could not be read for upgrading: {error.Message}");
            }
        }

        var work = Path.Combine(root, WorkFolderName);
        if (files.DirectoryExists(work))
        {
            foreach (var path in files.ListFiles(work, recursive: true).Where(p => p.EndsWith(".state", StringComparison.OrdinalIgnoreCase)))
            {
                Add(path, Kind.Checkpoint, new DiscIdentity(path[(work.Length + 1)..].Split('\\')[0]));
            }
        }

        var discs = Path.Combine(root, DiscRecordStore.DiscsFolderName);
        if (files.DirectoryExists(discs))
        {
            foreach (var path in files.ListFiles(discs, recursive: false).Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                Add(path, Kind.Record, new DiscIdentity(Path.GetFileNameWithoutExtension(path)));
            }
        }

        var problems = Path.Combine(root, DiscRecordStore.ProblemsFileName);
        if (files.FileExists(problems))
        {
            Add(problems, Kind.Problems, null);
        }

        var settings = Path.Combine(root, SettingsFileName);
        if (files.FileExists(settings))
        {
            Add(settings, Kind.Settings, null);
        }

        return found;
    }

    private async Task BackUpAsync(string root, IReadOnlyList<Saved> due, CancellationToken cancellationToken)
    {
        var name = $@"{root}\backup\before-v{DataVersion.Current}-{now():yyyyMMdd-HHmmss}";
        var folder = name;
        for (var n = 2; files.DirectoryExists(folder); n++)
        {
            folder = $"{name}-{n}";
        }

        foreach (var file in due)
        {
            var target = folder + file.Path[root.Length..];
            files.CreateFolder(target[..target.LastIndexOf('\\')]);
            using var source = files.OpenRead(file.Path);
            using var copy = files.OpenWrite(target, WriteMode.Create);
            await source.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            await files.FlushToDeviceAsync(copy, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The file at the current version, checked to load.</summary>
    private static byte[] Upgrade(Saved file)
    {
        var content = file.Content;
        for (var version = file.Version; version < DataVersion.Current; version++)
        {
            if (version == 1)
            {
                switch (file.Kind)
                {
                    case Kind.Record: UpgradeSteps.RecordTo2(content); break;
                    case Kind.Settings: UpgradeSteps.SettingsTo2(content); break;
                    case Kind.Checkpoint: UpgradeSteps.CheckpointTo2(content); break;
                }
            }

            content[DataVersion.PropertyName] = version + 1;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(content, new JsonSerializerOptions { WriteIndented = true });
        switch (file.Kind)
        {
            case Kind.Record:
                RecordJson.DeserializeEntry(bytes);
                break;
            case Kind.Problems:
                RecordJson.DeserializeProblems(bytes);
                break;
            case Kind.Checkpoint when content.ContainsKey("Pass"):
                JsonSerializer.Deserialize<TrackCheckpoint>(bytes);
                break;
            case Kind.Checkpoint:
                JsonSerializer.Deserialize<CopyCheckpoint>(bytes);
                break;
        }

        return bytes;
    }

    private async Task ReplaceAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        var temporary = path + ".tmp";
        using (var stream = files.OpenWrite(temporary, WriteMode.Create))
        {
            stream.Write(content, 0, content.Length);
            await files.FlushToDeviceAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        files.MoveFile(temporary, path, replace: true);
    }
}
