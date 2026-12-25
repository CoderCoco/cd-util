using System.Security.Cryptography;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// The cover of an audio CD: how it stands, and the one the person looks for.
public sealed partial class NamingService : IDiscCovers
{
    private const int SmallestCover = 600;
    private const int LargestCover = 1200;
    private const int PicturesOffered = 8;
    private const int ReleasesTried = 12;

    // Covers on their way, with the percentage received where known. Under `gate`.
    private readonly Dictionary<DiscIdentity, int?> downloading = new();

    public event EventHandler<DiscIdentity>? CoverChanged;

    // @spec NAME-160
    public DiscCover? CoverOf(DiscIdentity disc)
    {
        if (PartOf(records.Get(disc), PartKind.AudioTracks) is not { } part)
        {
            return null;
        }

        var applied = part.Naming.AppliedResult;
        var album = applied?.AlbumTitle ?? "";
        var artist = applied?.AlbumArtist is { } name && name != NameRules.UnknownArtist ? name : null;
        DiscCover As(CoverState state, int? percent = null, byte[]? image = null) => new(state, percent, image, album, artist);

        if (applied?.FrontCover is { } cover)
        {
            return As(CoverState.Found, image: cover);
        }

        lock (gate)
        {
            if (downloading.TryGetValue(disc, out var percent))
            {
                return As(CoverState.Downloading, percent);
            }

            if (inFlight.ContainsKey((disc, PartKind.AudioTracks)))
            {
                return As(CoverState.Looking);
            }
        }

        return applied is null ? null : As(CoverState.NotFound);
    }

    // @spec NAME-162, NAME-163, NAME-164
    public async Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken)
    {
        if (musicBrainz is not IReleaseFinder finder || coverArt is not ICoverGallery gallery || string.IsNullOrWhiteSpace(text))
        {
            return new CoverSearchResult(true, 0);
        }

        var releases = await finder.FindReleaseIdsAsync(text.Trim(), cancellationToken);
        if (!releases.Answered)
        {
            Decide(disc, "cover search got no answer: " + releases.Error);
            return new CoverSearchResult(false, 0, releases.Failure);
        }

        var seen = new HashSet<string>();
        var count = 0;
        var unanswered = 0;
        LookupFailure? failure = null;
        var failed = false;
        foreach (var release in releases.Value!.Take(ReleasesTried))
        {
            if (count >= PicturesOffered || unanswered >= 2)
            {
                break;
            }

            var reply = await gallery.GetLargeFrontCoverAsync(release, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!reply.Answered)
            {
                // A refused picture is an answer about that release only.
                unanswered = Refused(reply) ? 0 : unanswered + 1;
                failed = true;
                failure = reply.Failure ?? failure;
                continue;
            }

            unanswered = 0;
            if (reply.Value is { } picture
                && PictureSize.Of(picture) is { Width: >= SmallestCover, Height: >= SmallestCover } size
                && seen.Add(Convert.ToHexString(SHA256.HashData(picture))))
            {
                count++;
                found.Report(new CoverChoice(picture, size.Width, size.Height));
            }
        }

        Decide(disc, $"cover search: {count} picture(s) of {SmallestCover} pixels or more");
        return new CoverSearchResult(count > 0 || !failed, count, count > 0 ? null : failure);
    }

    // @spec NAME-165, NAME-166
    public async Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken)
    {
        if (PartOf(records.Get(disc), PartKind.AudioTracks)?.Naming.AppliedResult is null
            || await ScaledAsync(disc, image, LargestCover, cancellationToken) is not { } cover)
        {
            return false;
        }

        var used = await ApplyAsync(disc, PartKind.AudioTracks,
            p => p.Naming.AppliedResult is not null,
            n => n with
            {
                AppliedResult = n.AppliedResult! with { FrontCover = cover },
                // Only a year still to be looked up is left to retry.
                RetryDue = n.RetryDue && n.AppliedResult is { Source: NamingSource.OnDiscText, ReleaseId: null },
            },
            PendingOperationKind.Retag);
        if (used)
        {
            Decide(disc, "cover chosen by the person");
            RaiseCover(disc);
        }

        return used;
    }

    // The front cover of a release or group, with the disc's standing kept while it comes.
    // @spec NAME-161
    private async Task<OnlineReply<byte[]>> FrontAsync(
        DiscIdentity disc, string id, bool releaseGroup, CancellationToken cancellationToken)
    {
        SetDownloading(disc, null);
        if (coverArt is ICoverGallery gallery)
        {
            return await gallery.GetFrontCoverAsync(id, releaseGroup, new Received(this, disc), cancellationToken);
        }

        return releaseGroup
            ? await coverArt.GetFrontCoverForReleaseGroupAsync(id, cancellationToken)
            : await coverArt.GetFrontCoverForReleaseAsync(id, cancellationToken);
    }

    private void SetDownloading(DiscIdentity disc, int? percent)
    {
        lock (gate)
        {
            if (downloading.TryGetValue(disc, out var known) && known == percent)
            {
                return;
            }

            downloading[disc] = percent;
        }

        RaiseCover(disc);
    }

    private void EndDownloading(DiscIdentity disc)
    {
        lock (gate)
        {
            if (!downloading.Remove(disc))
            {
                return;
            }
        }

        RaiseCover(disc);
    }

    private void RaiseCover(DiscIdentity disc) => CoverChanged?.Invoke(this, disc);

    private sealed class Received(NamingService naming, DiscIdentity disc) : IProgress<double>
    {
        public void Report(double share) => naming.SetDownloading(disc, (int)(Math.Clamp(share, 0, 1) * 100));
    }
}
