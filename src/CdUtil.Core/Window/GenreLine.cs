using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The genres being added to discs ripped earlier, in the pieces the full update shows and in the one
/// <see cref="Line"/> shown beside a disc being read.
/// </summary>
public sealed record GenreStatus(
    string Title, string Count, string? Current, string? Note, string Line, double Share, bool Paused);

public static class GenreLine
{
    // @spec UI-598, UI-599, UI-600, UI-601
    public static GenreStatus? Of(GenreProgress? progress, bool driveReachable)
    {
        if (progress is null)
        {
            return null;
        }

        var paused = !driveReachable || progress.NextTry is not null;
        var title = paused ? "Adding genres paused" : "Adding genres";
        var discs = $"{progress.Done} of {progress.Total} CDs";
        var count = progress.Songs > 0 ? $"{discs} · {progress.SongsDone} of {progress.Songs} songs" : discs;
        var current = !paused && progress.Album is { Length: > 0 } album
            ? $"{album}: {progress.AlbumSongsDone} of {progress.AlbumSongs} songs"
            : null;
        var why = !driveReachable ? "the songs are tagged when the music drive is back"
            : progress.NextTry is { } next ? "MusicBrainz isn't answering, trying again at " + next.ToString("t", CultureInfo.CurrentCulture)
            : null;
        var note = why is not null ? char.ToUpperInvariant(why[0]) + why[1..]
            : progress.Slowed ? "Going slower, MusicBrainz is busy"
            : null;
        var line = why is not null ? $"{title} · {why}"
            : $"{title} · {discs}" + (progress.Slowed ? " · going slower" : "");
        var share = progress.Songs > 0 ? (double)progress.SongsDone / progress.Songs : 0;
        return new GenreStatus(title, count, current, note, line, share, paused);
    }
}
