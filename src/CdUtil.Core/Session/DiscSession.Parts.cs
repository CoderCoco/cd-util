using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// Parts of a finished disc's tracks the person marked to be heard, and best guesses put into parts.
public sealed partial class DiscSession
{
    private readonly HashSet<(DiscIdentity Disc, int Track, TrackStretch Part)> _guessing = new();
    private Learning? _learning;

    // @spec SES-346
    public async Task MarkPartAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        var part = new TrackStretch(startSector, lengthSectors);
        if (Judgeable(disc, trackNumber) is not var (entry, item)
            || item.Verdict is { Kind: TrackVerdictKind.Matches }
            || part.StartSector < 0 || part.LengthSectors <= 0
            || part.EndSector > entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == trackNumber)?.LengthSectors
            || Listed(item).Any(part.Overlaps))
        {
            return;
        }

        await ChangeTrackAsync(disc, trackNumber, i => i with
        {
            MarkedParts = (i.MarkedParts ?? Array.Empty<MarkedPart>())
                .Append(new MarkedPart(startSector, lengthSectors)).OrderBy(m => m.StartSector).ToList(),
        });
    }

    // @spec SES-348
    public async Task RemovePartAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        var part = new TrackStretch(startSector, lengthSectors);
        if (Judgeable(disc, trackNumber) is not var (_, item) || item.MarkedParts?.Any(m => m.Stretch == part) != true)
        {
            return;
        }

        foreach (var guess in item.Guesses?.Where(g => g.Stretch.Overlaps(part)).ToList() ?? new List<PartGuess>())
        {
            await _rip.TakeOutGuessAsync(disc, trackNumber, guess.Stretch, cancellationToken);
        }

        await ChangeTrackAsync(disc, trackNumber, i => i with
        {
            MarkedParts = i.MarkedParts?.Where(m => m.Stretch != part).ToList() is { Count: > 0 } left ? left : null,
            Heard = i.Heard?.Where(h => !part.Holds(new TrackStretch(h.StartSector, h.LengthSectors))).ToList() is { Count: > 0 } heard ? heard : null,
            Splits = i.Splits?.Where(s => !part.Holds(s.Stretch)).ToList() is { Count: > 0 } splits ? splits : null,
        });
    }

    // @spec SES-349, SES-353
    // @spec SES-354, SES-358
    public async Task<int?> GuessAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, GuessKind kind, CancellationToken cancellationToken)
    {
        var part = new TrackStretch(startSector, lengthSectors);
        // The other kind of guess in the same part is taken out first.
        if (Judgeable(disc, trackNumber) is var (_, had) && had.Guesses?.FirstOrDefault(g => g.Stretch == part) is { } inPart)
        {
            if (inPart.Kind == kind) return null;
            await TakeOutGuessAsync(disc, trackNumber, startSector, lengthSectors, cancellationToken);
        }

        if (Judgeable(disc, trackNumber) is not var (_, item)
            || item.ChosenAttempt is not null
            || item.Verdict is { Kind: TrackVerdictKind.Matches }
            || part.LengthSectors <= 0
            || (item.Rebuilt?.Places ?? Array.Empty<RecoveredRegion>()).Any(p => part.Overlaps(new TrackStretch(p.StartSector, p.LengthSectors)))
            || item.Guesses?.Any(g => g.Stretch.Overlaps(part)) == true
            || !Guessable(item).Any(part.Overlaps)
            || kind == GuessKind.Ai && (_reading is not null || _learning is not null || _rip.SongsToLearnFrom(disc) == 0)
            || !_guessing.Add((disc, trackNumber, part)))
        {
            return null;
        }

        Changed();
        try
        {
            if (kind == GuessKind.Ai && !_rip.HasLearnt(disc) && !await LearnAsync(disc, trackNumber))
            {
                return null;
            }

            var marked = SectionRatings.Marked(item).Any(part.Overlaps);
            return await _rip.UseGuessAsync(disc, trackNumber, part, marked, kind, cancellationToken);
        }
        finally
        {
            _guessing.Remove((disc, trackNumber, part));
            Changed();
        }
    }

    // @spec SES-355
    public Task StopLearningAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (_learning is { } learning && learning.Disc == disc) learning.Stop.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>Has the disc's sound learnt, saying how far it has got on the track that asked.</summary>
    // @spec SES-355
    private async Task<bool> LearnAsync(DiscIdentity disc, int track)
    {
        var learning = new Learning(disc, track, new CancellationTokenSource());
        _learning = learning;
        Changed();
        try
        {
            return await _rip.LearnSoundAsync(disc, new LearningShare(this, learning), learning.Stop.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _learning = null;
            learning.Stop.Dispose();
            Changed();
        }
    }

    /// <summary>Learning never runs while a disc is read.</summary>
    // @spec SES-356
    private void StopLearningWhileReading()
    {
        if (_reading is not null && _learning is { Stop.IsCancellationRequested: false } learning) learning.Stop.Cancel();
    }

    private sealed class Learning(DiscIdentity disc, int track, CancellationTokenSource stop)
    {
        public DiscIdentity Disc { get; } = disc;
        public int Track { get; } = track;
        public CancellationTokenSource Stop { get; } = stop;
        public double Share { get; set; }
    }

    private sealed class LearningShare(DiscSession session, Learning learning) : IProgress<double>
    {
        void IProgress<double>.Report(double value) => session.Run(() =>
        {
            if (session._learning == learning && value > learning.Share)
            {
                learning.Share = value;
                session.Changed();
            }
        });
    }

    /// <summary>How far learning has got, on the track that is waiting on it.</summary>
    private double? LearningOn(DiscIdentity disc, int? track) =>
        _learning is { } learning && learning.Disc == disc && learning.Track == track ? learning.Share : null;

    // @spec SES-350
    public async Task TakeOutGuessAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        var part = new TrackStretch(startSector, lengthSectors);
        if (Judgeable(disc, trackNumber) is not var (_, item)
            || item.Guesses?.Any(g => g.Stretch == part) != true
            || !_guessing.Add((disc, trackNumber, part)))
        {
            return;
        }

        Changed();
        try
        {
            await _rip.TakeOutGuessAsync(disc, trackNumber, part, cancellationToken);
        }
        finally
        {
            _guessing.Remove((disc, trackNumber, part));
            Changed();
        }
    }

    /// <summary>A placed track of a finished disc that is not being read, checked or read again.</summary>
    private (DiscRecordEntry Entry, DiscItem Item)? Judgeable(DiscIdentity disc, int trackNumber) =>
        _reading?.Identity == disc || _retrying == disc
        || _records.Get(disc) is not { State: DiscState.Finished } entry
        || AudioTrack(entry, trackNumber) is not { State: ItemState.Placed, StillChecking: false, ReadingAgain: null } item
            ? null
            : (entry, item);

    /// <summary>Every section offered for a track: its spots, rebuilt places, stretches to confirm and marked parts.</summary>
    private static IEnumerable<TrackStretch> Listed(DiscItem item) =>
        SectionRatings.Spots(item.FlaggedRegions, item.Rebuilt).Concat(SectionRatings.ToConfirm(item)).Concat(SectionRatings.Marked(item));

    /// <summary>Where a guess may go: flagged regions, stretches to confirm and marked parts.</summary>
    private static IEnumerable<TrackStretch> Guessable(DiscItem item) =>
        item.FlaggedRegions.Select(r => new TrackStretch(r.StartSector, r.LengthSectors))
            .Concat(SectionRatings.ToConfirm(item)).Concat(SectionRatings.Marked(item));

    /// <summary>The parts of a track whose guess is being put in or taken out.</summary>
    private IReadOnlyList<TrackStretch> GuessingOn(DiscIdentity disc, int? track) =>
        _guessing.Where(g => g.Disc == disc && g.Track == track).Select(g => g.Part).ToArray();
}
