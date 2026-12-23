using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

internal sealed partial class FakeSession : ICoverRequests
{
    public List<(DiscIdentity Disc, string Text)> CoverSearches { get; } = new();

    public List<(DiscIdentity Disc, byte[] Image)> CoversUsed { get; } = new();

    /// <summary>What a cover search finds and how it ends.</summary>
    public List<CoverChoice> Pictures { get; } = new();

    public CoverSearchResult? CoverSearchAnswer { get; set; }

    /// <summary>When set, a cover search stays running until this is completed or it is cancelled.</summary>
    public TaskCompletionSource? HoldCoverSearch { get; set; }

    public bool CoverUsed { get; set; } = true;

    public async Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken)
    {
        CoverSearches.Add((disc, text));
        foreach (var picture in Pictures)
        {
            found.Report(picture);
        }

        if (HoldCoverSearch is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        return CoverSearchAnswer ?? new CoverSearchResult(true, Pictures.Count);
    }

    public Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken)
    {
        CoversUsed.Add((disc, image));
        return Task.FromResult(CoverUsed);
    }
}
