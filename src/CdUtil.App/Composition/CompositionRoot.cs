using System.Windows.Threading;
using CdUtil.App.Media;
using CdUtil.App.Platform;
using CdUtil.App.Shell;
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
/// Builds the app's one object graph and drives its start and end. Use on the UI thread.
/// Session itself owns the start-up work (loading the record, starting Library, finishing
/// renames, queueing unplaced items, retrying lookups); none of it is repeated here.
/// </summary>
public sealed class CompositionRoot : IAsyncDisposable
{
    private readonly ForwardingDiagnostics _diagnostics = new();
    private readonly Dispatcher _dispatcher;
    private readonly DiscSession _session;
    private readonly List<IDisposable> _adapters = new();
    private readonly IDisposable? _speechModel;
    private readonly IAppNotifier? _notifier;
    private bool _registered;
    private Task<bool>? _start;
    private DiscIdentity? _discInDrive;

    public CompositionRoot(CompositionOptions options, IWindowShell shell, Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;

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

        var transport = options.HttpTransport ?? new HttpClientTransport();
        var microphone = options.Microphone ?? new WasapiMicrophone();
        var speechModel = options.SpeechModel ?? new WhisperSpeechModel();
        var tagReader = new TagLibTagReader();
        _speechModel = speechModel as IDisposable;
        var player = options.AudioPlayer ?? new MediaAudioPlayer();
        AlsoDispose(deviceLayer, transport, microphone, player);

        // Components, each after what it is given.
        var drives = new OpticalDrives(deviceLayer, clock, _diagnostics);
        var pipelineEvents = new ForwardingPipelineEvents();
        DiscRecordStore? records = null;
        var working = new WorkingFiles(fileSystem, systemInfo, () => records!, pipelineEvents, clock, _diagnostics);
        records = new DiscRecordStore(fileSystem, systemInfo, working, _diagnostics);
        var library = new MusicLibrary(fileSystem, records, clock, _diagnostics);
        var gate = new OnlineGate(transport, clock, systemInfo, _diagnostics);
        var naming = new NamingService(
            new MusicBrainzClient(gate), new CoverArtClient(gate), records, library,
            tagReader, new TagLibTagWriter(), new WpfImageScaler(), clock, _diagnostics);
        var ripPipeline = new AudioRipPipeline(
            working, records, library, naming, new LameMp3Encoder(), new CueToolsFlacEncoder(),
            fileSystem, clock, systemInfo, pipelineEvents, _diagnostics,
            new CueToolsRipCheck(transport, clock, systemInfo, _diagnostics));
        var fileDiscCopy = new FileDiscCopier(
            working, tagReader, naming, fileSystem, clock, pipelineEvents, _diagnostics, records, library);
        var handlers = new DiscHandlerService(
            drives, clock, records, library, _diagnostics, ShippedHandlers.Create(ripPipeline, fileDiscCopy));
        _diagnostics.Attach(new DiagnosticsService(fileSystem, clock, systemInfo, records, handlers));
        _session = new DiscSession(
            drives, handlers, records, library, naming, ripPipeline, fileDiscCopy, working, _diagnostics,
            settings, clock, fileSystem, sleepBlocker, singleInstance);
        pipelineEvents.Attach(_session);

        var speech = new DispatcherSpeechToText(new SpeechToText(microphone, speechModel, clock), dispatcher);
        ViewModel = new WindowViewModel(_session, speech, _diagnostics, shell, player);
    }

    public WindowViewModel ViewModel { get; }

    /// <summary>The reasons of the listed problems, which problem notifications carry as their text.</summary>
    public IEnumerable<string> ProblemReasons => _session.View.Problems.Select(p => p.Reason).ToList();

    /// <summary>
    /// Starts Session. Already completed with false on return when another instance is running,
    /// so the caller can leave before showing a window.
    /// </summary>
    // @spec SES-120, SES-124
    public Task<bool> StartAsync(CancellationToken cancellationToken) => _start = RunStartAsync(cancellationToken);

    /// <summary>Ends Session, after any start still under way.</summary>
    // @spec SES-122, SES-123
    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (_start is { IsCompleted: false })
        {
            await _start;
        }

        await _session.CloseAsync(cancellationToken);
    }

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

    private Task<bool> RunStartAsync(CancellationToken cancellationToken)
    {
        var events = new ObservedSessionEvents(ViewModel, () => _discInDrive = _session.View.Now?.Disc);
        var session = _session.StartAsync(new DispatcherSessionEvents(events, _dispatcher), cancellationToken);
        return session.IsCompleted && !session.IsFaulted && !session.IsCanceled && !session.Result
            ? session
            : ShowFirstViewAsync(session);
    }

    private async Task<bool> ShowFirstViewAsync(Task<bool> session)
    {
        var started = await session;
        if (started)
        {
            ViewModel.ViewChanged();
        }

        return started;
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
