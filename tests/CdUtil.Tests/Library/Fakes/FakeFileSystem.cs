using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library.Fakes;

/// <summary>One thing a fake did, in the order it happened, shared by the fake file system and the fake disc record.</summary>
public sealed record JournalEntry(string Op, string Path, string? Path2 = null);

/// <summary>
/// In-memory file system with volumes (letter, serial number, label, free space), which can be
/// detached, re-lettered and filled, and with injectable failures. Every mutating call is
/// written to the journal.
/// </summary>
public sealed class FakeFileSystem : IFileSystem
{
    public const string OpOpenWrite = "open-write";
    public const string OpWrite = "write";
    public const string OpFlush = "flush";
    public const string OpMove = "move";
    public const string OpMoveFolder = "move-folder";
    public const string OpCreateFolder = "create-folder";
    public const string OpDelete = "delete";
    public const string OpDeleteFolder = "delete-folder";
    public const string OpOpenRead = "open-read";

    private sealed class Volume
    {
        public uint Serial;
        public string Label = "";
        public long Free;
        public long Total;
    }

    private sealed class FileEntry
    {
        public byte[]? Data;
        public long Size;
    }

    private readonly Dictionary<char, Volume> _attached = new();
    private readonly Dictionary<string, FileEntry> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<JournalEntry> _journal;

    public FakeFileSystem(List<JournalEntry> journal)
    {
        _journal = journal;
    }

    /// <summary>
    /// Injected failure: given the operation and the path it is about, returns the failure to
    /// throw, or null to let the operation through.
    /// </summary>
    public Func<string, string, FileFailureKind?>? FailWhen { get; set; }

    public event EventHandler? VolumesChanged;

    // ----- test control -----

    public void AttachVolume(char letter, uint serial, string label, long freeBytes, long totalBytes = 0)
    {
        _attached[char.ToUpperInvariant(letter)] = new Volume
        {
            Serial = serial,
            Label = label,
            Free = freeBytes,
            Total = totalBytes == 0 ? freeBytes * 2 : totalBytes,
        };
    }

    /// <summary>Detaches the volume; its files and folders are kept under their letter so they can be moved or re-attached.</summary>
    public void DetachVolume(char letter) => _attached.Remove(char.ToUpperInvariant(letter));

    /// <summary>Moves everything stored under one drive letter to another (the same stick coming back under a new letter).</summary>
    public void ReletterContent(char from, char to)
    {
        from = char.ToUpperInvariant(from);
        to = char.ToUpperInvariant(to);
        foreach (var path in _files.Keys.Where(p => char.ToUpperInvariant(p[0]) == from).ToList())
        {
            var entry = _files[path];
            _files.Remove(path);
            _files[to + path[1..]] = entry;
        }

        foreach (var path in _folders.Where(p => char.ToUpperInvariant(p[0]) == from).ToList())
        {
            _folders.Remove(path);
            _folders.Add(to + path[1..]);
        }
    }

    public void SetFreeBytes(char letter, long freeBytes) => _attached[char.ToUpperInvariant(letter)].Free = freeBytes;

    public long GetFreeBytes(char letter) => _attached[char.ToUpperInvariant(letter)].Free;

    public void RaiseVolumesChanged() => VolumesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Puts a file in place without journal, failure injection or free-space accounting.</summary>
    public void SeedFile(string path, byte[] content)
    {
        path = Norm(path);
        SeedFolder(Parent(path)!);
        _files[path] = new FileEntry { Data = content, Size = content.Length };
    }

    /// <summary>Puts a file of a given size in place without holding its bytes.</summary>
    public void SeedSparseFile(string path, long size)
    {
        path = Norm(path);
        SeedFolder(Parent(path)!);
        _files[path] = new FileEntry { Data = null, Size = size };
    }

    public void SeedFolder(string path)
    {
        path = Norm(path);
        while (!IsRoot(path))
        {
            _folders.Add(path);
            path = Parent(path)!;
        }
    }

    /// <summary>Content of a file whatever the attachment state of its volume.</summary>
    public byte[] ReadAllBytes(string path)
    {
        var entry = _files[Norm(path)];
        return entry.Data ?? throw new InvalidOperationException("Sparse file has no content: " + path);
    }

    /// <summary>True when the file is stored, whatever the attachment state of its volume.</summary>
    public bool HasFile(string path) => _files.ContainsKey(Norm(path));

    /// <summary>True when the folder is stored, whatever the attachment state of its volume.</summary>
    public bool HasFolder(string path) => _folders.Contains(Norm(path));

