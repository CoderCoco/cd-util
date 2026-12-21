using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Speech.Fakes;

/// <summary>
/// A microphone whose recordings deliver scripted chunks. Each chunk moves the fake clock
/// forward by the chunk's own duration as it is pulled, so audio time and clock time agree.
/// </summary>
public sealed class FakeMicrophone : IMicrophone
{
    private readonly FakeClock clock;
    private readonly Queue<FakeRecording> scripted = new();

    public FakeMicrophone(FakeClock clock)
    {
        this.clock = clock;
    }

    public bool DeviceExists { get; set; } = true;

    /// <summary>When set, starting a recording is denied with this reason.</summary>
    public string? DeniedReason { get; set; }

    public int StartCount { get; private set; }

    public event EventHandler? DevicesChanged;

    /// <summary>Queues the audio the next started recording will deliver.</summary>
    public FakeRecording Script(params IEnumerable<AudioStep>[] parts)
    {
        var recording = new FakeRecording(clock, parts.SelectMany(p => p).ToArray());
        scripted.Enqueue(recording);
        return recording;
    }

    /// <summary>A device is added or removed.</summary>
    public void ChangeDevices(bool deviceExists)
    {
        DeviceExists = deviceExists;
        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<MicrophoneStart> StartRecordingAsync(CancellationToken cancellationToken)
    {
        StartCount++;
        if (!DeviceExists)
        {
            return Task.FromResult(new MicrophoneStart(null, "No recording device"));
        }

        if (DeniedReason is not null)
        {
            return Task.FromResult(new MicrophoneStart(null, DeniedReason));
        }

        if (scripted.Count == 0)
        {
            throw new InvalidOperationException("Test error: a recording was started but none was scripted.");
        }

        return Task.FromResult(new MicrophoneStart(scripted.Dequeue(), null));
    }
}

public sealed class FakeRecording : IMicrophoneRecording
{
    private readonly FakeClock clock;
    private readonly AudioStep[] steps;
    private readonly List<short> delivered = new();
    private readonly TaskCompletionSource reachedPause = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource resumed = new();
    private int index;

    public FakeRecording(FakeClock clock, AudioStep[] steps)
    {
        this.clock = clock;
        this.steps = steps;
        ScriptedSamples = steps.OfType<ChunkStep>().SelectMany(c => c.Samples).ToArray();
    }

    /// <summary>Every sample of the script, in order, whether delivered or not.</summary>
    public short[] ScriptedSamples { get; }

    public IReadOnlyList<short> DeliveredSamples => delivered;

    public bool IsDisposed { get; private set; }

    /// <summary>Completes when the recording reaches its scripted pause.</summary>
    public Task ReachedPause => reachedPause.Task;

    /// <summary>Lets a paused recording carry on delivering chunks.</summary>
    public void Resume() => resumed.TrySetResult();

    public IAsyncEnumerable<short[]> ReadChunksAsync(CancellationToken cancellationToken) =>
        new Chunks(this, cancellationToken);

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        resumed.TrySetResult();
        return ValueTask.CompletedTask;
    }

    private sealed class Chunks : IAsyncEnumerable<short[]>
    {
        private readonly FakeRecording recording;
        private readonly CancellationToken token;

        public Chunks(FakeRecording recording, CancellationToken token)
        {
            this.recording = recording;
            this.token = token;
        }

        public IAsyncEnumerator<short[]> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Reader(recording, token.CanBeCanceled ? token : cancellationToken);
    }

    // Hand-written so that stopping the recording from inside a pull (a clock delay falling
    // due while a chunk is being produced) is tolerated.
    private sealed class Reader : IAsyncEnumerator<short[]>
    {
        private readonly FakeRecording recording;
        private readonly CancellationToken token;

        public Reader(FakeRecording recording, CancellationToken token)
        {
            this.recording = recording;
            this.token = token;
        }

        public short[] Current { get; private set; } = Array.Empty<short>();

        public async ValueTask<bool> MoveNextAsync()
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (recording.IsDisposed)
                {
                    return false;
                }

                if (recording.index >= recording.steps.Length)
                {
                    throw new InvalidOperationException(
                        "Test error: the scripted audio ran out before the recording was stopped.");
                }

                var step = recording.steps[recording.index++];
                if (step is PauseStep)
                {
                    recording.reachedPause.TrySetResult();
                    await recording.resumed.Task.WaitAsync(token);
                    continue;
                }

                var chunk = ((ChunkStep)step).Samples;
                recording.clock.Advance(TimeSpan.FromTicks(chunk.Length * TimeSpan.TicksPerSecond / Audio.SampleRate));

                token.ThrowIfCancellationRequested();
                if (recording.IsDisposed)
                {
                    return false;
                }

                recording.delivered.AddRange(chunk);
                Current = chunk;
                return true;
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
