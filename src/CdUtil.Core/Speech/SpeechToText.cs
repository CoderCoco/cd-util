using CdUtil.Core.Contracts;

namespace CdUtil.Core.Speech;

/// <summary>
/// Speech to text: records one short spoken phrase from the default input device and
/// transcribes it locally.
/// </summary>
// @spec SPEECH-001, SPEECH-016
public sealed class SpeechToText : ISpeechToText
{
    private const string NoDeviceReason = "No recording device was found";

    private readonly IMicrophone microphone;
    private readonly ISpeechModel model;

    private readonly object gate = new();
    private bool deviceExists;

    private string? accessDenied;
    private Listen? current;

    // Only touched by the one listen that is running.
    private Task<string?>? modelLoad;

    // The clock is not read: a recording is timed by the audio it delivers (SPEECH-018).
    public SpeechToText(IMicrophone microphone, ISpeechModel model, IClock clock)
    {
        this.microphone = microphone;
        this.model = model;
        deviceExists = microphone.DeviceExists;
        microphone.DevicesChanged += (_, _) => RefreshDevices();
    }

    // @spec SPEECH-013, SPEECH-014
    public bool IsAvailable
    {
        get { lock (gate) { return Reason is null; } }
    }

    public string? UnavailableReason
    {
        get { lock (gate) { return Reason; } }
    }

    public event EventHandler? AvailabilityChanged;

    private string? Reason => deviceExists ? accessDenied : NoDeviceReason;

    // @spec SPEECH-008, SPEECH-020
    // @spec SPEECH-013
    public bool IsMicrophoneMissing
    {
        get { lock (gate) { return !deviceExists; } }
    }

    // @spec UI-163
    public async Task<ListenResult> ListenAsync(CancellationToken cancellationToken, IProgress<ListenStage>? stages = null)
    {
        var listen = new Listen(cancellationToken, stages);
        Listen? previous;
        lock (gate)
        {
            previous = current;
            current = listen;
        }

        try
        {
            if (previous is not null)
            {
                previous.Cancelled.Cancel();
                await previous.Finished.Task;
            }

            return await RunAsync(listen);
        }
        catch (OperationCanceledException) when (listen.Cancelled.IsCancellationRequested)
        {
            return Result(ListenOutcome.Cancelled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(ex.Message);
        }
        finally
        {
            lock (gate)
            {
                if (current == listen)
                {
                    current = null;
                }
            }

            // The token sources are not disposed: StopListening or a newer listen may still
            // hold this listen, and they own no timer or handle.
            listen.Finished.SetResult();
        }
    }

    // @spec SPEECH-004, SPEECH-019
    public void StopListening()
    {
        Listen? listen;
        lock (gate)
        {
            listen = current;
        }

        listen?.Stopped.Cancel();
    }

    // @spec SPEECH-013, SPEECH-021
    private async Task<ListenResult> RunAsync(Listen listen)
    {
        var token = listen.Cancelled.Token;
        token.ThrowIfCancellationRequested();

        RefreshDevices();
        lock (gate)
        {
            if (!deviceExists)
            {
                return Result(ListenOutcome.NoMicrophone);
            }
        }

        var loadFailure = await LoadModelAsync(token);
        if (loadFailure is not null)
        {
            return Failed(loadFailure);
        }

        var (samples, denied) = await RecordAsync(listen);
        token.ThrowIfCancellationRequested();
        if (denied is not null)
        {
            return Failed(denied);
        }

        if (samples is null)
        {
            return Result(ListenOutcome.NothingHeard);
        }

        listen.Stages?.Report(ListenStage.Transcribing);
        return await TranscribeAsync(samples, token);
    }

    // @spec SPEECH-010, SPEECH-022, SPEECH-024
    private async Task<string?> LoadModelAsync(CancellationToken token)
    {
        // A successful or still running load is reused; a failed one is replaced. The load is
        // not tied to one listen, so cancelling a listen does not abandon it.
        if (modelLoad is null
            || (modelLoad.IsCompleted && (!modelLoad.IsCompletedSuccessfully || modelLoad.Result is not null)))
        {
            modelLoad = LoadOnceAsync();
        }

        return await modelLoad.WaitAsync(token);
    }

    private async Task<string?> LoadOnceAsync()
    {
        try
        {
            return await model.LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Records until the phrase ends. Samples are null when no speech was heard; they are held
    /// in memory only.
    /// </summary>
    // @spec SPEECH-002, SPEECH-007, SPEECH-014, SPEECH-018
    private async Task<(short[]? Samples, string? DeniedReason)> RecordAsync(Listen listen)
    {
        if (listen.Stopped.IsCancellationRequested)
        {
            return default;
        }

        var start = await microphone.StartRecordingAsync(listen.Cancelled.Token);
        if (start.Recording is null)
        {
            var reason = start.DeniedReason ?? "The microphone could not be started";
            Change(() => accessDenied = reason);
            return (null, reason);
        }

        var phrase = new Phrase();
        await using (start.Recording)
        {
            Change(() => accessDenied = null);
            listen.Stages?.Report(ListenStage.Recording);

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(
                listen.Cancelled.Token, listen.Stopped.Token);
            try
            {
                await foreach (var chunk in start.Recording.ReadChunksAsync(ending.Token)
                    .WithCancellation(ending.Token))
                {
                    if (phrase.Add(chunk) || ending.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (ending.IsCancellationRequested)
            {
                // Stopped or cancelled; the caller tells the two apart.
            }
        }

        return (phrase.SpeechHeard ? phrase.ToArray() : null, null);
    }

    // @spec SPEECH-009, SPEECH-011, SPEECH-012
    private async Task<ListenResult> TranscribeAsync(short[] samples, CancellationToken token)
    {
        var raw = await model.TranscribeAsync(samples, token).WaitAsync(token);
        token.ThrowIfCancellationRequested();

        var text = TranscriptCleaner.Clean(raw);
        return text.Length == 0
            ? Result(ListenOutcome.NothingHeard)
            : new ListenResult(ListenOutcome.Text, text, null);
    }

    // @spec SPEECH-015
    private void RefreshDevices()
    {
        var exists = microphone.DeviceExists;
        Change(() => deviceExists = exists);
    }

    // @spec SPEECH-023
    private void Change(Action change)
    {
        bool changed;
        lock (gate)
        {
            var before = Reason is null;
            change();
            changed = before != (Reason is null);
        }

        if (changed)
        {
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static ListenResult Result(ListenOutcome outcome) => new(outcome, null, null);

    private static ListenResult Failed(string reason) => new(ListenOutcome.Failed, null, reason);

    /// <summary>One listen request and the two ways it can be ended from outside.</summary>
    private sealed class Listen(CancellationToken cancellationToken, IProgress<ListenStage>? stages)
    {
        public IProgress<ListenStage>? Stages { get; } = stages;

        /// <summary>The caller's token, or a newer listen: the result is Cancelled.</summary>
        public CancellationTokenSource Cancelled { get; } =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        /// <summary>The person: what was recorded is transcribed.</summary>
        public CancellationTokenSource Stopped { get; } = new();

        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
