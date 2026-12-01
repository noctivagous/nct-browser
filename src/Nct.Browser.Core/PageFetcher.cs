using Nct.Browser.Core.Resources;

namespace Nct.Browser.Core;

public sealed record FetchedPage(Uri FinalUri, int StatusCode, string? ContentType, string? CharacterSet, byte[] Bytes);

/// <summary>Fetches pages as raw bytes. Decoding is the parser's job; the fetcher never interprets the body.</summary>
public class PageFetcher : IResourceFetcher
{
    private readonly HttpClient client;
    private readonly HttpClient? checkedClient;

    /// <summary>The session's cookie store. The default constructor wires
    /// it into both HTTP handlers, so stored cookies are sent and
    /// Set-Cookie responses are kept for the fetcher's lifetime. With
    /// injected clients the jar still backs document.cookie, but the
    /// clients' own handlers decide the wire behaviour.</summary>
    public CookieJar Cookies { get; } = new();

    public PageFetcher() { client = CreateClient(true, Cookies); checkedClient = CreateClient(false, Cookies); }
    public PageFetcher(HttpClient client) => this.client = client;
    /// <summary>The checked client must use a handler with automatic redirects disabled.</summary>
    public PageFetcher(HttpClient client, HttpClient checkedClient) { this.client = client; this.checkedClient = checkedClient; }
    private static HttpClient CreateClient(bool allowRedirect, CookieJar cookies)
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, AllowAutoRedirect = allowRedirect, CookieContainer = cookies.Container, UseCookies = true });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NctBrowser/0.1");
        return client;
    }
    public virtual Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default)
        => FetchCheckedAsync(uri, "GET", null, null, check, cancellationToken);

    public virtual async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(check);
        var transport = checkedClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            check(current);
            using var request = new HttpRequestMessage(new HttpMethod(method), current);
            if (body is not null)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            }
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            int status = (int)response.StatusCode;
            if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                if (redirects >= 20) throw new HttpRequestException("Too many redirects.");
                current = new Uri(current, location);
                if ((status is 301 or 302 && method.Equals("POST", StringComparison.OrdinalIgnoreCase)) || (status == 303 && !method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)))
                {
                    method = "GET";
                    body = null;
                    contentType = null;
                }
                continue;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new(current, status, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes);
        }
    }
    public virtual async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes);
    }

    /// <summary>Fetches with an explicit method and body — form
    /// submission posts through here. Same return contract.</summary>
    public virtual async Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            if (contentType is not null) request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        }
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes);
    }
}
