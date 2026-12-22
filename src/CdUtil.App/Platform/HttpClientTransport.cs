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
public sealed class HttpClientTransport : IHttpTransport, IDisposable
{
    private const int MaxRedirects = 10;

    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        DefaultProxyCredentials = null,
        PreAuthenticate = false,
        ActivityHeadersPropagator = null,
    });

    public async Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken)
    {
        for (var redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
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

            // SendAsync has already read the whole body, under the same token.
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return new HttpGetResponse((int)response.StatusCode, body);
        }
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
        return new HttpGetResponse((int)response.StatusCode, body);
    }

    public void Dispose() => _client.Dispose();

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
