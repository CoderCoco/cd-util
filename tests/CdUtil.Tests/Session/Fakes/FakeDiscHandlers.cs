using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed record ProcessCall(
    DiscIdentity Disc,
    DiscDescription Description,
    DriveKey Drive,
    ReadMode Mode,
    CancellationToken Token,
    TaskCompletionSource<DiscReadResult> Completion)
{
    public bool Ended => Completion.Task.IsCompleted;
}

/// <summary>
/// Disc handlers as Session sees it: the test says what is in the drive, and ends each disc's
/// reading when it chooses.
/// </summary>
internal sealed class FakeDiscHandlers : IDiscHandlers
{
    private readonly List<string> _log;

    public FakeDiscHandlers(List<string> log) => _log = log;

    /// <summary>What describing the media in the drive gives; null means a waiting presence guard took it.</summary>
    public ArrivedDisc? InDrive { get; set; }

    public List<(DriveKey Drive, DateTimeOffset ArrivedAt)> MediaArrivedCalls { get; } = new();

    public List<ProcessCall> ProcessCalls { get; } = new();

    /// <summary>The most disc readings ever running at once.</summary>
    public int MaxRunningAtOnce { get; private set; }

    public int Running => ProcessCalls.Count(c => !c.Ended);

    /// <summary>False to have a cancelled reading run on until the test ends it, as a drive grinding on a spot does.</summary>
    public bool EndsWhenCancelled { get; set; } = true;

    public event EventHandler<DiscIdentity>? DiscComplete;
    public event EventHandler<ArrivedDisc>? NewDiscArrived;

    public Task<ArrivedDisc?> MediaArrivedAsync(DriveKey drive, DateTimeOffset arrivedAt, CancellationToken cancellationToken)
    {
        _log.Add("Handlers.MediaArrived");
        MediaArrivedCalls.Add((drive, arrivedAt));
        return Task.FromResult(InDrive);
    }

    public IReadOnlyList<HandlerVerdict> Inspect(DiscDescription description) => Array.Empty<HandlerVerdict>();

    public Task<DiscReadResult> ProcessAsync(DiscIdentity disc, DiscDescription description, DriveKey drive, ReadMode mode, CancellationToken cancellationToken)
    {
        _log.Add($"Handlers.Process:{disc.Value}:{mode}");
        var call = new ProcessCall(disc, description, drive, mode, cancellationToken, new TaskCompletionSource<DiscReadResult>());
        ProcessCalls.Add(call);
        MaxRunningAtOnce = Math.Max(MaxRunningAtOnce, Running);
        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() =>
            {
                if (EndsWhenCancelled) call.Completion.TrySetResult(new DiscReadResult(DiscReadEnd.Cancelled, null));
            });
        }

        return call.Completion.Task;
    }

    public ProcessCall? RunningFor(DiscIdentity disc) => ProcessCalls.LastOrDefault(c => c.Disc == disc && !c.Ended);

    /// <summary>Ends the running reading of a disc.</summary>
    public void End(DiscIdentity disc, DiscReadEnd end, string? problemReason = null)
    {
        var call = RunningFor(disc) ?? throw new InvalidOperationException($"Test script error: no reading of {disc.Value} is running.");
        call.Completion.TrySetResult(new DiscReadResult(end, problemReason));
    }

    public void RaiseDiscComplete(DiscIdentity disc) => DiscComplete?.Invoke(this, disc);

    public void RaiseNewDiscArrived(ArrivedDisc disc) => NewDiscArrived?.Invoke(this, disc);
}
