using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRepair;

/// <summary>Repair from the CUETools Database. Not written yet.</summary>
public sealed class CueToolsDiscRepair : IDiscRepair
{
    public CueToolsDiscRepair(
        IHttpTransport transport, IFileSystem fileSystem, IClock clock, ISystemInfo systemInfo, IDiagnostics diagnostics)
    {
    }

    public Task<RepairResult> TryAsync(
        RipLookup lookup, IDiscAudio audio, string folder, bool enabled, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
