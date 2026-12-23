using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    /// <summary>Save folders files cannot be written to, one entry per folder and condition.</summary>
    private readonly Dictionary<(SaveFolder Folder, SaveDriveCondition Condition), SaveWait> _saveWaits = new();

    private sealed class SaveWait
    {
        public HashSet<DiscIdentity> Discs { get; } = new();

        public bool Sounded { get; set; }
    }

    private static readonly TimeSpan SaveFolderCheckInterval = TimeSpan.FromSeconds(10);
    private bool _watchingSaveFolders;
    private bool _watchingPendingNaming;

    /// <summary>One listing of one problem disc.</summary>
    private sealed record Problem(string Reason, DiscIdentity? Identity, bool HasRecord, ArrivedDisc? Arrived, InDrive? Drive);

    // @spec SES-090, SES-093
    private async Task ListProblemAsync(Problem problem)
    {
        string? report = null;
        try
        {
            report = await _diagnostics.WriteProblemReportAsync(
                new ProblemReportRequest(problem.Reason, problem.Identity, problem.Arrived?.Description, problem.Arrived?.Verdicts, null),
                _closing.Token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _diagnostics.Log(LogLevel.Error, Component, problem.Identity, $"No problem report could be written: {error}");
        }

        var time = _clock.Now;
        if (problem.HasRecord)
        {
            await _records.UpdateAsync(
                problem.Identity!.Value, e => e with { Problem = new DiscProblem(problem.Reason, time, report) }, _closing.Token);
        }
        else
        {
            if (problem.Identity is { } identity)
            {
                await RemoveEntriesAsync(identity);
            }

            await _records.AddProblemEntryAsync(new ProblemEntry(time, problem.Reason, report, problem.Identity), _closing.Token);
        }

        _diagnostics.Log(LogLevel.Warning, Component, problem.Identity, $"Problem disc: {problem.Reason}");
        _events!.PlaySound(SoundKind.Problem);
        _events.ShowNotification(new NotificationRequest(NotificationKind.Problem, problem.Reason, problem.Identity));
        Changed();
        if (problem.Drive is not null)
        {
            await EjectAsync(problem.Drive);
        }
    }

    // @spec SES-105
    public async Task<string> MakeReportAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        await _diagnostics.WriteProblemReportAsync(
            new ProblemReportRequest("Report requested for this disc", disc, null, null, null), cancellationToken);

    // @spec SES-104
    public Task<string> GetReportTextAsync(string reportPath, CancellationToken cancellationToken) =>
        _diagnostics.ReadProblemReportAsync(reportPath, cancellationToken);

    // @spec SES-112, SES-113, SES-114
    public void PlacementHeld(DiscIdentity disc, LibraryErrorKind reason) => Run(() =>
    {
        if (reason is not (LibraryErrorKind.SaveGone or LibraryErrorKind.SaveFull) || FolderOf(disc) is not { } folder)
        {
            return;
        }

        var condition = reason == LibraryErrorKind.SaveGone ? SaveDriveCondition.Disconnected : SaveDriveCondition.Full;
        var wait = WaitFor(folder, condition);
        wait.Discs.Add(disc);
        Sound(wait);
        Changed();
    });

    // @spec SES-112, SES-113
    public void PlacementResumed(DiscIdentity disc) => Run(() =>
    {
        if (FolderOf(disc) is not { } folder)
        {
            return;
        }

        foreach (var key in _saveWaits.Keys.Where(k => k.Folder == folder).ToList())
        {
            _saveWaits[key].Discs.Remove(disc);
            if (_saveWaits[key].Discs.Count == 0)
            {
                _saveWaits.Remove(key);
            }
        }

        Changed();
    });

    private SaveFolder? FolderOf(DiscIdentity disc) => _records.Get(disc)?.SaveFolder ?? _settings.SaveFolder;

    private bool IsBlocked(SaveFolder folder) => _saveWaits.Keys.Any(k => k.Folder == folder);

    private SaveWait WaitFor(SaveFolder folder, SaveDriveCondition condition)
    {
        if (!_saveWaits.TryGetValue((folder, condition), out var wait))
        {
            _saveWaits[(folder, condition)] = wait = new SaveWait();
        }

        return wait;
    }

    private void Sound(SaveWait wait)
    {
        if (!wait.Sounded)
        {
            wait.Sounded = true;
            _events!.PlaySound(SoundKind.Problem);
        }
    }

    private void ForgetSaveWait(DiscIdentity disc)
    {
        foreach (var key in _saveWaits.Keys.ToList())
        {
            if (_saveWaits[key].Discs.Remove(disc) && _saveWaits[key].Discs.Count == 0)
            {
                _saveWaits.Remove(key);
            }
        }
    }

    private IReadOnlyList<DiscRecordEntry> UnfinishedDiscs() =>
        _records.GetReading()
            .Concat(_records.GetWithItemsRead())
            .Where(e => !e.SetAside)
            .DistinctBy(e => e.Identity)
            .ToList();

    /// <summary>There is a save folder to look at: a disc is unfinished, or a placement is held.</summary>
    private bool SaveFoldersToWatch() => _saveWaits.Values.Any(w => w.Discs.Count > 0) || UnfinishedDiscs().Count > 0;

    private void WatchSaveFolders()
    {
        if (!_watchingSaveFolders && SaveFoldersToWatch())
        {
            _watchingSaveFolders = true;
            Fire(WatchSaveFoldersAsync());
        }
    }

    /// <summary>
    /// Looks every 10 seconds for as long as there is anything to look at. The last look, after
    /// the last disc has gone, takes its messages away.
    /// </summary>
    // @spec SES-132
    private async Task WatchSaveFoldersAsync()
    {
        try
        {
            do
            {
                await _clock.DelayAsync(SaveFolderCheckInterval, _closing.Token);
                try
                {
                    await CheckSaveFoldersAsync();
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _diagnostics.Log(LogLevel.Error, Component, null, $"The save folders could not be checked: {error}");
                }
            }
            while (SaveFoldersToWatch());
        }
        finally
        {
            _watchingSaveFolders = false;
        }
    }

    /// <summary>
    /// Asks, for every started, unfinished disc, whether its save folder is reachable and has room
    /// for its files waiting to be placed, and shows or removes the save-drive messages to match.
    /// </summary>
    // @spec SES-013, SES-112, SES-113, SES-114, SES-132, SES-135, SES-136
    private async Task CheckSaveFoldersAsync()
    {
        var folders = UnfinishedDiscs().GroupBy(e => e.SaveFolder).ToList();
        // A folder no started disc is waiting on has nothing to say.
        var idle = _saveWaits
            .Where(w => w.Key.Condition == SaveDriveCondition.Disconnected && w.Value.Discs.Count == 0
                && folders.All(g => g.Key != w.Key.Folder))
            .Select(w => w.Key)
            .ToList();
        foreach (var key in idle)
        {
            _saveWaits.Remove(key);
        }

        // A held placement is looked at too, though its disc may be finished (one being ripped again).
        var asked = folders.SelectMany(g => g.Select(e => (Folder: g.Key, Disc: e.Identity)))
            .Concat(_saveWaits.SelectMany(w => w.Value.Discs.Select(d => (w.Key.Folder, Disc: d))))
            .Distinct()
            .GroupBy(a => a.Folder, a => a.Disc)
            .ToList();
        var room = new List<(SaveFolder Folder, DiscIdentity Disc, bool HasRoom)>();
        foreach (var discs in asked)
        {
            var folder = discs.Key;
            if (!await _library.IsReachableAsync(folder, _closing.Token))
            {
                var wait = WaitFor(folder, SaveDriveCondition.Disconnected);
                if (discs.Any(HasFilesWaiting))
                {
                    Sound(wait);
                }

                continue;
            }

            _saveWaits.Remove((folder, SaveDriveCondition.Disconnected));
            foreach (var disc in discs)
            {
                room.Add((folder, disc, await _library.HasRoomForWaitingFilesAsync(disc, folder, _closing.Token)));
            }
        }

        // Those short of room first, so that a condition that carries on is not seen to begin again.
        foreach (var (folder, disc, _) in room.Where(r => !r.HasRoom && _records.Get(r.Disc) is { SetAside: false }))
        {
            var wait = WaitFor(folder, SaveDriveCondition.Full);
            wait.Discs.Add(disc);
            Sound(wait);
        }

        foreach (var (folder, disc, _) in room.Where(r => r.HasRoom))
        {
            var key = (folder, SaveDriveCondition.Full);
            if (_saveWaits.TryGetValue(key, out var wait) && wait.Discs.Remove(disc) && wait.Discs.Count == 0)
            {
                _saveWaits.Remove(key);
            }
        }

        await RefreshSpaceAsync();
        Changed();
    }

    private bool HasFilesWaiting(DiscIdentity disc) =>
        _records.Get(disc)?.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read)) == true;

    // @spec SES-334
    private async Task CompletePendingThenTellAsync()
    {
        await _naming.CompletePendingAsync(_closing.Token);
        Changed();
    }

    // A change waiting to be written may be a finished disc's, whose folder nothing else looks at.
    private void WatchPendingNaming()
    {
        if (!_watchingPendingNaming && _records.GetWithPendingOperation().Count > 0)
        {
            _watchingPendingNaming = true;
            Fire(WatchPendingNamingAsync());
        }
    }

    // Asking is enough: Library says when a folder that was away has come back.
    // @spec SES-333
    private async Task WatchPendingNamingAsync()
    {
        try
        {
            while (true)
            {
                await _clock.DelayAsync(SaveFolderCheckInterval, _closing.Token);
                var folders = _records.GetWithPendingOperation().Select(e => e.SaveFolder).Distinct().ToList();
                if (folders.Count == 0)
                {
                    return;
                }

                foreach (var folder in folders)
                {
                    await _library.IsReachableAsync(folder, _closing.Token);
                }
            }
        }
        finally
        {
            _watchingPendingNaming = false;
        }
    }

    // @spec SES-125
    private void OnSaveFolderReachable(SaveFolder folder)
    {
        _saveWaits.Remove((folder, SaveDriveCondition.Disconnected));
        Fire(CompletePendingThenTellAsync());
        MarkFinishedDiscs();
        Fire(RefreshAndRecheckAsync());
    }
}
