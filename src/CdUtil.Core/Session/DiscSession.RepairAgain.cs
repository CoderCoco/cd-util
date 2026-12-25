using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// Trying a repair again on a finished disc, from its saved files.
public sealed partial class DiscSession
{
    private DiscIdentity? _retrying;
    private double _retryShare;
    private readonly Dictionary<DiscIdentity, RetryResult> _retried = new();

    // @spec SES-339
    public async Task RepairAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (_retrying is not null || _records.Get(disc) is not { } entry || !OffersRepairAgain(entry))
        {
            return;
        }

        _retrying = disc;
        _retryShare = 0;
        _retried.Remove(disc);
        Log(disc, "Trying a repair again");
        Changed();
        try
        {
            _retried[disc] = await _rip.RepairAgainAsync(disc, new RetryShare(this, disc), _closing.Token);
        }
        catch (OperationCanceledException)
        {
            // The disc is being read again, or the app is closing.
        }
        finally
        {
            _retrying = null;
            Changed();
        }

        // Tracks proven without their audio changing are not saved again, so are marked here.
        MarkDamage(disc);
    }

    // @spec SES-338
    private bool OffersRepairAgain(DiscRecordEntry entry) =>
        entry is { State: DiscState.Finished, RepairOn: true, CompareOn: true }
        && entry.RipLookup?.Outcome != RipLookupOutcome.NotInDatabase
        && _reading?.Identity != entry.Identity
        && entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items).Any(i =>
            i is { State: ItemState.Placed, SoundsFine: false }
            && i.Verdict is not { Kind: TrackVerdictKind.Matches, Rips: >= 2 }
            && (i.FlaggedRegions.Count > 0 || i.Verdict is { Kind: TrackVerdictKind.Differs } || i.Attempts is { Count: > 0 }));

    /// <summary>What the finished list says of trying a repair again; null when there is nothing to say.</summary>
    private RepairAgainView? RepairAgainOf(DiscRecordEntry entry)
    {
        var offered = OffersRepairAgain(entry);
        double? share = _retrying == entry.Identity ? _retryShare : null;
        var result = _retried.GetValueOrDefault(entry.Identity);
        return offered || share is not null || result is not null
            ? new RepairAgainView(offered, offered && _retrying is null, share, result)
            : null;
    }

    private sealed class RetryShare(DiscSession session, DiscIdentity disc) : IProgress<double>
    {
        void IProgress<double>.Report(double value) => session.Run(() =>
        {
            if (session._retrying == disc && value > session._retryShare)
            {
                session._retryShare = value;
                session.Changed();
            }
        });
    }
}
