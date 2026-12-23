using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The card asking for a disc to be cleaned: an offer while it is read, or what to do once it is out.</summary>
public sealed record CleaningCard(bool Offer, string Headline, string Explanation, string How, string Footer)
{
    private const string Wipe = "Use a soft, dry cloth. Wipe the shiny side in straight lines from the center out, never in circles.";

    // @spec UI-256, UI-257
    public static CleaningCard? For(SessionView view)
    {
        if (view.Now?.CleaningOffered == true)
        {
            return new CleaningCard(
                true,
                "This disc is struggling",
                "Parts of it will not read. Cleaning it may help. Tracks already saved stay saved.",
                Wipe,
                "Reading carries on unless you eject.");
        }

        if (view.ToClean is not { } request) return null;

        var why = new List<string>();
        if (request.Unreadable.Count > 0) why.Add("Parts of " + Tracks(request.Unreadable) + " would not read.");
        if (request.Differing.Count > 0)
        {
            why.Add(Capital(Tracks(request.Differing)) + (request.Differing.Count == 1 ? " doesn't" : " don't")
                + " match other people's copies.");
        }

        var saved = request.Saved == request.Total
            ? string.Create(CultureInfo.InvariantCulture, $"All {request.Total} tracks are saved.")
            : string.Create(CultureInfo.InvariantCulture, $"{request.Saved} of {request.Total} tracks are saved.");
        return new CleaningCard(
            false,
            "Please clean this disc and put it back in",
            string.Join(" ", new[] { request.Name + ".", saved }.Concat(why)),
            Wipe,
            "Don't want to clean it? Put it straight back in and it carries on.");
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Tracks(IReadOnlyList<int> numbers)
    {
        var text = numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToList();
        return text.Count == 1 ? "track " + text[0] : "tracks " + string.Join(", ", text.Take(text.Count - 1)) + " and " + text[^1];
    }
}
