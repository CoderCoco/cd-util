using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The line about genres being added to discs ripped earlier.</summary>
public static class GenreLine
{
    // @spec UI-598
    public static double Share(GenreProgress? progress) =>
        progress is { Total: > 0 } ? (double)progress.Done / progress.Total : 0;

    // @spec UI-598, UI-599
    public static string? Of(GenreProgress? progress, bool driveReachable)
    {
        if (progress is null)
        {
            return null;
        }

        var line = $"Adding genres · {progress.Done} of {progress.Total} CDs";
        if (!driveReachable)
        {
            return line + " · the songs are tagged when the music drive is back";
        }

        return progress.NextTry is { } next
            ? line + " · MusicBrainz isn't answering, trying again at " + next.ToString("t", CultureInfo.CurrentCulture)
            : line;
    }
}
