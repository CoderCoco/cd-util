using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics.Fakes;

/// <summary>
/// An in-memory file system. Paths are case-insensitive. Bytes written through a stream are
/// visible at once, whether or not the stream has been closed. Like a real disk, a file cannot
/// be created in a folder that does not exist.
/// </summary>
internal sealed class FakeFileSystem : IFileSystem
{
    private sealed class FileData
    {
        public byte[] Buffer = new byte[256];
        public long Length;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, FileData> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? VolumesChanged { add { } remove { } }

    private static string Norm(string path)
    {
        var p = path.Replace('/', '\\');
        while (p.Length > 2 && p.EndsWith('\\'))
        {
            p = p[..^1];
        }

        return p;
    }

    private static string? Parent(string path)
    {
        var i = path.LastIndexOf('\\');
        return i < 0 ? null : path[..i];
    }

    private static bool IsRoot(string path) => path.Length == 2 && path[1] == ':';

    private bool FolderExistsNoLock(string path) => IsRoot(path) || _folders.Contains(path);

    private static FileSystemException Fail(string message) => new(FileFailureKind.Other, "FakeFileSystem: " + message);

    public bool FileExists(string path)
    {
        lock (_gate) { return _files.ContainsKey(Norm(path)); }
    }

    public bool DirectoryExists(string path)
    {
        lock (_gate) { return FolderExistsNoLock(Norm(path)); }
    }

    public long GetFileSize(string path)
    {
        lock (_gate)
        {
            return _files.TryGetValue(Norm(path), out var f) ? f.Length : throw Fail("no such file: " + path);
        }
    }

