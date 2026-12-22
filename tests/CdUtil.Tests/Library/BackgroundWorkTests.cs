using CdUtil.Core.Contracts;
using CdUtil.Core.Library;
using CdUtil.Tests.Library.Fakes;

namespace CdUtil.Tests.Library;

/// <summary>Library's file-system work does not hold up the thread that asked for it.</summary>
public class BackgroundWorkTests : LibraryTestBase
{
    /// <summary>
    /// Asks <paramref name="ask"/> of a library over a file system that answers nothing until
    /// released, from a thread of its own, and checks that the thread gets an unfinished task back
    /// and never touches the file system itself. Returns what the task then gives.
    /// </summary>
    private async Task<T> AskWhileTheDriveIsSlow<T>(Func<ILibrary, Task<T>> ask)
    {
        using var slow = new SlowFileSystem(Fs);
        ILibrary library = new MusicLibrary(slow, Store, Clock, Diag);
        Task<T>? answer = null;
        Exception? failure = null;
        var caller = new Thread(() =>
        {
            try
            {
                answer = ask(library);
            }
            catch (Exception error)
            {
                failure = error;
            }
        })
        { IsBackground = true };

        bool returned;
        bool finishedEarly;
        try
        {
            slow.Hold();
            caller.Start();
            returned = caller.Join(Guard);
            finishedEarly = returned && answer is { IsCompleted: true };
        }
        finally
        {
            slow.Release();
        }

        Assert.True(caller.Join(Guard), "The call never returned.");
        Assert.Null(failure);
        Assert.True(returned, "The call blocked its caller until the file system answered.");
        Assert.False(finishedEarly, "The task was complete before the file system had answered.");
        var result = await answer!.WaitAsync(Guard);
        Assert.NotEmpty(slow.Threads);
        Assert.DoesNotContain(caller.ManagedThreadId, slow.Threads);
        return result;
    }

    // @spec LIB-079
    [Fact]
    public async Task Starting_clears_leftovers_without_blocking_the_caller()
    {
        SeedDisc("disc-a", trackCount: 1);
        var leftover = Abs(@"MP3\Someone\Album\01 - Song.mp3.part");
        Fs.SeedFile(leftover, Bytes("half"));

        await AskWhileTheDriveIsSlow(async library =>
        {
            await library.StartAsync(CancellationToken.None);
            return true;
        });

        Assert.False(Fs.HasFile(leftover));
    }

    // @spec LIB-079
    [Fact]
    public async Task Reporting_space_does_not_block_the_caller()
    {
        var space = await AskWhileTheDriveIsSlow(library => library.GetSpaceAsync(Save, OutputFormats.Both, CancellationToken.None));

        Assert.True(space.Reachable);
        Assert.Equal("MUSIC", space.VolumeLabel);
        Assert.Equal(100 * Gb, space.FreeBytes);
    }

    // @spec LIB-079
    [Fact]
    public async Task Checking_that_a_save_folder_is_reachable_does_not_block_the_caller()
    {
        Assert.True(await AskWhileTheDriveIsSlow(library => library.IsReachableAsync(Save, CancellationToken.None)));
    }

    // @spec LIB-079
    [Fact]
    public async Task Checking_for_room_does_not_block_the_caller()
    {
        var check = await AskWhileTheDriveIsSlow(
            library => library.CheckRoomAsync(Save, AudioCd(1), new[] { PartKind.AudioTracks }, OutputFormats.Both, CancellationToken.None));

        Assert.True(check.HasRoom);
        Assert.Equal(100 * Gb, check.FreeBytes);
    }

    /// <summary>A file system whose calls wait while it is held, and which notes the threads that call it.</summary>
    private sealed class SlowFileSystem : IFileSystem, IDisposable
    {
        private readonly IFileSystem _inner;
        private readonly ManualResetEventSlim _open = new(true);
        private readonly List<int> _threads = new();

        public SlowFileSystem(IFileSystem inner) => _inner = inner;

        public event EventHandler? VolumesChanged
        {
            add => _inner.VolumesChanged += value;
            remove => _inner.VolumesChanged -= value;
        }

        public IReadOnlyList<int> Threads
        {
            get
            {
                lock (_threads)
                {
                    return _threads.ToList();
                }
            }
        }

        public void Hold() => _open.Reset();

        public void Release() => _open.Set();

        public void Dispose() => _open.Set();

        public bool FileExists(string path) => Slow(() => _inner.FileExists(path));
        public bool DirectoryExists(string path) => Slow(() => _inner.DirectoryExists(path));
        public long GetFileSize(string path) => Slow(() => _inner.GetFileSize(path));
        public IReadOnlyList<string> ListFiles(string folder, bool recursive) => Slow(() => _inner.ListFiles(folder, recursive));
        public IReadOnlyList<string> ListFolders(string folder) => Slow(() => _inner.ListFolders(folder));
        public void CreateFolder(string path) => Slow(() => _inner.CreateFolder(path));
        public void DeleteFolder(string path, bool recursive) => Slow(() => _inner.DeleteFolder(path, recursive));
        public void DeleteFile(string path) => Slow(() => _inner.DeleteFile(path));
        public Stream OpenRead(string path) => Slow(() => _inner.OpenRead(path));
        public Stream OpenWrite(string path, WriteMode mode) => Slow(() => _inner.OpenWrite(path, mode));
        public Task FlushToDeviceAsync(Stream stream, CancellationToken cancellationToken) => Slow(() => _inner.FlushToDeviceAsync(stream, cancellationToken));
        public void MoveFile(string sourcePath, string destinationPath, bool replace) => Slow(() => _inner.MoveFile(sourcePath, destinationPath, replace));
        public void MoveFolder(string sourcePath, string destinationPath) => Slow(() => _inner.MoveFolder(sourcePath, destinationPath));
        public IReadOnlyList<AttachedVolume> ListVolumes() => Slow(() => _inner.ListVolumes());
        public AttachedVolume? GetVolume(string path) => Slow(() => _inner.GetVolume(path));

        private T Slow<T>(Func<T> call)
        {
            lock (_threads)
            {
                _threads.Add(Environment.CurrentManagedThreadId);
            }

            // Never for ever: a failing test must not leave a thread stuck.
            _open.Wait(TimeSpan.FromSeconds(30));
            return call();
        }

        private void Slow(Action call) => Slow(() =>
        {
            call();
            return true;
        });
    }
}
