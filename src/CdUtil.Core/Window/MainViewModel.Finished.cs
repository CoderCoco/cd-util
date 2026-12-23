using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

public sealed partial class MainViewModel
{
    private (NowView? Now, bool BeingRead) _inDrive;

    /// <summary>Rip again, on a Finished card whose disc is in the drive.</summary>
    // @spec UI-516
    public Task RipAgainAsync(FinishedDiscViewModel disc) =>
        disc.CanRipAgain && _disc == disc.Disc ? RipAgainAsync() : Task.CompletedTask;

    /// <summary>Read this track again, on a track of a Finished card whose disc is in the drive.</summary>
    // @spec UI-515
    public Task ReadTrackAgainAsync(FinishedDiscViewModel disc, FinishedTrackViewModel row) =>
        row is { CanReadAgain: true, TrackNumber: { } track } && _disc == disc.Disc
            ? _session.ReadTrackAgainAsync(track, CancellationToken.None)
            : Task.CompletedTask;

    private void OfferReadingAgain()
    {
        foreach (var disc in _finishedDiscs)
        {
            disc.TakeDrive(_inDrive.Now, _inDrive.BeingRead);
        }
    }

    /// <summary>The cards of the Problems list, with the help card second while there is something to rate.</summary>
    // @spec UI-469
    private IReadOnlyList<object> ProblemCardsOf()
    {
        var cards = _problems.Cast<object>().Concat(_damaged).ToList();
        if (_damaged.Count > 0)
        {
            cards.Insert(1, RatingGuide);
        }

        return cards;
    }
}
