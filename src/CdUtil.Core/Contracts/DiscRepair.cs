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
    /// <param name="useCard">Whether the graphics card may do the arithmetic.</param>
    Task<RepairResult> TryAsync(
        RipLookup lookup, IDiscAudio audio, string folder, bool enabled, bool useCard, IProgress<RepairProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>
/// The arithmetic of a repair done on a graphics card, giving exactly the processor's answers.
/// Any call may throw when the card fails or is lost. Serves REPAIR-050, REPAIR-051.
/// </summary>
public interface IRepairCard : IDisposable
{
    /// <summary>The card's name, for the log.</summary>
    string Name { get; }

    /// <summary>
    /// The syndromes of whole rows of 11,760 words, from none: for each level x below
    /// <paramref name="levels"/> (at most 16) and each column, the words of that column taken in
    /// order, each time multiplying what came before by 2^x in GF(2^16) with polynomial 0x1100B.
    /// <paramref name="into"/> holds one level of 11,760 after another.
    /// </summary>
    void Syndromes(ReadOnlySpan<ushort> rows, int levels, Span<ushort> into);

    /// <summary>
    /// For each error locator of degree 1 to 8, lowest degree first, the powers p below
    /// <paramref name="rows"/> at which it is zero at 2^-p, rising; null for one with fewer such
    /// powers than its degree.
    /// </summary>
    int[]?[] Roots(IReadOnlyList<ushort[]> locators, int rows);
}

/// <summary>Opens the graphics card for one try at a repair. Serves REPAIR-050.</summary>
public interface IRepairCards
{
    /// <summary>The card, or null when none can be used.</summary>
    IRepairCard? Open();
}
