using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>MusicBrainz web service (version 2, JSON) over the shared <see cref="OnlineGate"/>.</summary>
// @spec NAME-020, NAME-030, NAME-041
public sealed partial class MusicBrainzClient : IMusicBrainzClient
{
    private const string Root = "https://musicbrainz.org/ws/2/";
    private const string VariousArtistsId = "89ad4ac3-39f7-470e-963a-56509c546377";

    /// <summary>Text-search results whose tracks are asked for.</summary>
    private const int SearchLimit = 25;

    private readonly OnlineGate gate;

    /// <summary>A release list is asked for in parts of this size, the most the service gives.</summary>
    private const int PageSize = 100;

    // Kept for as long as the app runs: every release received with its tracks, and every
    // search that found something.
    private readonly ConcurrentDictionary<string, MbRelease> held = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<Found>> searched = new(StringComparer.Ordinal);

    public MusicBrainzClient(OnlineGate gate) => this.gate = gate;

    // @spec NAME-013, NAME-020, NAME-023, NAME-024, NAME-112
    public Task<OnlineReply<MbDiscLookup>> LookupDiscAsync(string discId, TableOfContents tableOfContents, CancellationToken cancellationToken)
    {
        var address = $"{Root}discid/{Uri.EscapeDataString(discId)}?toc={Toc(tableOfContents)}" +
                      "&cdstubs=no&inc=artist-credits+recordings+release-groups+genres&fmt=json";
        return GetAsync(
            address,
            root =>
            {
                var releases = Releases(root, discId);
                Hold(releases);
                // A disc ID match echoes the disc ID; a table-of-contents match has no "id".
                var match = releases.Count == 0 ? MbDiscMatch.None
                    : Text(root, "id") is not null ? MbDiscMatch.Exact
                    : MbDiscMatch.Approximate;
                return new MbDiscLookup(match, releases);
            },
            () => new MbDiscLookup(MbDiscMatch.None, Array.Empty<MbRelease>()),
            cancellationToken);
    }

