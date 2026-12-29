namespace CdUtil.Core.Contracts;

/// <summary>Where a naming result came from. Serves NAME-003, NAME-005, NAME-032.</summary>
public enum NamingSource
{
    OnDiscText,
    Online,
    ByPerson,
}

/// <summary>One track of a naming result. Serves NAME-003, NAME-033.</summary>
public sealed record NamedTrack(int Number, string Title, string? Artist) : Kept
{
    /// <summary>Null when none is known. Serves NAME-170.</summary>
    public string? Genre { get; init; }
}

/// <summary>
/// Naming result for one part of a disc: album artist, album title, year, disc number and
/// count, each track's title, artist and number, an optional front cover (image bytes), the
/// source, and for online results the release identifier. Names are the original, unsanitised
/// ones. Serves NAME-003, NAME-004, NAME-077, REC-011, RIP-092, LIB-004, LIB-005.
/// </summary>
public sealed record NamingResult(
    string AlbumArtist,
    string AlbumTitle,
    int? Year,
    int? DiscNumber,
    int? DiscCount,
    IReadOnlyList<NamedTrack> Tracks,
    byte[]? FrontCover,
    NamingSource Source,
    string? ReleaseId) : Kept
{
    /// <summary>The release's genres have been asked for, whether or not it has any. Serves NAME-176.</summary>
    public bool GenresLookedUp { get; init; }

    /// <summary>The person has given songs their own titles, artists or genres. Serves NAME-185.</summary>
    public bool SongsEdited { get; init; }
}

/// <summary>What the person gave one song. Serves NAME-181, NAME-182.</summary>
public sealed record SongEdit(int Number, string Title, string? Artist, string? Genre);

/// <summary>Which disc of a set a naming result is for. Serves LIB-004, SES-079.</summary>
public static class DiscOfSet
{
    /// <summary>
    /// The number of the disc's own folder, or null when it has none: a set of more than one
    /// disc, or a number given without saying how many there are.
    /// </summary>
    public static int? FolderNumber(this NamingResult result) => result.DiscCount is { } count
        ? count > 1 ? result.DiscNumber ?? 1 : null
        : result.DiscNumber;

    /// <summary>"Disc 1 of 2" or "Disc 2", or null for an album of one disc.</summary>
    public static string? DiscLabel(this NamingResult result) => result.FolderNumber() is not { } number
        ? null
        : result.DiscCount is { } count ? $"Disc {number} of {count}" : $"Disc {number}";
}

/// <summary>
/// A candidate: a possible album for a part that needs a name, or one text-search result, shown
/// with artist, album, year and track count. Serves NAME-022, NAME-023, NAME-027, NAME-030,
/// REC-011, UI-043, UI-044.
/// </summary>
public sealed record NamingCandidate(string ReleaseId, string AlbumArtist, string AlbumTitle, int? Year, int TrackCount) : Kept;

/// <summary>
/// Album title and album artist held by incomplete on-disc text, offered as suggested text for
/// the naming question. Serves NAME-029, SES-102, UI-054.
/// </summary>
public sealed record SuggestedText(string? Album, string? Artist);

/// <summary>Why an online request ended without an answer. Serves NAME-109, UI-159, UI-161.</summary>
public enum LookupFailureCause
{
    SiteError,
    NoConnection,
    TimedOut,
}

/// <summary>The cause, with the HTTP status when the site answered with an error. Serves NAME-109.</summary>
public sealed record LookupFailure(LookupFailureCause Cause, int? HttpStatus = null) : Kept;

/// <summary>
/// Which attempt at a request is being made, of how many allowed. A number of 1 after a larger
/// one says the request that was being tried again has got through. Serves NAME-110, UI-160.
/// </summary>
public sealed record LookupAttempt(int Number, int Allowed);

/// <summary>
/// Result of a search by text: results in MusicBrainz's order, or no answer, with its cause, when
/// the request failed or timed out. <see cref="Exchanged"/> marks results found with the album
/// and artist the other way round. Serves NAME-030, NAME-031, NAME-041, NAME-055, NAME-109, NAME-111.
/// </summary>
public sealed record TextSearchResult(
    bool Answered, IReadOnlyList<NamingCandidate> Results, LookupFailure? Failure = null, bool Exchanged = false);

/// <summary>Raised when a part's naming status or applied result changes. Serves NAME-002, NAME-028, NAME-044, NAME-045, SES-072.</summary>
/// <summary>Discs having genres looked up: how many are done, and when the next pass starts while one is waited for.</summary>
public sealed record GenreProgress(
    int Done, int Total, DateTimeOffset? NextTry,
    string? Album = null, int AlbumSongsDone = 0, int AlbumSongs = 0,
    int SongsDone = 0, int Songs = 0)
{
    /// <summary>Requests are spaced further apart than usual, the server having been busy.</summary>
    public bool Slowed { get; init; }
}

