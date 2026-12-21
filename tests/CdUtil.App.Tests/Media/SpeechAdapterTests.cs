using System.IO;
using System.Runtime.InteropServices;
using CdUtil.App.Media;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CdUtil.App.Tests.Media;

// @spec SPEECH-002, SPEECH-007, SPEECH-014, SPEECH-015
public class MicrophoneTests
{
    private sealed class FakeCapture : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new(48000, 32, 2);
        public Exception? FailStart { get; init; }
        public ManualResetEventSlim? Gate { get; init; }
        public bool Stopped { get; private set; }
        public ManualResetEventSlim Disposed { get; } = new();

        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;

        public void StartRecording()
        {
            Gate?.Wait();
            if (FailStart is not null)
                throw FailStart;
        }

        public void StopRecording() => Stopped = true;
        public void Dispose() => Disposed.Set();
        public void Deliver(byte[] buffer, int count) => DataAvailable?.Invoke(this, new WaveInEventArgs(buffer, count));
        public void Fail(Exception error) => RecordingStopped?.Invoke(this, new StoppedEventArgs(error));
    }

    [Fact]
    public async Task Records_16_kHz_mono_16_bit_and_delivers_samples()
    {
        var capture = new FakeCapture();
        var start = await new WasapiMicrophone(() => capture).StartRecordingAsync(default);

        Assert.Null(start.DeniedReason);
        Assert.Equal((16000, 16, 1),
            (capture.WaveFormat.SampleRate, capture.WaveFormat.BitsPerSample, capture.WaveFormat.Channels));
        await using var chunks = start.Recording!.ReadChunksAsync(default).GetAsyncEnumerator();
        var buffer = new byte[] { 0x01, 0x00, 0xFF, 0xFF, 0x55, 0x55 };
        capture.Deliver(buffer, 4);
        buffer[0] = 0x7F; // the driver reuses its buffer

        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(new short[] { 1, -1 }, chunks.Current);

        await start.Recording.DisposeAsync();
        Assert.True(capture.Stopped);
        Assert.True(capture.Disposed.IsSet);
        Assert.False(await chunks.MoveNextAsync());
    }

    [Fact]
    public async Task Reading_is_cancelled_even_when_no_audio_arrives()
    {
        var start = await new WasapiMicrophone(() => new FakeCapture()).StartRecordingAsync(default);
        await using var recording = start.Recording!;
        using var cancel = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in recording.ReadChunksAsync(cancel.Token))
            {
            }
        });
    }

    [Fact]
    public async Task A_device_failure_ends_the_reading_with_it()
    {
        var capture = new FakeCapture();
        var start = await new WasapiMicrophone(() => capture).StartRecordingAsync(default);
        await using var recording = start.Recording!;
        capture.Fail(new InvalidOperationException("unplugged"));

        var error = await Assert.ThrowsAsync<IOException>(async () =>
        {
            await foreach (var _ in recording.ReadChunksAsync(default))
            {
            }
        });
        Assert.Contains("unplugged", error.Message);
    }

    [Fact]
    public async Task Windows_refusing_access_is_a_reason_not_an_exception()
    {
        var capture = new FakeCapture { FailStart = new COMException("denied", unchecked((int)0x80070005)) };

        var start = await new WasapiMicrophone(() => capture).StartRecordingAsync(default);

        Assert.Null(start.Recording);
        Assert.Equal(WasapiMicrophone.DeniedReason, start.DeniedReason);
        Assert.True(capture.Disposed.IsSet);
    }

    [Fact]
    public async Task Other_start_failures_throw()
    {
        var capture = new FakeCapture { FailStart = new COMException("busy", unchecked((int)0x8889000A)) };

        await Assert.ThrowsAsync<COMException>(() => new WasapiMicrophone(() => capture).StartRecordingAsync(default));
    }

    [Fact]
    public async Task A_cancelled_start_ends_the_recording_that_still_began()
    {
        using var gate = new ManualResetEventSlim();
        var capture = new FakeCapture { Gate = gate };
        using var cancel = new CancellationTokenSource();
        var starting = new WasapiMicrophone(() => capture).StartRecordingAsync(cancel.Token);

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        gate.Set();

        Assert.True(capture.Disposed.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Device_changes_are_announced()
    {
        var microphone = new WasapiMicrophone(() => new FakeCapture());
        using var raised = new SemaphoreSlim(0);
        microphone.DevicesChanged += (_, _) => raised.Release();

        microphone.Notifications.OnDeviceAdded("x");
        microphone.Notifications.OnDeviceRemoved("x");
        microphone.Notifications.OnDeviceStateChanged("x", DeviceState.Disabled);
        microphone.Notifications.OnDefaultDeviceChanged(DataFlow.Capture, Role.Console, "x");
        microphone.Notifications.OnDefaultDeviceChanged(DataFlow.Render, Role.Console, "x");

        for (var i = 0; i < 4; i++)
            Assert.True(raised.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(raised.Wait(100));
    }
}

// @spec SPEECH-001, SPEECH-009, SPEECH-010, SPEECH-014
public class SpeechModelTests
{
    [Fact]
    public async Task A_missing_model_file_is_a_reason()
    {
        using var folder = new TempFolder();
        using var model = new WhisperSpeechModel(folder.File("ggml-base.bin"));

        var reason = await model.LoadAsync(default);

        Assert.Contains("ggml-base.bin", reason);
        Assert.DoesNotContain(folder.Path, reason);
    }

    [Fact]
    public async Task A_file_that_is_not_a_model_is_a_reason_and_can_be_tried_again()
    {
        using var folder = new TempFolder();
        var path = folder.File("ggml-base.bin");
        File.WriteAllBytes(path, new byte[4096]);
        using var model = new WhisperSpeechModel(path);

        Assert.StartsWith("The speech model could not be loaded", await model.LoadAsync(default));
        Assert.NotNull(await model.LoadAsync(default));
    }

    [Fact(Skip = "needs the 148 MB model file models\\ggml-base.bin and recorded speech")]
    public void Transcribes_speech_with_the_bundled_model()
    {
    }
}
