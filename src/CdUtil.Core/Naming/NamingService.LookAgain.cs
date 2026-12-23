using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

public sealed partial class NamingService
{
    // @spec NAME-151, NAME-153
    public async Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (PartOf(records.Get(disc), PartKind.AudioTracks)?.Naming.Status
            is not (NamingStatus.NeedsName or NamingStatus.AwaitingAnswer))
        {
            return;
        }

        var work = Exclusive((disc, PartKind.AudioTracks), () => PartOf(records.Get(disc), PartKind.AudioTracks)?.Naming.Status
            is { } status and (NamingStatus.NeedsName or NamingStatus.AwaitingAnswer)
                ? LookUpNamesAsync(disc, status)
                : Task.CompletedTask);
        Track(work);
        await work.WaitAsync(cancellationToken);
    }
}