public sealed record NamingChangedEvent(DiscIdentity Disc, PartKind Part, NamingStatus Status);

/// <summary>What prompts a retry of lookups awaiting an answer. Serves NAME-042, NAME-043, NAME-046.</summary>
public enum RetryTrigger
{
    AppStart,
    DiscInserted,
    OtherRequestSucceeded,
    QuestionOpened,
}

/// <summary>
/// Naming as the other components see it. It never delays reading; results are recorded in
/// the disc record per part and applied through Library. Serves NAME-001..083.
/// </summary>
public interface INaming
{
    /// <summary>
    /// Starts naming a part of a disc that has just been started: the decoded on-disc text in
    /// the disc description, then the online lookup. Returns without waiting on the network. Serves NAME-010..029, NAME-040, NAME-050.
    /// </summary>
    Task BeginAsync(DiscIdentity disc, PartKind part, CancellationToken cancellationToken);

    /// <summary>
    /// Retries lookups for discs awaiting an answer; <paramref name="disc"/> is the inserted
    /// disc for <see cref="RetryTrigger.DiscInserted"/> and null otherwise. Completes when the
    /// retried lookups have answered or failed. Serves NAME-016, NAME-042..046, NAME-083, SES-035.
    /// </summary>
    Task RetryAsync(RetryTrigger trigger, DiscIdentity? disc, CancellationToken cancellationToken);

    /// <summary>Serves NAME-029.</summary>
    SuggestedText GetSuggestedText(DiscIdentity disc, PartKind part);

    /// <summary>
    /// Search by album name and optional artist. <paramref name="retrying"/> is told of each
    /// further attempt at a failed request. Serves NAME-030, NAME-031, NAME-055, NAME-048, NAME-110.
    /// </summary>
    Task<TextSearchResult> SearchAsync(
        DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken,
        IProgress<LookupAttempt>? retrying = null);

    /// <summary>
    /// The person picked a candidate or a search result. True when the pick was applied; false
    /// when it did not succeed or a later answer for the same part replaced it, in which case
    /// the pick has changed nothing.
    /// Serves NAME-032, NAME-056, NAME-057, NAME-060..065, NAME-096, NAME-101, NAME-102.
    /// </summary>
    Task<bool> ChooseAsync(DiscIdentity disc, PartKind part, NamingCandidate choice, CancellationToken cancellationToken);

    /// <summary>
    /// "Look again": asks the disc-ID lookup again for an audio part that needs a name or is
    /// awaiting an answer, and completes when it has answered or failed. Serves NAME-151..153.
    /// </summary>
    Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>"Use this name anyway". Serves NAME-033, NAME-034, NAME-035, NAME-058.</summary>
    Task UseThisNameAnywayAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, int? discNumber = null);

    /// <summary>
    /// Gives the songs of the disc's audio tracks the titles, artists and genres the person typed,
    /// and applies them; does nothing when the part has no applied result. Serves NAME-181..184.
    /// </summary>
    Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Writes tags and cover into a file the app has just encoded, on local disk, before it is
    /// placed; a null result means the placeholder names. Serves RIP-086, RIP-092, NAME-061,
    /// NAME-070..077.
    /// </summary>
    Task WriteTagsToEncodedFileAsync(string localFilePath, DiscIdentity disc, int trackNumber, NamingResult? result, CancellationToken cancellationToken);

    /// <summary>
    /// The name of a copied file read after a naming result was applied to its part: records on
    /// its item the track number and title that result gives it, and returns them. Null, with
    /// nothing recorded, when the part has no applied result or the record does not mark the file
    /// as lacking names. Serves NAME-099, NAME-100, COPY-066.
    /// </summary>
    Task<GivenName?> GiveNameToCopiedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken);

    /// <summary>
    /// Writes into the working copy of a copied file that lacks names, before it is placed, the
    /// fields its part's applied naming result offers, each only where the file's own field is
    /// empty; does nothing when the part has no applied result. Serves NAME-061, NAME-098, COPY-063.
    /// </summary>
    Task WriteTagsToCopiedFileAsync(string localFilePath, DiscIdentity disc, string discPath, CancellationToken cancellationToken);

    /// <summary>
    /// Has the fields the part's applied naming result offers written into the library file of a
    /// copied file that was placed without names, each only where the file's own field is empty,
    /// through Library's copy-then-replace; does nothing when the part has no applied result.
    /// Serves NAME-064, NAME-103, COPY-068.
    /// </summary>
    Task WriteTagsToPlacedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken);

    /// <summary>
    /// Fills in cover and year for the disc's copied files that have names but lack them;
    /// never delays placement. Serves COPY-053, NAME-051..054, NAME-078, NAME-079.
    /// </summary>
    Task FillInAsync(DiscIdentity disc, CancellationToken cancellationToken);

    /// <summary>
    /// Completes naming operations pending for discs whose save folder is reachable; called at
    /// start and when a save folder becomes reachable. Serves NAME-063, SES-124, SES-125.
    /// </summary>
    Task CompletePendingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Brings the damage marks of a finished disc's library files up to date; with
    /// <paramref name="mark"/> false, takes every mark off. Serves NAME-131..138.
    /// </summary>
    Task MarkDamageAsync(DiscIdentity disc, bool mark, CancellationToken cancellationToken) => Task.CompletedTask;

    event EventHandler<NamingChangedEvent>? NamingChanged;

    /// <summary>How far the looking up of genres has got; null while there is none. Serves NAME-178.</summary>
    GenreProgress? Genres => null;

    /// <summary>Raised when <see cref="Genres"/> changes. Serves NAME-178.</summary>
    event EventHandler? GenresChanged { add { } remove { } }
}

