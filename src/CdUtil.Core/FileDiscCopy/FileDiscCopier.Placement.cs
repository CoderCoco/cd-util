using CdUtil.Core.Contracts;

namespace CdUtil.Core.FileDiscCopy;

/// <summary>Placement of copied files on the background workers, and the disc record.</summary>
public sealed partial class FileDiscCopier
{
    private const int PlacementAttempts = 3;

    private readonly object _gate = new();
    private readonly Dictionary<DiscIdentity, DiscRun> _runs = new();
    private readonly HashSet<Placement> _placements = new();
    private readonly List<Placement> _held = new();
    private int _retrySignals;

    // @spec COPY-046, COPY-056
    public Task QueueUnplacedAsync(CancellationToken cancellationToken)
    {
        var entries = _record.GetReading()
            .Concat(_record.GetWithItemsRead())
            .Concat(_record.GetFinished())
            .DistinctBy(e => e.Identity)
            .ToList();
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var disc = entry.Identity;

            // A copy again is not carried across the app closing.
            foreach (var root in CopyTarget.CandidateRoots(_workingFiles.GetDiscFolder(disc)))
            {
                if (_files.DirectoryExists(root))
                {
                    _files.DeleteFolder(root, recursive: true);
                }
            }

            foreach (var item in ItemsOf(disc))
            {
                if (item.State == ItemState.Read)
                {
                    QueuePlacement(disc, item.DiscPath!, null);
                }
                else if (item.State == ItemState.Placed)
                {
                    // Left behind when the app stopped between recording the placement and deleting.
                    CopyTarget.Working(_workingFiles.GetDiscFolder(disc), item.DiscPath!).Delete(_files);
                }
            }
        }

