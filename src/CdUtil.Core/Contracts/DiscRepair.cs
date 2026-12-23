namespace CdUtil.Core.Contracts;

/// <summary>What one try at repairing a disc came to.</summary>
public enum RepairOutcome
{
    Repaired,
    AlreadyMatches,
    TooDamaged,
    NotAvailable,
}

/// <summary>One 16-bit word to write: the disc sector, the byte offset within it and the value.</summary>
public sealed record Correction(int Sector, int Byte, ushort Value);

/// <summary>The outcome of a try, the words to change and the number of rips the result matches.</summary>
public sealed record RepairResult(RepairOutcome Outcome, IReadOnlyList<Correction> Corrections, int Rips = 0);

/// <summary>
/// How far a try at repairing has got: the copy it is on, from 1, out of how many, and the share of
/// all of them done, which never falls. Serves REPAIR-018.
/// </summary>
public sealed record RepairProgress(int Copy, int Copies, double Share);

/// <summary>Repair of a disc's audio from the CUETools Database.</summary>
public interface IDiscRepair
{
    Task<RepairResult> TryAsync(RipLookup lookup, IDiscAudio audio, string folder, bool enabled, IProgress<RepairProgress>? progress, CancellationToken cancellationToken);
}
