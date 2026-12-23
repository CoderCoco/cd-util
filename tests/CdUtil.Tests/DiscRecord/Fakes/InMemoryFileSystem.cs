using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord.Fakes;

/// <summary>Thrown by <see cref="InMemoryFileSystem"/> at the moment the simulated app or computer stops.</summary>
internal sealed class SimulatedStopException : Exception
{
    public SimulatedStopException()
        : base("Simulated stop: the app or the computer stopped here.")
    {
    }
}

internal enum FsOpKind
{
    CreateFolder,
    DeleteFolder,
    DeleteFile,
    OpenWrite,
    Write,
    SetLength,
    FlushToDevice,
    MoveFile,
    MoveFolder,
}

/// <summary>One change the code under test made to the file system, in order.</summary>
internal sealed record FsOp(FsOpKind Kind, string Path, string? Destination = null, bool Replace = false);

/// <summary>
/// An in-memory file system that records every change and can stop mid-write.
/// <para>
/// <see cref="StopAtChange"/> makes the n-th change from now throw <see cref="SimulatedStopException"/>
/// before it takes effect (a write puts only half its bytes down first). From then until
/// <see cref="Restart"/> every operation throws, as the process is gone.
/// </para>
/// <para>
/// <see cref="Restart"/> with power loss tears every file whose bytes were not flushed through to
/// the device: only the first half of its content survives. A rename carries that state with the
/// file, so renaming an unflushed file over a good one loses the good one at power loss.
/// </para>
/// Renaming a file that still has a write stream open fails, as it does on Windows.
/// </summary>
internal sealed class InMemoryFileSystem : IFileSystem
{
    private sealed class Node
    {
        public byte[] Content = Array.Empty<byte>();
        public bool Unflushed;
        public int OpenWriters;
    }

    private readonly Dictionary<string, Node> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FsOp> _ops = new();
    private int _generation;
    private int _stopCountdown = -1;

    public InMemoryFileSystem(params string[] existingFolders)
    {
        foreach (var folder in existingFolders)
        {
            AddFolderWithParents(Normalize(folder));
        }
    }

    /// <summary>Every change made so far, in order.</summary>
    public IReadOnlyList<FsOp> Ops => _ops;

    /// <summary>True once a simulated stop has happened and until <see cref="Restart"/>.</summary>
    public bool Stopped { get; private set; }

    /// <summary>When set, every operation (reads included) throws <see cref="FileSystemException"/>.</summary>
    public bool Unavailable { get; set; }

    /// <summary>The n-th change from now (1 = the next one) stops the app.</summary>
    public void StopAtChange(int n) => _stopCountdown = n;

    /// <summary>Starts again after a stop. With <paramref name="powerLoss"/>, unflushed files are torn.</summary>
    public void Restart(bool powerLoss)
    {
        Stopped = false;
        _stopCountdown = -1;
        _generation++;
        foreach (var node in _files.Values)
        {
            node.OpenWriters = 0;
            if (powerLoss && node.Unflushed)
            {
                node.Content = node.Content.AsSpan(0, node.Content.Length / 2).ToArray();
            }

            node.Unflushed = false;
        }
    }

    // ---- direct access for tests: not recorded, never stops, always durable ----

    public IReadOnlyList<string> AllFiles => _files.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    public byte[] ReadAllBytes(string path) => (byte[])_files[Normalize(path)].Content.Clone();

    public void WriteAllBytes(string path, byte[] content)
    {
        path = Normalize(path);
        AddFolderWithParents(ParentOf(path));
        _files[path] = new Node { Content = (byte[])content.Clone() };
    }

    // ---- IFileSystem ----

    public bool FileExists(string path)
    {
        Read();
        return _files.ContainsKey(Normalize(path));
    }

    public bool DirectoryExists(string path)
    {
        Read();
        return _folders.Contains(Normalize(path));
    }

    public long GetFileSize(string path)
    {
        Read();
        return FileNode(path).Content.Length;
    }

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        Read();
        folder = RequireFolder(folder);
        return _files.Keys
            .Where(p => recursive ? IsUnder(p, folder) : SamePath(ParentOf(p), folder))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        Read();
        folder = RequireFolder(folder);
        return _folders
            .Where(p => !SamePath(p, folder) && SamePath(ParentOf(p), folder))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void CreateFolder(string path)
    {
        path = Normalize(path);
        Change(new FsOp(FsOpKind.CreateFolder, path));
        if (_files.Keys.Any(f => SamePath(f, path) || IsUnder(path, f)))
        {
            throw new FileSystemException(FileFailureKind.Other, "A file has this name: " + path);
        }

        AddFolderWithParents(path);
    }

