using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>What one handler's Process is given for one disc.</summary>
internal sealed class DiscHandlerContext : IDiscHandlerContext
{
    private readonly Action _partComplete;

    public DiscHandlerContext(
        DiscIdentity discIdentity,
        DiscDescription description,
        ReadMode mode,
        IOpticalDrive drive,
        IDiscRecordStore discRecord,
        ILibrary library,
        IPresenceGuard presenceGuard,
        Action partComplete)
    {
        DiscIdentity = discIdentity;
        Description = description;
        Mode = mode;
        Drive = drive;
        DiscRecord = discRecord;
        Library = library;
        PresenceGuard = presenceGuard;
        _partComplete = partComplete;
    }

    public DiscIdentity DiscIdentity { get; }

    public DiscDescription Description { get; }

    public ReadMode Mode { get; }

    public IOpticalDrive Drive { get; }

    public IDiscRecordStore DiscRecord { get; }

    public ILibrary Library { get; }

    public IPresenceGuard PresenceGuard { get; }

    public void ReportPartComplete() => _partComplete();
}
