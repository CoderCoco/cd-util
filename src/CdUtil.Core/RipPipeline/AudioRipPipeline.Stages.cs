using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>Stopping early and flagging what was not settled. Not written yet.</summary>
public sealed partial class AudioRipPipeline
{
    public Task EndReadingEarlyAsync(DiscIdentity disc) => throw new NotImplementedException();

    public Task FlagUnsettledAsync(DiscIdentity disc, CancellationToken cancellationToken) => throw new NotImplementedException();
}
