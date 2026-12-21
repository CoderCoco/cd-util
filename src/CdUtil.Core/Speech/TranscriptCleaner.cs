using System.Text.RegularExpressions;

namespace CdUtil.Core.Speech;

/// <summary>Turns a raw transcript into text fit for use as a name.</summary>
internal static partial class TranscriptCleaner
{
    // @spec SPEECH-011
    public static string Clean(string transcript)
    {
        var text = Annotation().Replace(transcript, "");
        text = WhitespaceRun().Replace(text, " ").Trim();
        return text.EndsWith('.') ? text[..^1] : text;
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*")]
    private static partial Regex Annotation();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();
}
