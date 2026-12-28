using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Genres for discs that were named without them.
public sealed partial class NamingService
{
    /// <summary>Unanswered requests in a row after which the rest wait for a later start.</summary>
    private const int UnansweredLimit = 2;

    private static readonly TimeSpan GenreWait = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan GenreSpacing = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GenreSpacingMost = TimeSpan.FromSeconds(60);

    // The wait between two genre requests; the first of a pass goes at once.
    private TimeSpan genreSpacing = GenreSpacing;

    public GenreProgress? Genres { get; private set; }

    public event EventHandler? GenresChanged;

    // @spec NAME-172, NAME-176
    private async Task LookUpMissingGenresAsync(CancellationToken cancellationToken)
    {
        var total = MissingGenres().Select(p => p.Disc).Distinct().Count();
        if (total > 0 && !await GenrePassAsync(total, cancellationToken))
        {
            // Not awaited: the caller has had its pass.
            _ = KeepAskingForGenresAsync(total, cancellationToken);
        }
    }

    // @spec NAME-177
    private async Task KeepAskingForGenresAsync(int total, CancellationToken cancellationToken)
    {
        try
        {
            do
            {
                ReportGenres(total, clock.Now + GenreWait);
                await clock.DelayAsync(GenreWait, cancellationToken);
            }
            while (!await GenrePassAsync(total, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            // The app is closing; the next start takes it up.
        }
        catch (Exception error)
        {
            diagnostics.Log(LogLevel.Warning, Component, null, "genre lookups stopped: " + error.Message);
            SetGenres(null);
        }
    }

    private List<(DiscIdentity Disc, PartKind Kind, string ReleaseId)> MissingGenres() =>
        records.GetNeedingNameOrAwaitingAnswer()
            .Concat(records.GetReading())
            .Concat(records.GetWithItemsRead())
            .Concat(records.GetFinished())
            .DistinctBy(e => e.Identity)
            .SelectMany(e => e.Parts
                .Where(p => p.Naming.AppliedResult is { ReleaseId: not null, GenresLookedUp: false })
                .Select(p => (Disc: e.Identity, p.Kind, ReleaseId: p.Naming.AppliedResult!.ReleaseId!)))
            .ToList();

    // Asks for every release still to be asked for; true when none is left.
    private async Task<bool> GenrePassAsync(int total, CancellationToken cancellationToken)
    {
        var unanswered = 0;
        var first = true;
        foreach (var (disc, kind, releaseId) in MissingGenres())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReportGenres(total, null);
            // @spec NAME-179
            if (!first)
            {
                await clock.DelayAsync(genreSpacing, cancellationToken);
            }

            first = false;
            var reply = await musicBrainz.GetReleaseAsync(releaseId, cancellationToken);
            var doubled = genreSpacing * 2;
            var halved = genreSpacing / 2;
            genreSpacing = !reply.Answered || reply.Busy
                ? (doubled < GenreSpacing * 2 ? GenreSpacing * 2 : doubled < GenreSpacingMost ? doubled : GenreSpacingMost)
                : (halved > GenreSpacing ? halved : GenreSpacing);
            if (!reply.Answered)
            {
                Decide(disc, "no answer to the genre lookup, to be asked again: " + reply.Error);
                if (++unanswered == UnansweredLimit)
                {
                    break;
                }

                continue;
            }

            unanswered = 0;
            await RecordGenresAsync(disc, kind, releaseId, reply.Value);
        }

        if (MissingGenres().Count > 0)
        {
            return false;
        }

        SetGenres(null);
        return true;
    }

    // @spec NAME-178
    private void ReportGenres(int total, DateTimeOffset? nextTry)
    {
        var left = MissingGenres().Select(p => p.Disc).Distinct().Count();
        SetGenres(new GenreProgress(Math.Max(0, total - left), total, nextTry));
    }

    private void SetGenres(GenreProgress? progress)
    {
        if (Genres != progress)
        {
            Genres = progress;
            GenresChanged?.Invoke(this, EventArgs.Empty);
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
