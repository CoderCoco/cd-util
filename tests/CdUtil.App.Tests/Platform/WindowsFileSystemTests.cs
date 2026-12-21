using System.IO;
using CdUtil.App.Platform;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Platform;

public class WindowsFileSystemTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly WindowsFileSystem _files = new();

    public void Dispose() => _temp.Dispose();

    private void Write(string path, params byte[] content)
    {
        using var stream = _files.OpenWrite(path, WriteMode.Create);
        stream.Write(content);
    }

    private byte[] Read(string path)
    {
        using var stream = _files.OpenRead(path);
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    [Fact]
    public async Task Written_content_is_flushed_and_read_back()
    {
        var path = _temp.File("a.bin");
        using (var stream = _files.OpenWrite(path, WriteMode.Create))
        {
            await stream.WriteAsync(new byte[] { 1, 2, 3 });
            await _files.FlushToDeviceAsync(stream, CancellationToken.None);
        }

        Assert.True(_files.FileExists(path));
        Assert.Equal(3, _files.GetFileSize(path));
        Assert.Equal(new byte[] { 1, 2, 3 }, Read(path));
    }

    [Fact]
    public void Open_or_create_keeps_content_and_can_truncate()
    {
        var path = _temp.File("a.bin");
        Write(path, 1, 2, 3, 4);

        using (var stream = _files.OpenWrite(path, WriteMode.OpenOrCreate))
        {
            Assert.Equal(4, stream.Length);
            stream.SetLength(2);
            stream.Seek(0, SeekOrigin.End);
            stream.WriteByte(9);
        }

        Assert.Equal(new byte[] { 1, 2, 9 }, Read(path));
    }

    // @spec REC-003
    [Fact]
    public void A_move_replaces_only_when_asked()
    {
        Write(_temp.File("a"), 1);
        Write(_temp.File("b"), 2);

        var refused = Assert.Throws<FileSystemException>(() => _files.MoveFile(_temp.File("a"), _temp.File("b"), replace: false));
        _files.MoveFile(_temp.File("a"), _temp.File("b"), replace: true);

        Assert.Equal(FileFailureKind.Other, refused.Kind);
        Assert.False(_files.FileExists(_temp.File("a")));
        Assert.Equal(new byte[] { 1 }, Read(_temp.File("b")));
    }

    // @spec LIB-050
    [Fact]
    public void A_folder_can_be_renamed_even_in_case_only()
    {
        _files.CreateFolder(_temp.File("album", "disc"));
        _files.MoveFolder(_temp.File("album"), _temp.File("Album"));

        Assert.Equal("Album", Path.GetFileName(Assert.Single(_files.ListFolders(_temp.Path))));
        Assert.True(_files.DirectoryExists(_temp.File("Album", "disc")));
    }

    [Fact]
    public void Listing_covers_hidden_files_and_sub_folders()
    {
        _files.CreateFolder(_temp.File("sub"));
        Write(_temp.File("b"));
        Write(_temp.File("sub", "c"));
        Write(_temp.File("a"));
        File.SetAttributes(_temp.File("a"), FileAttributes.Hidden);

        Assert.Equal(new[] { _temp.File("a"), _temp.File("b") }, _files.ListFiles(_temp.Path, recursive: false));
        Assert.Equal(new[] { _temp.File("a"), _temp.File("b"), _temp.File("sub", "c") }, _files.ListFiles(_temp.Path, recursive: true));
        Assert.Equal(new[] { _temp.File("sub") }, _files.ListFolders(_temp.Path));
    }

    [Fact]
    public void Folders_are_deleted_recursively_only_when_asked()
    {
        _files.CreateFolder(_temp.File("sub"));
        Write(_temp.File("sub", "c"));

        Assert.Throws<FileSystemException>(() => _files.DeleteFolder(_temp.File("sub"), recursive: false));
        _files.DeleteFolder(_temp.File("sub"), recursive: true);

        Assert.False(_files.DirectoryExists(_temp.File("sub")));
    }

    [Fact]
    public void Paths_beyond_260_characters_work()
    {
        var folder = _temp.File(new string('a', 120), new string('b', 120));
        var path = Path.Combine(folder, new string('c', 100));
        _files.CreateFolder(folder);
        Write(path + ".part", 7);

        _files.MoveFile(path + ".part", path, replace: false);

        Assert.True(path.Length > 300);
        Assert.Equal(new byte[] { 7 }, Read(path));
        _files.DeleteFile(path);
        Assert.False(_files.FileExists(path));
    }

    // @spec LIB-074
    [Fact]
    public void A_path_on_a_volume_that_is_not_there_fails_as_volume_gone()
    {
        var root = UnusedRoot();

        Assert.Equal(FileFailureKind.VolumeGone, Assert.Throws<FileSystemException>(() => _files.OpenRead(root + "x")).Kind);
        Assert.Equal(FileFailureKind.VolumeGone, Assert.Throws<FileSystemException>(() => _files.CreateFolder(root + "x")).Kind);
        Assert.Equal(FileFailureKind.VolumeGone, Assert.Throws<FileSystemException>(() => _files.MoveFile(root + "x", root + "y", true)).Kind);
        Assert.False(_files.FileExists(root + "x"));
        Assert.Null(_files.GetVolume(root + "x"));
    }

    [Fact]
    public void A_missing_file_on_a_present_volume_is_an_ordinary_failure()
        => Assert.Equal(FileFailureKind.Other, Assert.Throws<FileSystemException>(() => _files.OpenRead(_temp.File("absent"))).Kind);

    // @spec LIB-074, LIB-075, RIP-095
    [Theory]
    [InlineData(112, FileFailureKind.VolumeFull)]
    [InlineData(39, FileFailureKind.VolumeFull)]
    [InlineData(1295, FileFailureKind.VolumeFull)]
    [InlineData(21, FileFailureKind.VolumeGone)]
    [InlineData(55, FileFailureKind.VolumeGone)]
    [InlineData(1167, FileFailureKind.VolumeGone)]
    [InlineData(1006, FileFailureKind.VolumeGone)]
    [InlineData(5, FileFailureKind.Other)]
    [InlineData(32, FileFailureKind.Other)]
    public void Windows_errors_map_to_failure_kinds(int error, FileFailureKind kind)
    {
        var failure = FileSystemErrors.From(new IOException("x", unchecked((int)0x80070000) | error), _temp.File("a"));

        Assert.Equal(kind, failure.Kind);
        Assert.IsType<IOException>(failure.InnerException);
    }

    // @spec LIB-065, LIB-071, RIP-102
    [Fact]
    public void The_volume_of_a_path_carries_its_serial_number_and_space()
    {
        var volume = _files.GetVolume(_temp.Path)!;

        Assert.Equal(char.ToUpperInvariant(_temp.Path[0]), volume.Letter);
        Assert.NotEqual(0u, volume.SerialNumber);
        Assert.InRange(volume.FreeBytes, 1, volume.TotalBytes);
    }

    private static string UnusedRoot()
    {
        var used = Directory.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        return Enumerable.Range('D', 23).Select(i => (char)i).First(c => !used.Contains(c)) + @":\";
    }
}
