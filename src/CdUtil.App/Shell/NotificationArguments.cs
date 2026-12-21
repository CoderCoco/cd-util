using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>
/// What a Windows notification carries so that a click can be acted on, even by a later run.
/// The text goes as a digest only: it can name folders, and Windows keeps the arguments.
/// </summary>
public static class NotificationArguments
{
    private const string Kind = "kind";
    private const string Disc = "disc";
    private const string Text = "text";

    public static IReadOnlyDictionary<string, string> Encode(NotificationRequest request)
    {
        var arguments = new Dictionary<string, string>
        {
            [Kind] = request.Kind.ToString(),
            [Text] = Digest(request.Text),
        };
        if (request.Disc is { } disc)
        {
            arguments[Disc] = disc.Value;
        }

        return arguments;
    }

    /// <summary>
    /// The request the arguments were made from, with the text taken from
    /// <paramref name="knownTexts"/>, or empty when none matches. Null for arguments the app
    /// did not write.
    /// </summary>
    public static NotificationRequest? Decode(
        IReadOnlyDictionary<string, string> arguments, IEnumerable<string> knownTexts)
    {
        if (!arguments.TryGetValue(Kind, out var name)
            || !Enum.TryParse<NotificationKind>(name, out var kind)
            || !Enum.IsDefined(kind))
        {
            return null;
        }

        arguments.TryGetValue(Text, out var digest);
        var text = knownTexts.FirstOrDefault(t => Digest(t) == digest) ?? "";
        DiscIdentity? disc = arguments.TryGetValue(Disc, out var value) ? new DiscIdentity(value) : null;
        return new NotificationRequest(kind, text, disc);
    }

    private static string Digest(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8);
}