/// <summary>
/// Reply to one online request: answered with a value, or no answer (failed or timed out),
/// which is never the same as "no match". Serves NAME-040, NAME-041.
/// </summary>
public sealed record OnlineReply<T>(bool Answered, T? Value, string? Error, LookupFailure? Failure = null)
{
    /// <summary>The server said it was busy before this answer, or instead of one. Serves NAME-179.</summary>
    public bool Busy { get; init; }
}

/// <summary>One track of a MusicBrainz medium. Serves NAME-030, NAME-055.</summary>
public sealed record MbTrack(int Number, string Title, string? Artist, TimeSpan? Length)
{
    /// <summary>The one genre chosen for the track on its release. Serves NAME-170, NAME-171.</summary>
    public string? Genre { get; init; }
}

/// <summary>
/// One disc of a MusicBrainz release. <see cref="HasLookedUpDiscId"/> is true when the medium's
/// disc list holds the disc ID that was looked up; false outside a disc-ID lookup.
/// Serves NAME-030, NAME-053, NAME-055, NAME-093, NAME-094.
/// </summary>
public sealed record MbMedium(int Position, IReadOnlyList<MbTrack> Tracks, bool HasLookedUpDiscId = false);

/// <summary>
/// A MusicBrainz release as Naming needs it. <see cref="Date"/> is as MusicBrainz gives it
/// (<c>yyyy</c>, <c>yyyy-MM</c> or <c>yyyy-MM-dd</c>), null when undated.
/// Serves NAME-006, NAME-021, NAME-022, NAME-026, NAME-082.
/// </summary>
public sealed record MbRelease(
    string Id,
    string? ReleaseGroupId,
    string Title,
    string Artist,
    bool IsVariousArtists,
    string? Date,
    bool HasCoverArt,
    IReadOnlyList<MbMedium> Media);

/// <summary>How a disc-ID lookup matched. Serves NAME-021..024.</summary>
public enum MbDiscMatch
{
    Exact,
    Approximate,
    None,
}

/// <summary>Answer to a disc-ID lookup. Serves NAME-020..024.</summary>
public sealed record MbDiscLookup(MbDiscMatch Match, IReadOnlyList<MbRelease> Releases);

/// <summary>
/// MusicBrainz web service, parsed. Implementations sit on <see cref="IHttpTransport"/>.
/// Serves NAME-020, NAME-030, NAME-052, NAME-055.
/// </summary>
public interface IMusicBrainzClient
{
    /// <summary>Lookup by disc ID with the table of contents attached. Serves NAME-013, NAME-020.</summary>
    Task<OnlineReply<MbDiscLookup>> LookupDiscAsync(string discId, TableOfContents tableOfContents, CancellationToken cancellationToken);

    /// <summary>Release search by text, in the service's relevance order. Serves NAME-030, NAME-031, NAME-052.</summary>
    Task<OnlineReply<IReadOnlyList<MbRelease>>> SearchReleasesAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null,
        int fewestTracks = 0);

    /// <summary>One release by its identifier, with its track titles. Serves NAME-086.</summary>
    Task<OnlineReply<MbRelease>> GetReleaseAsync(string releaseId, CancellationToken cancellationToken);
}

