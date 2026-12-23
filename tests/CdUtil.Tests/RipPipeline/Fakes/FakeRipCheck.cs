using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>
/// Rip check with a lookup the test answers and verdicts the test chooses. Like the real one, a
/// comparison needs the track and ten sectors on either side of it.
/// </summary>
public sealed class FakeRipCheck : IRipCheck
{
    private const int Sector = 2352;
    private readonly object _gate = new();
    private readonly List<TaskCompletionSource<RipLookup>> _lookups = new();
    private TableOfContents _toc = null!;

    public sealed record Comparison(int Track, byte[] Audio, RipLookup Lookup);

    public int LookUps { get; private set; }

    /// <summary>The usable entries a lookup gives.</summary>
    public IReadOnlyList<RipEntry> Entries { get; set; } = Array.Empty<RipEntry>();

    /// <summary>The outcome given to a lookup as it is made; null holds it until <see cref="Answer"/>.</summary>
    public RipLookupOutcome? Outcome { get; set; } = RipLookupOutcome.Found;

    public Dictionary<int, TrackVerdict> Verdicts { get; } = new();

    /// <summary>The comparisons that gave a verdict, with the track's audio as it was then.</summary>
    public List<Comparison> Compared { get; } = new();

    /// <summary>What each comparison cost, by this count, up to having all its audio.</summary>
    public Func<int>? Counting { get; set; }

    public List<int> Costs { get; } = new();

    /// <summary>Holds a track's comparison, cancelled or not, before it looks for its audio.</summary>
    public Func<int, Task?>? Hold { get; set; }

    /// <summary>Holds a track's verdict once reached, whatever is cancelled meanwhile.</summary>
    public Func<int, Task?>? HoldVerdict { get; set; }

    /// <summary>The most comparisons that were ever under way at once.</summary>
    public int MostAtOnce { get; private set; }

    private int _underWay;

    public List<int> Started { get; } = new();

    public CancellationToken LookUpToken { get; private set; }

    public Task<RipLookup> LookUpAsync(TableOfContents tableOfContents, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            LookUps++;
            LookUpToken = cancellationToken;
            _toc = tableOfContents;
            var source = new TaskCompletionSource<RipLookup>(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
            _lookups.Add(source);
            if (Outcome is { } outcome) source.TrySetResult(Result(outcome));
            return source.Task;
        }
    }

    public void Answer(RipLookupOutcome outcome)
    {
        lock (_gate) _lookups[^1].TrySetResult(Result(outcome));
    }

    private RipLookup Result(RipLookupOutcome outcome) => new(
        new RipLookupResult(outcome, outcome == RipLookupOutcome.NoAnswer ? new LookupFailure(LookupFailureCause.NoConnection) : null),
        _toc, Entries);

    public async Task<TrackComparison> CompareAsync(RipLookup lookup, int trackNumber, IDiscAudio audio, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Started.Add(trackNumber);
            MostAtOnce = Math.Max(MostAtOnce, ++_underWay);
        }
        try
        {
            if (Hold?.Invoke(trackNumber) is { } hold) await hold;
            cancellationToken.ThrowIfCancellationRequested();
            var comparison = Compare(lookup, trackNumber, audio);
            if (HoldVerdict?.Invoke(trackNumber) is { } late) await late;
            return comparison;
        }
        finally
        {
            lock (_gate) _underWay--;
        }
    }

    private TrackComparison Compare(RipLookup lookup, int trackNumber, IDiscAudio audio)
    {
        var track = lookup.TableOfContents.Tracks.Single(t => t.Number == trackNumber);
        var end = lookup.TableOfContents.Tracks.Max(t => t.StartSector + t.LengthSectors);
        var from = Math.Max(0, track.StartSector - 10);
        var to = Math.Min(end, track.StartSector + track.LengthSectors + 10);
        var before = Counting?.Invoke() ?? 0;
        var lacking = Enumerable.Range(from, to - from).Where(s => !audio.Has(s))
            .Select(s => new SectorRange(s, 1)).ToList();
        lock (_gate) Costs.Add((Counting?.Invoke() ?? 0) - before);
        if (lacking.Count > 0) return new TrackComparison(null, lacking);

        var all = new byte[(to - from) * Sector];
        audio.Read(from, to - from, all);
        var own = all.AsSpan((track.StartSector - from) * Sector, track.LengthSectors * Sector).ToArray();
        lock (_gate)
        {
            Compared.Add(new Comparison(trackNumber, own, lookup));
            var verdict = Verdicts.GetValueOrDefault(trackNumber) ?? new TrackVerdict(TrackVerdictKind.Matches, 12);
            // As the real one: a match shows the disc's offset, and nothing differs before that.
            if (verdict.Kind == TrackVerdictKind.Matches) lookup.SetOffset(0, 0);
            else if (verdict.Kind == TrackVerdictKind.Differs && lookup.Offsets.Count == 0)
                verdict = new TrackVerdict(TrackVerdictKind.CannotCompare);
            return new TrackComparison(verdict, Array.Empty<SectorRange>());
        }
    }
}
