using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The sections of finished discs' tracks. A section is the same object every time it is asked for,
/// so an open split editor stays open while the lists are brought up to date.
/// </summary>
internal sealed class SectionBook
{
    private readonly ClipPlayback _playback;
    private readonly Dictionary<(DiscIdentity, int, SectionKind, int, int), SectionViewModel> _sections = new();
    private readonly Dictionary<(DiscIdentity, int), (string Album, IReadOnlyList<SectionViewModel> Sections)> _tracks = new();

    public SectionBook(ClipPlayback playback) => _playback = playback;

    /// <summary>What ratings are told to; nothing is recorded while it is not set.</summary>
    public ISession? Session { get; set; }

    /// <summary>The disc being read, whose sections cannot be rated.</summary>
    public DiscIdentity? BeingRead { get; set; }

    /// <summary>A rating settled a track: what to say, and what takes the rating back.</summary>
    public event Action<string, Func<Task>>? Settled;

    /// <summary>
    /// Whether a track of a finished disc has something to rate, so that its ratings settle it and
    /// no Sounds fine is offered for it.
    /// </summary>
    // @spec UI-537
    public static bool HasSomethingToRate(ItemView item) =>
        item is { TrackNumber: not null, StillChecking: false, Audio.Files.Count: > 0 }
        && (item.State == ItemDisplayState.Flagged || RipWords.IsPlaced(item.State))
        && (item.FlaggedRegions.Count > 0 || item.Rebuilt is { Places.Count: > 0 }
            || item.Verdict is { Kind: TrackVerdictKind.Differs });

    private readonly Dictionary<(DiscIdentity, int), TrackFold> _folds = new();

    /// <summary>What has been opened and shown of a track, the same wherever the track is listed.</summary>
    // @spec UI-634
    public TrackFold FoldFor(DiscIdentity disc, int track, IReadOnlyList<SectionViewModel> sections)
    {
        if (!_folds.TryGetValue((disc, track), out var fold))
        {
            fold = _folds[(disc, track)] = new TrackFold();
        }

        fold.Take(sections);
        return fold;
    }

