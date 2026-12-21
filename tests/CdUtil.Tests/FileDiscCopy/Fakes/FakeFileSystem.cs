using CdUtil.Core.Contracts;

namespace CdUtil.Tests.FileDiscCopy.Fakes;

/// <summary>One OpenRead of a file: what was on disk, and whether the reader read it to the end.</summary>
public sealed class ReadBack
{
    private readonly TrackingReadStream _stream;

    internal ReadBack(string path, byte[] onDisk, TrackingReadStream stream)
    {
        Path = path;
        OnDisk = onDisk;
        _stream = stream;
    }

    public string Path { get; }

    /// <summary>The file's true content when it was opened (before any test corruption).</summary>
    public byte[] OnDisk { get; }

    public bool ReadToEnd => _stream.Consumed >= _stream.TotalLength;
}

internal sealed class TrackingReadStream : MemoryStream
{
    private long _finalPosition = -1;

    public TrackingReadStream(byte[] content)
        : base(content, writable: false)
    {
        TotalLength = content.Length;
    }

    public long TotalLength { get; }

    public long Consumed => _finalPosition >= 0 ? _finalPosition : Position;

    protected override void Dispose(bool disposing)
    {
        if (_finalPosition < 0)
        {
            _finalPosition = Position;
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// In-memory file system. Written bytes are visible at once (no buffering), so a snapshot taken
/// at any moment is what a crash at that moment would leave behind. Write streams cannot be read.
/// </summary>
public sealed class FakeFileSystem : IFileSystem
{
    private sealed class FakeFile
    {
        public byte[] Buffer = new byte[256];
        public int Length;

        public byte[] ToArray()
        {
            var copy = new byte[Length];
            Array.Copy(Buffer, copy, Length);
            return copy;
        }

        public void SetLength(long length)
        {
            EnsureCapacity(length);
            if (length > Length)
            {
                Array.Clear(Buffer, Length, (int)length - Length);
            }

            Length = (int)length;
        }

        public void Write(long position, byte[] source, int offset, int count)
        {
            var end = position + count;
            if (end > Length)
            {
                SetLength(end);
            }

            Array.Copy(source, offset, Buffer, position, count);
        }

        private void EnsureCapacity(long needed)
        {
            if (needed <= Buffer.Length)
            {
                return;
            }

            var size = Math.Max(needed, (long)Buffer.Length * 2);
            Array.Resize(ref Buffer, (int)size);
        }
    }

    private sealed class FakeWriteStream : Stream
    {
        private readonly FakeFileSystem _owner;
        private readonly FakeFile _file;
        private long _position;

        public FakeWriteStream(FakeFileSystem owner, FakeFile file)
        {
            _owner = owner;
            _file = file;
        }

        public override bool CanRead => false;
        public override bool CanSeek => true;
        public override bool CanWrite => true;

        public override long Length
        {
            get
            {
                lock (_owner._gate)
                {
                    return _file.Length;
                }
            }
        }

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("A stream from OpenWrite cannot be read; use OpenRead.");

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => Length + offset,
            };
            return _position;
        }

        public override void SetLength(long value)
        {
            lock (_owner._gate)
            {
                _file.SetLength(value);
            }

            if (_position > value)
            {
                _position = value;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (_owner._gate)
            {
                _file.Write(_position, buffer, offset, count);
            }

            _position += count;
        }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, FakeFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every OpenRead, in order.</summary>
    public List<ReadBack> OpenReads { get; } = new();

    /// <summary>Lets a test hand back different bytes than are on disk: (path, true content) → content served.</summary>
    public Func<string, byte[], byte[]>? ReadFilter { get; set; }

    /// <summary>Called just before a file is deleted.</summary>
    public Action<string>? BeforeDeleteFile { get; set; }

    public int FlushToDeviceCount { get; private set; }

    public event EventHandler? VolumesChanged;

    public static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');

    public static bool SamePath(string a, string b)
        => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    public static bool IsUnder(string path, string folder)
        => Normalize(path).StartsWith(Normalize(folder) + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>An independent copy of everything on disk right now.</summary>
    public FakeFileSystem Snapshot()
    {
        var copy = new FakeFileSystem();
        lock (_gate)
        {
            foreach (var (path, file) in _files)
            {
                var content = file.ToArray();
                var clone = new FakeFile();
                clone.Write(0, content, 0, content.Length);
                copy._files[path] = clone;
            }

            foreach (var folder in _folders)
            {
                copy._folders.Add(folder);
            }
        }

        return copy;
    }

    /// <summary>Content of a file without recording a read; null when it does not exist.</summary>
    public byte[]? Peek(string path)
    {
        lock (_gate)
        {
            return _files.TryGetValue(Normalize(path), out var file) ? file.ToArray() : null;
        }
    }

    /// <summary>Every file beneath a folder, with its content.</summary>
    public IReadOnlyList<(string Path, byte[] Content)> FilesUnder(string folder)
    {
        lock (_gate)
        {
            return _files
                .Where(pair => IsUnder(pair.Key, folder))
                .Select(pair => (pair.Key, pair.Value.ToArray()))
                .ToList();
        }
    }

    public bool FileExists(string path)
    {
        lock (_gate)
        {
            return _files.ContainsKey(Normalize(path));
        }
    }

    public bool DirectoryExists(string path)
    {
        lock (_gate)
        {
            return AllFolders().Contains(Normalize(path));
        }
    }

    public long GetFileSize(string path)
    {
        lock (_gate)
        {
            return Find(path).Length;
        }
    }

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        var root = Normalize(folder);
        lock (_gate)
        {
            return _files.Keys
                .Where(path => recursive
                    ? IsUnder(path, root)
                    : string.Equals(ParentOf(path), root, StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        var root = Normalize(folder);
        lock (_gate)
        {
            return AllFolders()
                .Where(path => string.Equals(ParentOf(path), root, StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public void CreateFolder(string path)
    {
        lock (_gate)
        {
            _folders.Add(Normalize(path));
        }
    }

    public void DeleteFolder(string path, bool recursive)
    {
        var root = Normalize(path);
        lock (_gate)
        {
            var filesBeneath = _files.Keys.Where(file => IsUnder(file, root)).ToList();
            var foldersBeneath = AllFolders().Where(folder => IsUnder(folder, root)).ToList();
            if (!recursive && (filesBeneath.Count > 0 || foldersBeneath.Count > 0))
            {
                throw new FileSystemException(FileFailureKind.Other, $"Folder is not empty: {path}");
            }

            foreach (var file in filesBeneath)
            {
                _files.Remove(file);
            }

            _folders.RemoveWhere(folder => IsUnder(folder, root));
            _folders.Remove(root);
        }
    }

    public void DeleteFile(string path)
    {
        BeforeDeleteFile?.Invoke(path);
        lock (_gate)
        {
            _files.Remove(Normalize(path));
        }
    }

    public Stream OpenRead(string path)
    {
        byte[] onDisk;
        lock (_gate)
        {
            onDisk = Find(path).ToArray();
        }

        var served = ReadFilter?.Invoke(path, onDisk) ?? onDisk;
        var stream = new TrackingReadStream(served);
        lock (_gate)
        {
            OpenReads.Add(new ReadBack(Normalize(path), onDisk, stream));
        }

        return stream;
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        var key = Normalize(path);
        lock (_gate)
        {
            if (!_files.TryGetValue(key, out var file))
            {
                file = new FakeFile();
                _files[key] = file;
            }
            else if (mode == WriteMode.Create)
            {
                file.SetLength(0);
            }

            return new FakeWriteStream(this, file);
        }
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken)
    {
        FlushToDeviceCount++;
        return Task.CompletedTask;
    }

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        var from = Normalize(sourcePath);
        var to = Normalize(destinationPath);
        lock (_gate)
        {
            var file = Find(from);
            if (_files.ContainsKey(to) && !replace)
            {
                throw new FileSystemException(FileFailureKind.Other, $"File already exists: {destinationPath}");
            }

            _files.Remove(from);
            _files[to] = file;
        }
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        var from = Normalize(sourcePath);
        var to = Normalize(destinationPath);
        lock (_gate)
        {
            foreach (var path in _files.Keys.Where(file => IsUnder(file, from)).ToList())
            {
                var file = _files[path];
                _files.Remove(path);
                _files[to + path.Substring(from.Length)] = file;
            }

            foreach (var folder in _folders.Where(f => IsUnder(f, from) || SamePath(f, from)).ToList())
            {
                _folders.Remove(folder);
                _folders.Add(to + folder.Substring(from.Length));
            }
        }
    }

    public IReadOnlyList<AttachedVolume> ListVolumes()
        => new[] { LocalVolume };

    public AttachedVolume? GetVolume(string path) => LocalVolume;

    public void RaiseVolumesChanged() => VolumesChanged?.Invoke(this, EventArgs.Empty);

    private static AttachedVolume LocalVolume
        => new('C', 0x1234ABCD, "Local", 500L * 1024 * 1024 * 1024, 1000L * 1024 * 1024 * 1024);

    private static string? ParentOf(string path)
    {
        var cut = path.LastIndexOf('\\');
        return cut < 0 ? null : path.Substring(0, cut);
    }

    private FakeFile Find(string path)
    {
        if (!_files.TryGetValue(Normalize(path), out var file))
        {
            throw new FileSystemException(FileFailureKind.Other, $"File not found: {path}");
        }

        return file;
    }

    private HashSet<string> AllFolders()
    {
        var all = new HashSet<string>(_folders, StringComparer.OrdinalIgnoreCase);
        foreach (var start in _files.Keys.Concat(_folders).ToList())
        {
            for (var parent = ParentOf(start); parent != null; parent = ParentOf(parent))
            {
                all.Add(parent);
            }
        }

        return all;
    }
}
