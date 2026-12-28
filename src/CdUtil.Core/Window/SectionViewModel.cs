using System.ComponentModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>What a section is made of.</summary>
public enum SectionKind
{
    Spots,
    Rebuilt,
    WholeTrack,

    /// <summary>Stretches agreed on only after re-reading, to be confirmed by ear.</summary>
    ToConfirm,

    /// <summary>A part the person marked to be heard.</summary>
    Marked,

    /// <summary>A whole track with nothing to judge: it is heard, not rated.</summary>
    Song,
}

/// <summary>A divider on a section's bar.</summary>
// @spec UI-322
public sealed class DividerViewModel : ViewModelBase
{
    private readonly SectionViewModel _section;
    private int _sector;

    internal DividerViewModel(SectionViewModel section, int index, int sector)
    {
        _section = section;
        Index = index;
        _sector = sector;
    }

    /// <summary>Which divider of its section it is, from 0.</summary>
    public int Index { get; }

    public int Sector => _sector;

    /// <summary>Where it is, as a share of the bar.</summary>
    public double Position => _section.ShareOf(_sector);

    /// <summary>What it is called where it cannot be seen: "Divider at 2:55".</summary>
    public string Label => $"Divider at {TimeText.Length(Clip.Time(_sector))}";

    internal void MoveTo(int sector)
    {
        _sector = sector;
        Raise(nameof(Sector));
        Raise(nameof(Position));
        Raise(nameof(Label));
    }
}

/// <summary>A time written under a section's bar, and where, as a share of the bar.</summary>
public sealed record BarTime(double Position, string Text);

/// <summary>
/// One section of a finished disc's track: what plays it, how it is rated, and the pieces it is split
/// into. Wherever the section is listed, it is this one object.
/// </summary>
// @spec UI-310, UI-318, UI-319, UI-320, UI-324
public sealed partial class SectionViewModel : RatedStretch
{
    /// <summary>The shortest piece, one second.</summary>
    private const int ShortestPiece = SectorsPerSecond;

    private static readonly int[] TimeSteps = { 1, 2, 5, 10, 20, 30, 60, 120, 300, 600, 1200 };

    private readonly List<PieceViewModel> _known = new();
    private readonly HashSet<ClipViewModel> _heard = new();
    private TrackStretch _stretch;

    /// <summary>What the bar covers: the section, and what is played either side of it.</summary>
    private TrackStretch _shown;

    private IReadOnlyList<TrackStretch> _spots = Array.Empty<TrackStretch>();
    private IReadOnlyList<PieceViewModel> _pieces = Array.Empty<PieceViewModel>();
    private IReadOnlyList<DividerViewModel> _dividers = Array.Empty<DividerViewModel>();
    private IReadOnlyList<ClipMark> _marks = Array.Empty<ClipMark>();
    private IReadOnlyList<BarTime> _times = Array.Empty<BarTime>();
    private ClipViewModel? _asRead;
    private ClipViewModel? _attemptAsRead;
    private IReadOnlyList<AttemptChoice> _attempts = Array.Empty<AttemptChoice>();
    private bool _canGoBack;
    private bool _splitting;
    private bool _dragging;
    private bool _canSplit;
    private int? _playhead;

    internal SectionViewModel(SectionBook book, DiscIdentity disc, int trackNumber, SectionKind kind)
        : base(book, disc, trackNumber) => Kind = kind;

    public SectionKind Kind { get; }

    /// <summary>Whether it is only played.</summary>
    // @spec UI-513
    public bool IsPlain => Kind == SectionKind.Song;

    /// <summary>The section itself, which is what is rated, in sectors within the track.</summary>
    public int StartSector => _stretch.StartSector;
    public int LengthSectors => _stretch.LengthSectors;

    /// <summary>Where on the bar the section starts and ends; what is outside is only heard.</summary>
    // @spec UI-637
    public double SectionStart => ShareOf(_stretch.StartSector);
    public double SectionEnd => ShareOf(_stretch.EndSector);

