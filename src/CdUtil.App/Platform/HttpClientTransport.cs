using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// Plain GET requests carrying the given user-agent and nothing that identifies anyone: no
/// cookies, no credentials, no tracing headers. Redirects are followed here so that a secure
/// request is never followed to an insecure address.
/// </summary>
// @spec NAME-040, NAME-081
public sealed class HttpClientTransport : IProgressHttpTransport, IDisposable
{
    private const int MaxRedirects = 10;

    private readonly ActivityCounters? _activity;

    // @spec UI-563
    public HttpClientTransport(ActivityCounters? activity = null) => _activity = activity;

    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        DefaultProxyCredentials = null,
        PreAuthenticate = false,
        ActivityHeadersPropagator = null,
    });

    public Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken)
        => GetFollowingAsync(address, userAgent, null, cancellationToken);

    // @spec NAME-161
    public Task<HttpGetResponse> GetWithProgressAsync(
        Uri address, string userAgent, IProgress<double> received, CancellationToken cancellationToken)
        => GetFollowingAsync(address, userAgent, received, cancellationToken);

    private async Task<HttpGetResponse> GetFollowingAsync(
        Uri address, string userAgent, IProgress<double>? received, CancellationToken cancellationToken)
    {
        for (var redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            var completion = received is null ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead;
            using var response = await _client.SendAsync(request, completion, cancellationToken).ConfigureAwait(false);
            if (redirects < MaxRedirects && IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
            {
                var next = new Uri(address, location);
                if (address.Scheme == Uri.UriSchemeHttps && next.Scheme == Uri.UriSchemeHttp)
                {
                    next = new UriBuilder(next) { Scheme = Uri.UriSchemeHttps, Port = next.IsDefaultPort ? -1 : next.Port }.Uri;
                }

                address = next;
                continue;
            }

            // Without progress SendAsync has already read the whole body, under the same token.
            var body = received is not null && response.Content.Headers.ContentLength is > 0 and var length
                ? await ReadTellingAsync(response.Content, length, received, cancellationToken).ConfigureAwait(false)
                : await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            // A download told of as it arrives has been counted already.
            if (received is null || response.Content.Headers.ContentLength is not > 0)
            {
                _activity?.AddDownloaded(body.Length);
            }

            return new HttpGetResponse((int)response.StatusCode, body);
        }
    }

    private async Task<byte[]> ReadTellingAsync(
        HttpContent content, long length, IProgress<double> received, CancellationToken cancellationToken)
    {
        using var body = new MemoryStream();
        using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            body.Write(buffer, 0, read);
            _activity?.AddDownloaded(read);
            received.Report((double)body.Length / length);
        }

        return body.ToArray();
    }

    /// <summary>Follows no redirect: the caller has chosen which host may be asked.</summary>
    // @spec REPAIR-002
    public async Task<HttpGetResponse> GetRangeAsync(
        Uri address, string userAgent, long from, long to, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        request.Headers.Range = new RangeHeaderValue(from, to);
        using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        _activity?.AddDownloaded(body.Length);
        return new HttpGetResponse((int)response.StatusCode, body);
    }

    public void Dispose() => _client.Dispose();

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
