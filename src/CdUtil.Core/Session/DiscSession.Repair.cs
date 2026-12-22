using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>Stages and repair. Not written yet.</summary>
public sealed partial class DiscSession
{
    public Task SetRepairAsync(bool repair, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task StopHereAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

    public void StageChanged(DiscIdentity disc, StageProgress progress) => throw new NotImplementedException();
}
