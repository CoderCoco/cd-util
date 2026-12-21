using System.Globalization;
using System.Text;

namespace CdUtil.Core.Diagnostics;

/// <summary>
/// What the report writer and the loader share: section headings, field names, the escaping that
/// keeps each value on one line, and the delimiters of raw byte blocks.
/// </summary>
internal static class ReportFormat
{
    public const string SummaryHeading = "== Summary ==";
    public const string DriveHeading = "== Drive ==";
    public const string VolumeHeading = "== Volume ==";
    public const string TocHeading = "== Table of contents ==";
    public const string TextHeading = "== On-disc text ==";
    public const string ListingHeading = "== File listing ==";
    public const string HandlersHeading = "== Handlers ==";
    public const string RecordHeading = "== Record ==";
    public const string ErrorHeading = "== Error ==";
    public const string LogHeading = "== Recent log ==";

    public const string TocBlock = "table-of-contents";
    public const string TextBlock = "on-disc-text-packs";

    public const string NewLine = "\r\n";

    public static string BeginBlock(string name, int length) =>
        string.Create(CultureInfo.InvariantCulture, $"-----BEGIN RAW {name} ({length} bytes)-----");

    public static string EndBlock(string name) => $"-----END RAW {name}-----";

    /// <summary>
    /// Writes a value so that it holds no line break or tab. Only <c>%</c>, control characters and
    /// unpaired surrogates are changed, so paths and names read as they are.
    /// </summary>
    public static string Escape(string value)
    {
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                result.Append(c).Append(value[++i]);
            }
            else if (char.IsSurrogate(c))
            {
                result.Append("%u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else if (c == '%' || char.IsControl(c))
            {
                result.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Reverses <see cref="Escape"/>. A <c>%</c> that does not start something Escape writes (as in
    /// <c>%USERPROFILE%</c>) is left as it is.
    /// </summary>
    public static string Unescape(string value)
    {
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '%')
            {
                if (i + 5 < value.Length && value[i + 1] == 'u' && TryHex(value.AsSpan(i + 2, 4), out var unit) && char.IsSurrogate((char)unit))
                {
                    result.Append((char)unit);
                    i += 5;
                    continue;
                }

                if (i + 2 < value.Length && TryHex(value.AsSpan(i + 1, 2), out var code) && (code == '%' || char.IsControl((char)code)))
                {
                    result.Append((char)code);
                    i += 2;
                    continue;
                }
            }

            result.Append(value[i]);
        }

        return result.ToString();
    }

    private static bool TryHex(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
}
