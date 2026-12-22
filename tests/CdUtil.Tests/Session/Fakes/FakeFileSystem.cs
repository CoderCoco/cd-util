using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

/// <summary>An in-memory file system with the failures the save-folder check must notice.</summary>
internal sealed class FakeFileSystem : IFileSystem
{
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<char, AttachedVolume> Volumes { get; } = new();

    public bool FailCreateFolder { get; set; }

    public bool FailWrite { get; set; }

    public bool FailDeleteFile { get; set; }

    public List<string> CreatedFolders { get; } = new();

    public List<string> WrittenFiles { get; } = new();

    public List<string> DeletedFiles { get; } = new();

    public List<string> DeletedFolders { get; } = new();

    public IReadOnlyCollection<string> Files => _files;

    public event EventHandler? VolumesChanged;

    public void AddVolume(char letter, uint serial, string label = "VOL") =>
        Volumes[char.ToUpperInvariant(letter)] = new AttachedVolume(char.ToUpperInvariant(letter), serial, label, 50_000_000_000, 64_000_000_000);

    public void RemoveVolume(char letter) => Volumes.Remove(char.ToUpperInvariant(letter));

    public void AddFolder(string path) => _folders.Add(path.TrimEnd('\\'));

    public void RaiseVolumesChanged() => VolumesChanged?.Invoke(this, EventArgs.Empty);

    public bool FileExists(string path) => OnVolume(path) && _files.Contains(path);

    public bool DirectoryExists(string path) => OnVolume(path) && (_folders.Contains(path.TrimEnd('\\')) || path.TrimEnd('\\').Length == 2);

    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A file that exists with this size.</summary>
    public void AddFile(string path, long size)
    {
        _files.Add(path);
        _sizes[path] = size;
    }

    public long GetFileSize(string path) => _sizes.GetValueOrDefault(path);

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        RequireVolume(folder);
        var prefix = folder.TrimEnd('\\') + "\\";
        return _files
            .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (recursive || !f[prefix.Length..].Contains('\\')))
            .ToList();
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        RequireVolume(folder);
        var prefix = folder.TrimEnd('\\') + "\\";
        return _folders
            .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !f[prefix.Length..].Contains('\\'))
            .ToList();
    }

    public void CreateFolder(string path)
    {
        RequireVolume(path);
        if (FailCreateFolder)
        {
            throw new FileSystemException(FileFailureKind.Other, "Access to the path is denied.");
        }

        CreatedFolders.Add(path);
        _folders.Add(path.TrimEnd('\\'));
    }

    public void DeleteFolder(string path, bool recursive)
    {
        RequireVolume(path);
        DeletedFolders.Add(path);
        _folders.Remove(path.TrimEnd('\\'));
    }

    public void DeleteFile(string path)
    {
        RequireVolume(path);
        if (FailDeleteFile)
        {
            throw new FileSystemException(FileFailureKind.Other, "Access to the path is denied.");
        }

        DeletedFiles.Add(path);
        _files.Remove(path);
    }

    public Stream OpenRead(string path)
    {
        RequireVolume(path);
        return new MemoryStream();
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        RequireVolume(path);
        var slash = path.LastIndexOf('\\');
        var parent = slash > 2 ? path[..slash] : path[..2];
        if (FailWrite || !DirectoryExists(parent))
        {
            throw new FileSystemException(FileFailureKind.Other, "Cannot write here.");
        }

        WrittenFiles.Add(path);
        _files.Add(path);
        return new MemoryStream();
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken) => Task.CompletedTask;

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        RequireVolume(sourcePath);
        _files.Remove(sourcePath);
        _files.Add(destinationPath);
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        RequireVolume(sourcePath);
        _folders.Remove(sourcePath.TrimEnd('\\'));
        _folders.Add(destinationPath.TrimEnd('\\'));
    }

    public IReadOnlyList<AttachedVolume> ListVolumes() => Volumes.Values.ToList();

    public AttachedVolume? GetVolume(string path) =>
        path.Length >= 2 && path[1] == ':' ? Volumes.GetValueOrDefault(char.ToUpperInvariant(path[0])) : null;

    private bool OnVolume(string path) => GetVolume(path) is not null;

    private void RequireVolume(string path)
    {
        if (!OnVolume(path))
        {
            throw new FileSystemException(FileFailureKind.VolumeGone, "The volume is not attached.");
        }
    }
}
