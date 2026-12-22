using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

/// <summary>Speech whose listen stays running until the test ends it.</summary>
internal sealed class FakeSpeech : ISpeechToText
{
    private TaskCompletionSource<ListenResult>? _running;

    public bool IsAvailable { get; private set; } = true;
    public string? UnavailableReason { get; private set; }
    public event EventHandler? AvailabilityChanged;

    public int ListenCalls { get; private set; }
    public int StopCalls { get; private set; }

    public void SetAvailability(bool available, string? reason)
    {
        IsAvailable = available;
        UnavailableReason = reason;
        AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsMicrophoneMissing { get; private set; }

    public void SetMicrophoneMissing(bool missing)
    {
        IsMicrophoneMissing = missing;
        SetAvailability(!missing, missing ? "No recording device was found" : null);
    }

    private IProgress<ListenStage>? _stages;

    /// <summary>The running listen reaches this stage.</summary>
    public void Report(ListenStage stage) => _stages?.Report(stage);

    public Task<ListenResult> ListenAsync(CancellationToken cancellationToken, IProgress<ListenStage>? stages = null)
    {
        _stages = stages;
        ListenCalls++;
        _running = new TaskCompletionSource<ListenResult>();
        return _running.Task;
    }

    public void StopListening() => StopCalls++;

    /// <summary>Ends the running listen with <paramref name="result"/>.</summary>
    public void Finish(ListenResult result)
    {
        var running = _running ?? throw new InvalidOperationException("No listen is running.");
        _running = null;
        running.SetResult(result);
    }
}
