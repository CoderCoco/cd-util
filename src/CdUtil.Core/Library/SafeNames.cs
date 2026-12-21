namespace CdUtil.Core.Library;

/// <summary>Makes folder and file names that Windows and simple players accept.</summary>
internal static class SafeNames
{
    /// <summary>Longest folder name, or file name without its extension.</summary>
    public const int MaxName = 100;

    /// <summary>Longest full path, counted from the drive letter.</summary>
    public const int MaxPath = 240;

    /// <summary>The fewest characters a title or album folder name is shortened to.</summary>
    public const int MinShortened = 10;

    private const string Forbidden = "\\/:*?\"<>|";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>A safe folder name, or file name without its extension.</summary>
    // @spec LIB-020, LIB-021, LIB-022, LIB-023, LIB-024, LIB-026
    public static string Make(string name)
    {
        var safe = Trim(Replace(name));

        var dot = safe.IndexOf('.');
        var stem = dot < 0 ? safe : safe[..dot];
        if (Reserved.Contains(stem.TrimEnd(' ')))
        {
            safe = stem + "_" + safe[stem.Length..];
        }

        return safe.Length == 0 ? "_" : Cut(safe, MaxName);
    }

    /// <summary>A safe extension, with its dot, or nothing.</summary>
    public static string Extension(string extension)
    {
        var safe = Replace(extension).TrimEnd(' ', '.');
        return safe.Length > 1 ? safe : "";
    }

    /// <summary>Shortens a safe name, removing the trailing spaces and dots that leaves.</summary>
    // @spec LIB-024
    public static string Cut(string name, int max)
    {
        if (name.Length <= max)
        {
            return name;
        }

        if (max > 0 && char.IsHighSurrogate(name[max - 1]))
        {
            max--;
        }

        var cut = name[..Math.Max(max, 0)].TrimEnd(' ', '.');
        return cut.Length == 0 ? "_" : cut;
    }

    /// <summary>A name with a numeric suffix (none for 1), shortened so the whole still fits.</summary>
    // @spec LIB-027
    public static string Numbered(string name, int number, int max)
    {
        if (number <= 1)
        {
            return Cut(name, max);
        }

        var suffix = $" ({number})";
        return Cut(name, max - suffix.Length) + suffix;
    }

    private static string Replace(string name) =>
        string.Create(name.Length, name, static (chars, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                chars[i] = char.IsControl(source[i]) || Forbidden.Contains(source[i]) ? '_' : source[i];
            }
        });

    private static string Trim(string name) => name.TrimStart(' ').TrimEnd(' ', '.');
}
