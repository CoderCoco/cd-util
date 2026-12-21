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

    /// <summary>Looks at the save folder of every started, unfinished disc.</summary>
    // @spec SES-013, SES-112, SES-114
    private async Task CheckSaveFoldersAsync()
    {
        var unfinished = _records.GetReading().Where(e => !e.SetAside)
            .Concat(_records.GetWithItemsRead())
            .DistinctBy(e => e.Identity)
            .GroupBy(e => e.SaveFolder)
            .ToList();
        // A folder no started disc is waiting on has nothing to say.
        var idle = _saveWaits.Keys
            .Where(k => k.Condition == SaveDriveCondition.Disconnected && unfinished.All(g => g.Key != k.Folder))
            .ToList();
        foreach (var key in idle)
        {
            _saveWaits.Remove(key);
        }

        foreach (var discs in unfinished)
        {
            var key = (discs.Key, SaveDriveCondition.Disconnected);
            if (await _library.IsReachableAsync(discs.Key, _closing.Token))
            {
                _saveWaits.Remove(key);
                continue;
            }

            var wait = WaitFor(discs.Key, SaveDriveCondition.Disconnected);
            if (discs.Any(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Read))))
            {
                Sound(wait);
            }
        }

        await RefreshSpaceAsync();
        Changed();
    }

    // @spec SES-125
    private void OnSaveFolderReachable(SaveFolder folder)
    {
        _saveWaits.Remove((folder, SaveDriveCondition.Disconnected));
        Fire(_naming.CompletePendingAsync(_closing.Token));
        Fire(RefreshAndRecheckAsync());
    }
}
