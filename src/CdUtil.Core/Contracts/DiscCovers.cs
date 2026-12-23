namespace CdUtil.Core.Contracts;

/// <summary>How the cover of the disc in the Now view stands. Serves NAME-160.</summary>
public enum CoverState
{
    Looking,
    Downloading,
    Found,
    NotFound,
}

/// <summary>
/// The cover of an audio CD's tracks: how it stands, the percentage received while downloading,
/// the picture once found, and the album and artist a search starts from (empty and null where
/// the disc has no name yet). Serves NAME-160, NAME-161, SES-310, UI-350..352.
/// </summary>
public sealed record DiscCover(CoverState State, int? Percent, byte[]? Image, string Album, string? Artist);

/// <summary>
/// The cover standing of a disc in a list: whether its save folder's volume is away, and whether
/// a found cover is still waiting to be written into its files. Serves SES-327, UI-550..553.
/// </summary>
public sealed record ListCover(DiscCover Cover, bool FilesAway, bool Waiting);

/// <summary>A picture a cover search offers, with its size in pixels. Serves NAME-163.</summary>
public sealed record CoverChoice(byte[] Image, int Width, int Height);

/// <summary>
/// How a cover search ended: not answered only where it offered nothing and a request got no
/// answer. Serves NAME-164.
/// </summary>
public sealed record CoverSearchResult(bool Answered, int Found, LookupFailure? Failure = null);

/// <summary>
/// What the person can ask about a disc's cover, as Session takes it. Serves SES-312, UI-353..356.
/// </summary>
public interface ICoverRequests
{
    /// <summary>Each picture is told of as it arrives. Serves NAME-162..164.</summary>
    Task<CoverSearchResult> SearchCoversAsync(
        DiscIdentity disc, string text, IProgress<CoverChoice> found, CancellationToken cancellationToken);

    /// <summary>False when the picture was not used. Serves NAME-165, NAME-166.</summary>
    Task<bool> UseCoverAsync(DiscIdentity disc, byte[] image, CancellationToken cancellationToken);
}

/// <summary>Disc covers as Naming provides them. Serves NAME-160..167.</summary>
public interface IDiscCovers : ICoverRequests
{
    /// <summary>Null where there is nothing to say of a cover. Serves NAME-160.</summary>
    DiscCover? CoverOf(DiscIdentity disc);

    /// <summary>Raised, on any thread, when a disc's cover stands differently. Serves NAME-161.</summary>
    event EventHandler<DiscIdentity>? CoverChanged;
}

/// <summary>
/// The person's choice of a picture file, which is the platform's to offer: the file's bytes,
/// null when they chose none; throws where the file cannot be read. Serves UI-355.
/// </summary>
public interface IPictureChooser
{
    Task<byte[]?> ChooseAsync(CancellationToken cancellationToken);
}

/// <summary>MusicBrainz releases for a cover search. Serves NAME-162.</summary>
public interface IReleaseFinder
{
    /// <summary>Identifiers of releases holding every word, one of each release group first.</summary>
    Task<OnlineReply<IReadOnlyList<string>>> FindReleaseIdsAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// Cover Art Archive requests beyond <see cref="ICoverArtClient"/>. As there, an answered reply
/// with a null value means there is no cover. Serves NAME-161, NAME-163.
/// </summary>
public interface ICoverGallery
{
    /// <summary>The front cover of a release or release group, telling of the share received, 0 to 1.</summary>
    Task<OnlineReply<byte[]>> GetFrontCoverAsync(
        string id, bool releaseGroup, IProgress<double> received, CancellationToken cancellationToken);

    /// <summary>A release's front cover, no larger than 1200 pixels.</summary>
    Task<OnlineReply<byte[]>> GetLargeFrontCoverAsync(string releaseId, CancellationToken cancellationToken);
}

/// <summary>A transport that can tell how much of an answer has arrived. Serves NAME-161.</summary>
public interface IProgressHttpTransport : IHttpTransport
{
    /// <summary>
    /// As <see cref="IHttpTransport.GetAsync"/>, telling of the share of the body received, 0 to 1,
    /// where the answer states its length.
    /// </summary>
    Task<HttpGetResponse> GetWithProgressAsync(
        Uri address, string userAgent, IProgress<double> received, CancellationToken cancellationToken);
}
