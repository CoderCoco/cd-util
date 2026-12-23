namespace CdUtil.Core.Contracts;

/// <summary>How a rip-database lookup ended. Serves CHECK-005, CHECK-006, REC-051.</summary>
public enum RipLookupOutcome
{
    Found,
    NotInDatabase,
    NoAnswer,
}

/// <summary>
/// The outcome of a disc's lookup, with its cause where it got no answer.
/// Serves CHECK-006, REC-051, SES-194, UI-187.
/// </summary>
public sealed record RipLookupResult(RipLookupOutcome Outcome, LookupFailure? Failure = null) : Kept;

/// <summary>One usable entry of the database: the rips it stands for and its checksums. Serves CHECK-004.</summary>
public sealed record RipEntry(int Confidence, uint Crc32, int Stride, IReadOnlyList<uint> TrackCrcs)
{
    public int Npar { get; init; }
    public string? Syndrome { get; init; }
    public string? ParityAddress { get; init; }
}

/// <summary>
/// What a lookup gave for one disc: the outcome, the disc's layout, the usable entries and the
/// offset of each entry once a track of the disc has shown it. Serves CHECK-009, CHECK-010.
/// </summary>
public sealed class RipLookup
{
    private readonly object _gate = new();
    private readonly Dictionary<int, int> _offsets = new();

    public RipLookup(RipLookupResult result, TableOfContents tableOfContents, IReadOnlyList<RipEntry> entries)
    {
        Result = result;
        TableOfContents = tableOfContents;
        Entries = entries;
    }

    public RipLookupResult Result { get; }

    public TableOfContents TableOfContents { get; }

    public IReadOnlyList<RipEntry> Entries { get; }

    /// <summary>The offset, in samples, of each entry whose offset is known, by its place in <see cref="Entries"/>.</summary>
    public IReadOnlyDictionary<int, int> Offsets
    {
        get
        {
            lock (_gate) return new Dictionary<int, int>(_offsets);
        }
    }

    public void SetOffset(int entry, int samples)
    {
        lock (_gate) _offsets[entry] = samples;
    }
}

/// <summary>What the comparison of a track found. Serves CHECK-011..013.</summary>
public enum TrackVerdictKind
{
    Matches,
    Differs,
    CannotCompare,
}

/// <summary>A track's verdict, with the number of rips matched. Serves CHECK-011, REC-051, UI-185.</summary>
public sealed record TrackVerdict(TrackVerdictKind Kind, int Rips = 0) : Kept
{
    /// <summary>For a track that differs, the rips it was compared with; 0 where not recorded. Serves CHECK-012.</summary>
    public int Compared { get; init; }
}

/// <summary>A run of sectors of the disc.</summary>
public sealed record SectorRange(int StartSector, int SectorCount);

/// <summary>
/// The answer to a comparison: a verdict, or none with the sectors that are needed and not
/// available. Serves CHECK-014.
/// </summary>
public sealed record TrackComparison(TrackVerdict? Verdict, IReadOnlyList<SectorRange> Lacking);

/// <summary>The disc's audio as read so far, by absolute disc sector of 2352 bytes. Serves CHECK-007, CHECK-014.</summary>
public interface IDiscAudio
{
    bool Has(int sector);

    /// <summary>Fills <paramref name="into"/> with whole sectors, every one of which <see cref="Has"/> says is there.</summary>
    void Read(int startSector, int sectorCount, Span<byte> into);
}

/// <summary>Rip check as the rip pipeline uses it. Serves CHECK-001..015.</summary>
public interface IRipCheck
{
    Task<RipLookup> LookUpAsync(TableOfContents tableOfContents, CancellationToken cancellationToken);

    Task<TrackComparison> CompareAsync(RipLookup lookup, int trackNumber, IDiscAudio audio, CancellationToken cancellationToken);
}
