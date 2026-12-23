using System.Collections.Concurrent;
using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Library;

/// <summary>
/// Library: decides where files live on the save drive and is the only component that writes
/// there.
/// </summary>
// @spec LIB-001
public sealed partial class MusicLibrary : ILibrary
{
    private const string Component = "Library";
    private const long Megabyte = 1_000_000;
    private const long MarginBytes = 50 * Megabyte;
    private const long DefaultMp3DiscBytes = 130 * Megabyte;
    private const long DefaultFlacDiscBytes = 320 * Megabyte;
    private const int SectorBytes = 2352;
    private const int SectorsPerMinute = 75 * 60;
    private const long Mp3BytesPerMinute = 2_400_000;
    private const int CopyBufferBytes = 1 << 20;

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".aiff", ".aif", ".ape", ".wv",
    };

    private readonly IFileSystem _fileSystem;
    private readonly IDiscRecordStore _discRecord;
    private readonly IDiagnostics _diagnostics;
    private readonly SaveFolderMonitor _saveFolders;

    /// <summary>One operation at a time for each disc.</summary>
    private readonly ConcurrentDictionary<DiscIdentity, SemaphoreSlim> _discLocks = new();

    /// <summary>One choice of folder at a time, so that two discs cannot both take one.</summary>
    private readonly SemaphoreSlim _allocating = new(1, 1);

    private readonly object _reservationSync = new();
    private readonly Dictionary<DiscIdentity, (uint Serial, long Bytes)> _reservations = new();

    /// <summary>
    /// Placements that failed because the save volume was full, each with the free space the
    /// volume had then: room has returned once there is more than that.
    /// </summary>
    private readonly ConcurrentDictionary<(DiscIdentity Disc, ItemKey Item), long> _heldForFull = new();

    /// <summary>Size of the ripped files, by format, of each completed audio CD already measured.</summary>
    private readonly ConcurrentDictionary<DiscIdentity, (long Mp3, long Flac)> _discSizes = new();

    private readonly ActivityCounters? _activity;

    public MusicLibrary(
        IFileSystem fileSystem, IDiscRecordStore discRecord, IClock clock, IDiagnostics diagnostics, ActivityCounters? activity = null)
    {
        _activity = activity;
        _fileSystem = fileSystem;
        _discRecord = discRecord;
        _diagnostics = diagnostics;
        _saveFolders = new SaveFolderMonitor(fileSystem, clock, diagnostics);
        _saveFolders.Reachable += folder => SaveFolderReachable?.Invoke(this, folder);
        _saveFolders.FreeSpaceIncreased += folder => FreeSpaceIncreased?.Invoke(this, folder);
    }

    public event EventHandler<SaveFolder>? SaveFolderReachable;

    public event EventHandler<SaveFolder>? FreeSpaceIncreased;

    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;

    // @spec LIB-043, LIB-064, LIB-079
    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Start(cancellationToken), cancellationToken);

    private void Start(CancellationToken cancellationToken)
    {
        var discs = _discRecord.GetReading()
            .Concat(_discRecord.GetWithItemsRead())
            .Concat(_discRecord.GetFinished())
            .DistinctBy(e => e.Identity)
            .ToList();

        var events = new List<Action>();
        foreach (var folder in discs.Select(e => e.SaveFolder).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            _saveFolders.Observe(folder, events);
        }

        foreach (var disc in discs.Where(e => e.State != DiscState.Finished && !e.SetAside))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var estimate = Estimate(disc.Description, disc.Parts.Select(p => p.Kind).ToList(), disc.OutputFormats);
            var placed = _saveFolders.Locate(disc.SaveFolder) is { } found ? LibraryBytes(found.Root, disc, FilesToBeMade(disc)) : 0;
            Reserve(disc.Identity, disc.SaveFolder, Math.Max(0, estimate - placed));
        }

        SaveFolderMonitor.Raise(events);
    }

    // @spec LIB-002, LIB-004, LIB-005, LIB-006, LIB-009, LIB-025, LIB-028, LIB-029, LIB-053
    public Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(
            request.Disc,
            new ItemKey(PartKind.AudioTracks, request.TrackNumber, null),
            request.LocalFilePath,
            async entry =>
            {
                var naming = AppliedResult(entry, PartKind.AudioTracks);
                await request.TagBeforePlacing(naming, cancellationToken).ConfigureAwait(false);
                return TrackTarget(entry, naming, request.TrackNumber, request.Format);
            },
            cancellationToken);

    // @spec LIB-003, LIB-004, LIB-007, LIB-008, LIB-009, LIB-044, LIB-053
    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(
            request.Disc,
            new ItemKey(PartKind.AudioFiles, null, request.DiscPath),
            request.LocalFilePath,
            entry => Task.FromResult(CopiedTarget(entry, request)),
            cancellationToken);

    // @spec LIB-036, LIB-037, LIB-042, LIB-074, LIB-075
    public async Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken)
    {
        var events = new List<Action>();
        var gate = DiscLock(disc);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = _discRecord.Get(disc);
            if (entry is null)
            {
                return new LibraryError(LibraryErrorKind.Other, $"The disc {disc.Value} has no record.");
            }

            if (_saveFolders.Observe(entry.SaveFolder, events) is not { } found)
            {
                return Gone(entry.SaveFolder);
            }

            if (!Owns(entry, OwnedUnit(relativePath)))
            {
                return new LibraryError(LibraryErrorKind.Other, $"{relativePath} is not in a folder of the disc {disc.Value}.");
            }

            var final = found.Root + "\\" + relativePath;
            if (!_fileSystem.FileExists(final))
            {
                return new LibraryError(LibraryErrorKind.Missing, $"{relativePath} is not in the save folder.");
            }

            var part = final + SaveFolderMonitor.PartSuffix;
            _saveFolders.BeginPart(part);
            try
            {
                await CopyAsync(final, part, localSource: false, cancellationToken).ConfigureAwait(false);
                await changeCopy(part, cancellationToken).ConfigureAwait(false);
                using (var stream = _fileSystem.OpenWrite(part, WriteMode.OpenOrCreate))
                {
                    await _fileSystem.FlushToDeviceAsync(stream, cancellationToken).ConfigureAwait(false);
                }

                _fileSystem.MoveFile(part, final, replace: true);
                _discSizes.TryRemove(disc, out _);
                _saveFolders.NoteSpaceUsed(entry.SaveFolder);
                return null;
            }
            catch (Exception error)
            {
                TryDelete(part);
                if (error is OperationCanceledException)
                {
                    throw;
                }

                return Failure(disc, entry.SaveFolder, error, events);
            }
            finally
            {
                _saveFolders.EndPart(part);
            }
        }
        finally
        {
            gate.Release();
            SaveFolderMonitor.Raise(events);
        }
    }

    // @spec LIB-036, LIB-037, LIB-074, LIB-082
    public async Task<LibraryError?> MarkTrackAsync(
        DiscIdentity disc, int trackNumber, string suffix, string title, CancellationToken cancellationToken)
    {
        var events = new List<Action>();
        var gate = DiscLock(disc);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = _discRecord.Get(disc);
            if (entry is null)
            {
                return new LibraryError(LibraryErrorKind.Other, $"The disc {disc.Value} has no record.");
            }

            if (_saveFolders.Observe(entry.SaveFolder, events) is not { } found)
            {
                return Gone(entry.SaveFolder);
            }

            try
            {
                foreach (var file in Item(entry, trackNumber)?.LibraryFiles ?? Array.Empty<LibraryFile>())
                {
                    if (!Owns(entry, OwnedUnit(file.RelativePath)))
                    {
                        continue;
                    }

                    PutBackStray(found.Root, file.RelativePath, title);
                    var path = MarkedPath(found.Root, file.RelativePath, suffix, title);
                    if (Same(path, file.RelativePath))
                    {
                        continue;
                    }

                    // A destination with the source gone is a move not yet recorded.
                    if (_fileSystem.FileExists(found.Root + "\\" + path) && _fileSystem.FileExists(found.Root + "\\" + file.RelativePath))
                    {
                        return new LibraryError(LibraryErrorKind.Other, $"{path} is already there.");
                    }

                    await MoveAsync(found.Root, disc, file, file with { RelativePath = path }, cancellationToken).ConfigureAwait(false);
                }

                return null;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                return Failure(disc, entry.SaveFolder, error, events);
            }
        }
        finally
        {
            gate.Release();
            SaveFolderMonitor.Raise(events);
        }
    }

    // @spec LIB-037, LIB-050, LIB-051, LIB-052, LIB-054, LIB-074
    public async Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken)
    {
        var events = new List<Action>();
        var gate = DiscLock(disc);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (files is not null)
            {
                RememberNames(disc, files);
            }

            var entry = _discRecord.Get(disc);
            if (entry is null)
            {
                return new LibraryError(LibraryErrorKind.Other, $"The disc {disc.Value} has no record.");
            }

            if (_saveFolders.Observe(entry.SaveFolder, events) is not { } found)
            {
                return Gone(entry.SaveFolder);
            }

            try
            {
                return await RenameAsync(found.Root, entry, part, result, events, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                return Failure(disc, entry.SaveFolder, error, events);
            }
            finally
            {
                _discSizes.TryRemove(disc, out _);
                _saveFolders.NoteSpaceUsed(entry.SaveFolder);
            }
        }
        finally
        {
            gate.Release();
            SaveFolderMonitor.Raise(events);
        }
    }

    // @spec LIB-060, LIB-061, LIB-063, LIB-067, LIB-068, LIB-079
    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken) =>
        Task.Run(() => CheckRoom(saveFolder, description, claimedParts, formats, null), cancellationToken);

    // @spec LIB-063, SES-150
    public Task<RoomCheck> CheckRoomToStartOverAsync(DiscIdentity disc, SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken) =>
        Task.Run(() => CheckRoom(saveFolder, description, claimedParts, formats, disc), cancellationToken);

    private RoomCheck CheckRoom(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, DiscIdentity? replacing)
    {
        var events = new List<Action>();
        var needed = Estimate(description, claimedParts, formats);
        RoomCheck check;
        if (_saveFolders.Observe(saveFolder, events) is { } found)
        {
            long reserved;
            lock (_reservationSync)
            {
                reserved = _reservations.Where(r => r.Key != replacing && r.Value.Serial == saveFolder.VolumeSerialNumber).Sum(r => r.Value.Bytes);
            }

            var free = Math.Max(0, found.Volume.FreeBytes - reserved);
            check = new RoomCheck(free >= needed, needed, free);

            // A disc held for lack of space waits to hear that there is more.
            if (!check.HasRoom)
            {
                _saveFolders.WatchSpace(saveFolder);
            }
        }
        else
        {
            check = new RoomCheck(false, needed, 0);
        }

        SaveFolderMonitor.Raise(events);
        return check;
    }

    // @spec LIB-078, LIB-079
    public Task<bool> HasRoomForWaitingFilesAsync(DiscIdentity disc, SaveFolder saveFolder, CancellationToken cancellationToken) =>
        Task.Run(() => HasRoomForWaitingFiles(disc, saveFolder), cancellationToken);

    private bool HasRoomForWaitingFiles(DiscIdentity disc, SaveFolder saveFolder)
    {
        var held = _heldForFull.Where(h => h.Key.Disc == disc).ToList();
        if (held.Count == 0)
        {
            return true;
        }

        var events = new List<Action>();
        if (_saveFolders.Observe(saveFolder, events) is { } found)
        {
            foreach (var placement in held.Where(h => found.Volume.FreeBytes > h.Value))
            {
                _heldForFull.TryRemove(placement);
            }
        }

        SaveFolderMonitor.Raise(events);
        return !_heldForFull.Keys.Any(k => k.Disc == disc);
    }

    // @spec LIB-062
    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes)
    {
        lock (_reservationSync)
        {
            _reservations[disc] = (saveFolder.VolumeSerialNumber, estimateBytes);
        }
    }

    // @spec LIB-062
    public void ReleaseReservation(DiscIdentity disc)
    {
        lock (_reservationSync)
        {
            _reservations.Remove(disc);
        }
    }

    // @spec LIB-065, LIB-066, LIB-079, LIB-080
    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken) =>
        Task.Run(() => GetSpace(saveFolder, formats), cancellationToken);

    private SaveFolderSpace GetSpace(SaveFolder saveFolder, OutputFormats formats)
    {
        var events = new List<Action>();
        var space = new SaveFolderSpace(false, null, 0, 0);
        if (_saveFolders.Observe(saveFolder, events) is { } found)
        {
            var free = found.Volume.FreeBytes;
            space = new SaveFolderSpace(true, found.Volume.Label, free, (int)Math.Min(int.MaxValue, free / AverageDiscBytes(formats)));
        }

        SaveFolderMonitor.Raise(events);
        return space;
    }

    // @spec LIB-071, LIB-072, LIB-073, LIB-079
    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken) =>
        Task.Run(() => IsReachable(saveFolder), cancellationToken);

    private bool IsReachable(SaveFolder saveFolder)
    {
        var events = new List<Action>();
        var reachable = _saveFolders.Observe(saveFolder, events) is not null;
        SaveFolderMonitor.Raise(events);
        return reachable;
    }

    // @spec LIB-010, LIB-035, LIB-037, LIB-038, LIB-040, LIB-041, LIB-062, LIB-074, LIB-075
    private async Task<PlacementResult> PlaceAsync(
        DiscIdentity disc,
        ItemKey item,
        string localFilePath,
        Func<DiscRecordEntry, Task<Target>> targetOf,
        CancellationToken cancellationToken)
    {
        var events = new List<Action>();
        var gate = DiscLock(disc);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = _discRecord.Get(disc);
            if (entry is null)
            {
                return Refused(new LibraryError(LibraryErrorKind.Other, $"The disc {disc.Value} has no record."));
            }

            if (_saveFolders.Observe(entry.SaveFolder, events) is not { } found)
            {
                return Refused(Gone(entry.SaveFolder));
            }

            try
            {
                var target = await targetOf(entry).ConfigureAwait(false);
                var placed = await WriteAsync(found.Root, disc, item, target, localFilePath, events, cancellationToken).ConfigureAwait(false);
                _heldForFull.TryRemove((disc, item), out _);
                return placed;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                var failure = Failure(disc, entry.SaveFolder, error, events);
                if (failure.Kind == LibraryErrorKind.SaveFull)
                {
                    _heldForFull[(disc, item)] = _saveFolders.Locate(entry.SaveFolder)?.Volume.FreeBytes ?? 0;
                }

                return Refused(failure);
            }
        }
        finally
        {
            gate.Release();
            SaveFolderMonitor.Raise(events);
        }
    }

    private async Task<PlacementResult> WriteAsync(
        string root,
        DiscIdentity disc,
        ItemKey item,
        Target target,
        string localFilePath,
        List<Action> events,
        CancellationToken cancellationToken)
    {
        var relative = await ResolveAsync(root, disc, item, target, localFilePath, events, cancellationToken).ConfigureAwait(false);
        var final = root + "\\" + relative;
        var part = final + SaveFolderMonitor.PartSuffix;
        long size;

        _saveFolders.BeginPart(part);
        try
        {
            size = await CopyAsync(localFilePath, part, localSource: true, cancellationToken).ConfigureAwait(false);
            _fileSystem.MoveFile(part, final, replace: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
        finally
        {
            _saveFolders.EndPart(part);
        }

        var file = new LibraryFile(target.Tree, relative);
        var older = new List<string>();
        var entry = await _discRecord.UpdateAsync(
            disc,
            e => ChangeItem(e, item, files =>
            {
                older = files.Where(f => f.Tree == file.Tree && !Same(f.RelativePath, relative)).Select(f => f.RelativePath).ToList();
                return files.Where(f => f.Tree != file.Tree).Append(file).ToList();
            }),
            cancellationToken).ConfigureAwait(false);

        // An earlier version of this item under another name has been replaced by this one.
        foreach (var path in older.Where(p => Owns(entry, OwnedUnit(p))))
        {
            TryDelete(root + "\\" + path);
        }

        lock (_reservationSync)
        {
            if (_reservations.TryGetValue(disc, out var held))
            {
                _reservations[disc] = (held.Serial, Math.Max(0, held.Bytes - size));
            }
        }

        _discSizes.TryRemove(disc, out _);
        _saveFolders.NoteSpaceUsed(entry.SaveFolder);
        return new PlacementResult(file, null);
    }

    /// <summary>Copies a file to a <c>.part</c> file and flushes it. Returns its size.</summary>
    // @spec UI-563
    private async Task<long> CopyAsync(string source, string part, bool localSource, CancellationToken cancellationToken)
    {
        // A failure to read the computer's own disk says nothing about the save folder.
        Exception Read(IOException error) =>
            localSource ? new LocalFileException($"{source} could not be read: {error.Message}", error) : error;

        Stream input;
        try
        {
            input = _fileSystem.OpenRead(source);
        }
        catch (IOException error)
        {
            throw Read(error);
        }

        using (input)
        {
            using var output = _fileSystem.OpenWrite(part, WriteMode.Create);
            var buffer = new byte[CopyBufferBytes];
            long total = 0;
            while (true)
            {
                int count;
                try
                {
                    count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException error)
                {
                    throw Read(error);
                }

                if (count == 0)
                {
                    break;
                }

                output.Write(buffer, 0, count);
                _activity?.AddLibraryWritten(count);
                total += count;
            }

            await _fileSystem.FlushToDeviceAsync(output, cancellationToken).ConfigureAwait(false);
            return total;
        }
    }

    // @spec LIB-029, LIB-074, LIB-075, LIB-078
    private LibraryError Failure(DiscIdentity disc, SaveFolder saveFolder, Exception error, List<Action> events)
    {
        var kind = LibraryErrorKind.Other;
        if (error is PathTooLongForLibraryException)
        {
            kind = LibraryErrorKind.PathTooLong;
        }
        else if (error is not LocalFileException)
        {
            var reachable = _saveFolders.Observe(saveFolder, events) is not null;
            var failure = (error as FileSystemException)?.Kind;
            if (failure == FileFailureKind.VolumeFull)
            {
                kind = LibraryErrorKind.SaveFull;
                _saveFolders.WatchSpace(saveFolder);
            }
            else if (failure == FileFailureKind.VolumeGone || !reachable)
            {
                kind = LibraryErrorKind.SaveGone;
            }
        }

        _diagnostics.Log(LogLevel.Warning, Component, disc, $"{kind}: {error.Message}");
        return new LibraryError(kind, error.Message);
    }

    private static LibraryError Gone(SaveFolder folder) =>
        new(LibraryErrorKind.SaveGone, $"The save folder {folder.Path} is not reachable.");

    private static PlacementResult Refused(LibraryError error) => new(null, error);

    private void TryDelete(string path)
    {
        try
        {
            if (_fileSystem.FileExists(path))
            {
                _fileSystem.DeleteFile(path);
            }
        }
        catch (IOException error)
        {
            _diagnostics.Log(LogLevel.Warning, Component, null, $"{path} could not be deleted: {error.Message}");
        }
    }

    private SemaphoreSlim DiscLock(DiscIdentity disc) => _discLocks.GetOrAdd(disc, _ => new SemaphoreSlim(1, 1));

    // @spec LIB-060, LIB-061, LIB-067, LIB-068
    private static long Estimate(DiscDescription description, IReadOnlyList<PartKind> parts, OutputFormats formats)
    {
        long estimate = 0;
        if (parts.Contains(PartKind.AudioTracks))
        {
            long sectors = description.TableOfContents.Value?.Tracks
                .Where(t => t.Type == TrackType.Audio)
                .Sum(t => (long)t.LengthSectors) ?? 0;
            estimate += MarginBytes;
            if (formats.Includes(AudioFormat.Flac))
            {
                estimate += sectors * SectorBytes;
            }

            if (formats.Includes(AudioFormat.Mp3))
            {
                estimate += sectors * Mp3BytesPerMinute / SectorsPerMinute;
            }
        }

        if (parts.Contains(PartKind.AudioFiles))
        {
            var files = description.FileListing.Value?.Entries
                .Where(f => !f.IsFolder && !f.IsStub && AudioExtensions.Contains(Path.GetExtension(f.RelativePath)))
                .Sum(f => f.SizeBytes) ?? 0;
            estimate += files + MarginBytes;
        }

        return estimate;
    }

    /// <summary>The space a completed audio CD made in these formats takes, on average.</summary>
    // @spec LIB-065, LIB-066, LIB-080
    private long AverageDiscBytes(OutputFormats formats)
    {
        var measured = new List<(long Mp3, long Flac)>();
        foreach (var disc in _discRecord.GetFinished().Where(e => e.Parts.Any(p => p.Kind == PartKind.AudioTracks)))
        {
            if (!_discSizes.TryGetValue(disc.Identity, out var size))
            {
                if (_saveFolders.Locate(disc.SaveFolder) is not { } found)
                {
                    continue;
                }

                var ripped = disc.Parts.Where(p => p.Kind == PartKind.AudioTracks)
                    .SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).ToList();
                size = (
                    LibraryBytes(found.Root, disc, ripped.Where(f => f.Tree == LibraryTree.Mp3)),
                    LibraryBytes(found.Root, disc, ripped.Where(f => f.Tree == LibraryTree.Flac)));
                if (size != default)
                {
                    _discSizes[disc.Identity] = size;
                }
            }

            measured.Add(size);
        }

        long total = 0;
        if (formats.Includes(AudioFormat.Mp3))
        {
            total += Average(measured.Select(m => m.Mp3), DefaultMp3DiscBytes);
        }

        if (formats.Includes(AudioFormat.Flac))
        {
            total += Average(measured.Select(m => m.Flac), DefaultFlacDiscBytes);
        }

        return Math.Max(1, total);
    }

    /// <summary>The average over the discs that have files of a format; a fixed figure until there are three.</summary>
    private static long Average(IEnumerable<long> sizes, long fallback)
    {
        var having = sizes.Where(s => s > 0).ToList();
        return having.Count < 3 ? fallback : (long)having.Average();
    }

    /// <summary>A disc's library files, leaving out ripped files of a format it is not made in.</summary>
    private static IEnumerable<LibraryFile> FilesToBeMade(DiscRecordEntry disc) =>
        disc.Parts.SelectMany(part => part.Items
            .Where(i => !i.LibraryFilesOutdated)
            .SelectMany(i => i.LibraryFiles)
            .Where(f => part.Kind != PartKind.AudioTracks
                || disc.OutputFormats.Includes(f.Tree == LibraryTree.Mp3 ? AudioFormat.Mp3 : AudioFormat.Flac)));

    private long LibraryBytes(string root, DiscRecordEntry disc, IEnumerable<LibraryFile> files)
    {
        long total = 0;
        foreach (var file in files)
        {
            var path = root + "\\" + file.RelativePath;
            try
            {
                if (_fileSystem.FileExists(path))
                {
                    total += _fileSystem.GetFileSize(path);
                }
            }
            catch (IOException error)
            {
                _diagnostics.Log(LogLevel.Warning, Component, disc.Identity, $"{path} could not be measured: {error.Message}");
            }
        }

        return total;
    }

    private static NamingResult? AppliedResult(DiscRecordEntry entry, PartKind part) =>
        entry.Parts.FirstOrDefault(p => p.Kind == part)?.Naming.AppliedResult;

    // @spec LIB-008
    private static string Timestamp(DiscRecordEntry entry) =>
        entry.FirstInserted.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture);

    private sealed class LocalFileException : IOException
    {
        public LocalFileException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    private sealed class PathTooLongForLibraryException : Exception
    {
        public PathTooLongForLibraryException(string name)
            : base($"The path for {name} cannot be made to fit in {SafeNames.MaxPath} characters.")
        {
        }
    }
}