    /// <summary>Every stored file at or beneath a folder, whatever the attachment state of its volume.</summary>
    public IReadOnlyList<string> FilesUnder(string folder)
    {
        var prefix = Norm(folder) + "\\";
        return _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsUnder(string path, string folder)
    {
        var prefix = Norm(folder) + "\\";
        path = Norm(path);
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(path, Norm(folder), StringComparison.OrdinalIgnoreCase);
    }

    // ----- IFileSystem -----

    public bool FileExists(string path)
    {
        path = Norm(path);
        return IsAttached(path) && _files.ContainsKey(path);
    }

    public bool DirectoryExists(string path)
    {
        path = Norm(path);
        return IsAttached(path) && (IsRoot(path) || _folders.Contains(path));
    }

    public long GetFileSize(string path)
    {
        path = Norm(path);
        RequireVolume(path);
        return _files.TryGetValue(path, out var entry) ? entry.Size : throw Other("File not found: " + path);
    }

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        folder = Norm(folder);
        RequireVolume(folder);
        RequireFolder(folder);
        var prefix = folder.TrimEnd('\\') + "\\";
        return _files.Keys
            .Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Where(p => recursive || !p[prefix.Length..].Contains('\\'))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        folder = Norm(folder);
        RequireVolume(folder);
        RequireFolder(folder);
        var prefix = folder.TrimEnd('\\') + "\\";
        return _folders
            .Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !p[prefix.Length..].Contains('\\'))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void CreateFolder(string path)
    {
        path = Norm(path);
        RequireVolume(path);
        Inject(OpCreateFolder, path);
        _journal.Add(new JournalEntry(OpCreateFolder, path));
        SeedFolder(path);
    }

    public void DeleteFolder(string path, bool recursive)
    {
        path = Norm(path);
        RequireVolume(path);
        Inject(OpDeleteFolder, path);
        RequireFolder(path);
        var prefix = path + "\\";
        var files = _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        var folders = _folders.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!recursive && (files.Count > 0 || folders.Count > 0))
        {
            throw Other("Folder is not empty: " + path);
        }

        _journal.Add(new JournalEntry(OpDeleteFolder, path));
        foreach (var file in files)
        {
            VolumeOf(path).Free += _files[file].Size;
            _files.Remove(file);
        }

        foreach (var sub in folders)
        {
            _folders.Remove(sub);
        }

