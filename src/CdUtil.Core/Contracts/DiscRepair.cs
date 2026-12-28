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
public sealed record RepairResult(RepairOutcome Outcome, IReadOnlyList<Correction> Corrections, int Rips = 0)
{
    /// <summary>What a try too damaged to prove worked out, for the person to hear. Serves REPAIR-040.</summary>
    public IReadOnlyList<RepairAttempt> Attempts { get; init; } = Array.Empty<RepairAttempt>();

    /// <summary>The most columns solved for one entry and level, of <see cref="Columns"/>; both 0 where none were counted. Serves REPAIR-055.</summary>
    public int Mended { get; init; }

    public int Columns { get; init; }

    /// <summary>Whether the graphics card did the arithmetic to the end of the try. Serves REPAIR-056.</summary>
    public bool OnCard { get; init; }
}

/// <summary>One word an attempt changes: the disc sector, the byte offset within it, its value as read and the attempt's.</summary>
public sealed record AttemptWord(int Sector, int Byte, ushort AsRead, ushort Value);

/// <summary>
/// Corrections worked out but not proven: 1 holds those of the columns solved, 2 those and every
/// suspect of the columns left open set to what the sound around it calls for.
/// </summary>
public sealed record RepairAttempt(int Number, IReadOnlyList<AttemptWord> Words);

/// <summary>
/// How far a try at repairing has got: the copy it is on, from 1, out of how many, and the share of
/// all of them done, which never falls. Serves REPAIR-018.
/// </summary>
public sealed record RepairProgress(int Copy, int Copies, double Share)
{
    /// <summary>The rips of the entry being worked with, and whether suspect words are being looked for. Serves REPAIR-054.</summary>
    public int Rips { get; init; }

    public bool Searching { get; init; }
}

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

    /// <summary>
    /// Tries every guess of three words of each set, as <see cref="GuessSets"/> lays them out, and gives for
    /// each guess of the second and third how many guesses of the first fit and the best of them.
    /// </summary>
    void Guess(ReadOnlySpan<uint> sets, Span<uint> results);
}

/// <summary>
/// The layout of the sets of words whose values are guessed, three at a time, on the card or the
/// processor. Serves REPAIR-033.
/// </summary>
public static class GuessSets
{
    /// <summary>How far each guess goes either side of what the sound calls for.</summary>
    public const int Reach = 37;

    /// <summary>The guesses of one word: <see cref="Reach"/> either side and the value itself.</summary>
    public const int Span = 2 * Reach + 1;

    /// <summary>The guesses of the second and third words together, each with its own result.</summary>
    public const int Cells = Span * Span;

    /// <summary>
    /// The uints of one set. [0]: n, the words worked out from the others, at most 16. Then for each i
    /// below 16, at 1 + 7i: its value with the three guessed words unchanged (A), what each guessed
    /// word's change adds to it for each unit (B0, B1, B2, as field words), the word as read, what the
    /// sound calls for (a whole number, two's complement) and the most it may lie from that. Then at
    /// 113 + 2f, for each guessed word f, the word as read and what the sound calls for.
    /// </summary>
    public const int SetSize = 120;

    /// <summary>
    /// The uints of one set's results: for each cell (second word's guess × Span + third's), three:
    /// how many guesses of the first fit, the smallest sum of distances, and the index of that guess
    /// (first word's guess × Cells + cell). A guess fits where no word worked out is zero or further
    /// than its most from what the sound calls for; its sum is the distances of every word from what
    /// the sound calls for, the guessed ones included. Cells whose guessed words would not change are
    /// none fit and a sum of 0xFFFFFFFF.
    /// </summary>
    public const int ResultSize = 3 * Cells;
}

/// <summary>Opens the graphics card for one try at a repair. Serves REPAIR-050.</summary>
public interface IRepairCards
{
    /// <summary>The card, or null when none can be used.</summary>
    IRepairCard? Open();
}
