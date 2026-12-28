using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The line about genres being added to discs ripped earlier.</summary>
public static class GenreLine
{
    // @spec UI-598
    public static double Share(GenreProgress? progress) =>
        progress is { Songs: > 0 } ? (double)progress.SongsDone / progress.Songs : 0;

    // @spec UI-600
    public static bool Paused(GenreProgress? progress, bool driveReachable) =>
        progress is not null && (!driveReachable || progress.NextTry is not null);

    // @spec UI-598, UI-599, UI-600
    public static string? Of(GenreProgress? progress, bool driveReachable)
    {
        if (progress is null)
        {
            return null;
        }

        var line = $"Adding genres{(Paused(progress, driveReachable) ? " paused" : "")} · {progress.Done} of {progress.Total} CDs";
        if (!driveReachable)
        {
            return line + " · the songs are tagged when the music drive is back";
        }

        if (progress.Album is { Length: > 0 } album)
        {
            line += $" · {album}: {progress.AlbumSongsDone} of {progress.AlbumSongs} songs";
        }

        if (progress.Songs > 0)
        {
            line += $" · {progress.SongsDone} of {progress.Songs} songs";
        }

        if (progress is { Slowed: true, NextTry: null })
        {
            line += " · going slower, MusicBrainz is busy";
        }

        return progress.NextTry is { } next
            ? line + " · MusicBrainz isn't answering, trying again at " + next.ToString("t", CultureInfo.CurrentCulture)
            : line;
    }
}
