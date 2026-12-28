using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

// What a section plays: as read, or a best guess put in. Serves UI-606..609, UI-613.
public sealed partial class SectionViewModel
{
    private const string Working = "Putting in the guess…";
    private const string NothingToLearn = "Nothing to learn from: no song on this CD matched other rips";
    private const string NothingFound = "Nothing here stands out to change";

    private bool _offersUse;
    private bool _guessInUse;
    private GuessKind? _kindInUse;
    private bool _canAiGuess;
    private double? _learning;
    private bool _guessBusy;
    private bool _nothingFound;
    private bool _canRemove;
    private ClipViewModel? _guessAsRead;

    /// <summary>Whether the Use row is offered.</summary>
    // @spec UI-606
    public bool OffersUse => _offersUse;

    /// <summary>Whether a best guess is in the track for the section.</summary>
    public bool GuessInUse => _guessInUse;

    /// <summary>Whether the guess in is a best guess.</summary>
    public bool BestGuessInUse => _kindInUse == GuessKind.Best;

    /// <summary>Whether the guess in is an AI guess.</summary>
    // @spec UI-630
    public bool AiGuessInUse => _kindInUse == GuessKind.Ai;

    /// <summary>Whether AI guess can be pressed: its disc has a song to learn from.</summary>
    // @spec UI-630
    public bool CanAiGuess => _canAiGuess;

    /// <summary>Why AI guess cannot be pressed; null where it can.</summary>
    public string? AiGuessNote => _offersUse && !_canAiGuess ? NothingToLearn : null;

    /// <summary>How far learning the CD's sound has got, while this section waits on it; null otherwise.</summary>
    // @spec UI-631
    public string? LearningText => _learning is { } share ? $"Learning this CD's sound… {(int)Math.Round(share * 100)}%" : null;

    /// <summary>Whether the section plays as it was read.</summary>
    public bool AsReadInUse => !_guessInUse;

    /// <summary>The section as read while a guess is in, to compare by ear.</summary>
    // @spec UI-607
    public ClipViewModel? GuessAsRead => _guessAsRead;

    /// <summary>What the Use row says of a guess under way, or of one that found nothing; null otherwise.</summary>
    // @spec UI-608
    public string? GuessStatus => _learning is not null ? null : _guessBusy ? Working : _nothingFound ? NothingFound : null;

    /// <summary>The quiet line under the Use row.</summary>
    // @spec UI-609
    public string GuessNote => "A guess only changes this part. The song keeps its label.";

    /// <summary>Whether Remove is offered: a part the person marked, while it can be rated.</summary>
    // @spec UI-613
    public bool CanRemove => _canRemove;

    /// <summary>Best guess.</summary>
    // @spec UI-606, UI-608
    public Task UseGuessAsync() => GuessAsync(GuessKind.Best);

    /// <summary>AI guess.</summary>
    // @spec UI-630
    public Task UseAiGuessAsync() => _canAiGuess ? GuessAsync(GuessKind.Ai) : Task.CompletedTask;

    /// <summary>Stop, while the CD's sound is learnt.</summary>
    // @spec UI-631
    public Task StopLearningAsync() => _learning is null ? Task.CompletedTask : Book.StopLearningAsync(Disc);

    private async Task GuessAsync(GuessKind kind)
    {
        if (!_offersUse || _kindInUse == kind || _guessBusy)
        {
            return;
        }

        SetNothingFound(false);
        var changed = await Book.GuessAsync(this, kind);
        SetNothingFound(changed == 0);
    }

    /// <summary>As read.</summary>
    // @spec UI-606
    public Task UseAsReadAsync() =>
        _offersUse && _guessInUse && !_guessBusy ? Book.TakeOutGuessAsync(this) : Task.CompletedTask;

    // @spec UI-613
    public Task RemoveAsync() => _canRemove ? Book.RemovePartAsync(this) : Task.CompletedTask;

    private void SetNothingFound(bool found)
    {
        if (_nothingFound != found)
        {
            _nothingFound = found;
            Raise(nameof(GuessStatus));
        }
    }

    private void TakeGuess(ItemView item, bool canRate)
    {
        var part = Recorded;
        var guess = item.Guesses.FirstOrDefault(g => g.Part.Overlaps(part));
        var guessable = Kind is SectionKind.Spots or SectionKind.ToConfirm or SectionKind.Marked
            && item.Verdict is not { Kind: TrackVerdictKind.Matches }
            && !(item.Rebuilt?.Places ?? Array.Empty<RecoveredRegion>()).Any(p => part.Overlaps(new TrackStretch(p.StartSector, p.LengthSectors)));
        Set(ref _offersUse, guessable && canRate && item.ChosenAttempt is null, nameof(OffersUse));
        if (_guessInUse != guess is not null)
        {
            _guessInUse = guess is not null;
            Raise(nameof(GuessInUse));
            Raise(nameof(AsReadInUse));
        }

        if (_kindInUse != guess?.Kind)
        {
            _kindInUse = guess?.Kind;
            Raise(nameof(BestGuessInUse));
            Raise(nameof(AiGuessInUse));
        }

        Set(ref _canAiGuess, item.SongsToLearnFrom > 0, nameof(CanAiGuess));
        Raise(nameof(AiGuessNote));
        var learning = item.Learning is not null && item.Guessing.Any(part.Overlaps) ? item.Learning : null;
        if (_learning != learning)
        {
            _learning = learning;
            Raise(nameof(LearningText));
            Raise(nameof(GuessStatus));
        }

        Set(ref _guessAsRead, guess is null ? null : Book.GuessAsReadClip(Disc, item, guess), nameof(GuessAsRead));
        var busy = item.Guessing.Any(part.Overlaps);
        if (_guessBusy != busy)
        {
            _guessBusy = busy;
            Raise(nameof(GuessStatus));
        }

        Set(ref _canRemove, Kind == SectionKind.Marked && canRate, nameof(CanRemove));
    }
}

