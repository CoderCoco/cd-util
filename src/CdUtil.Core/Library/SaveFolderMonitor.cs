using CdUtil.Core.Contracts;

namespace CdUtil.Core.Library;

/// <summary>
/// What is known about each save folder: where it is now, whether it is reachable, its free
/// space, and whether its stale <c>.part</c> files are gone.
/// </summary>
internal sealed class SaveFolderMonitor
{
    public const string PartSuffix = ".part";

    private const string Component = "Library";
    private static readonly TimeSpan SpaceCheckInterval = TimeSpan.FromSeconds(30);
    private static readonly string[] Trees = { "MP3", "FLAC", "Other", "Discs" };

    private readonly IFileSystem _fileSystem;
    private readonly IClock _clock;
    private readonly IDiagnostics _diagnostics;
    private readonly object _sync = new();
    private readonly Dictionary<(uint Serial, string Path), State> _folders = new();

    /// <summary><c>.part</c> files being written now, which are not stale.</summary>
    private readonly HashSet<string> _writing = new(StringComparer.OrdinalIgnoreCase);

    public SaveFolderMonitor(IFileSystem fileSystem, IClock clock, IDiagnostics diagnostics)
    {
        _fileSystem = fileSystem;
        _clock = clock;
        _diagnostics = diagnostics;
        _fileSystem.VolumesChanged += (_, _) => OnVolumesChanged();
    }

    public event Action<SaveFolder>? Reachable;

    public event Action<SaveFolder>? FreeSpaceIncreased;

    private sealed class State
    {
        public required SaveFolder Folder { get; set; }
        public bool? Reachable { get; set; }
        public bool Cleaned { get; set; }
        public long? LastFree { get; set; }

        /// <summary>Zero when free space is not being watched; otherwise identifies the watch.</summary>
        public int Watch { get; set; }
        public int Watches { get; set; }
    }

    /// <summary>
    /// The save folder's present path (without a trailing backslash) and its volume, or null
    /// when no volume with its serial number is attached or the folder is not on it.
    /// </summary>
    // @spec LIB-070, LIB-071, LIB-072, LIB-073
    public (string Root, AttachedVolume Volume)? Locate(SaveFolder folder)
    {
        var volume = _fileSystem.ListVolumes().FirstOrDefault(v => v.SerialNumber == folder.VolumeSerialNumber);
        if (volume is null || folder.Path.Length < 2)
        {
            return null;
        }

        var root = (volume.Letter + folder.Path[1..]).TrimEnd('\\');
        return _fileSystem.DirectoryExists(root.Length == 2 ? root + "\\" : root) ? (root, volume) : null;
    }

    /// <summary>
    /// Looks at a save folder, removing stale files if it has just become reachable. Events
    /// that follow are added to <paramref name="events"/> for the caller to raise once it
    /// holds nothing.
    /// </summary>
    // @spec LIB-043, LIB-076, LIB-077
    public (string Root, AttachedVolume Volume)? Observe(SaveFolder folder, List<Action> events)
    {
        lock (_sync)
        {
            var state = StateOf(folder);
            var found = Locate(folder);
            if (found is null || (!state.Cleaned && !DeleteStaleParts(found.Value.Root)))
            {
                state.Reachable = false;
                state.Cleaned = false;
                return null;
            }

            // Cleaning may have freed space.
            found = Locate(folder);
            if (found is null)
            {
                state.Reachable = false;
                state.Cleaned = false;
                return null;
            }

            state.Cleaned = true;
            var remembered = state.Folder;
            if (state.Reachable == false)
            {
                events.Add(() => Reachable?.Invoke(remembered));
            }

            state.Reachable = true;
            var free = found.Value.Volume.FreeBytes;
            if (state.LastFree is { } last && free > last)
            {
                state.Watch = 0;
                events.Add(() => FreeSpaceIncreased?.Invoke(remembered));
            }

            state.LastFree = free;
            return found;
        }
    }

