using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>Asking for a damaged disc to be cleaned and put back.</summary>
public sealed partial class DiscSession
{
    private const string StrugglingText = "This disc is struggling. Cleaning it may help.";

    private (DiscIdentity Disc, CleanRequest Request)? _toClean;

    // @spec SES-225
    public void CleaningOffered(DiscIdentity disc) => Run(() =>
    {
        if (_reading is not { } run || run.Identity != disc) return;
        _events!.PlaySound(SoundKind.Problem);
        _events.ShowNotification(new NotificationRequest(NotificationKind.DiscRead, StrugglingText, disc));
        Log(disc, "Offered to eject the disc for cleaning");
        Changed();
    });

    // @spec SES-226
    private bool CleaningOnOffer(ReadingRun run) =>
        run.Mode is ReadMode.Normal && !run.Abandoned && _records.Get(run.Identity) is { Cleaning.Answered: false };

    // @spec SES-227
    public async Task EjectToCleanAsync(CancellationToken cancellationToken)
    {
        if (_reading is not { } run || !CleaningOnOffer(run)) return;
        run.Abandoned = true;
        run.Cancellation.Cancel();
        Changed();
        try
        {
            await run.Ended;
        }
        catch (OperationCanceledException)
        {
        }

        if (Closed || !ReferenceEquals(_reading, run)) return;
        var ask = await _rip.SetAsideToCleanAsync(run.Identity, _closing.Token);
        _reading = null;
        await SetAsideToCleanAsync(run.Identity, ask);
        var waiting = _waitingArrival;
        _waitingArrival = null;
        if (waiting is not null && _mediaPresent) await ProcessArrivedAsync(waiting);
        Changed();
    }

    // @spec SES-229
    public async Task CarryOnWithoutCleaningAsync(CancellationToken cancellationToken)
    {
        if (_reading is not { } run || !CleaningOnOffer(run)) return;
        await _records.UpdateAsync(
            run.Identity, e => e with { Cleaning = e.Cleaning! with { Answered = true } }, _closing.Token);
        Changed();
    }

    /// <summary>Says what the disc needs, and ejects it.</summary>
    // @spec SES-228
    private async Task SetAsideToCleanAsync(DiscIdentity disc, CleaningAsk ask)
    {
        var entry = _records.Get(disc)!;
        var tracks = entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items).ToList();
        var saved = tracks.Count(i => i.State is ItemState.Read or ItemState.Placed);
        _toClean = (disc, new CleanRequest(NameOf(entry), saved, tracks.Count, ask.Unreadable, ask.Differing));
        Log(disc, "Set aside to be cleaned");
        _events!.PlaySound(SoundKind.NeedsName);
        _events.ShowNotification(new NotificationRequest(
            NotificationKind.DiscRead, $"Please clean {NameOf(entry)} and put it back in", disc));
        Changed();
        if (Holding(disc) is { } drive && _mediaPresent) await EjectAsync(drive);
    }
}
