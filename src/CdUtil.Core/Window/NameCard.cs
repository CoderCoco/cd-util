using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One close match, as its button says it.</summary>
public sealed record NameChoice(string Label, NamingCandidate Candidate);

/// <summary>
/// The card asking which album the disc being read is. <see cref="Picking"/> is set while a
/// pick is fetched; <see cref="Problem"/> says that the last one failed.
/// </summary>
public sealed record NameCard(DiscIdentity Disc, IReadOnlyList<NameChoice> Choices, bool Picking = false, string? Problem = null)
{
    public const string PickFailed = "Couldn't get that album's details. Press it again to retry.";

    public bool CanPick => !Picking;

    // @spec UI-262
    public static NameCard? For(SessionView view)
        => view.Now is { Disc: { } disc, NameChoices.Count: > 0 } now
            ? new NameCard(disc, now.NameChoices.Select(c => new NameChoice(Label(c), c)).ToList())
            : null;

    private static string Label(NamingCandidate c)
        => c.Year is { } year
            ? string.Create(CultureInfo.InvariantCulture, $"{c.AlbumArtist} – {c.AlbumTitle} ({year})")
            : $"{c.AlbumArtist} – {c.AlbumTitle}";

    internal bool SameChoices(NameCard other) => Disc == other.Disc && Choices.SequenceEqual(other.Choices);
}