    /// <summary>The sections of a track of a finished disc, in the order they are in it.</summary>
    // @spec UI-310, UI-313, UI-326
    public IReadOnlyList<SectionViewModel> SectionsFor(DiscIdentity disc, string name, ItemView item)
    {
        if (item is not { TrackNumber: { } track, Audio: { } audio }
            || !(item.State == ItemDisplayState.Flagged || RipWords.IsPlaced(item.State)))
        {
            return Array.Empty<SectionViewModel>();
        }

        var spots = SectionRatings.Spots(item.FlaggedRegions, item.Rebuilt);
        if (spots.Count == 0 && item.ToConfirm.Count == 0 && item.MarkedParts.Count == 0 && item.Verdict is not { Kind: TrackVerdictKind.Differs })
        {
            return Array.Empty<SectionViewModel>();
        }

        var canRate = !item.StillChecking && audio.Files.Count > 0 && BeingRead != disc;
        var clips = spots.Count > 0
            ? _playback.ClipsFor(disc, item, item.FlaggedRegions.Select(r => new ClipSpot(r.StartSector, r.LengthSectors)))
            : item.ToConfirm.Count > 0 || item.Verdict is not { Kind: TrackVerdictKind.Differs } ? Array.Empty<ClipViewModel>()
            : _playback.WholeTrack(disc, item);
        var found = new List<(ClipViewModel Clip, ClipViewModel? AsRead, SectionKind Kind, TrackStretch[] Spots, TrackStretch Core)>();
        ClipViewModel? asRead = null;
        foreach (var clip in clips)
        {
            if (clip.Label == "As read")
            {
                asRead = clip;
                continue;
            }

            var kind = spots.Count == 0 ? SectionKind.WholeTrack : clip.Label is null ? SectionKind.Spots : SectionKind.Rebuilt;
            var held = clip.Spots.Select(s => new TrackStretch(s.StartSector, s.LengthSectors)).ToArray();
            var start = held.Length == 0 ? 0 : held.Min(s => s.StartSector);
            var core = held.Length == 0 ? clip.Heard : new TrackStretch(start, held.Max(s => s.EndSector) - start);
            found.Add((clip, asRead, kind, held, core));
            asRead = null;
        }

        var plain = item with { Rebuilt = null, AsReadFiles = Array.Empty<string>() };

        // Each part the person marked is heard by itself.
        // @spec UI-613
        foreach (var part in item.MarkedParts)
        {
            var clip = _playback.ClipsFor(disc, plain, new[] { new ClipSpot(part.StartSector, part.LengthSectors) })[0];
            found.Add((clip, null, SectionKind.Marked, new[] { part }, part));
        }

        // A stretch to confirm that lies among a section's spots belongs to that section. The others make
        // sections of their own, grouped only as far as the next section, so that none runs over another.
        // @spec UI-605, UI-638
        found = found.OrderBy(f => f.Core.StartSector).ToList();
        var between = new List<TrackStretch>();
        foreach (var stretch in item.ToConfirm)
        {
            var at = found.FindIndex(f => f.Core.Overlaps(stretch));
            if (at < 0)
            {
                between.Add(stretch);
            }
            else
            {
                found[at] = found[at] with { Spots = found[at].Spots.Append(stretch).OrderBy(s => s.StartSector).ToArray() };
            }
        }

        var gaps = between.GroupBy(s => found.Count(f => f.Core.StartSector <= s.StartSector)).ToArray();
        foreach (var clip in gaps.SelectMany(g => _playback.ClipsFor(disc, plain, g.Select(s => new ClipSpot(s.StartSector, s.LengthSectors)))))
        {
            var held = clip.Spots.Select(s => new TrackStretch(s.StartSector, s.LengthSectors)).ToArray();
            var start = held.Min(s => s.StartSector);
            found.Add((clip, null, SectionKind.ToConfirm, held, new TrackStretch(start, held.Max(s => s.EndSector) - start)));
        }

        found = found.OrderBy(f => f.Core.StartSector).ToList();
        var sections = new List<SectionViewModel>();
        for (var i = 0; i < found.Count; i++)
        {
            var (clip, before, kind, held, core) = found[i];
            // Half way to the neighbours at most, so that no two sections share a sector.
            var from = i == 0 ? clip.Heard.StartSector
                : Math.Min(core.StartSector, Math.Max(clip.Heard.StartSector, (found[i - 1].Core.EndSector + core.StartSector) / 2));
            var to = i + 1 == found.Count ? clip.Heard.EndSector
                : Math.Max(core.EndSector, Math.Min(clip.Heard.EndSector, (core.EndSector + found[i + 1].Core.StartSector) / 2));
            var key = (disc, track, kind, core.StartSector, core.LengthSectors);
            if (!_sections.TryGetValue(key, out var section))
            {
                _sections[key] = section = new SectionViewModel(this, disc, track, kind);
            }

            section.Take(new TrackStretch(from, to - from), held, clip, before, item, canRate);
            sections.Add(section);
        }

        _tracks[(disc, track)] = (CardName.Of(name).Title, sections);
        return sections;
    }

    /// <summary>What plays the whole of a saved track that has no section; null where there is nothing to play.</summary>
    // @spec UI-513
    public SectionViewModel? PlayerFor(DiscIdentity disc, ItemView item)
    {
        if (item is not { TrackNumber: { } track, Audio: { } audio }
            || !(item.State == ItemDisplayState.Flagged || RipWords.IsPlaced(item.State)))
        {
            return null;
        }

        var key = (disc, track, SectionKind.Song, 0, audio.LengthSectors);
        if (!_sections.TryGetValue(key, out var player))
        {
            _sections[key] = player = new SectionViewModel(this, disc, track, SectionKind.Song);
        }

        player.Take(
            new TrackStretch(0, audio.LengthSectors), Array.Empty<TrackStretch>(), _playback.WholeTrack(disc, item)[0], null,
            item with { Splits = null, Heard = null }, canRate: false);
        return player;
    }

    internal (ClipViewModel? AsRead, IReadOnlyList<(AttemptView Attempt, ClipViewModel Clip)> Attempts) AttemptClips(
        DiscIdentity disc, ItemView item, TrackStretch stretch) => _playback.AttemptClips(disc, item, stretch);

    /// <summary>Has an attempt put into a track, or with none the track put back as read.</summary>
    // @spec UI-590, UI-591
    public Task UseAttemptAsync(DiscIdentity disc, int track, int? attempt) =>
        Session?.UseAttemptAsync(disc, track, attempt, CancellationToken.None) ?? Task.CompletedTask;

    public ClipViewModel PieceClip(DiscIdentity disc, ItemView item, TrackStretch piece, IEnumerable<TrackStretch> spots) =>
        _playback.Piece(disc, item, piece, spots.Select(s => new ClipSpot(s.StartSector, s.LengthSectors)).ToArray());