    /// <summary>How long the bar is, in sectors.</summary>
    internal int ShownSectors => _shown.LengthSectors;

    public override string TimesText => Times(_stretch.StartSector, _stretch.EndSector);

    /// <summary>The section in words: "2:37 – 2:50 · 6 spots".</summary>
    // @spec UI-318
    public string Text => Kind switch
    {
        SectionKind.Rebuilt => $"{TimesText} · rebuilt",
        SectionKind.WholeTrack or SectionKind.Song => $"Whole track · {TimesText}",
        // @spec UI-605
        SectionKind.ToConfirm => $"{TimesText} · {SpotCount(_spots.Count)} to confirm",
        // @spec UI-613
        SectionKind.Marked => $"{TimesText} · marked by you",
        _ => $"{TimesText} · {SpotCount(_spots.Count)}",
    };

    /// <summary>A rebuilt place as it was read; null for any other section, or once that audio is gone.</summary>
    public ClipViewModel? AsRead => _asRead;

    /// <summary>The place an attempt changes in the section, as read; null where none does.</summary>
    public ClipViewModel? AttemptAsRead => _attemptAsRead;

    /// <summary>The attempts that change the section, each to be heard and used. Serves UI-589.</summary>
    public IReadOnlyList<AttemptChoice> Attempts => _attempts;

    public bool HasAttempts => _attempts.Count > 0;

    /// <summary>Whether `Go back to as read` is offered. Serves UI-591.</summary>
    public bool CanGoBack => _canGoBack;

    // @spec UI-591
    public Task GoBackAsync() => _canGoBack ? Book.UseAttemptAsync(Disc, TrackNumber, null) : Task.CompletedTask;

    /// <summary>The spots on the bar, as shares of it.</summary>
    public IReadOnlyList<ClipMark> Marks => _marks;

    /// <summary>The times written under the bar.</summary>
    // @spec UI-325
    public IReadOnlyList<BarTime> BarTimes => _times;

    /// <summary>Whether the split editor is open.</summary>
    public bool IsSplitting => _splitting;

    /// <summary>Whether Split… is offered.</summary>
    public bool CanSplit => _canSplit;

    /// <summary>Whether it is in pieces, each rated by itself.</summary>
    public bool IsSplit => _pieces.Count > 0;

    /// <summary>The pieces; none while the section is whole.</summary>
    public IReadOnlyList<PieceViewModel> Pieces => _pieces;

    public IReadOnlyList<DividerViewModel> Dividers => _dividers;

    /// <summary>Where the section was last played, as a share of the bar; null before it has been.</summary>
    // @spec UI-319
    public double? Playhead => _playhead is { } sector ? ShareOf(sector) : null;

    /// <summary>How far into what is played that is, and how long that is: "0:05 / 0:17".</summary>
    // @spec UI-319
    public string PositionText =>
        $"{TimeText.Length(Window.Clip.Time((_playhead ?? _shown.StartSector) - _shown.StartSector))} / {TimeText.Length(Window.Clip.Time(_shown.LengthSectors))}";

    /// <summary>Whether Split at playhead can be pressed.</summary>
    public bool CanSplitAtPlayhead => _canSplit && _playhead is { } sector && HasRoom(sector);

    /// <summary>What is rated by itself here: the pieces, or the section where it is whole.</summary>
    internal IReadOnlyList<RatedStretch> Rated => IsSplit ? _pieces : new RatedStretch[] { this };

    /// <summary>Its spots alone, so that a rating of it does not say anything of the audio either side.</summary>
    internal override TrackStretch Recorded => _spots.Count == 0
        ? _stretch
        : new TrackStretch(_spots.Min(s => s.StartSector), _spots.Max(s => s.EndSector) - _spots.Min(s => s.StartSector));

    /// <summary>Where the section was last played, in sectors within the track; null before it has been.</summary>
    internal int? PlayheadSector => _playhead;

    internal bool HasSpot(int startSector) => _spots.Any(s => s.StartSector == startSector);

