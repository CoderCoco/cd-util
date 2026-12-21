using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics.Fakes;

/// <summary>Only Inspect is usable; Diagnostics has no business with the rest.</summary>
internal sealed class FakeDiscHandlers : IDiscHandlers
{
    public List<HandlerVerdict> Verdicts { get; } = new();

    public List<DiscDescription> InspectedDescriptions { get; } = new();

    public IReadOnlyList<HandlerVerdict> Inspect(DiscDescription description)
    {
        InspectedDescriptions.Add(description);
        return Verdicts.ToList();
    }

    public Task<ArrivedDisc?> MediaArrivedAsync(DriveKey drive, DateTimeOffset arrivedAt, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscHandlers: Diagnostics is not expected to call MediaArrivedAsync.");

    public Task<DiscReadResult> ProcessAsync(DiscIdentity disc, DiscDescription description, DriveKey drive, ReadMode mode, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeDiscHandlers: Diagnostics is not expected to call ProcessAsync.");

    public event EventHandler<DiscIdentity>? DiscComplete { add { } remove { } }

    public event EventHandler<ArrivedDisc>? NewDiscArrived { add { } remove { } }
}
