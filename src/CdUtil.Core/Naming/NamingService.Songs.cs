using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// The person's own titles, artists and genres for a disc's songs.
public sealed partial class NamingService
{
    // @spec NAME-181, NAME-182, NAME-183, NAME-184
    public async Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (PartOf(records.Get(disc), PartKind.AudioTracks)?.Naming.AppliedResult is not { } applied
            || Edited(applied, songs).SequenceEqual(AsKept(applied)))
        {
            return;
        }

        Decide(disc, "AudioTracks: songs named by the person");
        var answer = NextAnswer(disc, PartKind.AudioTracks);
        // Edited from what is applied at the moment of writing, so a cover just arrived is kept.
        await ApplyAsync(disc, PartKind.AudioTracks, p => p.Naming.AppliedResult is not null,
            n =>
            {
                lock (gate)
                {
                    written[(disc, PartKind.AudioTracks)] = answer;
                }

                var result = n.AppliedResult!;
                return n with
                {
                    Status = NamingStatus.ByPerson,
                    // Looked up or not, no lookup is to write over what the person typed.
                    AppliedResult = result with
                    {
                        Tracks = Edited(result, songs),
                        Source = NamingSource.ByPerson,
                        SongsEdited = true,
                        GenresLookedUp = true,
                    },
                };
            },
            PendingOperationKind.Rename);
    }

    // The applied songs as an edit would record them: the album artist is none of a song's own.
    private static IEnumerable<NamedTrack> AsKept(NamingResult result) =>
        result.Tracks.Select(t => t.Artist == result.AlbumArtist ? t with { Artist = null } : t);

    private static List<NamedTrack> Edited(NamingResult result, IReadOnlyList<SongEdit> songs)
    {
        var given = songs.ToDictionary(s => s.Number);
        return result.Tracks
            .Select(t => given.TryGetValue(t.Number, out var song)
                ? t with
                {
                    Title = Blank(song.Title)?.Trim() ?? TagPlan.PlaceholderTitle(t.Number),
                    Artist = Blank(song.Artist)?.Trim() is { } artist && artist != result.AlbumArtist ? artist : null,
                    Genre = Blank(song.Genre)?.Trim(),
                }
                : t)
            .ToList();
    }
}
