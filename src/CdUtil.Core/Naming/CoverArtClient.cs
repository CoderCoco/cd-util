using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>Cover Art Archive over the shared <see cref="OnlineGate"/>.</summary>
// @spec NAME-082, NAME-083
public sealed class CoverArtClient : ICoverArtClient
{
    private const string Root = "https://coverartarchive.org/";

    private readonly OnlineGate gate;

    public CoverArtClient(OnlineGate gate) => this.gate = gate;

    public Task<OnlineReply<byte[]>> GetFrontCoverForReleaseAsync(string releaseId, CancellationToken cancellationToken)
        => GetAsync("release", releaseId, cancellationToken);

    public Task<OnlineReply<byte[]>> GetFrontCoverForReleaseGroupAsync(string releaseGroupId, CancellationToken cancellationToken)
        => GetAsync("release-group", releaseGroupId, cancellationToken);

    private async Task<OnlineReply<byte[]>> GetAsync(string kind, string id, CancellationToken cancellationToken)
    {
        var reply = await gate.GetAsync(new Uri($"{Root}{kind}/{Uri.EscapeDataString(id)}/front"), cancellationToken);
        if (!reply.Answered)
        {
            return new OnlineReply<byte[]>(false, null, reply.Error);
        }

        var response = reply.Value!;
        return response.StatusCode switch
        {
            200 => new OnlineReply<byte[]>(true, response.Body, null),
            404 => new OnlineReply<byte[]>(true, null, null),
            _ => new OnlineReply<byte[]>(false, null, $"HTTP {response.StatusCode}"),
        };
    }
}
