using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>
/// The presence guard given to one handler while it processes one disc. It watches the drive for
/// loss and removal until it is disposed, when the handler's reading has ended.
/// </summary>
internal sealed class PresenceGuard : IPresenceGuard, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(3);

    private readonly IOpticalDrives _drives;
    private readonly IClock _clock;
    private readonly DiscIdentity _disc;
    private readonly char? _letter;
    private readonly CancellationToken _closing;

    private TaskCompletionSource _arrival = new();
    private volatile bool _absenceSeen;
    private int _waiting;

    public PresenceGuard(IOpticalDrives drives, IClock clock, DriveKey drive, DiscIdentity disc, char? letter = null, CancellationToken closing = default)
    {
        _drives = drives;
        _clock = clock;
        Drive = drive;
        _disc = disc;
        _letter = letter;
        _closing = closing;
        _drives.DriveLost += OnDriveLost;
        _drives.MediaRemoved += OnMediaRemoved;
    }

    public event EventHandler? Dropped;

    public DriveKey Drive { get; }

    public bool IsWaiting => _waiting > 0;

    /// <summary>How the latest wait ended.</summary>
    public PresenceOutcome? Outcome { get; private set; }

    /// <summary>Media arrived in the drive while waiting: read it now.</summary>
    // @spec DISC-057
    public void Offer() => _arrival.TrySetResult();

    // @spec DISC-050, DISC-051, DISC-053, DISC-054, DISC-055, DISC-056
    public async Task<PresenceOutcome> WaitForReturnAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing);
        Outcome = null;
        _waiting++;
        try
        {
            Outcome = await WaitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            Outcome = PresenceOutcome.Cancelled;
        }
        finally
        {
            _waiting--;
        }

        return Outcome.Value;
    }

    // @spec DISC-060
    public async Task<bool> ConfirmDiscAsync(CancellationToken cancellationToken)
        => await DiscIdentityCalculator.ReadAsync(_drives.Open(Drive, _letter), cancellationToken) == _disc;

    public void Dispose()
    {
        _drives.DriveLost -= OnDriveLost;
        _drives.MediaRemoved -= OnMediaRemoved;
    }

    private async Task<PresenceOutcome> WaitAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? unreadableSince = null;
        (DiscIdentity Identity, DateTimeOffset At)? other = null;
        _absenceSeen = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _arrival = new TaskCompletionSource();
            if (_absenceSeen)
            {
                _absenceSeen = false;
                unreadableSince = null;
                other = null;
            }

            var startedAt = _clock.Now;
            var info = await _drives.FindAsync(Drive, _letter, cancellationToken);
            if (info is not { MediaPresent: true })
            {
                unreadableSince = null;
                other = null;
            }
            else if (await ReadIdentityAsync(cancellationToken) is not { } identity)
            {
                other = null;
                unreadableSince ??= startedAt;
                if (startedAt - unreadableSince >= GiveUpAfter)
                {
                    return PresenceOutcome.GaveUp;
                }
            }
            else
            {
                unreadableSince = null;
                if (identity == _disc)
                {
                    return PresenceOutcome.Returned;
                }

                if (other?.Identity != identity)
                {
                    other = (identity, _clock.Now);
                }
                else if (_clock.Now - other.Value.At >= Interval)
                {
                    return PresenceOutcome.Superseded;
                }
            }

            if (other is { } first)
            {
                // The second reading of another disc is taken 5 seconds after the first, no sooner.
                await _clock.DelayAsync(first.At + Interval - _clock.Now, cancellationToken);
            }
            else
            {
                await PauseAsync(cancellationToken);
            }
        }
    }

    private async Task<DiscIdentity?> ReadIdentityAsync(CancellationToken cancellationToken)
    {
        var drive = _drives.Open(Drive, _letter);
        return await drive.CheckHealthAsync(cancellationToken)
            ? await DiscIdentityCalculator.ReadAsync(drive, cancellationToken)
            : null;
    }

    /// <summary>Waits for the next attempt, cut short by media arriving.</summary>
    private async Task PauseAsync(CancellationToken cancellationToken)
    {
        using var pause = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await Task.WhenAny(_clock.DelayAsync(Interval, pause.Token), _arrival.Task);
        pause.Cancel();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void OnDriveLost(object? sender, DriveLostEvent e) => Drop(e.DriveKey);

    private void OnMediaRemoved(object? sender, MediaRemovedEvent e) => Drop(e.DriveKey);

    // @spec DISC-059
    private void Drop(DriveKey drive)
    {
        if (drive != Drive)
        {
            return;
        }

        _absenceSeen = true;
        Dropped?.Invoke(this, EventArgs.Empty);
    }
}
