using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>Cover Art Archive over the shared <see cref="OnlineGate"/>.</summary>
// @spec NAME-082, NAME-083
public sealed class CoverArtClient : ICoverArtClient, ICoverGallery
{
    private const string Root = "https://coverartarchive.org/";

    private readonly OnlineGate gate;

    public CoverArtClient(OnlineGate gate) => this.gate = gate;

    public Task<OnlineReply<byte[]>> GetFrontCoverForReleaseAsync(string releaseId, CancellationToken cancellationToken)
        => GetAsync("release", releaseId, cancellationToken);

    public Task<OnlineReply<byte[]>> GetFrontCoverForReleaseGroupAsync(string releaseGroupId, CancellationToken cancellationToken)
        => GetAsync("release-group", releaseGroupId, cancellationToken);

    // @spec NAME-161
    public Task<OnlineReply<byte[]>> GetFrontCoverAsync(
        string id, bool releaseGroup, IProgress<double> received, CancellationToken cancellationToken)
        => GetAsync(releaseGroup ? "release-group" : "release", id, cancellationToken, received);

    // @spec NAME-163
    public Task<OnlineReply<byte[]>> GetLargeFrontCoverAsync(string releaseId, CancellationToken cancellationToken)
        => GetAsync("release", releaseId, cancellationToken, picture: "front-1200");

    private async Task<OnlineReply<byte[]>> GetAsync(
        string kind, string id, CancellationToken cancellationToken,
        IProgress<double>? received = null, string picture = "front")
    {
        var reply = await gate.GetAsync(
            new Uri($"{Root}{kind}/{Uri.EscapeDataString(id)}/{picture}"), cancellationToken, received: received);
        if (!reply.Answered)
        {
            return new OnlineReply<byte[]>(false, null, reply.Error);
        }

        var response = reply.Value!;
        return response.StatusCode switch
        {
            200 => new OnlineReply<byte[]>(true, response.Body, null),
            404 => new OnlineReply<byte[]>(true, null, null),
            _ => new OnlineReply<byte[]>(
                false, null, $"HTTP {response.StatusCode}",
                new LookupFailure(LookupFailureCause.SiteError, response.StatusCode)),
        };
    }
}
