using System.Net;
using System.Net.Sockets;
using System.Threading;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Resources;

namespace Nct.Browser.Core;

public sealed record FetchedPage(Uri FinalUri, int StatusCode, string? ContentType, string? CharacterSet, byte[] Bytes)
{
    /// <summary>The final response's headers (response headers then
    /// content headers, duplicates preserved), populated by the real
    /// transports. CORS evaluation and script-visible header
    /// filtering read this (docs/cors-design.md §1); stub transports
    /// may leave it empty, in which case cross-origin evaluation
    /// fails closed and same-origin reads fall back to the
    /// ContentType/CharacterSet fields.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
}

/// <summary>Fetches pages as raw bytes. Decoding is the parser's job; the fetcher never interprets the body.</summary>
public class PageFetcher : IResourceFetcher
{
    private readonly HttpClient client;
    private readonly HttpClient? checkedClient;
    private readonly HttpClient? checkedNoCookiesClient;

    /// <summary>The session's cookie store. The default constructor wires
    /// it into both HTTP handlers, so stored cookies are sent and
    /// Set-Cookie responses are kept for the fetcher's lifetime. With
    /// injected clients the jar still backs document.cookie, but the
    /// clients' own handlers decide the wire behaviour.</summary>
    public CookieJar Cookies { get; } = new();

    /// <summary>The session's Web Storage (localStorage) store,
    /// in-memory unless the host replaces it with a file-backed
    /// instance (the app does, at %LOCALAPPDATA%\NctBrowser\
    /// storage.json). It backs the localStorage binding only; no
    /// transport reads it.</summary>
    public WebStorage Storage { get; set; } = new();

    /// <summary>The user-agent string every client of this fetcher
    /// sends. The script-visible navigator.userAgent returns the same
    /// string (DomBindings), so a page sees the identity the wire
    /// already presents.</summary>
    public const string UserAgentString = "NctBrowser/0.1";