/// <summary>Where the person marks a part of a track to be heard: the whole track as one bar, and a stretch on it.</summary>
// @spec UI-610, UI-611, UI-612
public sealed class MarkEditorViewModel : ViewModelBase
{
    private const int FirstLength = 3 * 75;
    private const int Shortest = 8;

    private readonly SectionBook _book;
    private int _length = 1;
    private int _start;
    private int _end;
    private bool _open;
    private IReadOnlyList<TrackStretch> _listed = Array.Empty<TrackStretch>();
    private IReadOnlyList<ClipMark> _shaded = Array.Empty<ClipMark>();
    private SectionViewModel? _player;

    internal MarkEditorViewModel(SectionBook book, DiscIdentity disc, int track)
    {
        _book = book;
        Disc = disc;
        TrackNumber = track;
    }

    public DiscIdentity Disc { get; }
    public int TrackNumber { get; }

    public bool IsOpen => _open;

    /// <summary>What plays the whole track, to find the part by ear.</summary>
    public SectionViewModel? Player => _player;

    public int StartSector => _start;
    public int EndSector => _end;

    /// <summary>The stretch as shares of the bar.</summary>
    public double StartShare => (double)_start / _length;
    public double LengthShare => (double)(_end - _start) / _length;
    public double EndShare => (double)_end / _length;

    /// <summary>The sections already listed, shaded on the bar.</summary>
    public IReadOnlyList<ClipMark> Shaded => _shaded;

    // @spec UI-611
    public string TimesText => $"{Tenths(_start)} – {Tenths(_end)}";

    public bool CanMark => WhyNot is null;

    // @spec UI-612
    public string? WhyNot => _listed.Any(new TrackStretch(_start, _end - _start).Overlaps) ? "Overlaps a part already listed" : null;

    /// <summary>Mark a part…</summary>
    // @spec UI-610, UI-611
    public void Open()
    {
        var from = _player?.PlayheadSector ?? 0;
        _start = Math.Clamp(from, 0, Math.Max(0, _length - Shortest));
        _end = Math.Min(_length, _start + FirstLength);
        Set(ref _open, true, nameof(IsOpen));
        RaiseStretch();
    }

    // @spec UI-612
    public void Close() => Set(ref _open, false, nameof(IsOpen));

    /// <summary>The stretch's start was dragged to this share of the bar.</summary>
    public void DragStart(double share)
    {
        _start = Math.Clamp(SectorAt(share), 0, _end - Shortest);
        RaiseStretch();
    }

    /// <summary>The stretch's end was dragged to this share of the bar.</summary>
    public void DragEnd(double share)
    {
        _end = Math.Clamp(SectorAt(share), _start + Shortest, _length);
        RaiseStretch();
    }

    /// <summary>Mark.</summary>
    // @spec UI-612
    public async Task MarkAsync()
    {
        if (!_open || !CanMark)
        {
            return;
        }

        var part = new TrackStretch(_start, _end - _start);
        Close();
        await _book.MarkPartAsync(Disc, TrackNumber, part);
    }

    internal void Take(int length, IReadOnlyList<TrackStretch> listed, SectionViewModel? player)
    {
        _length = Math.Max(Shortest + 1, length);
        _listed = listed;
        var shaded = listed.Select(s => new ClipMark((double)s.StartSector / _length, (double)s.LengthSectors / _length, null)).ToArray();
        if (!_shaded.SequenceEqual(shaded))
        {
            _shaded = shaded;
            Raise(nameof(Shaded));
        }

        Set(ref _player, player, nameof(Player));
        _end = Math.Min(_end, _length);
        _start = Math.Min(_start, Math.Max(0, _end - Shortest));
        RaiseStretch();
    }

    private int SectorAt(double share) => (int)Math.Round(Math.Clamp(share, 0, 1) * _length);

    private void RaiseStretch()
    {
        foreach (var name in new[] { nameof(StartSector), nameof(EndSector), nameof(StartShare), nameof(LengthShare), nameof(EndShare), nameof(TimesText), nameof(CanMark), nameof(WhyNot) })
        {
            Raise(name);
        }
    }

    private static string Tenths(int sector)
    {
        var tenths = (int)Math.Round(sector / 7.5);
        return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
    }
}
