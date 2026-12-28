using CdUtil.Core.Contracts;
using CdUtil.Core.DataVersions;

namespace CdUtil.Core.Session;

/// <summary>
/// Session: the conductor. Turns events from the other components into what starts, what is
/// signalled, and when the tray opens.
/// </summary>
/// <remarks>
/// All of Session's state is touched on one thread at a time: the synchronization context
/// <see cref="StartAsync"/> was called on (the window's). Events raised elsewhere are posted
/// to it, and no await leaves it.
/// </remarks>
public sealed partial class DiscSession : ISession, IPipelineEvents
{
    private const string Component = "Session";

    private readonly IOpticalDrives _opticalDrives;
    private readonly IDiscHandlers _handlers;
    private readonly IDiscRecordStore _records;
    private readonly ILibrary _library;
    private readonly INaming _naming;
    private readonly IRipPipeline _rip;
    private readonly IFileDiscCopy _copy;
    private readonly IWorkingFiles _working;
    private readonly IDiagnostics _diagnostics;
    private readonly ISettingsStore _settingsStore;
    private readonly IClock _clock;
    private readonly IFileSystem _files;
    private readonly ISleepBlocker _sleep;
    private readonly ISingleInstance _singleInstance;
    private readonly IDataUpgrade? _dataUpgrade;

    private readonly CancellationTokenSource _closing = new();

    private ISessionEvents? _events;
    private SynchronizationContext? _context;
    private AppSettings _settings = new(null, null, null, true, true);
    private bool _started;
    private bool _keptAwake;

    private IReadOnlyList<OpticalDriveInfo> _driveList = Array.Empty<OpticalDriveInfo>();
    private bool _driveAttached = true;
    private bool _mediaPresent;
    private SaveFolderSpace? _space;

    /// <summary>Told each time a tray is asked to open, so that what follows is logged.</summary>
    public IHeavyWork? Heavy { get; init; }

    public DiscSession(
        IOpticalDrives opticalDrives,
        IDiscHandlers discHandlers,
        IDiscRecordStore discRecord,
        ILibrary library,
        INaming naming,
        IRipPipeline ripPipeline,
        IFileDiscCopy fileDiscCopy,
        IWorkingFiles workingFiles,
        IDiagnostics diagnostics,
        ISettingsStore settingsStore,
        IClock clock,
        IFileSystem fileSystem,
        ISleepBlocker sleepBlocker,
        ISingleInstance singleInstance,
        IDataUpgrade? dataUpgrade = null)
    {
        _dataUpgrade = dataUpgrade;
        _opticalDrives = opticalDrives;
        _handlers = discHandlers;
        _records = discRecord;
        _library = library;
        _naming = naming;
        _rip = ripPipeline;
        _copy = fileDiscCopy;
        _working = workingFiles;
        _diagnostics = diagnostics;
        _settingsStore = settingsStore;
        _clock = clock;
        _files = fileSystem;
        _sleep = sleepBlocker;
        _singleInstance = singleInstance;
    }

    private bool Closed => _closing.IsCancellationRequested;

    // ---- running and closing ----

    // @spec SES-002, SES-003, SES-009, SES-040, SES-120, SES-124, SES-125, SES-127
    public async Task<bool> StartAsync(ISessionEvents events, CancellationToken cancellationToken)
    {
        if (!_singleInstance.TryClaim())
        {
            _singleInstance.SignalExistingInstance();
            return false;
        }

        _events = events;
        _appStarted = _clock.Now;
        _context = SynchronizationContext.Current;
        _singleInstance.SecondInstanceStarted += (_, _) => Run(() => _events!.BringToFront());

        // Before anything reads the saved data.
        // @spec DATA-010
        var upgrade = _dataUpgrade is null ? null : await _dataUpgrade.RunAsync(cancellationToken);

        var remembered = await _settingsStore.LoadAsync(cancellationToken);
        _settings = remembered ?? _settings;
        _diagnostics.LogAppStart(_settings);

        await _records.LoadAsync(cancellationToken);
        Subscribe();

        // Work left from earlier comes before any disc is accepted.
        await Step("removing stale temporary files", () => _library.StartAsync(cancellationToken));
        await Step("completing pending renames", () => _naming.CompletePendingAsync(cancellationToken));
        if (remembered is not null)
        {
            await Step("noting how tracks are labelled", () => NoteLabellingAsync(cancellationToken));
        }

        LogPendingMarks();
        MarkFinishedDiscs();
        await Step("queueing unplaced tracks", () => _rip.QueueUnplacedAsync(cancellationToken));
        await Step("queueing unplaced files", () => _copy.QueueUnplacedAsync(cancellationToken));

        // Scheduled, not awaited: discs are not held up by the network.
        Fire(_naming.RetryAsync(RetryTrigger.AppStart, null, _closing.Token));

        _driveList = await _opticalDrives.ListDrivesAsync(cancellationToken);
        var valid = remembered is not null && await RememberedSettingsAreValidAsync(cancellationToken);
        _started = true;
        if (valid)
        {
            var info = SelectedDriveInfo();
            _driveAttached = info is not null;
            _mediaPresent = info?.MediaPresent ?? false;
            await RefreshSpaceAsync();
        }
        else
        {
            await OpenSetupAsync(canCancel: false);
        }

        await CheckSaveFoldersAsync();
        ReportUpgrade(upgrade);
        Changed();
        ArriveIfPresent();
        return true;
    }