/// <summary>
/// Cover Art Archive. An answered reply with a null value means there is no cover.
/// Serves NAME-082, NAME-083.
/// </summary>
public interface ICoverArtClient
{
    Task<OnlineReply<byte[]>> GetFrontCoverForReleaseAsync(string releaseId, CancellationToken cancellationToken);
    Task<OnlineReply<byte[]>> GetFrontCoverForReleaseGroupAsync(string releaseGroupId, CancellationToken cancellationToken);
}

/// <summary>Response to one HTTP GET. Serves NAME-040, DIAG-007.</summary>
public sealed record HttpGetResponse(int StatusCode, byte[] Body);

/// <summary>
/// The single point where the app touches the network, so tests can observe every request's
/// address, user-agent and timing. Serves NAME-001, NAME-040, NAME-080, NAME-081, DIAG-007.
/// </summary>
public interface IHttpTransport
{
    /// <summary>Throws or is cancelled when the request fails or times out.</summary>
    Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken);

    /// <summary>The bytes from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    Task<HttpGetResponse> GetRangeAsync(Uri address, string userAgent, long from, long to, CancellationToken cancellationToken);
}

/// <summary>
/// Tag fields of an audio file; a field that is absent or blank is null. Names are the
/// original, unsanitised ones. Serves COPY-030, COPY-047, COPY-048, NAME-072, NAME-077.
/// </summary>
public sealed record TagFields(
    string? Title,
    string? Artist,
    string? AlbumArtist,
    string? Album,
    int? TrackNumber,
    int? TrackTotal,
    int? DiscNumber,
    int? DiscTotal,
    int? Year,
    bool IsCompilation,
    string? Comment = null)
{
    public string? Genre { get; init; }
}

/// <summary>
/// What is known about a copied audio file from the information inside it.
/// Serves COPY-030, COPY-031, COPY-053, NAME-055.
/// </summary>
public sealed record EmbeddedInfo(TagFields Fields, bool HasCover, TimeSpan? Duration);

/// <summary>How tags are to be written. Serves NAME-051, NAME-070, NAME-078, NAME-079.</summary>
public enum TagWriteMode
{
    /// <summary>A file the app encoded itself: ID3v2.3 with UTF-16 text plus ID3v1 for MP3, Vorbis comments for FLAC.</summary>
    EncodedByApp,

    /// <summary>A copied file: write only fields that are empty, keeping an existing ID3v2 tag in its version.</summary>
    FillEmptyFieldsOnly,

    /// <summary>
    /// A library file of a ripped track: only the title's damage label and the app's own comment
    /// change. Of the fields, only the comment, null taking it off, and the song's real title are used.
    /// </summary>
    DamageMarkOnly,
}

/// <summary>
/// One tag write: the fields, an optional front-cover JPEG already within the size limit for
/// the file type, and the mode. Serves NAME-070..079.
/// </summary>
public sealed record TagWriteRequest(TagFields Fields, byte[]? FrontCoverJpeg, TagWriteMode Mode, string TitleSuffix = "");

/// <summary>
/// What makes a ripped track damaged and what it is then marked with.
/// Serves NAME-130..133, NAME-140..144, LIB-082, LIB-083, UI-331, SES-233.
/// </summary>
public static class Damage
{
    // What follows the song name. Every word the app says is here.
    public const string Unrated = " (SCRATCHED)";
    public const string Flawed = " (FLAWED)";
    public const string Damaged = " (DAMAGED)";
    public const string Ruined = " (RUINED)";

    /// <summary>A label files may already carry that is no longer given; known so it can be taken off.</summary>
    public const string Retired = " (SONG DAMAGED)";

    public static readonly IReadOnlyList<string> Suffixes = new[] { Unrated, Flawed, Damaged, Ruined, Retired };

    /// <summary>Ten seconds: from here the title and file name of a track not rated say so.</summary>
    public const int RenameSectors = 750;

    private const string CommentStart = "Damaged rip:";
    private const string SlightStart = "Slight defects";

    // @spec NAME-146
    private const string SlightNote = SlightStart + ", nothing major: rated 2 of 5, where 5 is the worst.";

    // @spec NAME-130, NAME-147
    public static int Sectors(IReadOnlyList<FlaggedRegion> regions, TrackVerdict? verdict, bool soundsFine)
    {
        if (soundsFine || verdict is { Kind: TrackVerdictKind.Matches })
            return 0;

        var total = 0;
        var covered = 0;
        foreach (var region in regions
            .Where(r => r.Kind is FlaggedRegionKind.Disagreement or FlaggedRegionKind.Unreadable || r.Stalled)
            .OrderBy(r => r.StartSector))
        {
            var end = region.StartSector + region.LengthSectors;
            total += Math.Max(0, end - Math.Max(covered, region.StartSector));
            covered = Math.Max(covered, end);
        }

        return total;
    }

