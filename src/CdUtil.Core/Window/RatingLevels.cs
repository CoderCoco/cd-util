using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>One of the five ratings: its number, its name and what is heard.</summary>
// @spec UI-311, UI-317
public sealed record RatingLevel(int Number, string Name, string Text)
{
    /// <summary>What the rating's button is called where it cannot be seen: "1, Sounds fine".</summary>
    public string AccessibleName => string.Create(CultureInfo.InvariantCulture, $"{Number}, {Name}");

    /// <summary>The colour of the rating: good for 1 and 2, attention for 3 and 4, problem for 5.</summary>
    // @spec UI-459
    public CardTone Tone => Number <= 2 ? CardTone.Good : Number <= 4 ? CardTone.Attention : CardTone.Problem;

    /// <summary>The number again, under the name the colours are picked by.</summary>
    // @spec UI-530
    public int Rating => Number;

    public static IReadOnlyList<RatingLevel> All { get; } = new RatingLevel[]
    {
        new(1, "Sounds fine", "You cannot hear anything wrong, even on headphones. Clears the damage note."),
        new(2, "Barely there", "One faint tick or a soft dull moment. You only catch it when you listen for it."),
        new(3, "Noticeable", "A clear click or pop, or a short fizz. The music carries on and stays in time."),
        new(4, "Bad", "Several clicks in a row, a stutter, a dropout, or a moment that jumps or repeats."),
        new(5, "Ruined", "Long silence, harsh noise or garbled sound. You would skip this song."),
    };

    internal static string NameOf(int rating) => All[rating - 1].Name;
}

/// <summary>One rating button of a section or a piece.</summary>
public sealed record RatingChoice(RatingLevel Level, bool IsChosen)
{
    public int Number => Level.Number;
    public string AccessibleName => Level.AccessibleName;
}

/// <summary>The help card on what to listen for.</summary>
// @spec UI-317
public sealed class RatingGuideViewModel : ViewModelBase
{
    private bool _openInColumn = true;
    private bool _openPinned;
    private bool _pinned;

    public string Title => "What to listen for";

    public string Intro =>
        "Rate each section from 1 to 5. The ratings are saved with the disc, so a later repair pass can start with the easy ones.";

    public IReadOnlyList<RatingLevel> Levels => RatingLevel.All;

    /// <summary>
    /// Whether it stands above a narrow list, where it is folded until asked for, and not in a
    /// column of its own, where it is open. Each place remembers what the person chose.
    /// </summary>
    // @spec UI-538, UI-539
    public bool IsPinned
    {
        get => _pinned;
        set
        {
            if (Set(ref _pinned, value))
            {
                Raise(nameof(IsOpen));
            }
        }
    }

    public bool IsOpen => _pinned ? _openPinned : _openInColumn;

    public void ToggleOpen()
    {
        if (_pinned)
        {
            _openPinned = !_openPinned;
        }
        else
        {
            _openInColumn = !_openInColumn;
        }

        Raise(nameof(IsOpen));
    }
}
