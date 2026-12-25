using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Genres for discs that were named without them.
public sealed partial class NamingService
{
    /// <summary>Unanswered requests in a row after which the rest wait for a later start.</summary>
    private const int UnansweredLimit = 2;

    // @spec NAME-172, NAME-176, NAME-177
    private async Task LookUpMissingGenresAsync(CancellationToken cancellationToken)
    {
        var parts = records.GetNeedingNameOrAwaitingAnswer()
            .Concat(records.GetReading())
            .Concat(records.GetWithItemsRead())
            .Concat(records.GetFinished())
            .DistinctBy(e => e.Identity)
            .SelectMany(e => e.Parts
                .Where(p => p.Naming.AppliedResult is { ReleaseId: not null, GenresLookedUp: false })
                .Select(p => (Disc: e.Identity, p.Kind, ReleaseId: p.Naming.AppliedResult!.ReleaseId!)))
            .ToList();

        var unanswered = 0;
        foreach (var (disc, kind, releaseId) in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var reply = await musicBrainz.GetReleaseAsync(releaseId, cancellationToken);
            if (!reply.Answered)
            {
                Decide(disc, "no answer to the genre lookup, to be asked again at a later start: " + reply.Error);
                if (++unanswered == UnansweredLimit)
                {
                    return;
                }

                continue;
            }

            unanswered = 0;
            await RecordGenresAsync(disc, kind, releaseId, reply.Value);
        }
    }

    private async Task RecordGenresAsync(DiscIdentity disc, PartKind kind, string releaseId, MbRelease? release)
    {
        // The person may have named the disc again since the release was asked for.
        bool StillWanted(DiscPart p) => p.Naming.AppliedResult is { GenresLookedUp: false } r && r.ReleaseId == releaseId;

        var applied = PartOf(records.Get(disc), kind)?.Naming.AppliedResult;
        if (applied is null)
        {
            return;
        }

        var medium = release?.Media.FirstOrDefault(m => m.Position == (applied.DiscNumber ?? 1));
        PartNaming Looked(PartNaming n) => n with
        {
            AppliedResult = n.AppliedResult! with
            {
                Tracks = WithGenres(n.AppliedResult!.Tracks, medium),
                GenresLookedUp = true,
            },
        };

        if (medium is null || medium.Tracks.All(t => t.Genre is null))
        {
            Decide(disc, $"{kind}: release {releaseId} has no genres");
            await SetNamingAsync(disc, kind, StillWanted, Looked);
            return;
        }

        Decide(disc, $"{kind}: genres taken from release {releaseId}");
        await ApplyAsync(disc, kind, StillWanted, Looked, PendingOperationKind.Retag);
    }
}