    /// <summary>
    /// Takes note of space the app's own writing has used. A rise is left to the next
    /// observation, so that it is still announced.
    /// </summary>
    public void NoteSpaceUsed(SaveFolder folder)
    {
        lock (_sync)
        {
            var state = StateOf(folder);
            if (Locate(folder) is { } found && (state.LastFree is null || found.Volume.FreeBytes < state.LastFree))
            {
                state.LastFree = found.Volume.FreeBytes;
            }
        }
    }

    /// <summary>Checks a volume's free space every 30 seconds until it has increased.</summary>
    // @spec LIB-077, LIB-078
    public void WatchSpace(SaveFolder folder)
    {
        State state;
        int watch;
        lock (_sync)
        {
            state = StateOf(folder);
            if (Locate(folder) is { } found)
            {
                state.LastFree = found.Volume.FreeBytes;
            }

            if (state.Watch != 0)
            {
                return;
            }

            watch = state.Watch = ++state.Watches;
        }

        _ = WatchAsync(state, watch);
    }

    public void BeginPart(string path)
    {
        lock (_sync)
        {
            _writing.Add(Unlettered(path));
        }
    }

    public void EndPart(string path)
    {
        lock (_sync)
        {
            _writing.Remove(Unlettered(path));
        }
    }

    public static void Raise(List<Action> events)
    {
        foreach (var raise in events)
        {
            raise();
        }
    }

    private static string Unlettered(string path) => path.Length > 1 ? path[1..] : path;

    private State StateOf(SaveFolder folder)
    {
        var key = (folder.VolumeSerialNumber, Unlettered(folder.Path).TrimEnd('\\').ToUpperInvariant());
        if (!_folders.TryGetValue(key, out var state))
        {
            _folders[key] = state = new State { Folder = folder };
        }

        state.Folder = folder;
        return state;
    }

    private async Task WatchAsync(State state, int watch)
    {
        while (true)
        {
            await _clock.DelayAsync(SpaceCheckInterval, CancellationToken.None).ConfigureAwait(false);
            var events = new List<Action>();
            try
            {
                SaveFolder folder;
                lock (_sync)
                {
                    if (state.Watch != watch)
                    {
                        return;
                    }

                    folder = state.Folder;
                }

                Observe(folder, events);
                Raise(events);
            }
            catch (Exception error)
            {
                _diagnostics.Log(LogLevel.Warning, Component, null, $"Checking free space failed: {error}");
            }
        }
    }

    private void OnVolumesChanged()
    {
        var events = new List<Action>();
        try
        {
            List<SaveFolder> folders;
            lock (_sync)
            {
                folders = _folders.Values.Select(s => s.Folder).ToList();
            }

            foreach (var folder in folders)
            {
                Observe(folder, events);
            }

            Raise(events);
        }
        catch (Exception error)
        {
            _diagnostics.Log(LogLevel.Warning, Component, null, $"Checking the save folders failed: {error}");
        }
    }

    /// <summary>
    /// Deletes the <c>.part</c> files in the four trees. False when the folder went away
    /// before that was done.
    /// </summary>
    // @spec LIB-043
    private bool DeleteStaleParts(string root)
    {
        foreach (var tree in Trees)
        {
            var folder = root + "\\" + tree;
            try
            {
                if (!_fileSystem.DirectoryExists(folder))
                {
                    continue;
                }

                foreach (var file in _fileSystem.ListFiles(folder, recursive: true))
                {
                    if (!file.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase) || _writing.Contains(Unlettered(file)))
                    {
                        continue;
                    }

                    try
                    {
                        _fileSystem.DeleteFile(file);
                    }
                    catch (FileSystemException error) when (error.Kind == FileFailureKind.Other)
                    {
                        _diagnostics.Log(LogLevel.Warning, Component, null, $"The unfinished file {file} could not be deleted: {error.Message}");
                    }
                }
            }
            catch (IOException error)
            {
                _diagnostics.Log(LogLevel.Warning, Component, null, $"Unfinished files under {folder} could not be removed: {error.Message}");
                return false;
            }
        }

        return true;
    }
}