    public void DeleteFolder(string path, bool recursive)
    {
        path = Normalize(path);
        Change(new FsOp(FsOpKind.DeleteFolder, path));
        RequireFolder(path);
        var files = _files.Keys.Where(p => IsUnder(p, path)).ToList();
        var folders = _folders.Where(p => IsUnder(p, path)).ToList();
        if (!recursive && (files.Count > 0 || folders.Count > 0))
        {
            throw new FileSystemException(FileFailureKind.Other, "The folder is not empty: " + path);
        }

        foreach (var file in files)
        {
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
        path = Normalize(path);
        Change(new FsOp(FsOpKind.DeleteFile, path));
        if (FileNode(path).OpenWriters > 0)
        {
            throw new FileSystemException(FileFailureKind.Other, "The file is in use: " + path);
        }

        _files.Remove(path);
    }

    public Stream OpenRead(string path)
    {
        Read();
        return new MemoryStream(FileNode(path).Content, writable: false);
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        path = Normalize(path);
        Change(new FsOp(FsOpKind.OpenWrite, path));
        RequireFolder(ParentOf(path));
        if (_folders.Contains(path))
        {
            throw new FileSystemException(FileFailureKind.Other, "A folder has this name: " + path);
        }

        if (!_files.TryGetValue(path, out var node))
        {
            node = new Node { Unflushed = true };
            _files[path] = node;
        }
        else if (mode == WriteMode.Create)
        {
            node.Content = Array.Empty<byte>();
            node.Unflushed = true;
        }

        if (node.OpenWriters > 0)
        {
            throw new FileSystemException(FileFailureKind.Other, "The file is already open for writing: " + path);
        }

        node.OpenWriters++;
        return new WriteStream(this, node, path);
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream is not WriteStream ws || ws.Owner != this)
        {
            throw new ArgumentException("Not a stream opened by this file system's OpenWrite.", nameof(stream));
        }

        ws.ThrowIfClosed();
        Change(new FsOp(FsOpKind.FlushToDevice, ws.Path));
        ws.Node.Unflushed = false;
        return Task.CompletedTask;
    }

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        sourcePath = Normalize(sourcePath);
        destinationPath = Normalize(destinationPath);
        Change(new FsOp(FsOpKind.MoveFile, sourcePath, destinationPath, replace));
        var node = FileNode(sourcePath);
        RequireFolder(ParentOf(destinationPath));
        if (node.OpenWriters > 0)
        {
            throw new FileSystemException(FileFailureKind.Other, "The file is still open for writing: " + sourcePath);
        }

        if (_files.TryGetValue(destinationPath, out var existing) && !SamePath(sourcePath, destinationPath))
        {
            if (!replace)
            {
                throw new FileSystemException(FileFailureKind.Other, "The destination exists: " + destinationPath);
            }

            if (existing.OpenWriters > 0)
            {
                throw new FileSystemException(FileFailureKind.Other, "The destination is in use: " + destinationPath);
            }
        }

        _files.Remove(sourcePath);
        _files[destinationPath] = node;
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        sourcePath = Normalize(sourcePath);
        destinationPath = Normalize(destinationPath);
        Change(new FsOp(FsOpKind.MoveFolder, sourcePath, destinationPath));
        RequireFolder(sourcePath);
        if (_folders.Contains(destinationPath))
        {
            throw new FileSystemException(FileFailureKind.Other, "The destination exists: " + destinationPath);
        }

        foreach (var file in _files.Keys.Where(p => IsUnder(p, sourcePath)).ToList())
        {
            var node = _files[file];
            _files.Remove(file);
            _files[destinationPath + file.Substring(sourcePath.Length)] = node;
        }

