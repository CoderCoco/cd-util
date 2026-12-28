using System.Windows.Threading;
using CdUtil.App.Media;
using CdUtil.App.Platform;
using CdUtil.App.Shell;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;
using CdUtil.Core.Diagnostics;
using CdUtil.Core.DiscHandlers;
using CdUtil.Core.DiscRecord;
using CdUtil.Core.DriveAccess;
using CdUtil.Core.FileDiscCopy;
using CdUtil.Core.Library;
using CdUtil.Core.Naming;
using CdUtil.Core.RipCheck;
using CdUtil.Core.RipPipeline;
using CdUtil.Core.Session;
using CdUtil.Core.Speech;
using CdUtil.Core.Window;

namespace CdUtil.App.Composition;

/// <summary>
/// Builds the app's one object graph and drives its start and end. Use on the UI thread; Session
/// and what it calls run on a thread of their own from its start.
/// Session itself owns the start-up work (loading the record, starting Library, finishing
/// renames, queueing unplaced items, retrying lookups); none of it is repeated here.
/// </summary>
public sealed class CompositionRoot : IAsyncDisposable
{
    private static readonly TimeSpan SessionEndWait = TimeSpan.FromSeconds(2);

    private readonly ForwardingDiagnostics _diagnostics = new();
    private readonly IOpticalDrives _drives;
    private readonly SessionHost _session;
    private readonly List<IDisposable> _adapters = new();
    private readonly IDisposable? _speechModel;
    private readonly IAppNotifier? _notifier;
    private bool _registered;
    private Task<bool>? _start;
    private DiscIdentity? _discInDrive;
    private readonly string? _assistantPipeName;
    private readonly AssistantResponder _assistant;
    private AssistantPipe? _assistantPipe;

    /// <param name="onSessionError">Told, on Session's thread, of an error nothing there handled; reported when left out.</param>
    public CompositionRoot(
        CompositionOptions options, IWindowShell shell, Dispatcher dispatcher, Action<Exception>? onSessionError = null)
    {
        // Adapters.
        ISystemInfo systemInfo = new WindowsSystemInfo();
        if (options.DataFolder is { } dataFolder)
        {
            systemInfo = new RelocatedSystemInfo(systemInfo, dataFolder);
        }

        var clock = new SystemClock();
        var fileSystem = options.FileSystem ?? Owned(new WindowsFileSystem());
        var deviceLayer = options.DeviceLayer ?? new WindowsOpticalDeviceLayer();
        var settings = new JsonSettingsStore(systemInfo.LocalDataFolder);
        var sleepBlocker = Owned(new SleepBlocker());
        ISingleInstance singleInstance = Owned(new SingleInstance(options.SingleInstanceName));
        if (options.Notifier is { } notifier)
        {
            // Registered by the one instance only, as soon as it is known to be that.
            _notifier = notifier;
            notifier.Logged += LogNotifications;
            singleInstance = new RegisteringSingleInstance(singleInstance, RegisterForNotifications);
        }

        var activity = new ActivityCounters();
        var transport = options.HttpTransport ?? new HttpClientTransport(activity);
        var microphone = options.Microphone ?? new WasapiMicrophone();
        var speechModel = options.SpeechModel ?? new WhisperSpeechModel();
        var tagReader = new TagLibTagReader();
        _speechModel = speechModel as IDisposable;
        var player = options.AudioPlayer ?? new MediaAudioPlayer();
        AlsoDispose(deviceLayer, transport, microphone, player);

        // Components, each after what it is given.

        // Asks what is attached as it is made, which is not for the window's thread to do.
        // @spec SES-204
        var drives = Task.Run(() => new OpticalDrives(deviceLayer, clock, _diagnostics)).GetAwaiter().GetResult();
        _drives = drives;
        var pipelineEvents = new ForwardingPipelineEvents();
        DiscRecordStore? records = null;
        var working = new WorkingFiles(fileSystem, systemInfo, () => records!, pipelineEvents, clock, _diagnostics);
        records = new DiscRecordStore(fileSystem, systemInfo, working, _diagnostics);
        var library = new MusicLibrary(fileSystem, records, clock, _diagnostics, activity);
        var gate = new OnlineGate(transport, clock, systemInfo, _diagnostics);
        var naming = new NamingService(
            new MusicBrainzClient(gate), new CoverArtClient(gate), records, library,
            tagReader, new TagLibTagWriter(), new WpfImageScaler(), clock, _diagnostics);
        // @spec HEAVY-001, HEAVY-021
        var probe = new WindowsResourceProbe();
        var heavy = Owned(new CdUtil.Core.HeavyWork.HeavyWorkService(clock, systemInfo, probe, _diagnostics));
        // Let go of after what reads it.
        Owned(probe);
        var ripPipeline = new AudioRipPipeline(
            working, records, library, naming, new LameMp3Encoder(), new CueToolsFlacEncoder(),
            fileSystem, clock, systemInfo, pipelineEvents, _diagnostics,
            new CueToolsRipCheck(transport, clock, systemInfo, _diagnostics),
            new CdUtil.Core.DiscRepair.CueToolsDiscRepair(transport, fileSystem, clock, systemInfo, _diagnostics, new Direct3DRepairCards()))
        {
            AsksToClean = true,
            Heavy = heavy,
            DriveRetryLimit = async token => (await settings.LoadAsync(token))?.DriveReadRetries,
            RepairOnCard = async token => (await settings.LoadAsync(token))?.RepairOnCard ?? true,
        };
        var fileDiscCopy = new FileDiscCopier(
            working, tagReader, naming, fileSystem, clock, pipelineEvents, _diagnostics, records, library);
        var handlers = new DiscHandlerService(
            drives, clock, records, library, _diagnostics, ShippedHandlers.Create(ripPipeline, fileDiscCopy));
        var diagnostics = new DiagnosticsService(fileSystem, clock, systemInfo, records, handlers);
        _diagnostics.Attach(diagnostics);
        var session = new DiscSession(
            drives, handlers, records, library, naming, ripPipeline, fileDiscCopy, working, _diagnostics,
            settings, clock, fileSystem, sleepBlocker, singleInstance, new CdUtil.Core.DataVersions.DataUpgrader(fileSystem, systemInfo, _diagnostics, () => clock.Now))
        {
            Heavy = heavy,
        };
        pipelineEvents.Attach(session);
        _session = new SessionHost(
            session, new WindowContext(dispatcher), clock, onSessionError ?? (error => _ = ReportUnhandledErrorAsync(error)));

        // Given the latest view and the log to read, and nothing it could change anything with.
        // @spec ASK-003
        var host = _session;
        _assistantPipeName = options.AssistantPipeName;
        _assistant = new AssistantResponder(() => host.Latest, diagnostics.RecentLines, systemInfo.AppVersion);

        var speech = new DispatcherSpeechToText(new SpeechToText(microphone, speechModel, clock), dispatcher);
        ViewModel = new WindowViewModel(
            _session, speech, _diagnostics, shell, player, new TagLibCoverReader(new WpfImageScaler()),
            new FilePictureChooser(), clock);

        // @spec UI-562
        var window = ViewModel;
        Owned(new ActivitySampler(activity, history => dispatcher.BeginInvoke(() => window.Main.ShowActivity(history))));
    }

