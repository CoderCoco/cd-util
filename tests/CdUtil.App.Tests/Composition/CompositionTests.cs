using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CdUtil.App.Composition;
using CdUtil.App.Platform;
using CdUtil.App.Tests.Platform;
using CdUtil.App.Tests.Shell;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Tests.Composition;

/// <summary>
/// The whole app composed as App composes it, with no drive, microphone, network or window,
/// and its data in a temp folder.
/// </summary>
public class CompositionTests
{
    // @spec SES-002, SES-122, SES-127
    [Fact]
    public Task The_app_starts_into_setup_and_closes() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var files = RecordingFileSystem.Around(new WindowsFileSystem(), out var calls);
        var devices = new NoDrives();
        var transport = new NoNetwork();
        var shell = new FakeShell();
        var root = new CompositionRoot(Options(temp, devices, transport) with { FileSystem = files }, shell, dispatcher);

        Assert.True(await root.StartAsync(CancellationToken.None));

        var setup = root.ViewModel.Setup;
        Assert.NotNull(setup);
        await root.CloseAsync(CancellationToken.None);
        await root.DisposeAsync();

        var log = string.Concat(Directory.GetFiles(temp.File("logs")).Select(File.ReadAllText));
        Assert.Contains("App start", log);
        Assert.Contains("App stop", log);
        Assert.DoesNotContain(" Error ", log);
        Assert.Empty(shell.Notifications);
        Assert.Equal(0, transport.Requests);
        Assert.True(devices.Enumerations > 0);