    /// <summary>Split…</summary>
    // @spec UI-320
    public void OpenSplit()
    {
        if (_canSplit)
        {
            Set(ref _splitting, true, nameof(IsSplitting));
        }
    }

    /// <summary>Done.</summary>
    // @spec UI-320
    public void CloseSplit() => Set(ref _splitting, false, nameof(IsSplitting));

    /// <summary>Split at playhead.</summary>
    // @spec UI-321
    public Task SplitAtPlayheadAsync() => _playhead is { } sector ? AddDividerAsync(sector) : Task.CompletedTask;

    /// <summary>The bar was double-clicked at this share of it.</summary>
    // @spec UI-321
    public Task SplitAtAsync(double position) => AddDividerAsync(SectorAt(position));

    private Task AddDividerAsync(int sector) =>
        _canSplit && HasRoom(sector) ? DivideAsync(Sectors().Append(sector).Order()) : Task.CompletedTask;

    /// <summary>A divider is being dragged over this share of the bar; nothing is recorded yet.</summary>
    // @spec UI-322
    public void DragDivider(DividerViewModel divider, double position)
    {
        if (!_canSplit || !_dividers.Contains(divider))
        {
            return;
        }

        var edges = Edges();
        var least = edges[divider.Index] + ShortestPiece;
        var most = edges[divider.Index + 2] - ShortestPiece;
        if (least > most)
        {
            return;
        }

        _dragging = true;
        divider.MoveTo(Math.Clamp(SectorAt(position), least, most));
        Reshape();
    }

    /// <summary>The divider was let go.</summary>
    // @spec UI-322
    public Task DropDividerAsync()
    {
        if (!_dragging)
        {
            return Task.CompletedTask;
        }

        _dragging = false;
        return DivideAsync(Sectors());
    }

    // @spec UI-323
    internal Task JoinWithNextAsync(PieceViewModel piece) =>
        _canSplit && piece.CanJoinWithNext && _pieces.Contains(piece)
            ? DivideAsync(Sectors().Where((_, i) => i != piece.Index))
            : Task.CompletedTask;

    private Task DivideAsync(IEnumerable<int> dividers) => Book.SplitAsync(this, dividers.ToArray());

    internal double ShareOf(int sector) => (double)(sector - _shown.StartSector) / Math.Max(1, _shown.LengthSectors);

    private int SectorAt(double position) =>
        _shown.StartSector + (int)Math.Round(Math.Clamp(position, 0, 1) * _shown.LengthSectors);

    private IEnumerable<int> Sectors() => _dividers.Select(d => d.Sector);

    private int[] Edges() => Sectors().Prepend(_stretch.StartSector).Append(_stretch.EndSector).ToArray();

    private bool HasRoom(int sector) => Edges().All(e => Math.Abs(e - sector) >= ShortestPiece)
        && sector > _stretch.StartSector && sector < _stretch.EndSector;

    // @spec UI-589, UI-590, UI-591
    private void TakeAttempts(ItemView item, bool canRate)
    {
        var (asRead, found) = Book.AttemptClips(Disc, item, _stretch);
        var attempts = found
            .Select(f => new AttemptChoice(Book, Disc, TrackNumber, f.Attempt.Number, f.Clip,
                isChosen: item.ChosenAttempt == f.Attempt.Number, canUse: canRate && item.ChosenAttempt != f.Attempt.Number))
            .ToList();
        Set(ref _attemptAsRead, asRead, nameof(AttemptAsRead));
        if (!_attempts.SequenceEqual(attempts))
        {
            _attempts = attempts;
            Raise(nameof(Attempts));
            Raise(nameof(HasAttempts));
        }

        Set(ref _canGoBack, canRate && attempts.Count > 0 && item.ChosenAttempt is not null, nameof(CanGoBack));
    }