    public PageFetcher() { client = CreateClient(true, Cookies); checkedClient = CreateCheckedClient(Cookies); checkedNoCookiesClient = CreateCheckedClient(null); }
    public PageFetcher(HttpClient client) => this.client = client;
    /// <summary>The checked client must use a handler with automatic redirects disabled.</summary>
    public PageFetcher(HttpClient client, HttpClient checkedClient) { this.client = client; this.checkedClient = checkedClient; }
    private static HttpClient CreateClient(bool allowRedirect, CookieJar cookies)
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, AllowAutoRedirect = allowRedirect, CookieContainer = cookies.Container, UseCookies = true });
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentString);
        return client;
    }

    // ---- Private-network gate plumbing (docs/private-network-access-plan.md)
    //
    // The checked transport connects through ConnectCallback below.
    // When an address gate is in scope for the calling async flow,
    // the fetch loop asks it to resolve and vet each hop's host
    // BEFORE the request is sent and pins the vetted address set on
    // the request; the callback then connects to exactly those
    // addresses. The checked set IS the connected set — the handler
    // never re-resolves, so there is no DNS-rebinding window between
    // the policy check and the connection. Without a gate in scope
    // the callback resolves and connects normally.
    private static readonly AsyncLocal<Func<Uri, CancellationToken, Task<IPAddress[]>>?> CurrentAddressGate = new();
    private static readonly HttpRequestOptionsKey<IReadOnlyList<IPAddress>> PinnedAddressesKey = new("Nct.PinnedAddresses");

    /// <summary>Scopes an address gate to checked fetches started
    /// from the current async flow. The gate resolves a hop URI's
    /// host, applies the caller's address policy (throwing to deny,
    /// before anything is sent), and returns the vetted addresses
    /// the transport must connect to. Dispose to restore the
    /// previous gate.</summary>
    public static IDisposable BeginAddressGate(Func<Uri, CancellationToken, Task<IPAddress[]>> gate)
    {
        var previous = CurrentAddressGate.Value;
        CurrentAddressGate.Value = gate;
        return new GateScope(previous);
    }

    private sealed class GateScope(Func<Uri, CancellationToken, Task<IPAddress[]>>? previous) : IDisposable
    {
        public void Dispose() => CurrentAddressGate.Value = previous;
    }

    /// <summary>The checked handler; with cookies == null it neither
    /// sends nor stores cookies (the credentials-omitted client the
    /// script-fetch CORS path uses for cross-origin hops).</summary>
    private static HttpClient CreateCheckedClient(CookieJar? cookies)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = cookies is not null,
            ConnectCallback = ConnectCheckedAsync,
        };
        if (cookies is not null) handler.CookieContainer = cookies.Container;
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentString);
        return client;
    }

    private static IReadOnlyList<KeyValuePair<string, string>> CollectHeaders(HttpResponseMessage response)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (var header in response.Headers)
            foreach (var value in header.Value) headers.Add(new(header.Key, value));
        foreach (var header in response.Content.Headers)
            foreach (var value in header.Value) headers.Add(new(header.Key, value));
        return headers;
    }

    private static async ValueTask<Stream> ConnectCheckedAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var request = context.InitialRequestMessage;
        IReadOnlyList<IPAddress> addresses;
        if (request is not null
            && request.Options.TryGetValue(PinnedAddressesKey, out var pinned)
            && pinned is { Count: > 0 }
            && request.RequestUri is { } requestUri
            && string.Equals(context.DnsEndPoint.Host, requestUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            // Pinned by the gate for this exact host: connect only
            // to the vetted set. (When a proxy is configured the
            // endpoint names the proxy, not the origin — the guard
            // above then falls through to ordinary resolution and
            // the gate's pre-send check stands unpinned; see the
            // plan's residual notes.)
            addresses = pinned;
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        }
        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) { last = ex; socket.Dispose(); }
        }
        throw last ?? new SocketException((int)SocketError.HostNotFound);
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
            // The address gate runs after the synchronous checks and
            // before the request exists on the wire: it resolves and
            // vets this hop, and its address set is pinned for the
            // connection (see ConnectCheckedAsync).
            IReadOnlyList<IPAddress>? pinned = null;
            if (CurrentAddressGate.Value is { } gate)
                pinned = await gate(current, cancellationToken);
            using var request = new HttpRequestMessage(new HttpMethod(method), current);
            if (pinned is not null) request.Options.Set(PinnedAddressesKey, pinned);
            if (body is not null)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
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
            return new(current, status, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response) };
        }
    }

    /// <summary>Script fetch() transport (docs/cors-design.md): the
    /// checked redirect loop with per-hop origin awareness. Each hop
    /// runs the caller's policy check before sending; a hop the
    /// caller's predicate calls cross-origin goes WITHOUT cookies
    /// (credentials-omitted — the binding has no credentials option)
    /// and carries the serialized page Origin header, while a
    /// same-origin hop uses the cookie-carrying client. The address
    /// gate in scope applies as for every checked fetch. CORS
    /// evaluation of the final response is the CALLER's job — this
    /// method returns the response with its headers either way,
    /// because a CORS failure means "sent but never exposed".</summary>
    public virtual async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(isCrossOrigin);
        ArgumentNullException.ThrowIfNull(check);
        var withCookies = checkedClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        var withoutCookies = checkedNoCookiesClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        var method = "GET";
        byte[]? body = null;
        string? contentType = null;
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            check(current);
            IReadOnlyList<IPAddress>? pinned = null;
            if (CurrentAddressGate.Value is { } gate)
                pinned = await gate(current, cancellationToken);
            var cross = isCrossOrigin(current);
            using var request = new HttpRequestMessage(new HttpMethod(method), current);
            if (pinned is not null) request.Options.Set(PinnedAddressesKey, pinned);
            if (cross && originHeader is not null)
                request.Headers.TryAddWithoutValidation("Origin", originHeader);
            if (body is not null)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
            }
            using var response = await (cross ? withoutCookies : withCookies).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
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
            return new(current, status, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response) };
        }
    }
    public virtual async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response) };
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
            if (contentType is not null) request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        }
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response) };
    }
}
