using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CdUtil.App.Platform;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Platform;

public class AppAdapterTests
{
    [Fact]
    public async Task The_clock_tells_local_time_and_delays_until_cancelled()
    {
        var clock = new SystemClock();

        Assert.InRange(clock.Now - DateTimeOffset.Now, TimeSpan.FromSeconds(-5), TimeSpan.FromSeconds(5));
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now), clock.Now.Offset);
        await clock.DelayAsync(TimeSpan.FromMilliseconds(10), CancellationToken.None);
        await clock.DelayAsync(TimeSpan.FromSeconds(-1), CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var pending = clock.DelayAsync(TimeSpan.FromHours(1), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    // @spec NAME-081, DIAG-002
    [Fact]
    public void System_facts_name_the_app_and_its_folders()
    {
        var info = new WindowsSystemInfo();

        Assert.Equal("CdUtil", info.AppName);
        Assert.Matches(@"^\d+(\.\d+){1,3}(-[0-9A-Za-z.]+)?$", info.AppVersion);
        Assert.Contains("Windows", info.WindowsVersion);
        Assert.True(info.LogicalProcessorCount >= 1);
        Assert.True(Path.IsPathFullyQualified(info.UserProfileFolder));
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CdUtil"),
            info.LocalDataFolder);
    }

    // @spec SES-002, SES-012
    [Fact]
    public async Task Settings_are_null_until_saved_and_survive_a_new_store()
    {
        using var temp = new TempFolder();
        var folder = temp.File("data");
        var settings = new AppSettings(new DriveKey("SN 1"), 'F', new SaveFolder(@"D:\Music", 0xFEDCBA98), false, true);

        Assert.Null(await new JsonSettingsStore(folder).LoadAsync(CancellationToken.None));
        await new JsonSettingsStore(folder).SaveAsync(settings with { Verify = true }, CancellationToken.None);
        await new JsonSettingsStore(folder).SaveAsync(settings, CancellationToken.None);

        Assert.Equal(settings, await new JsonSettingsStore(folder).LoadAsync(CancellationToken.None));
        Assert.Equal("settings.json", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
    }

    [Fact]
    public async Task Settings_without_a_drive_or_folder_round_trip()
    {
        using var temp = new TempFolder();
        var store = new JsonSettingsStore(temp.Path);
        var settings = new AppSettings(null, null, null, true, false);

        await store.SaveAsync(settings, CancellationToken.None);

        Assert.Equal(settings, await store.LoadAsync(CancellationToken.None));
    }

    // @spec SES-193
    [Fact]
    public async Task The_comparing_setting_is_saved_and_is_on_where_settings_do_not_name_it()
    {
        using var temp = new TempFolder();
        var settings = new AppSettings(null, null, null, true, true, CompareWithOtherRips: false);

        await new JsonSettingsStore(temp.Path).SaveAsync(settings, CancellationToken.None);
        Assert.Equal(settings, await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None));

        File.WriteAllText(temp.File("settings.json"), """{ "Verify": false }""");
        Assert.True((await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None))!.CompareWithOtherRips);
    }

    // @spec SES-216
    [Fact]
    public async Task The_repair_setting_is_kept_and_is_on_where_the_settings_name_none()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), """{ "schemaVersion": 2, "Verify": true }""");
        var store = new JsonSettingsStore(temp.Path);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.True(loaded!.Repair);

        await store.SaveAsync(loaded with { Repair = false }, CancellationToken.None);

        Assert.False((await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None))!.Repair);
    }

    // @spec DATA-003
    [Fact]
    public async Task A_setting_this_build_does_not_know_is_written_back()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), """{ "schemaVersion": 2, "Verify": true, "Unheard": 7 }""");
        var store = new JsonSettingsStore(temp.Path);
        var loaded = await store.LoadAsync(CancellationToken.None);

        await store.SaveAsync(loaded! with { Verify = false }, CancellationToken.None);

        Assert.Contains("\"Unheard\": 7", File.ReadAllText(temp.File("settings.json")));
    }

    // @spec DATA-017, DATA-020
    [Theory]
    [InlineData("""{ "Verify": true }""")]
    [InlineData("""{ "schemaVersion": 3, "Verify": true }""")]
    public async Task Settings_of_another_version_are_read_and_not_written_over(string written)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), written);
        var store = new JsonSettingsStore(temp.Path);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.True(loaded!.Verify);

        await store.SaveAsync(loaded with { Verify = false }, CancellationToken.None);

        Assert.Equal(written, File.ReadAllText(temp.File("settings.json")));
    }

    // @spec SES-142
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    public async Task The_chosen_output_formats_are_saved(OutputFormats formats)
    {
        using var temp = new TempFolder();
        var settings = new AppSettings(null, null, null, true, true, formats);

        await new JsonSettingsStore(temp.Path).SaveAsync(settings, CancellationToken.None);

        Assert.Equal(settings, await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None));
    }

    // @spec SES-245
    [Fact]
    public async Task A_drive_retry_limit_is_kept_and_is_none_where_the_settings_name_none()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), """{ "schemaVersion": 2, "Verify": true }""");
        var store = new JsonSettingsStore(temp.Path);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.Null(loaded!.DriveReadRetries);

        await store.SaveAsync(loaded with { DriveReadRetries = 1 }, CancellationToken.None);

        Assert.Equal(1, (await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None))!.DriveReadRetries);
    }

    // @spec SES-216, SES-335
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_repair_settings_are_kept_and_are_on_where_the_settings_name_neither(bool repair, bool onCard)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), """{ "schemaVersion": 2, "Verify": true }""");
        var store = new JsonSettingsStore(temp.Path);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.True(loaded!.Repair);
        Assert.True(loaded.RepairOnCard);

        await store.SaveAsync(loaded with { Repair = repair, RepairOnCard = onCard }, CancellationToken.None);

        var again = await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None);
        Assert.Equal((repair, onCard), (again!.Repair, again.RepairOnCard));
    }

    // @spec SES-142
    [Theory]
    [InlineData("""{ "Verify": false }""")]
    [InlineData("""{ "Verify": false, "OutputFormats": 0 }""")]
    public async Task Settings_saved_without_output_formats_load_as_both(string json)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), json);

        var loaded = await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None);

        Assert.Equal(OutputFormats.Both, loaded!.OutputFormats);
    }

    [Fact]
    public async Task Unreadable_settings_are_set_aside_and_count_as_never_set_up()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("settings.json"), "{ not json");

        Assert.Null(await new JsonSettingsStore(temp.Path).LoadAsync(CancellationToken.None));
        Assert.True(File.Exists(temp.File("settings.json.unreadable")));
    }

    // @spec SES-121
    [Fact]
    public void Keeping_awake_is_set_and_cleared_on_one_thread()
    {
        var calls = new List<(uint Flags, int Thread)>();
        using (var blocker = new SleepBlocker(flags => calls.Add((flags, Environment.CurrentManagedThreadId))))
        {
            blocker.SetKeepAwake(true);
            Task.Run(() => blocker.SetKeepAwake(false)).Wait();
            blocker.SetKeepAwake(true);
        }

        Assert.Equal(new[] { 0x80000001u, 0x80000000u, 0x80000001u, 0x80000000u }, calls.Select(c => c.Flags));
        Assert.Single(calls.Select(c => c.Thread).Distinct());
    }

    // @spec SES-120
    [Fact]
    public void A_second_instance_is_refused_and_can_signal_the_first()
    {
        var name = "CdUtil.Test." + Guid.NewGuid().ToString("N");
        using var first = new SingleInstance(name);
        using var signalled = new ManualResetEventSlim();
        Assert.True(first.TryClaim());
        Assert.True(first.TryClaim());

        using (var second = new SingleInstance(name))
        {
            Assert.False(second.TryClaim());
            second.SignalExistingInstance();
        }

        // Subscribing after the signal still hears it.
        first.SecondInstanceStarted += (_, _) => signalled.Set();
        Assert.True(signalled.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void The_claim_is_free_again_once_the_first_instance_is_gone()
    {
        var name = "CdUtil.Test." + Guid.NewGuid().ToString("N");
        using (var first = new SingleInstance(name))
        {
            Assert.True(first.TryClaim());
        }

        using var next = new SingleInstance(name);
        Assert.True(next.TryClaim());
    }

    // @spec NAME-081
    [Fact]
    public async Task A_request_carries_the_user_agent_and_nothing_that_identifies_anyone()
    {
        using var server = new LoopbackServer(
            "HTTP/1.1 302 Found\r\nLocation: /final\r\nSet-Cookie: id=1; Path=/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
            "HTTP/1.1 503 Service Unavailable\r\nContent-Length: 4\r\nConnection: close\r\n\r\nbusy");
        using var transport = new HttpClientTransport();

        var response = await transport.GetAsync(server.Address, "CdUtil/1.0.0", CancellationToken.None);

        Assert.Equal(503, response.StatusCode);
        Assert.Equal("busy", Encoding.ASCII.GetString(response.Body));
        Assert.Equal(2, server.Requests.Count);
        foreach (var request in server.Requests)
        {
            var headers = request.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split(':')[0]).Order().ToArray();
            Assert.Equal(new[] { "Host", "User-Agent" }, headers);
            Assert.Contains("User-Agent: CdUtil/1.0.0", request);
        }
    }

    // @spec NAME-161
    [Fact]
    public async Task A_request_that_tells_of_its_progress_ends_at_the_whole_body()
    {
        using var server = new LoopbackServer("HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\nabcd");
        using var transport = new HttpClientTransport();
        var shares = new List<double>();

        var response = await transport.GetWithProgressAsync(server.Address, "CdUtil/1.0.0", new Shares(shares), CancellationToken.None);

        Assert.Equal("abcd", Encoding.ASCII.GetString(response.Body));
        Assert.Equal(1.0, shares[^1]);
    }

    private sealed class Shares(List<double> into) : IProgress<double>
    {
        public void Report(double value) => into.Add(value);
    }

    // @spec NAME-040
    [Fact]
    public async Task Cancellation_is_honoured_while_the_body_is_still_coming()
    {
        using var server = new LoopbackServer("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nx") { HoldOpen = true };
        using var transport = new HttpClientTransport();
        using var cancel = new CancellationTokenSource();

        var pending = transport.GetAsync(server.Address, "CdUtil/1.0.0", cancel.Token);
        await server.Answered.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_request_that_cannot_be_delivered_throws()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var transport = new HttpClientTransport();

        await Assert.ThrowsAsync<System.Net.Http.HttpRequestException>(
            () => transport.GetAsync(new Uri($"http://127.0.0.1:{port}/"), "CdUtil/1.0.0", CancellationToken.None));
    }

    /// <summary>Answers one canned response per connection and keeps each request's head.</summary>
    private sealed class LoopbackServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<TcpClient> _clients = [];
        private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LoopbackServer(params string[] responses)
        {
            _listener.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/start");
            _ = ServeAsync(responses);
        }

        public Uri Address { get; }

        public bool HoldOpen { get; init; }

        public List<string> Requests { get; } = [];

        public Task Answered => _answered.Task;

        private async Task ServeAsync(string[] responses)
        {
            try
            {
                foreach (var response in responses)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    _clients.Add(client);
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[4096];
                    while (!head.ToString().Contains("\r\n\r\n"))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0)
                        {
                            break;
                        }

                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }

                    Requests.Add(head.ToString());
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
                    _answered.TrySetResult();
                    if (!HoldOpen)
                    {
                        client.Close();
                    }
                }
            }
            catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            _listener.Stop();
            _clients.ForEach(c => c.Dispose());
        }
    }
}
