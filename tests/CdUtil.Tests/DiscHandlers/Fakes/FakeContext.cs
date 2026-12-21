using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>A context for calling one handler's Process directly.</summary>
internal sealed class FakeContext : IDiscHandlerContext
{
    private readonly Harness _harness;

    public FakeContext(Harness harness, DiscDescription description)
    {
        _harness = harness;
        Description = description;
    }

    public DiscIdentity DiscIdentity { get; } = new("fake-disc");
    public DiscDescription Description { get; }
    public ReadMode Mode => ReadMode.Normal;
    public IOpticalDrive Drive => _harness.Drive;
    public IDiscRecordStore DiscRecord => _harness.Store;
    public ILibrary Library => _harness.Library;
    public IPresenceGuard PresenceGuard => throw new NotSupportedException("A shipped handler leaves the guard to its reader.");
    public void ReportPartComplete() => throw new NotSupportedException("A shipped handler leaves completion to its reader.");

    /// <summary>A description that holds only a table of contents.</summary>
    public static DiscDescription TocOnly(TableOfContents toc) => new(
        new(GatherStatus.Gathered, Harness.Details, null),
        new(GatherStatus.Absent, null, null),
        new(GatherStatus.Gathered, toc, null),
        new(GatherStatus.Absent, null, null),
        new(GatherStatus.Absent, null, null));
}
