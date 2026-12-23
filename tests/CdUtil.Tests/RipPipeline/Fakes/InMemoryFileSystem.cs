using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>One thing done to the file system. Kinds: OpenWrite, Write, SetLength, Flush, FlushToDevice, Move, DeleteFile, CreateFolder, DeleteFolder.</summary>
public sealed record FsOp(int Seq, string Kind, string Path, string? Path2, DateTimeOffset Time);

/// <summary>
/// A file system held in memory, with a log of every operation, write failures on demand,
/// files that have a size but no content (for the backlog limits), and volumes whose free
/// space the test sets.
/// </summary>
public sealed class InMemoryFileSystem : IFileSystem
{
    private sealed class FileData
    {
        public MemoryStream Bytes = new();
        public long? SparseLength;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, FileData> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timeline _timeline;
    private readonly FakeClock _clock;

    public InMemoryFileSystem(Timeline timeline, FakeClock clock)
    {
        _timeline = timeline;
        _clock = clock;
        Volumes = new List<AttachedVolume>
        {
            new('C', 0x1111, "Windows", 100L << 30, 500L << 30),
            new('E', 0xABCD, "Music", 200L << 30, 500L << 30),
        };
    }

    private readonly List<FsOp> _ops = new();

    /// <summary>A copy, so a test can look while background workers are still writing.</summary>
    public IReadOnlyList<FsOp> Ops
    {
        get { lock (_gate) return _ops.ToList(); }
    }
    public List<AttachedVolume> Volumes { get; private set; }

    /// <summary>Called with (path, file length before the write); a non-null answer makes the write throw.</summary>
    public Func<string, long, FileFailureKind?>? WriteFailure { get; set; }

    public event EventHandler? VolumesChanged;

    public void RaiseVolumesChanged() => VolumesChanged?.Invoke(this, EventArgs.Empty);

    public void SetFreeBytes(char letter, long freeBytes)
    {
        lock (_gate)
            Volumes = Volumes.Select(v => char.ToUpperInvariant(v.Letter) == char.ToUpperInvariant(letter) ? v with { FreeBytes = freeBytes } : v).ToList();
    }

    public void Seed(string path, byte[] content)
    {
        lock (_gate)
        {
            AddFolders(Parent(path));
            var data = new FileData();
            data.Bytes.Write(content, 0, content.Length);
            _files[path] = data;
        }
    }

    /// <summary>A file that reports this size without holding that many bytes.</summary>
    public void SeedSparse(string path, long length)
    {
        lock (_gate)
        {
            AddFolders(Parent(path));
            _files[path] = new FileData { SparseLength = length };
        }
    }