        // No volume was asked about and no path outside the temp folder was touched.
        lock (calls)
        {
            Assert.DoesNotContain(calls, c => c.Method is "ListVolumes" or "GetVolume");
            Assert.All(calls.Where(c => c.Path is not null), c => Assert.StartsWith(temp.Path, c.Path!));
        }
    });

    // @spec ASK-003, ASK-030, ASK-035
    [Fact]
    public Task The_running_app_answers_an_assistant_and_stops_on_closing() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var name = "CdUtil.Test.Ask." + Guid.NewGuid().ToString("N");
        var devices = new NoDrives();
        var options = Options(temp, devices, new NoNetwork()) with { AssistantPipeName = name };
        var root = new CompositionRoot(options, new FakeShell(), dispatcher);
        Assert.True(await root.StartAsync(CancellationToken.None));
        var client = new AssistantClient(name, () => true, TimeSpan.FromSeconds(3));
        var enumerations = devices.Enumerations;

        var status = await client.AskAsync("status", new JsonObject(), CancellationToken.None);
        var log = await client.AskAsync("log", new JsonObject(), CancellationToken.None);

        Assert.Contains("\"setupOpen\":true", status.Text);
        Assert.Contains("App start", log.Text);
        Assert.Equal(enumerations, devices.Enumerations);
        await root.CloseAsync(CancellationToken.None);
        var after = await new AssistantClient(name, () => true, TimeSpan.FromMilliseconds(300))
            .AskAsync("status", new JsonObject(), CancellationToken.None);
        Assert.Equal(AssistantNames.NoAnswer, after.Text);
        await root.DisposeAsync();
    });

    // @spec UI-082, UI-085, UI-086
    [Fact]
    public Task Only_the_one_instance_registers_for_notifications_and_leaving_only_unregisters() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var notifier = new FakeNotifier();
        var options = Options(temp, new NoDrives(), new NoNetwork()) with { Notifier = notifier };
        var first = new CompositionRoot(options, new FakeShell(), dispatcher);
        Assert.True(await first.StartAsync(CancellationToken.None));
        Assert.Equal(1, notifier.Registrations);

        var secondNotifier = new FakeNotifier();
        var second = new CompositionRoot(
            options with { DeviceLayer = new NoDrives(), Notifier = secondNotifier }, new FakeShell(), dispatcher);
        Assert.False(await second.StartAsync(CancellationToken.None));
        await second.DisposeAsync();
        Assert.Equal(0, secondNotifier.Registrations);
        Assert.Equal(0, secondNotifier.Unregistrations);
        Assert.Equal(0, notifier.Unregistrations);

        await first.CloseAsync(CancellationToken.None);
        await first.DisposeAsync();

        Assert.Equal(1, notifier.Unregistrations);
        var log = string.Concat(Directory.GetFiles(temp.File("logs")).Select(File.ReadAllText));
        Assert.Contains("fake registration", log);
    });

    // @spec DIAG-012
    [Fact]
    public Task An_unhandled_error_is_logged_in_the_data_folder() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var root = new CompositionRoot(Options(temp, new NoDrives(), new NoNetwork()), new FakeShell(), dispatcher);
        Assert.True(await root.StartAsync(CancellationToken.None));

        await root.ReportUnhandledErrorAsync(new InvalidOperationException("boom"));

        await root.CloseAsync(CancellationToken.None);
        await root.DisposeAsync();
        var log = string.Concat(Directory.GetFiles(temp.File("logs")).Select(File.ReadAllText));
        Assert.Contains("boom", log);
    });

    // @spec SES-120
    [Fact]
    public Task A_second_instance_is_refused_at_once_and_the_first_comes_forward() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var options = Options(temp, new NoDrives(), new NoNetwork());
        var shell = new FakeShell();
        var first = new CompositionRoot(options, shell, dispatcher);
        Assert.True(await first.StartAsync(CancellationToken.None));
        var second = new CompositionRoot(options with { DeviceLayer = new NoDrives() }, new FakeShell(), dispatcher);

        var refused = second.StartAsync(CancellationToken.None);

        Assert.True(refused.IsCompletedSuccessfully);
        Assert.False(await refused);
        await shell.BroughtForward.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await second.DisposeAsync();
        await first.CloseAsync(CancellationToken.None);
        await first.DisposeAsync();
    });

    // @spec SES-204
    [Fact]
    public Task Session_asks_about_the_drives_off_the_window_thread() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var devices = new NoDrives();
        var root = new CompositionRoot(Options(temp, devices, new NoNetwork()), new FakeShell(), dispatcher);

        Assert.True(await root.StartAsync(CancellationToken.None));
        await root.CloseAsync(CancellationToken.None);
        await root.DisposeAsync();

        Assert.NotEmpty(devices.Threads);
        Assert.DoesNotContain(dispatcher.Thread.ManagedThreadId, devices.Threads);
    });

    // @spec DIAG-012, DIAG-031, DIAG-032
    [Fact]
    public Task An_error_on_Sessions_thread_is_logged_and_the_person_is_told() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var devices = new NoDrives();
        CompositionRoot? root = null;
        var told = new TaskCompletionSource<NotificationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new UnhandledErrors(
            error => root!.ReportUnhandledErrorAsync(error), _ => { }, new SystemClock(), request => told.TrySetResult(request));
        root = new CompositionRoot(
            Options(temp, devices, new NoNetwork()), new FakeShell(), dispatcher, errors.OnBackgroundError);
        Assert.True(await root.StartAsync(CancellationToken.None));

        devices.Context!.Post(_ => throw new InvalidOperationException("boom"), null);

        Assert.Equal(NotificationKind.Problem, (await told.Task.WaitAsync(TimeSpan.FromSeconds(10))).Kind);
        await root.CloseAsync(CancellationToken.None);
        await root.DisposeAsync();
        var log = string.Concat(Directory.GetFiles(temp.File("logs")).Select(File.ReadAllText));
        Assert.Contains("boom", log);
    });

    // @spec SES-202
    [Fact]
    public Task The_app_stop_is_recorded_before_the_end_of_the_Windows_session_is_let_through() => OnUiThread(async dispatcher =>
    {
        using var temp = new TempFolder();
        var root = new CompositionRoot(Options(temp, new NoDrives(), new NoNetwork()), new FakeShell(), dispatcher);
        Assert.True(await root.StartAsync(CancellationToken.None));

        root.CloseForSessionEnd();

        var log = string.Concat(Directory.GetFiles(temp.File("logs")).Select(File.ReadAllText));
        Assert.Contains("App stop", log);
        await root.DisposeAsync();
    });

    private static CompositionOptions Options(TempFolder temp, IOpticalDeviceLayer devices, IHttpTransport transport) => new()
    {
        DataFolder = temp.Path,
        SingleInstanceName = "CdUtil.Test." + Guid.NewGuid().ToString("N"),
        DeviceLayer = devices,
        Microphone = new NoMicrophone(),
        SpeechModel = new NoSpeechModel(),
        HttpTransport = transport,

        // Never the real one: a test must not register with Windows or raise a notification.
        Notifier = new FakeNotifier(),
    };

    /// <summary>Runs the body on a thread of its own with a dispatcher, as the app's UI thread.</summary>
    private static Task OnUiThread(Func<Dispatcher, Task> body)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await body(dispatcher);
                    done.SetResult();
                }
                catch (Exception error)
                {
                    done.SetException(error);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    private sealed class NoDrives : IOpticalDeviceLayer
    {
        public int Enumerations;

        public System.Collections.Concurrent.ConcurrentBag<int> Threads { get; } = new();

        /// <summary>Where the drives were last asked for: Session's thread.</summary>
        public SynchronizationContext? Context { get; private set; }

        public event EventHandler? DeviceChangeNotified
        {
            add { }
            remove { }
        }

        public Task<IReadOnlyList<AttachedOpticalDevice>> EnumerateAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Enumerations);
            Threads.Add(Environment.CurrentManagedThreadId);
            Context = SynchronizationContext.Current ?? Context;
            return Task.FromResult<IReadOnlyList<AttachedOpticalDevice>>(Array.Empty<AttachedOpticalDevice>());
        }

        public Task<DeviceResult<IOpticalDeviceHandle>> OpenAsync(string devicePath, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("There is no drive to open.");
    }

    private sealed class NoNetwork : IHttpTransport
    {
        public Task<HttpGetResponse> GetRangeAsync(Uri address, string userAgent, long from, long to, CancellationToken cancellationToken) =>
            throw new System.Net.Http.HttpRequestException("No network in tests.");

        public int Requests;

        public Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            throw new InvalidOperationException("There is no network.");
        }
    }

    private sealed class NoMicrophone : IMicrophone
    {
        public bool DeviceExists => false;

        public event EventHandler? DevicesChanged
        {
            add { }
            remove { }
        }

        public Task<MicrophoneStart> StartRecordingAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("There is no microphone.");
    }

    private sealed class NoSpeechModel : ISpeechModel
    {
        public Task<string?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("No model");

        public Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("There is no model.");
    }

    private sealed class FakeShell : IWindowShell
    {
        public List<NotificationRequest> Notifications { get; } = new();

        public TaskCompletionSource BroughtForward { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SetClipboardText(string text) { }
        public void OpenAddress(Uri address) { }

        public void OpenFolder(string folderPath) { }

        public void OpenFile(string path) { }

        public void BringWindowForward() => BroughtForward.TrySetResult();

        public void ShowNotification(NotificationRequest request) => Notifications.Add(request);

        public void PlaySound(SoundKind sound) { }
    }

    /// <summary>Notes every file-system call, with its first argument when that is a path.</summary>
    public class RecordingFileSystem : DispatchProxy
    {
        private IFileSystem _inner = null!;
        private List<(string Method, string? Path)> _calls = null!;

        public static IFileSystem Around(IFileSystem inner, out List<(string Method, string? Path)> calls)
        {
            var proxy = Create<IFileSystem, RecordingFileSystem>();
            var recorder = (RecordingFileSystem)(object)proxy;
            recorder._inner = inner;
            recorder._calls = calls = new List<(string, string?)>();
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            lock (_calls)
            {
                _calls.Add((targetMethod!.Name, args?.FirstOrDefault() as string));
            }

            return targetMethod.Invoke(_inner, args);
        }
    }
}
