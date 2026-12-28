using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>Disc repair with an answer the test chooses, noting how much had been read at each try.</summary>
public sealed class FakeDiscRepair : IDiscRepair
{
    private readonly Func<int> _readsSoFar;
    private readonly object _gate = new();

    public FakeDiscRepair(Func<int> readsSoFar) => _readsSoFar = readsSoFar;

    public sealed record Try(int ReadsBefore, bool Enabled, bool UseCard = false);

    public List<Try> Tries { get; } = new();

    /// <summary>Reported, in order, before each answer.</summary>
    public List<RepairProgress> Reports { get; } = new();

    /// <summary>Answers by the number of the try, from 1. Not available unless set.</summary>
    public Func<int, IDiscAudio, RepairResult> Answer { get; set; } =
        (_, _) => new RepairResult(RepairOutcome.NotAvailable, Array.Empty<Correction>());

    public Task<RepairResult> TryAsync(RipLookup lookup, IDiscAudio audio, string folder, bool enabled, bool useCard, IProgress<RepairProgress>? progress,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Tries.Add(new Try(_readsSoFar(), enabled, useCard));
            foreach (var report in Reports) progress?.Report(report);
            return Task.FromResult(Answer(Tries.Count, audio));
        }
    }
}
