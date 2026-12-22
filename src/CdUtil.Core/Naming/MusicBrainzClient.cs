using System.Globalization;
using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>MusicBrainz web service (version 2, JSON) over the shared <see cref="OnlineGate"/>.</summary>
// @spec NAME-020, NAME-030, NAME-041
public sealed class MusicBrainzClient : IMusicBrainzClient
{
    private const string Root = "https://musicbrainz.org/ws/2/";
    private const string VariousArtistsId = "89ad4ac3-39f7-470e-963a-56509c546377";

    /// <summary>Text-search results whose tracks are fetched; each costs one paced request.</summary>
    private const int SearchLimit = 25;

    private readonly OnlineGate gate;

    public MusicBrainzClient(OnlineGate gate) => this.gate = gate;

    // @spec NAME-013, NAME-020, NAME-023, NAME-024
    public Task<OnlineReply<MbDiscLookup>> LookupDiscAsync(string discId, TableOfContents tableOfContents, CancellationToken cancellationToken)
    {
        var address = $"{Root}discid/{Uri.EscapeDataString(discId)}?toc={Toc(tableOfContents)}" +
                      "&cdstubs=no&inc=artist-credits+recordings+release-groups&fmt=json";
        return GetAsync(
            address,
            root =>
            {
                var releases = Releases(root, discId);
                // A disc ID match echoes the disc ID; a table-of-contents match has no "id".
                var match = releases.Count == 0 ? MbDiscMatch.None
                    : Text(root, "id") is not null ? MbDiscMatch.Exact
                    : MbDiscMatch.Approximate;
                return new MbDiscLookup(match, releases);
            },
            () => new MbDiscLookup(MbDiscMatch.None, Array.Empty<MbRelease>()),
            cancellationToken);
    }

    // @spec NAME-030, NAME-031, NAME-109, NAME-110
    public async Task<OnlineReply<IReadOnlyList<MbRelease>>> SearchReleasesAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
    {
        var query = $"release:{Phrase(album)}";
        if (!string.IsNullOrWhiteSpace(artist))
        {
            query += $" AND artist:{Phrase(artist)}";
        }

        var found = await GetAsync<IReadOnlyList<string>>(
            $"{Root}release?query={Uri.EscapeDataString(query)}&limit={SearchLimit}&fmt=json",
            root => Items(root, "releases").Select(r => Text(r, "id")).OfType<string>().ToList(),
            () => Array.Empty<string>(),
            cancellationToken,
            retrying);
        if (!found.Answered)
        {
            return new OnlineReply<IReadOnlyList<MbRelease>>(false, null, found.Error, found.Failure);
        }

        // A search names the releases only; their tracks come from a lookup of each.
        var releases = new List<MbRelease>();
        foreach (var id in found.Value!)
        {
            var release = await FetchReleaseAsync(id, cancellationToken, retrying);
            if (!release.Answered)
            {
                // A partial list could make one release look like the only match.
                return new OnlineReply<IReadOnlyList<MbRelease>>(false, null, release.Error, release.Failure);
            }

            if (release.Value is not null)
            {
                releases.Add(release.Value);
            }
        }

        return new OnlineReply<IReadOnlyList<MbRelease>>(true, releases, null);
    }

    // @spec NAME-086
    public Task<OnlineReply<MbRelease>> GetReleaseAsync(string releaseId, CancellationToken cancellationToken)
        => FetchReleaseAsync(releaseId, cancellationToken, null);

    private Task<OnlineReply<MbRelease>> FetchReleaseAsync(
        string releaseId, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying)
        => GetAsync<MbRelease>(
            $"{Root}release/{Uri.EscapeDataString(releaseId)}?inc=artist-credits+recordings+media+release-groups&fmt=json",
            root => Release(root, null),
            () => null!, // answered: there is no such release
            cancellationToken,
            retrying);

    private async Task<OnlineReply<T>> GetAsync<T>(
        string address, Func<JsonElement, T> parse, Func<T> notFound, CancellationToken cancellationToken,
        IProgress<LookupAttempt>? retrying = null)
    {
        var reply = await gate.GetAsync(new Uri(address), cancellationToken, retrying);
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
        var media = Items(release, "media").Select(m => Medium(m, discId)).ToList();

        string? group = null;
        if (Object(release, "release-group") is { } releaseGroup)
        {
            group = Text(releaseGroup, "id");
        }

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

    private static MbMedium Medium(JsonElement medium, string? discId)
        => new(
            Number(medium, "position") ?? 1,
            Items(medium, "tracks").Select(Track).ToList(),
            discId is not null && Items(medium, "discs").Any(d => Text(d, "id") == discId));

    private static MbTrack Track(JsonElement track)
    {
        var recording = Object(track, "recording");
        var length = Number(track, "length") ?? (recording is { } r ? Number(r, "length") : null);
        var title = Text(track, "title") ?? (recording is { } named ? Text(named, "title") : null);
        return new MbTrack(
            Number(track, "position") ?? 0,
            title ?? string.Empty,
            Credit(track),
            length is { } ms ? TimeSpan.FromMilliseconds(ms) : null);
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
