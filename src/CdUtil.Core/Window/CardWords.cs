using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>A list entry's name as its card shows it: the album, and the artist beneath where there is one.</summary>
// @spec UI-281
public sealed record CardName(string Title, string? Artist)
{
    private const string Between = " – ";

    public static CardName Of(string name)
    {
        var at = name.IndexOf(Between, StringComparison.Ordinal);
        return at < 0 ? new CardName(name, null) : new CardName(name[(at + Between.Length)..], name[..at]);
    }
}

/// <summary>The colour a card's tag is said in.</summary>
public enum CardTone
{
    Good,
    Attention,
    Problem,
    Plain,
}

/// <summary>How a disc stands, as its card's tag says it.</summary>
public sealed record CardTag
{
    public CardTag(string text, CardTone tone) => (Text, Tone) = (text, tone);

    /// <summary>For a tag written in the view.</summary>
    public CardTag()
    {
    }

    public string Text { get; init; } = "";
    public CardTone Tone { get; init; } = CardTone.Plain;

    /// <summary>The rating whose colour the tag takes; null where its tone says it all.</summary>
    public int? Rating { get; init; }

    // @spec UI-284
    public static CardTag? Finished(IEnumerable<ItemView> items) => Standings.Disc(items);
}
