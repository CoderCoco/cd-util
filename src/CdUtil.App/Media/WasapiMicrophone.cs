using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using CdUtil.Core.Contracts;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace CdUtil.App.Media;

/// <summary>
/// The default input device through WASAPI, which reports a refusal by Windows' privacy
/// settings as such. Recorded audio is only ever held in memory.
/// </summary>
// @spec SPEECH-002, SPEECH-007, SPEECH-013, SPEECH-014, SPEECH-015
public sealed class WasapiMicrophone : IMicrophone, IDisposable
{
    public const string DeniedReason =
        "Windows is not letting apps use the microphone (Settings > Privacy & security > Microphone)";

    private const int AccessDenied = unchecked((int)0x80070005);

    private readonly Func<IWaveIn> _openCapture;
    private readonly MMDeviceEnumerator? _enumerator;
    private readonly DeviceNotifications _notifications;

    public WasapiMicrophone()
        : this(() => new WasapiCapture())
    {
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(_notifications);
    }

    /// <summary>For tests: a capture source in place of the device, and no device notifications.</summary>
    public WasapiMicrophone(Func<IWaveIn> openCapture)
    {
        _openCapture = openCapture;
        _notifications = new DeviceNotifications(() => DevicesChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>What Windows calls when recording devices change.</summary>
    public IMMNotificationClient Notifications => _notifications;

    public event EventHandler? DevicesChanged;

    public bool DeviceExists
    {
        get
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                return enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            }
            catch (COMException)
            {
                // No audio service, so nothing to record from.
                return false;
            }
        }
    }

    public async Task<MicrophoneStart> StartRecordingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var starting = Task.Run(Start, CancellationToken.None);
        try
        {
            return await starting.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Opening the device cannot be interrupted; end the recording if it does start.
            _ = starting.ContinueWith(
                async t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result.Recording is { } recording)
                        await recording.DisposeAsync();
                    else
                        _ = t.Exception;
                },
                TaskScheduler.Default);
            throw;
        }
    }

    public void Dispose()
    {
        if (_enumerator is null)
            return;
        _enumerator.UnregisterEndpointNotificationCallback(_notifications);
        _enumerator.Dispose();
    }

    private MicrophoneStart Start()
    {
        IWaveIn? capture = null;
        try
        {
            capture = _openCapture();
            // Windows converts the device's own format to this one.
            capture.WaveFormat = new WaveFormat(16000, 16, 1);
            var recording = new Recording(capture);
            capture.StartRecording();
            return new MicrophoneStart(recording, null);
        }
        catch (Exception error) when (error is UnauthorizedAccessException
                                      || (error is COMException && error.HResult == AccessDenied))
        {
            capture?.Dispose();
            return new MicrophoneStart(null, DeniedReason);
        }
        catch
        {
            capture?.Dispose();
            throw;
        }
    }

    private sealed class Recording : IMicrophoneRecording
    {
        private readonly IWaveIn _capture;
        private readonly Channel<short[]> _chunks = Channel.CreateUnbounded<short[]>();
        private int _disposed;

        public Recording(IWaveIn capture)
        {
            _capture = capture;
            capture.DataAvailable += (_, e) =>
            {
                if (e.BytesRecorded < 2)
                    return;
                var samples = new short[e.BytesRecorded / 2];
                Buffer.BlockCopy(e.Buffer, 0, samples, 0, samples.Length * 2);
                _chunks.Writer.TryWrite(samples);
            };
            capture.RecordingStopped += (_, e) => _chunks.Writer.TryComplete(
                e.Exception is null ? null : new IOException("Recording stopped: " + e.Exception.Message, e.Exception));
        }

        public IAsyncEnumerable<short[]> ReadChunksAsync(CancellationToken cancellationToken) =>
            _chunks.Reader.ReadAllAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _chunks.Writer.TryComplete();
            // Disposing waits for the capture thread.
            await Task.Run(() =>
            {
                try
                {
                    _capture.StopRecording();
                }
                finally
                {
                    _capture.Dispose();
                }
            });
        }
    }

    private sealed class DeviceNotifications(Action changed) : IMMNotificationClient
    {
        // Windows forbids calling back into the audio system from these, so the news is
        // passed on from another thread.
        private void Raise() => ThreadPool.QueueUserWorkItem(_ => changed());

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Raise();
        public void OnDeviceAdded(string pwstrDeviceId) => Raise();
        public void OnDeviceRemoved(string deviceId) => Raise();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Capture)
                Raise();
        }

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
        }
    }
}