    // @spec UI-311, UI-316
    public async Task RateAsync(RatedStretch stretch, int rating)
    {
        if (!stretch.CanRate || rating is < 1 or > 5 || stretch.Rating == rating)
        {
            return;
        }

        var (disc, track, at, before) = (stretch.Disc, stretch.TrackNumber, stretch.Recorded, stretch.Said);
        if (rating <= 2 && _tracks.TryGetValue((disc, track), out var known)
            && known.Sections.SelectMany(s => s.Rated).All(r => r == stretch || r.Rating <= 2))
        {
            Settled?.Invoke(
                $"{known.Album}, track {track}, {stretch.TimesText} rated {rating} · {RatingLevel.NameOf(rating)}",
                () => SayAsync(disc, track, at, before));
        }

        await SayAsync(disc, track, at, HeardSection.Rated(at.StartSector, at.LengthSectors, rating));
    }

    /// <summary>Has a rating recorded, or what was said without one; null takes back what was said.</summary>
    public Task SayAsync(DiscIdentity disc, int track, TrackStretch at, HeardSection? said) =>
        Session is not { } session ? Task.CompletedTask
        : said is { Rating: null }
            ? session.HearSectionAsync(disc, track, at.StartSector, at.LengthSectors, false, CancellationToken.None)
            : session.RateSectionAsync(disc, track, at.StartSector, at.LengthSectors, said?.Rating, CancellationToken.None);

    // @spec UI-606, UI-608, UI-630
    public Task<int?> GuessAsync(SectionViewModel section, GuessKind kind) =>
        Session?.GuessAsync(section.Disc, section.TrackNumber, section.Recorded.StartSector, section.Recorded.LengthSectors, kind, CancellationToken.None)
        ?? Task.FromResult<int?>(null);

    // @spec UI-606
    public Task TakeOutGuessAsync(SectionViewModel section) =>
        Session?.TakeOutGuessAsync(section.Disc, section.TrackNumber, section.Recorded.StartSector, section.Recorded.LengthSectors, CancellationToken.None)
        ?? Task.CompletedTask;

    // @spec UI-631
    public Task StopLearningAsync(DiscIdentity disc) => Session?.StopLearningAsync(disc, CancellationToken.None) ?? Task.CompletedTask;

    // @spec UI-613
    public Task RemovePartAsync(SectionViewModel section) =>
        Session?.RemovePartAsync(section.Disc, section.TrackNumber, section.Recorded.StartSector, section.Recorded.LengthSectors, CancellationToken.None)
        ?? Task.CompletedTask;

    // @spec UI-612
    public Task MarkPartAsync(DiscIdentity disc, int track, TrackStretch part) =>
        Session?.MarkPartAsync(disc, track, part.StartSector, part.LengthSectors, CancellationToken.None) ?? Task.CompletedTask;

    internal ClipViewModel GuessAsReadClip(DiscIdentity disc, ItemView item, GuessView guess) => _playback.GuessAsRead(disc, item, guess);

    private readonly Dictionary<(DiscIdentity, int), MarkEditorViewModel> _markers = new();

    /// <summary>The mark editor of a track whose parts may be marked; null for any other.</summary>
    // @spec UI-610
    public MarkEditorViewModel? MarkerFor(DiscIdentity disc, ItemView item, IReadOnlyList<SectionViewModel> sections)
    {
        if (item is not { TrackNumber: { } track, Audio: { } audio, State: var state }
            || !RipWords.IsPlaced(state) && state != ItemDisplayState.Flagged
            || item.Verdict is { Kind: TrackVerdictKind.Matches }
            || item.StillChecking || audio.Files.Count == 0 || BeingRead == disc)
        {
            if (item.TrackNumber is { } gone && _markers.TryGetValue((disc, gone), out var stale)) stale.Close();
            return null;
        }

        if (!_markers.TryGetValue((disc, track), out var marker))
        {
            _markers[(disc, track)] = marker = new MarkEditorViewModel(this, disc, track);
        }

        marker.Take(audio.LengthSectors, sections.Where(s => s.Kind != SectionKind.WholeTrack).Select(s => s.Recorded).ToArray(), PlayerFor(disc, item));
        return marker;
    }

    public Task SplitAsync(SectionViewModel section, IReadOnlyList<int> dividers) =>
        Session?.SplitSectionAsync(
            section.Disc, section.TrackNumber, section.StartSector, section.LengthSectors, dividers, CancellationToken.None)
        ?? Task.CompletedTask;
}