    /// <summary>Takes what is now known of the section. A divider being dragged stays under the pointer.</summary>
    internal void Take(
        TrackStretch stretch, IReadOnlyList<TrackStretch> spots, ClipViewModel clip, ClipViewModel? asRead,
        ItemView item, bool canRate)
    {
        // A split was recorded with the stretch it divides, which is then what the bar shows.
        var split = item.Splits?.FirstOrDefault(s => spots.Count > 0
            ? spots.All(s.Stretch.Holds)
            : s.Stretch == stretch);
        stretch = split?.Stretch ?? stretch;
        var from = Math.Min(stretch.StartSector, clip.Heard.StartSector);
        var shown = new TrackStretch(from, Math.Max(stretch.EndSector, clip.Heard.EndSector) - from);
        if (_stretch != stretch || _shown != shown || !_spots.SequenceEqual(spots))
        {
            _stretch = stretch;
            _shown = shown;
            _spots = spots;
            _times = TimesUnder();
            foreach (var name in new[] { nameof(StartSector), nameof(LengthSectors), nameof(TimesText), nameof(Text), nameof(PlayLabel), nameof(BarTimes), nameof(PositionText), nameof(Playhead), nameof(SectionStart), nameof(SectionEnd) })
            {
                Raise(name);
            }
        }

        // Each mark takes the colour of what was said of the sectors under it. @spec UI-532
        var marks = spots.SelectMany(s => SectionRatings.Cut(s, item.Heard, item.SoundsFine))
            .Select(p => new ClipMark(ShareOf(p.Stretch.StartSector), (double)p.Stretch.LengthSectors / shown.LengthSectors, p.Rating))
            .ToArray();
        if (!_marks.SequenceEqual(marks))
        {
            _marks = marks;
            Raise(nameof(Marks));
        }

        TakeClip(clip);
        Set(ref _asRead, asRead, nameof(AsRead));
        TakeAttempts(item, canRate);
        TakeGuess(item, canRate);

        var could = CanSplitAtPlayhead;
        Set(ref _canSplit, canRate && stretch.LengthSectors >= 2 * ShortestPiece, nameof(CanSplit));
        if (!_canSplit)
        {
            _dragging = false;
            CloseSplit();
        }

        var dividers = split?.Dividers ?? Array.Empty<int>();
        if (!_dragging || dividers.Count != _dividers.Count)
        {
            _dragging = false;
            TakeDividers(dividers);
        }

        TakeSaid(
            IsSplit ? null : SectionRatings.Of(stretch, spots, item.Heard),
            canRate && !IsSplit);

        var recorded = split?.Pieces() ?? Array.Empty<TrackStretch>();
        for (var i = 0; i < _pieces.Count; i++)
        {
            var piece = recorded[i];
            _pieces[i].Take(
                Book.PieceClip(Disc, item, piece, spots.Where(piece.Overlaps)),
                item.Heard?.FirstOrDefault(h => h.Holds(piece.StartSector, piece.LengthSectors)),
                canRate,
                canRate && i + 1 < _pieces.Count);
        }

        Listen();
        TakePiecesText();
        if (could != CanSplitAtPlayhead)
        {
            Raise(nameof(CanSplitAtPlayhead));
        }
    }

    private void TakeDividers(IReadOnlyList<int> dividers)
    {
        if (dividers.Count != _dividers.Count)
        {
            _dividers = dividers.Select((d, i) => i < _dividers.Count ? _dividers[i] : new DividerViewModel(this, i, d)).ToArray();
            var pieces = dividers.Count == 0 ? 0 : dividers.Count + 1;
            while (_known.Count < pieces)
            {
                _known.Add(new PieceViewModel(Book, this, _known.Count));
            }

            _pieces = _known.Take(pieces).ToArray();
            Place();
            Raise(nameof(Dividers));
            Raise(nameof(Pieces));
            Raise(nameof(IsSplit));
        }
        else
        {
            Place();
        }

        void Place()
        {
            for (var i = 0; i < dividers.Count; i++)
            {
                if (_dividers[i].Sector != dividers[i])
                {
                    _dividers[i].MoveTo(dividers[i]);
                }
            }

            Reshape();
        }
    }

