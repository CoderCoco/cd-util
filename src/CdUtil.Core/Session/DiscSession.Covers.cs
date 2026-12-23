using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// The disc's cover: Naming's to know and change, shown with the Now view.
public sealed partial class DiscSession : ICoverRequests
{
    private IDiscCovers? Covers => _naming as IDiscCovers;

    // @spec SES-311
    private void SubscribeCovers()
    {
        if (Covers is { } covers)
        {
            covers.CoverChanged += (_, _) => Run(Changed);
        }
    }

    // @spec SES-310
    private DiscCover? CoverOf(DiscIdentity? disc) => disc is { } known ? Covers?.CoverOf(known) : null;

    // @spec SES-312
    public Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken) =>
        Covers?.SearchCoversAsync(disc, text, found, cancellationToken)
        ?? Task.FromResult(new CoverSearchResult(true, 0));

    // @spec SES-312
    public Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken) =>
        Covers?.UseCoverAsync(disc, image, cancellationToken) ?? Task.FromResult(false);
}