        _folders.Remove(path);
    }

    public void DeleteFile(string path)
    {
        path = Norm(path);
        RequireVolume(path);
        Inject(OpDelete, path);
        if (!_files.TryGetValue(path, out var entry))
        {
            throw Other("File not found: " + path);
        }

        _journal.Add(new JournalEntry(OpDelete, path));
        VolumeOf(path).Free += entry.Size;
        _files.Remove(path);
    }

    public Stream OpenRead(string path)
    {
        path = Norm(path);
        RequireVolume(path);
        Inject(OpOpenRead, path);
        if (!_files.TryGetValue(path, out var entry))
        {
            throw Other("File not found: " + path);
        }

        return new MemoryStream(entry.Data ?? throw new InvalidOperationException("Sparse file cannot be read: " + path), writable: false);
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        path = Norm(path);
        RequireVolume(path);
        Inject(OpOpenWrite, path);
        RequireFolder(Parent(path) ?? throw Other("No folder: " + path));
        _journal.Add(new JournalEntry(OpOpenWrite, path));

        var volume = VolumeOf(path);
        byte[] initial = Array.Empty<byte>();
        if (_files.TryGetValue(path, out var existing))
        {
            if (mode == WriteMode.Create)
            {
                volume.Free += existing.Size;
            }
            else
            {
                initial = existing.Data ?? throw new InvalidOperationException("Sparse file cannot be opened: " + path);
            }
        }

        var entry = new FileEntry { Data = initial, Size = initial.Length };
        _files[path] = entry;
        return new FakeWriteStream(this, path, entry, initial);
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken)
    {
        var fake = stream as FakeWriteStream ?? throw new InvalidOperationException("FlushToDeviceAsync was given a stream this file system did not open for writing.");
        RequireVolume(fake.Path);
        Inject(OpFlush, fake.Path);
        fake.Flush();
        _journal.Add(new JournalEntry(OpFlush, fake.Path));
        return Task.CompletedTask;
    }

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        sourcePath = Norm(sourcePath);
        destinationPath = Norm(destinationPath);
        RequireVolume(sourcePath);
        RequireVolume(destinationPath);
        Inject(OpMove, sourcePath);
        Inject(OpMove, destinationPath);
        if (char.ToUpperInvariant(sourcePath[0]) != char.ToUpperInvariant(destinationPath[0]))
        {
            throw Other("MoveFile works within one volume only.");
        }

        if (!_files.TryGetValue(sourcePath, out var entry))
        {
            throw Other("File not found: " + sourcePath);
        }

        RequireFolder(Parent(destinationPath)!);
        if (_files.TryGetValue(destinationPath, out var existing) && !string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
        {
            if (!replace)
            {
                throw Other("File already exists: " + destinationPath);
            }

            VolumeOf(destinationPath).Free += existing.Size;
        }

        _journal.Add(new JournalEntry(OpMove, sourcePath, destinationPath));
        _files.Remove(sourcePath);
        _files[destinationPath] = entry;
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        sourcePath = Norm(sourcePath);
        destinationPath = Norm(destinationPath);
        RequireVolume(sourcePath);
        RequireVolume(destinationPath);
        Inject(OpMoveFolder, sourcePath);
        Inject(OpMoveFolder, destinationPath);
        if (char.ToUpperInvariant(sourcePath[0]) != char.ToUpperInvariant(destinationPath[0]))
        {
            throw Other("MoveFolder works within one volume only.");
        }

        RequireFolder(sourcePath);
        RequireFolder(Parent(destinationPath)!);
        if (_folders.Contains(destinationPath) || _files.ContainsKey(destinationPath))
        {
            throw Other("Folder already exists: " + destinationPath);
        }

        _journal.Add(new JournalEntry(OpMoveFolder, sourcePath, destinationPath));
        var prefix = sourcePath + "\\";
        foreach (var file in _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var entry = _files[file];
            _files.Remove(file);
            _files[destinationPath + "\\" + file[prefix.Length..]] = entry;
        }

        foreach (var folder in _folders.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _folders.Remove(folder);
            _folders.Add(destinationPath + "\\" + folder[prefix.Length..]);
        }

        _folders.Remove(sourcePath);
        _folders.Add(destinationPath);
    }

    public IReadOnlyList<AttachedVolume> ListVolumes() =>
        _attached.OrderBy(v => v.Key).Select(v => new AttachedVolume(v.Key, v.Value.Serial, v.Value.Label, v.Value.Free, v.Value.Total)).ToList();

    public AttachedVolume? GetVolume(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var letter = char.ToUpperInvariant(path[0]);
        return _attached.TryGetValue(letter, out var v) ? new AttachedVolume(letter, v.Serial, v.Label, v.Free, v.Total) : null;
    }

    // ----- internals -----

    private static string Norm(string path)
    {
        path = path.Replace('/', '\\');
        if (path.Length >= 2 && path[1] == ':')
        {
            path = char.ToUpperInvariant(path[0]) + path[1..];
        }

        if (path.Length == 2 && path[1] == ':')
        {
            return path + "\\";
        }

        return path.Length > 3 ? path.TrimEnd('\\') : path;
    }

    private static bool IsRoot(string path) => path.Length <= 3;

    private static string? Parent(string path)
    {
        if (IsRoot(path))
        {
            return null;
        }

        var cut = path.LastIndexOf('\\');
        return cut <= 2 ? path[..3] : path[..cut];
    }

    private bool IsAttached(string path) => path.Length > 0 && _attached.ContainsKey(char.ToUpperInvariant(path[0]));

    private Volume VolumeOf(string path) => _attached[char.ToUpperInvariant(path[0])];

    private void RequireVolume(string path)
    {
        if (!IsAttached(path))
        {
            throw new FileSystemException(FileFailureKind.VolumeGone, "No volume is attached at " + path);
        }
    }

    private void RequireFolder(string path)
    {
        if (!IsRoot(path) && !_folders.Contains(path))
        {
            throw Other("Folder not found: " + path);
        }
    }

    private void Inject(string op, string path)
    {
        var kind = FailWhen?.Invoke(op, path);
        if (kind is { } k)
        {
            throw new FileSystemException(k, $"Injected {k} on {op} {path}");
        }
    }

    private static FileSystemException Other(string message) => new(FileFailureKind.Other, message);

    private sealed class FakeWriteStream : MemoryStream
    {
        private readonly FakeFileSystem _owner;
        private readonly FileEntry _entry;
        private long _accounted;

        public FakeWriteStream(FakeFileSystem owner, string path, FileEntry entry, byte[] initial)
        {
            _owner = owner;
            Path = path;
            _entry = entry;
            _accounted = initial.Length;
            if (initial.Length > 0)
            {
                base.Write(initial, 0, initial.Length);
                Position = 0;
            }
        }

        public string Path { get; }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _owner.RequireVolume(Path);
            _owner.Inject(OpWrite, Path);
            var end = Position + count;
            if (end > _accounted)
            {
                var volume = _owner.VolumeOf(Path);
                var need = end - _accounted;
                if (volume.Free < need)
                {
                    throw new FileSystemException(FileFailureKind.VolumeFull, "Volume is full: " + Path);
                }

                volume.Free -= need;
                _accounted = end;
            }

            base.Write(buffer, offset, count);
            Commit();
        }

        public override void WriteByte(byte value) => Write(new[] { value }, 0, 1);

        public override void SetLength(long value)
        {
            _owner.RequireVolume(Path);
            if (value < _accounted)
            {
                _owner.VolumeOf(Path).Free += _accounted - value;
                _accounted = value;
            }

            base.SetLength(value);
            Commit();
        }

        private void Commit()
        {
            // The entry may have been renamed to its final name; it is the same object there.
            _entry.Data = ToArray();
            _entry.Size = _entry.Data.Length;
        }
    }
}