        return Task.CompletedTask;
    }

    // @spec COPY-044
    public async Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        var folder = _workingFiles.GetDiscFolder(disc);
        var failed = ItemsOf(disc)
            .Where(i => i.State == ItemState.Failed && _files.FileExists(CopyTarget.Working(folder, i.DiscPath!).Data))
            .ToList();
        foreach (var item in failed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                RunOf(disc).Reported = false;
            }

            await SetStateAsync(disc, item.DiscPath!, ItemState.Read);
            QueuePlacement(disc, item.DiscPath!, null);
        }
    }

    private void QueuePlacement(DiscIdentity disc, string path, EmbeddedInfo? info)
    {
        var placement = new Placement(disc, path, false) { Info = info };
        lock (_gate)
        {
            if (!_placements.Add(placement))
            {
                return;
            }
        }

        Queue(placement);
    }

    private void QueueCandidate(DiscIdentity disc, string path, EmbeddedInfo info)
    {
        var placement = new Placement(disc, path, true) { Info = info };
        lock (_gate)
        {
            RunOf(disc).Candidates.Add(placement);
        }

        Queue(placement);
    }

    private void Queue(Placement placement)
        => _workingFiles.QueueBackgroundWork(placement.Disc, token => PlaceAsync(placement, token));

    /// <summary>
    /// Everything held for the disc that is not in the library: placing queued or held, working
    /// copies and candidates, and its record of having been copied.
    /// </summary>
    private async Task DiscardAsync(DiscIdentity disc)
    {
        List<Placement> held;
        lock (_gate)
        {
            held = _held.Where(p => p.Disc == disc).ToList();
            _held.RemoveAll(p => p.Disc == disc);
            // A placing still queued finds itself forgotten by the state of its item.
            _placements.RemoveWhere(p => p.Disc == disc);
            var run = RunOf(disc);
            run.Candidates.Clear();
            run.NeedsFillIn = false;
        }

        foreach (var placement in held)
        {
            _workingFiles.SetHeld(RefOf(disc, placement.Path), false);
        }

        foreach (var root in CopyTarget.AllRoots(_workingFiles.GetDiscFolder(disc)))
        {
            if (_files.DirectoryExists(root))
            {
                _files.DeleteFolder(root, recursive: true);
            }
        }

        foreach (var item in ItemsOf(disc).Where(i => i.State != ItemState.Pending))
        {
            await UpdateItemAsync(disc, item.DiscPath!, i => i with
            {
                State = ItemState.Pending,
                Checked = false,
                LibraryFilesOutdated = i.LibraryFiles.Count > 0,
            });
        }
    }

    // @spec COPY-056
    private void DiscardCandidates(DiscIdentity disc)
    {
        List<Placement> discarded;
        lock (_gate)
        {
            var run = RunOf(disc);
            discarded = run.Candidates.ToList();
            run.Candidates.Clear();
            _held.RemoveAll(discarded.Contains);
        }

        foreach (var placement in discarded)
        {
            _workingFiles.SetHeld(RefOf(disc, placement.Path), false);
        }

        foreach (var root in CopyTarget.CandidateRoots(_workingFiles.GetDiscFolder(disc)))
        {
            if (_files.DirectoryExists(root))
            {
                _files.DeleteFolder(root, recursive: true);
            }
        }
    }

    // @spec COPY-017, COPY-030, COPY-043, COPY-044, COPY-045, COPY-054, COPY-064
    private async Task PlaceAsync(Placement placement, CancellationToken cancellationToken)
    {
        var (disc, path, candidate) = (placement.Disc, placement.Path, placement.Candidate);
        var folder = _workingFiles.GetDiscFolder(disc);
        var target = candidate ? CopyTarget.Candidate(folder, path) : CopyTarget.Working(folder, path);
        var reference = RefOf(disc, path);
        var detail = string.Empty;

        for (var attempt = 1; attempt <= PlacementAttempts; attempt++)
        {
            if (!StillWanted(placement, target))
            {
                Forget(placement);
                return;
            }

            int signals;
            lock (_gate)
            {
                signals = _retrySignals;
            }

            PlacementResult result;
            CopiedFileNames? names = null;
            var ownNames = false;
            var givenNames = false;
            try
            {
                names = await GivenNamesAsync(disc, path, target.Data, cancellationToken);
                givenNames = names != null;
                if (names == null)
                {
                    placement.Info ??= await _tagReader.ReadAsync(target.Data, cancellationToken);
                    names = NamesOf(placement.Info.Fields);
                    ownNames = names != null;
                }

                result = await _library.PlaceCopiedFileAsync(
                    new PlaceCopiedFileRequest(disc, path, target.Data, names), cancellationToken);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                result = new PlacementResult(null, new LibraryError(LibraryErrorKind.Other, failure.ToString()));
            }

            if (result.Placed is { } placed)
            {
                var lacksFillIn = ownNames ? LacksCoverOrYear(placement.Info!)
                    : givenNames && await GivenNamedLacksCoverOrYearAsync(disc, path, target.Data, cancellationToken);
                await PlacedAsync(placement, target, placed, lacksFillIn);
                if (names == null)
                {
                    await HandOverLateNameAsync(disc, path, cancellationToken);
                }

                return;
            }

            var error = result.Error ?? new LibraryError(LibraryErrorKind.Other, "No file and no error returned");
            if (error.Kind is LibraryErrorKind.SaveGone or LibraryErrorKind.SaveFull)
            {
                Hold(placement, error.Kind, signals);
                return;
            }

            detail = error.Detail;
            _diagnostics.Log(LogLevel.Warning, Component, disc, $"Placing {path} failed, attempt {attempt}: {detail}");
        }

        if (candidate)
        {
            // The item keeps its state and its existing library file.
            _diagnostics.Log(LogLevel.Error, Component, disc, $"Could not replace {path}; the existing file stands");
            target.Delete(_files);
        }
        else
        {
            await SetStateAsync(disc, path, ItemState.Failed);
            _events.ItemFailed(reference, detail);
        }

        Forget(placement);
        CheckComplete(disc);
    }

    private bool StillWanted(Placement placement, CopyTarget target)
    {
        if (placement.Candidate)
        {
            lock (_gate)
            {
                if (!RunOf(placement.Disc).Candidates.Contains(placement))
                {
                    return false;
                }
            }
        }

        var item = ItemOf(placement.Disc, placement.Path);
        return item != null
            && (placement.Candidate || item.State == ItemState.Read)
            && _files.FileExists(target.Data);
    }

    /// <summary>
    /// The names a naming result gave a file that lacked its own, with the result's fields written
    /// into the copy about to be placed. Null when the record holds none for it: whatever the
    /// copy's tags say, the record's word comes first.
    /// </summary>
    // @spec COPY-062, COPY-063, COPY-066, COPY-067
    private async Task<CopiedFileNames?> GivenNamesAsync(DiscIdentity disc, string path, string localPath, CancellationToken cancellationToken)
    {
        var item = ItemOf(disc, path);
        var given = item?.Given;
        if (given == null && item?.LackedNames == true && AppliedResultOf(disc) != null)
        {
            // Read after the part was named.
            given = await _naming.GiveNameToCopiedFileAsync(disc, path, cancellationToken);
        }

        if (given == null || AppliedResultOf(disc) is not { } result)
        {
            return null;
        }

        await _naming.WriteTagsToCopiedFileAsync(localPath, disc, path, cancellationToken);
        var discFolder = result.DiscCount > 1 ? result.DiscNumber ?? 1 : (int?)null;
        return new CopiedFileNames(result.AlbumArtist, result.AlbumTitle, given.TrackNumber, given.Title, discFolder);
    }

    private NamingResult? AppliedResultOf(DiscIdentity disc)
        => _record.Get(disc)?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioFiles)?.Naming.AppliedResult;

    private static bool LacksCoverOrYear(EmbeddedInfo info) => !info.HasCover || info.Fields.Year == null;

    /// <summary>Judged on the file as placed, with the naming result's fields written into it.</summary>
    // @spec COPY-069
    private async Task<bool> GivenNamedLacksCoverOrYearAsync(DiscIdentity disc, string path, string localPath, CancellationToken cancellationToken)
    {
        try
        {
            return LacksCoverOrYear(await _tagReader.ReadAsync(localPath, cancellationToken));
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The file is in the library all the same; Naming looks at what it lacks for itself.
            _diagnostics.Log(LogLevel.Warning, Component, disc, $"Could not read the tags of {path}: {failure}");
            return true;
        }
    }

    /// <summary>A name given while the file was being placed without one still goes into it.</summary>
    // @spec COPY-068
    private async Task HandOverLateNameAsync(DiscIdentity disc, string path, CancellationToken cancellationToken)
    {
        if (ItemOf(disc, path)?.Given == null)
        {
            return;
        }

        try
        {
            await _naming.WriteTagsToPlacedFileAsync(disc, path, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _diagnostics.Log(LogLevel.Warning, Component, disc, $"Writing the name into {path} failed: {failure}");
        }
    }

    // @spec COPY-045, COPY-053
    private async Task PlacedAsync(Placement placement, CopyTarget target, LibraryFile placed, bool lacksFillIn)
    {
        var (disc, path) = (placement.Disc, placement.Path);
        await UpdateItemAsync(disc, path, item => item with
        {
            State = ItemState.Placed,
            Checked = true,
            LibraryFiles = new[] { placed },
            LibraryFilesOutdated = false,
        });
        _diagnostics.Log(LogLevel.Info, Component, disc, $"{path} is Placed and checked");

        // Fill-in is for files placed under names: their own, or ones a naming result gave.
        lock (_gate)
        {
            if (lacksFillIn)
            {
                RunOf(disc).NeedsFillIn = true;
            }
        }

        target.Delete(_files);
        if (placement.Candidate)
        {
            // A working file left from before the copy again is now out of date.
            CopyTarget.Working(_workingFiles.GetDiscFolder(disc), path).Delete(_files);
        }

        Forget(placement);
        _events.ItemPlaced(disc, RefOf(disc, path));
        CheckComplete(disc);
    }

    private void Forget(Placement placement)
    {
        lock (_gate)
        {
            if (placement.Candidate)
            {
                RunOf(placement.Disc).Candidates.Remove(placement);
            }
            else
            {
                _placements.Remove(placement);
            }
        }
    }

    // @spec COPY-043
    private void Hold(Placement placement, LibraryErrorKind reason, int signalsBefore)
    {
        bool again;
        lock (_gate)
        {
            // The library may have said to try again while this attempt was still failing.
            again = _retrySignals != signalsBefore;
            if (!again)
            {
                _held.Add(placement);
            }
        }

        if (again)
        {
            Queue(placement);
            return;
        }

        _workingFiles.SetHeld(RefOf(placement.Disc, placement.Path), true);
        _diagnostics.Log(LogLevel.Info, Component, placement.Disc, $"Holding {placement.Path}: {reason}");
        _events.PlacementHeld(placement.Disc, reason);
    }

    private void RetryHeld(SaveFolder saveFolder)
    {
        List<Placement> retry;
        lock (_gate)
        {
            _retrySignals++;
            retry = _held.Where(p => IsIn(p.Disc, saveFolder)).ToList();
            _held.RemoveAll(retry.Contains);
        }

        foreach (var disc in retry.Select(p => p.Disc).Distinct())
        {
            _events.PlacementResumed(disc);
        }

        foreach (var placement in retry)
        {
            _workingFiles.SetHeld(RefOf(placement.Disc, placement.Path), false);
            Queue(placement);
        }
    }

    private bool IsIn(DiscIdentity disc, SaveFolder saveFolder)
        => _record.Get(disc)?.SaveFolder is not { } folder
            || (folder.VolumeSerialNumber == saveFolder.VolumeSerialNumber
                && string.Equals(folder.Path, saveFolder.Path, StringComparison.OrdinalIgnoreCase));

    // @spec COPY-051, COPY-053, COPY-057
    private void CheckComplete(DiscIdentity disc)
    {
        IDiscHandlerContext? context;
        bool fillIn;
        lock (_gate)
        {
            var run = RunOf(disc);
            var items = ItemsOf(disc);
            if (run.Reading || run.Reported || run.Candidates.Count > 0 || items.Count == 0
                || items.Any(i => i.State is not (ItemState.Placed or ItemState.Unreadable or ItemState.Failed)))
            {
                return;
            }

            run.Reported = true;
            context = run.Context;
            fillIn = run.NeedsFillIn;
            run.NeedsFillIn = false;
            RemoveEmptyFolders(disc);
        }

        _events.PartComplete(disc, PartKind.AudioFiles);
        context?.ReportPartComplete();
        if (fillIn)
        {
            // Once for the disc, with every file in place; never waited for.
            _ = FillInAsync(disc);
        }
    }

    private async Task FillInAsync(DiscIdentity disc)
    {
        try
        {
            await _naming.FillInAsync(disc, CancellationToken.None);
        }
        catch (Exception failure)
        {
            _diagnostics.Log(LogLevel.Warning, Component, disc, $"Fill-in failed: {failure}");
        }
    }

    private void RemoveEmptyFolders(DiscIdentity disc)
    {
        var folder = _workingFiles.GetDiscFolder(disc);
        foreach (var root in CopyTarget.AllRoots(folder).Append(folder))
        {
            RemoveIfEmpty(root);
        }
    }

    private void RemoveIfEmpty(string folder)
    {
        if (!_files.DirectoryExists(folder))
        {
            return;
        }

        foreach (var child in _files.ListFolders(folder))
        {
            RemoveIfEmpty(child);
        }

        if (_files.ListFolders(folder).Count == 0 && _files.ListFiles(folder, recursive: false).Count == 0)
        {
            try
            {
                _files.DeleteFolder(folder, recursive: false);
            }
            catch (IOException)
            {
                // Something else has just used it.
            }
        }
    }

    // @spec COPY-031, COPY-040, COPY-047, COPY-048
    private static CopiedFileNames? NamesOf(TagFields fields)
    {
        if (string.IsNullOrWhiteSpace(fields.Album) || string.IsNullOrWhiteSpace(fields.Title))
        {
            return null;
        }

        var folder = fields.IsCompilation ? "Various Artists"
            : !string.IsNullOrWhiteSpace(fields.AlbumArtist) ? fields.AlbumArtist
            : !string.IsNullOrWhiteSpace(fields.Artist) ? fields.Artist
            : "Unknown Artist";
        var discFolder = fields.DiscNumber is { } number && (number > 1 || fields.DiscTotal > 1)
            ? fields.DiscNumber
            : null;
        return new CopiedFileNames(folder, fields.Album, fields.TrackNumber, fields.Title, discFolder);
    }

    private DiscRun RunOf(DiscIdentity disc)
    {
        if (!_runs.TryGetValue(disc, out var run))
        {
            _runs[disc] = run = new DiscRun();
        }

        return run;
    }

    private static ItemRef RefOf(DiscIdentity disc, string path) => new(disc, PartKind.AudioFiles, null, path);

    private IReadOnlyList<DiscItem> ItemsOf(DiscIdentity disc)
        => _record.Get(disc)?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioFiles)?.Items
            ?? Array.Empty<DiscItem>();

    private DiscItem? ItemOf(DiscIdentity disc, string path)
        => ItemsOf(disc).FirstOrDefault(i => SamePath(i.DiscPath, path));

    private static bool SamePath(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static DiscRecordEntry ChangePart(DiscRecordEntry entry, Func<DiscPart, DiscPart> change)
        => entry with { Parts = entry.Parts.Select(p => p.Kind == PartKind.AudioFiles ? change(p) : p).ToList() };

    private Task UpdateItemAsync(DiscIdentity disc, string path, Func<DiscItem, DiscItem> change)
        => _record.UpdateAsync(
            disc,
            entry => ChangePart(entry, part => part with
            {
                Items = part.Items.Select(i => SamePath(i.DiscPath, path) ? change(i) : i).ToList(),
            }),
            CancellationToken.None);

    private async Task SetStateAsync(DiscIdentity disc, string path, ItemState state)
    {
        if (ItemOf(disc, path)?.State == state)
        {
            return;
        }

        await UpdateItemAsync(disc, path, item => item with { State = state });
        _diagnostics.Log(LogLevel.Info, Component, disc, $"{path} is {state}");
    }

    private async Task<DiscItem> AddItemAsync(DiscIdentity disc, string path)
    {
        var item = new DiscItem(null, path, ItemState.Pending, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false);
        await _record.UpdateAsync(
            disc,
            entry => ChangePart(entry, part => part with { Items = part.Items.Append(item).ToList() }),
            CancellationToken.None);
        return item;
    }

    private sealed class DiscRun
    {
        public IDiscHandlerContext? Context { get; set; }
        public bool Reading { get; set; }
        public bool Reported { get; set; }
        public bool NeedsFillIn { get; set; }

        /// <summary>Candidates of a copy again that are neither placed nor discarded.</summary>
        public HashSet<Placement> Candidates { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private sealed class Placement : IEquatable<Placement>
    {
        public Placement(DiscIdentity disc, string path, bool candidate)
        {
            Disc = disc;
            Path = path;
            Candidate = candidate;
        }

        public DiscIdentity Disc { get; }
        public string Path { get; }
        public bool Candidate { get; }
        public EmbeddedInfo? Info { get; set; }

        public bool Equals(Placement? other)
            => other != null && other.Disc == Disc && other.Candidate == Candidate && SamePath(other.Path, Path);

        public override bool Equals(object? obj) => Equals(obj as Placement);

        public override int GetHashCode() => HashCode.Combine(Disc, Candidate, Path.ToUpperInvariant());
    }
}