    public IReadOnlyList<string> ListFiles(string folder, bool recursive)
    {
        var dir = Norm(folder);
        lock (_gate)
        {
            if (!FolderExistsNoLock(dir))
            {
                throw Fail("no such folder: " + folder);
            }

            return _files.Keys
                .Where(f => recursive
                    ? f.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)
                    : string.Equals(Parent(f), dir, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public IReadOnlyList<string> ListFolders(string folder)
    {
        var dir = Norm(folder);
        lock (_gate)
        {
            if (!FolderExistsNoLock(dir))
            {
                throw Fail("no such folder: " + folder);
            }

            return _folders
                .Where(f => string.Equals(Parent(f), dir, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public void CreateFolder(string path)
    {
        lock (_gate)
        {
            for (var p = Norm(path); p is not null && !IsRoot(p); p = Parent(p))
            {
                _folders.Add(p);
            }
        }
    }

    public void DeleteFolder(string path, bool recursive)
    {
        var dir = Norm(path);
        lock (_gate)
        {
            if (!_folders.Contains(dir))
            {
                throw Fail("no such folder: " + path);
            }

            var prefix = dir + "\\";
            var files = _files.Keys.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var folders = _folders.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!recursive && (files.Count > 0 || folders.Count > 0))
            {
                throw Fail("folder is not empty: " + path);
            }

            files.ForEach(f => _files.Remove(f));
            folders.ForEach(f => _folders.Remove(f));
            _folders.Remove(dir);
        }
    }

    public void DeleteFile(string path)
    {
        lock (_gate)
        {
            if (!_files.Remove(Norm(path)))
            {
                throw Fail("no such file: " + path);
            }
        }
    }

    public Stream OpenRead(string path)
    {
        lock (_gate)
        {
            return _files.TryGetValue(Norm(path), out var f)
                ? new FakeStream(f, canWrite: false)
                : throw Fail("no such file: " + path);
        }
    }

    public Stream OpenWrite(string path, WriteMode mode)
    {
        var p = Norm(path);
        lock (_gate)
        {
            var parent = Parent(p);
            if (parent is null || !FolderExistsNoLock(parent))
            {
                throw Fail("folder does not exist for: " + path);
            }

            if (_folders.Contains(p))
            {
                throw Fail("is a folder: " + path);
            }

            if (!_files.TryGetValue(p, out var f))
            {
                f = new FileData();
                _files[p] = f;
            }
            else if (mode == WriteMode.Create)
            {
                lock (f) { f.Length = 0; }
            }

            return new FakeStream(f, canWrite: true);
        }
    }

    public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken) => Task.CompletedTask;

    public void MoveFile(string sourcePath, string destinationPath, bool replace)
    {
        var src = Norm(sourcePath);
        var dst = Norm(destinationPath);
        lock (_gate)
        {
            if (!_files.TryGetValue(src, out var f))
            {
                throw Fail("no such file: " + sourcePath);
            }

            var parent = Parent(dst);
            if (parent is null || !FolderExistsNoLock(parent))
            {
                throw Fail("folder does not exist for: " + destinationPath);
            }

            if (_files.ContainsKey(dst) && !replace && !string.Equals(src, dst, StringComparison.OrdinalIgnoreCase))
            {
                throw Fail("file already exists: " + destinationPath);
            }

            _files.Remove(src);
            _files[dst] = f;
        }
    }

    public void MoveFolder(string sourcePath, string destinationPath)
    {
        var src = Norm(sourcePath);
        var dst = Norm(destinationPath);
        lock (_gate)
        {
            if (!_folders.Contains(src))
            {
                throw Fail("no such folder: " + sourcePath);
            }

            if (_folders.Contains(dst) || _files.ContainsKey(dst))
            {
                throw Fail("already exists: " + destinationPath);
            }

            string Rebase(string p) => dst + p[src.Length..];
            bool Under(string p) =>
                string.Equals(p, src, StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith(src + "\\", StringComparison.OrdinalIgnoreCase);

            foreach (var f in _files.Keys.Where(Under).ToList())
            {
                var data = _files[f];
                _files.Remove(f);
                _files[Rebase(f)] = data;
            }

            foreach (var d in _folders.Where(Under).ToList())
            {
                _folders.Remove(d);
                _folders.Add(Rebase(d));
            }
        }
    }

    public IReadOnlyList<AttachedVolume> ListVolumes() =>
        new[] { new AttachedVolume('C', 0x0C0C0C0C, "Local", 500_000_000_000, 1_000_000_000_000) };

    public AttachedVolume? GetVolume(string path) =>
        path.Length >= 2 && char.ToUpperInvariant(path[0]) == 'C' && path[1] == ':' ? ListVolumes()[0] : null;

    // ---- test helpers ----

    public byte[] ReadAllBytes(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(Norm(path), out var f))
            {
                throw new InvalidOperationException("Test expected a file at " + path);
            }

            lock (f)
            {
                return f.Buffer.AsSpan(0, (int)f.Length).ToArray();
            }
        }
    }

    /// <summary>Decodes strictly as UTF-8 (invalid bytes throw) and drops a leading byte-order mark.</summary>
    public string ReadAllText(string path)
    {
        var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(ReadAllBytes(path));
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    public IReadOnlyList<string> FilesUnder(string folder)
    {
        var dir = Norm(folder);
        lock (_gate)
        {
            return _files.Keys
                .Where(f => f.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private sealed class FakeStream : Stream
    {
        private readonly FileData _file;
        private readonly bool _canWrite;
        private long _position;

        public FakeStream(FileData file, bool canWrite)
        {
            _file = file;
            _canWrite = canWrite;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => _canWrite;

        public override long Length
        {
            get { lock (_file) { return _file.Length; } }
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
        {
            lock (_file)
            {
                var n = (int)Math.Max(0, Math.Min(count, _file.Length - _position));
                Array.Copy(_file.Buffer, _position, buffer, offset, n);
                _position += n;
                return n;
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            lock (_file)
            {
                _position = origin switch
                {
                    SeekOrigin.Begin => offset,
                    SeekOrigin.Current => _position + offset,
                    _ => _file.Length + offset,
                };
                return _position;
            }
        }

        public override void SetLength(long value)
        {
            if (!_canWrite)
            {
                throw new NotSupportedException();
            }

            lock (_file)
            {
                Ensure(value);
                if (value > _file.Length)
                {
                    Array.Clear(_file.Buffer, (int)_file.Length, (int)(value - _file.Length));
                }

                _file.Length = value;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!_canWrite)
            {
                throw new NotSupportedException();
            }

            lock (_file)
            {
                Ensure(_position + count);
                if (_position > _file.Length)
                {
                    Array.Clear(_file.Buffer, (int)_file.Length, (int)(_position - _file.Length));
                }

                Array.Copy(buffer, offset, _file.Buffer, _position, count);
                _position += count;
                _file.Length = Math.Max(_file.Length, _position);
            }
        }

        private void Ensure(long size)
        {
            if (size > _file.Buffer.Length)
            {
                Array.Resize(ref _file.Buffer, (int)Math.Max(size, _file.Buffer.Length * 2L));
            }
        }
    }
}