    // @spec DATA-012, DATA-016, DATA-017, DATA-021
    private void ReportUpgrade(UpgradeResult? upgrade)
    {
        if (upgrade is null) return;

        void Say(string text) => _events!.ShowNotification(new NotificationRequest(NotificationKind.Problem, text, null));

        if (upgrade.BackupFailed) Say("Your saved data could not be backed up, so it was not upgraded");
        if (upgrade.SettingsFailed) Say("Your settings could not be upgraded and are left as they were");
        if (upgrade.FailedDiscs.Count > 0)
        {
            var discs = upgrade.FailedDiscs.Count == 1 ? "disc's" : "discs'";
            Say($"{upgrade.FailedDiscs.Count} {discs} saved data could not be upgraded");
        }

        if (upgrade.Retired.Count > 0)
        {
            Say($"Some saved data is too old: open it with the data-v{DataVersion.Oldest} build first");
        }
    }

    // @spec SES-122, SES-123, SES-127
    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (Closed || !_started)
        {
            return;
        }

        // Noted before the reading is stopped; saved once everything else is done.
        var processing = _reading is { Abandoned: false } under ? under.Identity : (DiscIdentity?)null;

        var unfinished = _records.GetReading().Where(e => !e.SetAside)
            .Concat(_records.GetWithItemsRead().Where(e => e.State == DiscState.Read))
            .Select(e => e.Identity)
            .Distinct()
            .Count();
        _closing.Cancel();
        _reading?.Cancellation.Cancel();
        if (unfinished > 0)
        {
            var discs = unfinished == 1 ? "disc" : "discs";
            _events!.ShowNotification(new NotificationRequest(
                NotificationKind.UnfinishedAtClose, $"{unfinished} {discs} will continue next time", null));
        }

        _diagnostics.LogAppStop();
        if (_keptAwake)
        {
            _keptAwake = false;
            _sleep.SetKeepAwake(false);
        }

        // @spec SES-186
        if (processing is { } disc)
        {
            await SaveRipFiguresAsync(disc, ended: true, cancellationToken);
        }
    }

    private void Subscribe()
    {
        _library.SaveFolderReachable += (_, folder) => Run(() => OnSaveFolderReachable(folder));
        _library.FreeSpaceIncreased += (_, _) => Run(OnFreeSpaceIncreased);
        _library.AlbumFolderSuffixed += (_, e) => Run(() => OnAlbumFolderSuffixed(e));
        _handlers.DiscComplete += (_, disc) => Run(() => OnPossiblyComplete(disc));
        _handlers.NewDiscArrived += (_, disc) => Run(() => OnNewDiscArrived(disc));
        _naming.NamingChanged += (_, e) => Run(() => OnNamingChanged(e));
        // @spec UI-598
        _naming.GenresChanged += (_, _) => Run(Changed);
        SubscribeCovers();
        _opticalDrives.MediaArrived += (_, e) => Run(() => OnMediaArrived(e.DriveKey));
        _opticalDrives.MediaRemoved += (_, e) => Run(() => OnMediaRemoved(e.DriveKey));
        _opticalDrives.DriveLost += (_, e) => Run(() => OnDriveLost(e.DriveKey));
        _opticalDrives.DriveArrived += (_, e) => Run(() => OnDriveArrived(e.DriveKey));
        _files.VolumesChanged += (_, _) => Run(() => Fire(CheckSaveFoldersAsync()));
    }

    /// <summary>Runs on Session's own thread, at once when already there.</summary>
    private void Run(Action action)
    {
        if (_context is not null && SynchronizationContext.Current != _context)
        {
            _context.Post(_ => Guarded(action), null);
        }
        else
        {
            Guarded(action);
        }
    }

    private void Guarded(Action action)
    {
        if (!Closed)
        {
            action();
        }
    }

    /// <summary>Lets work started by an event carry on by itself; its failure is logged.</summary>
    private async void Fire(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            _diagnostics.Log(LogLevel.Error, Component, null, error.ToString());
        }
    }

    private async Task Step(string what, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _diagnostics.Log(LogLevel.Error, Component, null, $"At start, {what} failed: {error}");
        }
    }

    private void Log(DiscIdentity? disc, string message) => _diagnostics.Log(LogLevel.Info, Component, disc, message);

    /// <summary>Something the window shows, or that bears on sleep, has changed.</summary>
    private void Changed()
    {
        if (Closed || !_started)
        {
            return;
        }

        StopLearningWhileReading();
        UpdateReadingClock();
        UpdateStepWait();
        WatchSaveFolders();
        WatchPendingNaming();
        UpdateSleep();
        _events!.ViewChanged();
    }

    // @spec SES-121
    private void UpdateSleep()
    {
        var reading = _reading is { } run
            && _driveAttached
            && _mediaPresent
            && run.Pause is not (WaitingReason.DriveDisconnected or WaitingReason.DriveNotResponding or WaitingReason.DiscRemoved);
        var placing = _records.GetWithItemsRead().Any(e => !e.SetAside && !IsBlocked(e.SaveFolder));
        var keep = reading || placing;
        if (keep != _keptAwake)
        {
            _keptAwake = keep;
            _sleep.SetKeepAwake(keep);
        }
    }
}
