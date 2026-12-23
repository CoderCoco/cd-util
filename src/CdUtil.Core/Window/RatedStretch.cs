using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A stretch of a track that is heard and rated by itself: a whole section, or a piece of one.</summary>
// @spec UI-311, UI-312, UI-313
public abstract class RatedStretch : ViewModelBase
{
    private protected const int SectorsPerSecond = 75;

    private readonly SectionBook _book;
    private ClipViewModel? _clip;
    private bool _canRate;
    private HeardSection? _said;
    private IReadOnlyList<RatingChoice> _choices = ChoicesOf(null);

    private protected RatedStretch(SectionBook book, DiscIdentity disc, int trackNumber)
    {
        _book = book;
        Disc = disc;
        TrackNumber = trackNumber;
    }

    public DiscIdentity Disc { get; }
    public int TrackNumber { get; }

    private protected SectionBook Book => _book;

    /// <summary>What plays it.</summary>
    public ClipViewModel Clip => _clip!;

    /// <summary>Its times: "2:51 – 2:55".</summary>
    public abstract string TimesText { get; }

    /// <summary>What a rating of it is recorded against.</summary>
    internal abstract TrackStretch Recorded { get; }

    /// <summary>Whether the rating buttons can be pressed.</summary>
    public bool CanRate => _canRate;

    /// <summary>The rating chosen, from 1 to 5; null where there is none.</summary>
    public int? Rating => _said?.Rating;

    /// <summary>Whether it was said to be not fine without a rating.</summary>
    public bool IsNotFine => _said is { Rating: null };

    /// <summary>The name of the rating, or "Not fine"; null while nothing has been said.</summary>
    public string? RatingText => _said is null ? null : _said.Rating is { } rating ? RatingLevel.NameOf(rating) : "Not fine";

    /// <summary>The colour of what was said; plain while nothing has been.</summary>
    // @spec UI-459
    public CardTone Tone => _said is null ? CardTone.Plain
        : _said.Rating is { } rating ? RatingLevel.All[rating - 1].Tone
        : CardTone.Attention;

    /// <summary>Whether there is a rating to take back.</summary>
    public bool CanUndo => _canRate && _said is not null;

    /// <summary>The five rating buttons.</summary>
    public IReadOnlyList<RatingChoice> Choices => _choices;

    internal HeardSection? Said => _said;

    /// <summary>A rating button was pressed; the one already chosen changes nothing.</summary>
    public Task RateAsync(int rating) => _book.RateAsync(this, rating);

    /// <summary>Undo, beside the rating.</summary>
    public Task UndoAsync() => CanUndo ? _book.SayAsync(Disc, TrackNumber, Recorded, null) : Task.CompletedTask;

    private protected void TakeClip(ClipViewModel clip) => Set(ref _clip, clip, nameof(Clip));

    private protected void TakeSaid(HeardSection? said, bool canRate)
    {
        var changed = _said?.Rating != said?.Rating || _said is null != said is null;
        var couldUndo = CanUndo;
        _said = said;
        Set(ref _canRate, canRate, nameof(CanRate));
        if (changed)
        {
            _choices = ChoicesOf(said?.Rating);
            Raise(nameof(Rating));
            Raise(nameof(IsNotFine));
            Raise(nameof(RatingText));
            Raise(nameof(Tone));
            Raise(nameof(Choices));
        }

        if (couldUndo != CanUndo)
        {
            Raise(nameof(CanUndo));
        }
    }

    private static IReadOnlyList<RatingChoice> ChoicesOf(int? rating) =>
        RatingLevel.All.Select(l => new RatingChoice(l, l.Number == rating)).ToArray();

    private protected static string Times(int from, int to) =>
        $"{TimeText.Length(Window.Clip.Time(from))} – {TimeText.Length(Window.Clip.Time(to))}";

    private protected static string SpotCount(int spots) =>
        string.Create(CultureInfo.InvariantCulture, $"{spots} {(spots == 1 ? "spot" : "spots")}");
}

/// <summary>One piece of a split section.</summary>
// @spec UI-324
public sealed partial class PieceViewModel : RatedStretch
{
    private readonly SectionViewModel _section;
    private TrackStretch _stretch;
    private string _spotsText = "";
    private bool _canJoin;

    internal PieceViewModel(SectionBook book, SectionViewModel section, int index)
        : base(book, section.Disc, section.TrackNumber)
    {
        _section = section;
        Index = index;
    }

    /// <summary>Which piece of its section it is, from 0.</summary>
    public int Index { get; }

    public int StartSector => _stretch.StartSector;
    public int LengthSectors => _stretch.LengthSectors;
    public override string TimesText => Times(_stretch.StartSector, _stretch.EndSector);
    public string SpotsText => _spotsText;

    /// <summary>Where the piece starts on the section's bar and how wide it is, as shares of the bar.</summary>
    public double Start => _section.ShareOf(_stretch.StartSector);
    public double Length => (double)_stretch.LengthSectors / _section.LengthSectors;

    /// <summary>Whether it offers to be joined with the next; the last piece does not.</summary>
    // @spec UI-323
    public bool CanJoinWithNext => _canJoin;

    internal override TrackStretch Recorded => _stretch;

    /// <summary>Join with next.</summary>
    public Task JoinWithNextAsync() => _section.JoinWithNextAsync(this);

    /// <summary>Shows the piece as it would be, while a divider beside it is dragged.</summary>
    internal void Reshape(TrackStretch stretch, IReadOnlyList<TrackStretch> spots)
    {
        if (_stretch != stretch)
        {
            _stretch = stretch;
            Raise(nameof(StartSector));
            Raise(nameof(LengthSectors));
            Raise(nameof(TimesText));
            Raise(nameof(PlayLabel));
            Raise(nameof(Start));
            Raise(nameof(Length));
        }

        Set(ref _spotsText, SpotCount(spots.Count(stretch.Overlaps)), nameof(SpotsText));
    }

    internal void Take(ClipViewModel clip, HeardSection? said, bool canRate, bool canJoin)
    {
        TakeClip(clip);
        TakeSaid(said, canRate);
        Set(ref _canJoin, canJoin, nameof(CanJoinWithNext));
    }
}