    /// <summary>What a track's files are to be marked with, from its audio and the person's ratings.</summary>
    // @spec NAME-140, NAME-141, NAME-142
    public static DamageMark Of(DiscItem item)
    {
        var worst = item.Heard?.Max(h => h.Rating);
        if (worst >= 3)
        {
            var label = worst switch { 3 => Flawed, 4 => Damaged, _ => Ruined };
            return new DamageMark(Sectors(item.FlaggedRegions, item.Verdict, false), false, label);
        }

        var spots = SectionRatings.Spots(item);
        if (worst is not null && SectionRatings.AllRated(spots, item.Heard, item.Splits, SectionRatings.Marked(item)))
            return new DamageMark(0, false, "", worst == 2);

        // Ratings that fall short of all of them take nothing off.
        var sectors = Sectors(item.FlaggedRegions, item.Verdict, item.SoundsFine);
        return new DamageMark(sectors, false, sectors >= RenameSectors ? Unrated : "");
    }

    /// <summary>What the title and file names of a track marked so end with; empty for nothing.</summary>
    public static string SuffixOf(DamageMark? mark) =>
        mark is null ? "" : mark.Label ?? (mark.Sectors >= RenameSectors ? Retired : "");

    /// <summary>The comment a track marked so has; null for none.</summary>
    // @spec NAME-131, NAME-143
    public static string? NoteOf(DamageMark? mark) => SuffixOf(mark) switch
    {
        Flawed => Rated(3, "flawed"),
        Damaged => Rated(4, "damaged"),
        Ruined => Rated(5, "ruined"),
        _ => mark is { Slight: true } ? SlightNote : mark is { Sectors: > 0 } ? Comment(mark.Sectors) : null,
    };

    private static string Rated(int rating, string word) =>
        $"{CommentStart} rated {rating} of 5 ({word}), where 5 is the worst.";

    public static string Comment(int sectors)
    {
        var seconds = (int)Math.Ceiling(sectors / 75.0);
        var amount = seconds < 60
            ? $"about {seconds} s"
            : $"about {(int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero)} min";
        return $"{CommentStart} {amount} of this track is guessed or missing, so it may click or skip.";
    }

    public static bool IsOurComment(string? comment) =>
        comment?.StartsWith(CommentStart, StringComparison.Ordinal) == true
        || comment?.StartsWith(SlightStart, StringComparison.Ordinal) == true;

    /// <summary>
    /// A title or file name without its extension, ending with the given label and no other label of
    /// the app's. Label words that are part of the song's real title stay.
    /// </summary>
    // @spec NAME-144
    public static string Marked(string name, string suffix, string realTitle)
    {
        var own = Count(realTitle);
        while (Count(name) > own
            && Suffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)) is { } found)
        {
            name = name[..^found.Length];
        }

        return name + suffix;
    }

    private static int Count(string text) => Suffixes.Sum(suffix =>
    {
        var label = suffix.TrimStart();
        var count = 0;
        for (var at = text.IndexOf(label, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = text.IndexOf(label, at + label.Length, StringComparison.OrdinalIgnoreCase))
        {
            count++;
        }

        return count;
    });
}

/// <summary>
/// Image scaling supplied to Naming: given image bytes and a maximum width and height, returns
/// JPEG bytes within that limit, preserving aspect ratio; an image already within the limit
/// keeps its size, and a non-JPEG image is converted. Serves NAME-073..076, NAME-084.
/// </summary>
public interface IImageScaler
{
    Task<byte[]> ToJpegWithinAsync(byte[] image, int maxWidth, int maxHeight, CancellationToken cancellationToken);
}

/// <summary>Reads the information inside an audio file. Serves COPY-030, NAME-051, NAME-055.</summary>
public interface ITagReader
{
    Task<EmbeddedInfo> ReadAsync(string filePath, CancellationToken cancellationToken);
}

/// <summary>
/// Writes tags into an audio file at a local path or a library <c>.part</c> copy; never given a
/// library file under its final name. Returns false when the format's tags cannot be written.
/// Serves NAME-059, NAME-064, NAME-070..079.
/// </summary>
public interface ITagWriter
{
    Task<bool> WriteAsync(string filePath, TagWriteRequest request, CancellationToken cancellationToken);
}