        foreach (var folder in _folders.Where(p => IsUnder(p, sourcePath) || SamePath(p, sourcePath)).ToList())
        {
            _folders.Remove(folder);
            _folders.Add(destinationPath + folder.Substring(sourcePath.Length));
        }
    }

    public IReadOnlyList<AttachedVolume> ListVolumes()
    {
        Read();
        return new[]
        {
            new AttachedVolume('C', 0xC0FFEE01, "Windows", 100L << 30, 500L << 30),
            new AttachedVolume('E', 0x5A7E0001, "Music", 200L << 30, 1000L << 30),
        };
    }

    public AttachedVolume? GetVolume(string path)
    {
        var letter = char.ToUpperInvariant(Normalize(path)[0]);
        return ListVolumes().FirstOrDefault(v => v.Letter == letter);
    }

#pragma warning disable CS0067 // never raised: volumes do not change in these tests
    public event EventHandler? VolumesChanged;
#pragma warning restore CS0067

    // ---- internals ----

    private void Read()
    {
        if (Stopped)
        {
            throw new SimulatedStopException();
        }

        if (Unavailable)
        {
            throw new FileSystemException(FileFailureKind.Other, "The file system is not available.");
        }
    }

    /// <summary>Gate for every change: stops here when the countdown runs out, otherwise records it.</summary>
    private void Change(FsOp op)
    {
        Read();
        if (_stopCountdown > 0 && --_stopCountdown == 0)
        {
            Stopped = true;
            throw new SimulatedStopException();
        }

        _ops.Add(op);
    }

    /// <summary>True when the next change is the one that stops the app.</summary>
    private bool NextChangeStops => !Stopped && _stopCountdown == 1;

    private Node FileNode(string path)
    {
        path = Normalize(path);
        return _files.TryGetValue(path, out var node)
            ? node
            : throw new FileSystemException(FileFailureKind.Other, "No such file: " + path);
    }

    private string RequireFolder(string folder)
    {
        folder = Normalize(folder);
        return _folders.Contains(folder)
            ? folder
            : throw new FileSystemException(FileFailureKind.Other, "No such folder: " + folder);
    }

    private void AddFolderWithParents(string path)
    {
        while (path.Length > 0 && _folders.Add(path))
        {
            var parent = ParentOf(path);
            if (SamePath(parent, path))
            {
                break;
            }

            path = parent;
        }
    }

    private static string Normalize(string path)
    {
        path = path.Replace('/', '\\');
        return path.Length > 3 ? path.TrimEnd('\\') : path;
    }

    private static string ParentOf(string path)
    {
        var i = path.LastIndexOf('\\');
        if (i < 0)
        {
            return path;
        }

        return i <= 2 ? path.Substring(0, 3) : path.Substring(0, i);
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string folder)
        => path.Length > folder.Length
           && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private sealed class WriteStream : Stream
    {
        private readonly int _generation;
        private long _position;
        private bool _closed;

        public WriteStream(InMemoryFileSystem owner, Node node, string path)
        {
            Owner = owner;
            Node = node;
            Path = path;
            _generation = owner._generation;
        }

        public InMemoryFileSystem Owner { get; }
        public Node Node { get; }
        public string Path { get; }

        public override bool CanRead => false;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => Node.Content.Length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public void ThrowIfClosed()
        {
            if (_closed || _generation != Owner._generation)
            {
                throw new ObjectDisposedException(nameof(WriteStream), "The stream is closed: " + Path);
            }
        }

        public override void Flush()
        {
            // Flushing to the operating system is not flushing to the device.
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => Node.Content.Length + offset,
            };
            return _position;
        }

        public override void SetLength(long value)
        {
            ThrowIfClosed();
            Owner.Change(new FsOp(FsOpKind.SetLength, Path));
            Array.Resize(ref Node.Content, (int)value);
            Node.Unflushed = true;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ThrowIfClosed();
            if (count == 0)
            {
                return;
            }

            if (Owner.NextChangeStops)
            {
                // The stop lands in the middle of this write: half of it reaches the file.
                Put(buffer, offset, count / 2);
            }

            Owner.Change(new FsOp(FsOpKind.Write, Path));
            Put(buffer, offset, count);
        }

        private void Put(byte[] buffer, int offset, int count)
        {
            var end = (int)_position + count;
            if (end > Node.Content.Length)
            {
                Array.Resize(ref Node.Content, end);
            }

            Array.Copy(buffer, offset, Node.Content, (int)_position, count);
            _position = end;
            Node.Unflushed = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                if (_generation == Owner._generation && Node.OpenWriters > 0)
                {
                    Node.OpenWriters--;
                }
            }

            base.Dispose(disposing);
        }
    }
}
