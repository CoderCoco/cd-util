using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// The cover requests, taken to Session's thread, their pictures brought back to the window's.
public sealed partial class SessionHost : ICoverRequests
{
    // @spec SES-312
    public Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken)
    {
        var progress = new PictureProgress(this, found);
        return Ask(() => _session is ICoverRequests covers
            ? covers.SearchCoversAsync(disc, text, progress, cancellationToken)
            : Task.FromResult(new CoverSearchResult(true, 0)));
    }

    // @spec SES-312
    public Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken) =>
        Ask(() => _session is ICoverRequests covers
            ? covers.UseCoverAsync(disc, image, cancellationToken)
            : Task.FromResult(false));

    private sealed class PictureProgress(SessionHost host, IProgress<CoverChoice> window) : IProgress<CoverChoice>
    {
        public void Report(CoverChoice value) => host.ToWindow(() => window.Report(value));
    }
}