    public byte[] ReadAllBytes(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var data)) throw new FileNotFoundException(path);
            return data.Bytes.ToArray();
        }
    }

    public IReadOnlyList<string> FilesUnder(string folder)
    {
        lock (_gate)
            return _files.Keys.Where(p => p.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p).ToList();
    }

    public InMemoryFileSystem Clone(Timeline timeline, FakeClock clock)
    {
        lock (_gate)
        {
            var copy = new InMemoryFileSystem(timeline, clock) { Volumes = Volumes.ToList() };
            foreach (var folder in _folders) copy._folders.Add(folder);
            foreach (var (path, data) in _files)
            {
                var d = new FileData { SparseLength = data.SparseLength };
                var bytes = data.Bytes.ToArray();
                d.Bytes.Write(bytes, 0, bytes.Length);
                copy._files[path] = d;
            }
            return copy;
        }
    }

    /// <summary>How often this thread has asked whether a file exists.</summary>
    private readonly ThreadLocal<int> _existsAsked = new();

    public int ExistsAsked => _existsAsked.Value;

    public bool FileExists(string path)
    {
        _existsAsked.Value++;
        lock (_gate) return _files.ContainsKey(path);
    }

    public bool DirectoryExists(string path)
    {
        lock (_gate) return _folders.Contains(Norm(path));
    }

    public long GetFileSize(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var data)) throw new FileSystemException(FileFailureKind.Other, "No such file: " + path);
            return data.SparseLength ?? data.Bytes.Length;
        }
    }

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        folder = Norm(folder);
        lock (_gate)
        {
            return _files.Keys
                .Where(p => recursive
                    ? p.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)
                    : string.Equals(Parent(p), folder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p)
                .ToList();
        }
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        folder = Norm(folder);
        lock (_gate)
            return _folders.Where(f => string.Equals(Parent(f), folder, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p).ToList();
    }

    public void CreateFolder(string path)
    {
        lock (_gate)
        {
            AddFolders(Norm(path));
            Log("CreateFolder", Norm(path));
        }
    }

    public void DeleteFolder(string path, bool recursive)
    {
        path = Norm(path);
        lock (_gate)
        {
            var prefix = path + "\\";
            var files = _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var folders = _folders.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!recursive && (files.Count > 0 || folders.Count > 0))
                throw new FileSystemException(FileFailureKind.Other, "Folder is not empty: " + path);
            foreach (var f in files) _files.Remove(f);
            foreach (var f in folders) _folders.Remove(f);
            _folders.Remove(path);
            Log("DeleteFolder", path);
        }
    }

    public void DeleteFile(string path)
    {
        lock (_gate)
        {
            _files.Remove(path);
            Log("DeleteFile", path);
        }
    }

    public Stream OpenRead(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var data)) throw new FileSystemException(FileFailureKind.Other, "No such file: " + path);
            return new FakeFileStream(this, path, data, writable: false);
        }
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        lock (_gate)
        {
            if (!_folders.Contains(Parent(path))) throw new FileSystemException(FileFailureKind.Other, "No such folder: " + Parent(path));
            if (mode == WriteMode.Create || !_files.TryGetValue(path, out var data))
            {
                data = new FileData();
                _files[path] = data;
            }
            Log("OpenWrite", path);
            return new FakeFileStream(this, path, data, writable: true);
        }
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream is not FakeFileStream f) throw new ArgumentException("Not a stream opened by this file system.");
        lock (_gate) Log("FlushToDevice", f.FilePath);
        return Task.CompletedTask;
    }

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(sourcePath, out var data)) throw new FileSystemException(FileFailureKind.Other, "No such file: " + sourcePath);
            if (!_folders.Contains(Parent(destinationPath))) throw new FileSystemException(FileFailureKind.Other, "No such folder: " + Parent(destinationPath));
            if (_files.ContainsKey(destinationPath) && !replace) throw new FileSystemException(FileFailureKind.Other, "File exists: " + destinationPath);
            _files.Remove(sourcePath);
            _files[destinationPath] = data;
            Log("Move", sourcePath, destinationPath);
        }
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        sourcePath = Norm(sourcePath);
        destinationPath = Norm(destinationPath);
        lock (_gate)
        {
            var prefix = sourcePath + "\\";
            foreach (var f in _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var data = _files[f];
                _files.Remove(f);
                _files[destinationPath + "\\" + f[prefix.Length..]] = data;
            }
            foreach (var f in _folders.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _folders.Remove(f);
                _folders.Add(destinationPath + "\\" + f[prefix.Length..]);
            }
            _folders.Remove(sourcePath);
            AddFolders(destinationPath);
            Log("Move", sourcePath, destinationPath);
        }
    }

    public IReadOnlyList<AttachedVolume> ListVolumes()
    {
        lock (_gate) return Volumes.ToList();
    }

    public AttachedVolume? GetVolume(string path)
    {
        lock (_gate)
            return Volumes.FirstOrDefault(v => path.Length > 0 && char.ToUpperInvariant(v.Letter) == char.ToUpperInvariant(path[0]));
    }

    private static string Norm(string path) => path.Length > 3 ? path.TrimEnd('\\') : path;

    private static string Parent(string path)
    {
        path = Norm(path);
        var i = path.LastIndexOf('\\');
        return i <= 2 ? path[..Math.Min(path.Length, 3)] : path[..i];
    }

    private void AddFolders(string path)
    {
        while (true)
        {
            _folders.Add(path);
            var parent = Parent(path);
            if (string.Equals(parent, path, StringComparison.OrdinalIgnoreCase)) break;
            path = parent;
        }
    }

    private void Log(string kind, string path, string? path2 = null)
        => _ops.Add(new FsOp(_timeline.Next(), kind, path, path2, _clock.Now));

    private sealed class FakeFileStream : Stream
    {
        private readonly InMemoryFileSystem _owner;
        private readonly FileData _data;
        private readonly bool _writable;
        private long _position;

        public FakeFileStream(InMemoryFileSystem owner, string path, FileData data, bool writable)
        {
            _owner = owner;
            FilePath = path;
            _data = data;
            _writable = writable;
        }

        public string FilePath { get; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => _writable;

        public override long Length
        {
            get { lock (_owner._gate) return _data.Bytes.Length; }
        }

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            lock (_owner._gate)
            {
                if (_position >= _data.Bytes.Length) return 0;
                _data.Bytes.Position = _position;
                var n = _data.Bytes.Read(buffer, offset, count);
                _position += n;
                return n;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!_writable) throw new NotSupportedException();
            lock (_owner._gate)
            {
                var kind = _owner.WriteFailure?.Invoke(FilePath, _data.Bytes.Length);
                if (kind is not null) throw new FileSystemException(kind.Value, "Simulated write failure: " + FilePath);
                _data.Bytes.Position = _position;
                _data.Bytes.Write(buffer, offset, count);
                _position += count;
                _owner.Log("Write", FilePath);
            }
        }

        public override void SetLength(long value)
        {
            if (!_writable) throw new NotSupportedException();
            lock (_owner._gate)
            {
                _data.Bytes.SetLength(value);
                if (_position > value) _position = value;
                _owner.Log("SetLength", FilePath);
            }
        }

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

        public override void Flush()
        {
            if (!_writable) return;
            lock (_owner._gate) _owner.Log("Flush", FilePath);
        }
    }
}