    private void Reshape()
    {
        var edges = Edges();
        for (var i = 0; i < _pieces.Count; i++)
        {
            _pieces[i].Reshape(new TrackStretch(edges[i], edges[i + 1] - edges[i]), _spots);
        }

        Raise(nameof(CanSplitAtPlayhead));
    }

    // @spec UI-325
    private IReadOnlyList<BarTime> TimesUnder()
    {
        var seconds = (double)_shown.LengthSectors / SectorsPerSecond;
        var step = TimeSteps.FirstOrDefault(s => seconds / s <= 5, 3600) * SectorsPerSecond;
        var times = new List<BarTime> { new(0, TimeText.Length(Window.Clip.Time(_shown.StartSector))) };
        for (var at = (_shown.StartSector / step + 1) * step; at < _shown.EndSector; at += step)
        {
            // One right beside the start would be written over it.
            if (ShareOf(at) >= 0.08)
            {
                times.Add(new BarTime(ShareOf(at), TimeText.Length(Window.Clip.Time(at))));
            }
        }

        return times;
    }

    /// <summary>Follows the playing of everything that is heard of the section.</summary>
    private void Listen()
    {
        var now = _pieces.Select(p => p.Clip).Append(Clip).Concat(_asRead is null ? Array.Empty<ClipViewModel>() : new[] { _asRead }).ToHashSet();
        foreach (var clip in _heard.Except(now).ToArray())
        {
            // One still playing is followed to its end.
            if (!clip.IsPlaying)
            {
                clip.PropertyChanged -= OnClipChanged;
                _heard.Remove(clip);
            }
        }

        foreach (var clip in now.Where(_heard.Add))
        {
            clip.PropertyChanged += OnClipChanged;
        }
    }

    // @spec UI-319
    private void OnClipChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClipViewModel.IsPlaying))
        {
            TakePlaying();
        }

        // Stopping puts the clip back to its start; the place it had reached is kept.
        if (_scrubbing || sender is not ClipViewModel { IsPlaying: true } clip
            || e.PropertyName is not (nameof(ClipViewModel.Progress) or nameof(ClipViewModel.IsPlaying)))
        {
            return;
        }

        // Audio kept as it was read starts where the rebuilt clip does.
        var heard = (clip == _asRead ? Clip : clip).Heard;
        var sector = heard.StartSector + (int)(clip.Progress * heard.LengthSectors);
        MovePlayhead(sector);
    }
}

/// <summary>An attempt a section offers: its clip, whether it is the one chosen, and whether it can be used. Serves UI-589..580.</summary>
public sealed class AttemptChoice : IEquatable<AttemptChoice>
{
    private readonly SectionBook _book;
    private readonly DiscIdentity _disc;
    private readonly int _track;

    internal AttemptChoice(SectionBook book, DiscIdentity disc, int track, int number, ClipViewModel clip, bool isChosen, bool canUse)
    {
        (_book, _disc, _track) = (book, disc, track);
        (Number, Clip, IsChosen, CanUse) = (number, clip, isChosen, canUse);
    }

    public int Number { get; }
    public ClipViewModel Clip { get; }
    public bool IsChosen { get; }
    public bool CanUse { get; }

    /// <summary>`Chosen by ear` beside the chosen attempt; null beside any other.</summary>
    public string? ChosenText => IsChosen ? "Chosen by ear" : null;

    // @spec UI-590
    public Task UseAsync() => CanUse ? _book.UseAttemptAsync(_disc, _track, Number) : Task.CompletedTask;

    public bool Equals(AttemptChoice? other) => other is not null
        && other.Number == Number && other.Clip == Clip && other.IsChosen == IsChosen && other.CanUse == CanUse;

    public override bool Equals(object? obj) => Equals(obj as AttemptChoice);
    public override int GetHashCode() => HashCode.Combine(Number, Clip, IsChosen, CanUse);
}