    // @spec NAME-030, NAME-031, NAME-109, NAME-110, NAME-113, NAME-114
    public async Task<OnlineReply<IReadOnlyList<MbRelease>>> SearchReleasesAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null,
        int fewestTracks = 0)
    {
        var query = $"release:{Phrase(album)}";
        if (!string.IsNullOrWhiteSpace(artist))
        {
            query += $" AND artist:{Phrase(artist)}";
        }

        var address = $"{Root}release?query={Uri.EscapeDataString(query)}&limit={SearchLimit}&fmt=json";
        if (!searched.TryGetValue(address, out var found))
        {
            var reply = await GetAsync<IReadOnlyList<Found>>(
                address,
                root => Items(root, "releases").Select(FoundRelease).OfType<Found>().ToList(),
                () => Array.Empty<Found>(),
                cancellationToken,
                retrying);
            if (!reply.Answered)
            {
                return Unanswered(reply);
            }

            found = reply.Value!;
            if (found.Count > 0)
            {
                searched[address] = found;
            }
        }

        // A search names the releases only; their tracks are asked for afterwards.
        var wanted = found.Where(f => f.MostTracks is not { } most || most >= fewestTracks).ToList();
        var missing = await ListGroupsAsync(wanted, cancellationToken, retrying);
        if (missing is not null)
        {
            // A partial list could make one release look like the only match.
            return Unanswered(missing);
        }

        var releases = new List<MbRelease>();
        foreach (var one in wanted)
        {
            var release = await FetchReleaseAsync(one.Id, cancellationToken, retrying);
            if (!release.Answered)
            {
                return Unanswered(release);
            }

            if (release.Value is not null)
            {
                releases.Add(release.Value);
            }
        }

        return new OnlineReply<IReadOnlyList<MbRelease>>(true, releases, null);
    }

    // Takes in the releases that share a release group by listing each such group. Those not
    // supplied are left to be fetched singly. Returns the reply that got no answer, if any.
    // @spec NAME-115, NAME-116
    private async Task<OnlineReply<Listing>?> ListGroupsAsync(
        IReadOnlyList<Found> wanted, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying)
    {
        var groups = wanted
            .Where(f => f.Group is not null && !held.ContainsKey(f.Id))
            .GroupBy(f => f.Group!, f => f.Id);
        foreach (var group in groups)
        {
            var missing = group.ToHashSet();
            var offset = 0;
            var supplied = missing.Count;
            while (missing.Count >= 2 && supplied >= 2)
            {
                var reply = await GetAsync<Listing>(
                    $"{Root}release?release-group={Uri.EscapeDataString(group.Key)}&inc=artist-credits+recordings+media+release-groups+genres" +
                    $"&limit={PageSize}&offset={offset}&fmt=json",
                    root => new Listing(
                        Items(root, "releases").Select(r => Release(r, null)).ToList(),
                        Number(root, "release-count") ?? 0),
                    () => new Listing(Array.Empty<MbRelease>(), 0),
                    cancellationToken,
                    retrying);
                if (!reply.Answered)
                {
                    return reply;
                }

                var page = reply.Value!;
                Hold(page.Releases);
                supplied = page.Releases.Count(r => missing.Remove(r.Id));
                offset += page.Releases.Count;
                if (page.Releases.Count == 0 || offset >= page.Total)
                {
                    break;
                }
            }
        }

        return null;
    }

    // @spec NAME-086
    public Task<OnlineReply<MbRelease>> GetReleaseAsync(string releaseId, CancellationToken cancellationToken)
        => FetchReleaseAsync(releaseId, cancellationToken, null);

    // @spec NAME-112
    private async Task<OnlineReply<MbRelease>> FetchReleaseAsync(
        string releaseId, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying)
    {
        if (held.TryGetValue(releaseId, out var known))
        {
            return new OnlineReply<MbRelease>(true, known, null);
        }

        var reply = await GetAsync<MbRelease>(
            $"{Root}release/{Uri.EscapeDataString(releaseId)}?inc=artist-credits+recordings+media+release-groups+genres&fmt=json",
            root => Release(root, null),
            () => null!, // answered: there is no such release
            cancellationToken,
            retrying);
        if (reply is { Answered: true, Value: not null })
        {
            Hold(new[] { reply.Value });
        }

        return reply;
    }

    // Kept without the mark of which disc was looked up, since it may next serve another disc.
    // One without its tracks is not kept.
    private void Hold(IReadOnlyList<MbRelease> releases)
    {
        foreach (var release in releases)
        {
            if (release.Media.Count > 0 && release.Media.All(m => m.Tracks.Count > 0))
            {
                held[release.Id] = release with { Media = release.Media.Select(m => m with { HasLookedUpDiscId = false }).ToList() };
            }
        }
    }

    private static OnlineReply<IReadOnlyList<MbRelease>> Unanswered<T>(OnlineReply<T> reply)
        => new(false, null, reply.Error, reply.Failure);

    private static Found? FoundRelease(JsonElement release)
    {
        if (Text(release, "id") is not { } id)
        {
            return null;
        }

        var group = Object(release, "release-group") is { } g ? Text(g, "id") : null;
        var counts = Items(release, "media").Select(m => Number(m, "track-count")).ToList();
        // Unknown when any disc's count is not given.
        int? most = counts.Count > 0 && counts.All(c => c is not null) ? counts.Max() : null;
        return new Found(id, group, most);
    }

    /// <summary>A release as a search names it.</summary>
    private sealed record Found(string Id, string? Group, int? MostTracks);

    private sealed record Listing(IReadOnlyList<MbRelease> Releases, int Total);

    private async Task<OnlineReply<T>> GetAsync<T>(
        string address, Func<JsonElement, T> parse, Func<T> notFound, CancellationToken cancellationToken,
        IProgress<LookupAttempt>? retrying = null)
    {
        var reply = await gate.GetAsync(new Uri(address), cancellationToken, retrying);
        return Read(reply, parse, notFound) with { Busy = reply.Busy };
    }

    private static OnlineReply<T> Read<T>(OnlineReply<HttpGetResponse> reply, Func<JsonElement, T> parse, Func<T> notFound)
    {
        if (!reply.Answered)
        {
            return new OnlineReply<T>(false, default, reply.Error, reply.Failure);
        }

        var response = reply.Value!;
        if (response.StatusCode == 404)
        {
            return new OnlineReply<T>(true, notFound(), null);
        }

        if (response.StatusCode != 200)
        {
            return new OnlineReply<T>(
                false, default, $"HTTP {response.StatusCode}",
                new LookupFailure(LookupFailureCause.SiteError, response.StatusCode));
        }

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            return new OnlineReply<T>(true, parse(document.RootElement), null);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            return new OnlineReply<T>(
                false, default, "unreadable answer: " + error.Message,
                new LookupFailure(LookupFailureCause.SiteError, response.StatusCode));
        }
    }

    // First track, last track, lead-out, then each track's offset; MusicBrainz offsets
    // include the 150-sector lead-in. Only the session holding the audio counts.
    private static string Toc(TableOfContents toc)
    {
        var session = toc.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio)?.Session ?? 1;
        var tracks = toc.Tracks.Where(t => t.Session == session).OrderBy(t => t.Number).ToList();
        var last = tracks[^1];
        var values = new List<int> { tracks[0].Number, last.Number, last.StartSector + last.LengthSectors + 150 };
        values.AddRange(tracks.Select(t => t.StartSector + 150));
        return string.Join("+", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));
    }

    private static string Phrase(string value)
        => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static IReadOnlyList<MbRelease> Releases(JsonElement root, string discId)
        => Items(root, "releases").Select(r => Release(r, discId)).ToList();

    private static MbRelease Release(JsonElement release, string? discId)
    {
        string? group = null;
        string? albumGenre = Genre(release);
        if (Object(release, "release-group") is { } releaseGroup)
        {
            group = Text(releaseGroup, "id");
            albumGenre ??= Genre(releaseGroup);
        }

        var media = Items(release, "media").Select(m => Medium(m, discId, albumGenre)).ToList();

        var various = Items(release, "artist-credit")
            .Any(c => Object(c, "artist") is { } a && Text(a, "id") == VariousArtistsId);
        var front = Object(release, "cover-art-archive") is { } art
                    && art.TryGetProperty("front", out var has) && has.ValueKind == JsonValueKind.True;
        var date = Text(release, "date");

        return new MbRelease(
            Text(release, "id") ?? throw new FormatException("release without id"),
            group,
            Text(release, "title") ?? string.Empty,
            Credit(release) ?? string.Empty,
            various,
            string.IsNullOrWhiteSpace(date) ? null : date,
            front,
            media);
    }

    private static MbMedium Medium(JsonElement medium, string? discId, string? albumGenre)
        => new(
            Number(medium, "position") ?? 1,
            Items(medium, "tracks").Select(t => Track(t, albumGenre)).ToList(),
            discId is not null && Items(medium, "discs").Any(d => Text(d, "id") == discId));

    private static MbTrack Track(JsonElement track, string? albumGenre)
    {
        var recording = Object(track, "recording");
        var length = Number(track, "length") ?? (recording is { } r ? Number(r, "length") : null);
        var title = Text(track, "title") ?? (recording is { } named ? Text(named, "title") : null);
        return new MbTrack(
            Number(track, "position") ?? 0,
            title ?? string.Empty,
            Credit(track),
            length is { } ms ? TimeSpan.FromMilliseconds(ms) : null)
        {
            Genre = (recording is { } tagged ? Genre(tagged) : null) ?? albumGenre,
        };
    }

    // The most voted of an entity's genres, of equals the first alphabetically.
    // @spec NAME-170, NAME-171
    private static string? Genre(JsonElement element)
        => Items(element, "genres")
            .Select(g => (Name: Text(g, "name"), Votes: Number(g, "count") ?? 0))
            .Where(g => !string.IsNullOrWhiteSpace(g.Name))
            .OrderByDescending(g => g.Votes)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => Capitalised(g.Name!))
            .FirstOrDefault();

    private static string Capitalised(string name)
    {
        var letters = name.ToCharArray();
        for (var i = 0; i < letters.Length; i++)
        {
            if (i == 0 || letters[i - 1] is ' ' or '-' or '&' or '/' or '(')
            {
                letters[i] = char.ToUpperInvariant(letters[i]);
            }
        }

        return new string(letters);
    }

    private static string? Credit(JsonElement element)
    {
        var credit = string.Concat(Items(element, "artist-credit").Select(c => Text(c, "name") + Text(c, "joinphrase")));
        return credit.Length == 0 ? null : credit;
    }

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static JsonElement? Object(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : Enumerable.Empty<JsonElement>();
}
