using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed partial class FakeNaming : IDiscCovers
{
    public Dictionary<DiscIdentity, DiscCover> Covers { get; } = new();

    public List<(DiscIdentity Disc, string Text)> CoverSearches { get; } = new();

    public List<(DiscIdentity Disc, byte[] Image)> CoversUsed { get; } = new();

    public event EventHandler<DiscIdentity>? CoverChanged;

    public DiscCover? CoverOf(DiscIdentity disc) => Covers.GetValueOrDefault(disc);

    public void SetCover(DiscIdentity disc, DiscCover cover)
    {
        Covers[disc] = cover;
        CoverChanged?.Invoke(this, disc);
    }

    public Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken)
    {
        CoverSearches.Add((disc, text));
        return Task.FromResult(new CoverSearchResult(true, 0));
    }

    public Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken)
    {
        CoversUsed.Add((disc, image));
        return Task.FromResult(true);
    }
}