    public WindowViewModel ViewModel { get; }

    /// <summary>The reasons of the listed problems, which problem notifications carry as their text.</summary>
    public IEnumerable<string> ProblemReasons =>
        _session.HasView ? _session.View.Problems.Select(p => p.Reason).ToList() : Enumerable.Empty<string>();

    /// <summary>
    /// Starts Session. Already completed with false on return when another instance is running,
    /// so the caller can leave before showing a window.
    /// </summary>
    // @spec SES-120, SES-124, ASK-030
    public Task<bool> StartAsync(CancellationToken cancellationToken)
    {
        var start = _start = _session.StartAsync(
            new ObservedSessionEvents(ViewModel, () => _discInDrive = _session.View.Now?.Disc), cancellationToken);

        // Refused at once where another instance runs, which keeps the pipe.
        var refused = start.IsCompletedSuccessfully && !start.Result;
        if (!refused && _assistantPipeName is { } name && _assistantPipe is null)
        {
            _assistantPipe = new AssistantPipe(
                name, _assistant.Answer, message => _diagnostics.Log(LogLevel.Warning, "Assistant", null, message));
        }

        return start;
    }

    /// <summary>Ends Session, after any start still under way.</summary>
    // @spec SES-122, SES-123
    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (_start is { IsCompleted: false })
        {
            await _start;
        }

        // @spec ASK-035
        _assistantPipe?.Dispose();
        _assistantPipe = null;

        await _session.CloseAsync(cancellationToken);

        // A reading that was still under way may not have got as far as putting this back.
        // @spec DRIVE-064
        await _drives.RestoreReadRetriesAsync(cancellationToken);
    }

    /// <summary>
    /// Ends Session when Windows is ending the person's session, which does not wait for the
    /// app: returns once the stop is recorded, or without it when that takes too long.
    /// </summary>
    // @spec SES-202
    public void CloseForSessionEnd() => _session.CloseWithin(SessionEndWait);

    // @spec DIAG-012
    public Task ReportUnhandledErrorAsync(Exception error) =>
        _diagnostics.ReportUnhandledErrorAsync(error, _discInDrive, CancellationToken.None);

    // @spec UI-086
    public async ValueTask DisposeAsync()
    {
        if (_notifier is { } notifier)
        {
            // Only unregistered: what was raised stays in the notification centre.
            if (_registered)
            {
                _registered = false;
                notifier.Unregister();
            }

            notifier.Logged -= LogNotifications;
        }

        // Before what it uses.
        _assistantPipe?.Dispose();
        _assistantPipe = null;
        _session.Dispose();
        foreach (var adapter in _adapters)
        {
            adapter.Dispose();
        }

        _adapters.Clear();

        // Disposing waits for a transcription under way, which finishes on the UI thread, so
        // the wait is made elsewhere. The process is ending: it is not waited for long.
        if (_speechModel is { } model)
        {
            await Task.WhenAny(Task.Run(model.Dispose), Task.Delay(TimeSpan.FromSeconds(5)));
        }
    }

    private void RegisterForNotifications() => _registered = _notifier!.TryRegister() || _registered;

    private void LogNotifications(LogLevel level, string message) =>
        _diagnostics.Log(level, "Notifications", null, message);

    private T Owned<T>(T adapter)
        where T : IDisposable
    {
        _adapters.Add(adapter);
        return adapter;
    }

    private void AlsoDispose(params object[] adapters) => _adapters.AddRange(adapters.OfType<IDisposable>());
}
