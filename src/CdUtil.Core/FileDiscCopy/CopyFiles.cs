using System.Text.Json;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.FileDiscCopy;

/// <summary>Where a byte position, and what is counted against a file, is remembered across restarts.</summary>
internal sealed record CopyCheckpoint(long Position, string? PrefixHash, int Drops, int Mismatches)
{
    // @spec DATA-001, DATA-003
    [JsonPropertyName(DataVersions.DataVersion.PropertyName)]
    public int SchemaVersion { get; init; } = DataVersions.DataVersion.Current;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <summary>
/// The files of one copy of one disc file: the bytes and their checkpoint. Working files mirror
/// the disc path under <c>files\</c>; candidates of a copy again mirror it under
/// <c>candidates\</c>. Checkpoints are kept in separate folders so that the first two hold
/// nothing but copied bytes.
/// </summary>
internal sealed record CopyTarget(string Data, string State)
{
    public const string FilesFolder = "files";
    public const string CandidatesFolder = "candidates";
    private const string FileStateFolder = "filestate";
    private const string CandidateStateFolder = "candidatestate";

    public static CopyTarget Working(string discFolder, string discPath) => In(discFolder, FilesFolder, FileStateFolder, discPath);

    public static CopyTarget Candidate(string discFolder, string discPath) => In(discFolder, CandidatesFolder, CandidateStateFolder, discPath);

    public static IEnumerable<string> CandidateRoots(string discFolder)
        => new[] { $@"{discFolder}\{CandidatesFolder}", $@"{discFolder}\{CandidateStateFolder}" };

    public static IEnumerable<string> AllRoots(string discFolder)
        => CandidateRoots(discFolder).Append($@"{discFolder}\{FilesFolder}").Append($@"{discFolder}\{FileStateFolder}");

    private static CopyTarget In(string discFolder, string data, string state, string discPath)
        => new($@"{discFolder}\{data}\{discPath}", $@"{discFolder}\{state}\{discPath}.state");

    public static string ParentOf(string path) => path[..path.LastIndexOf('\\')];

    public CopyCheckpoint Load(IFileSystem files)
    {
        var fresh = new CopyCheckpoint(0, null, 0, 0);
        if (!files.FileExists(State))
        {
            return fresh;
        }

        try
        {
            using var stream = files.OpenRead(State);
            return JsonSerializer.Deserialize<CopyCheckpoint>(stream) ?? fresh;
        }
        catch (JsonException)
        {
            return fresh;
        }
    }

    /// <summary>Replaces the checkpoint in one step.</summary>
    public async Task SaveAsync(IFileSystem files, CopyCheckpoint checkpoint)
    {
        var temporary = State + ".tmp";
        files.CreateFolder(ParentOf(State));
        using (var stream = files.OpenWrite(temporary, WriteMode.Create))
        {
            JsonSerializer.Serialize(stream, checkpoint);
            await files.FlushToDeviceAsync(stream, CancellationToken.None);
        }

        files.MoveFile(temporary, State, replace: true);
    }

    public void Delete(IFileSystem files, bool keepData = false)
    {
        if (!keepData)
        {
            Remove(files, Data);
        }

        Remove(files, State);
    }

    private static void Remove(IFileSystem files, string path)
    {
        if (files.FileExists(path))
        {
            files.DeleteFile(path);
        }
    }
}
