using System.Net;
using System.Net.Sockets;
using System.IO.Compression;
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

    /// <summary>The final response's reason phrase (HTTP/1.1 only —
    /// HTTP/2 sends none, so the field reads empty there). The
    /// script-visible Response.statusText.</summary>
    public string StatusText { get; init; } = "";
}

/// <summary>The fetch() credentials mode, as the transport applies
/// it per hop: Omit never sends or stores cookies; SameOrigin only
/// on same-origin hops; Include on every hop (SameSite still
/// filters cross-site hops against the page initiator).</summary>
public enum ScriptCredentials { Omit, SameOrigin, Include }

/// <summary>The navigation response was handed to the shell's download manager.</summary>
public sealed class DownloadStartedException(Uri uri) : Exception($"Download started: {uri}")
{
    public Uri Uri { get; } = uri;
}

/// <summary>One script fetch() request for the script transport:
/// the target, method, author headers (Content-Type travels
/// separately as the body's), the body bytes, the credentials mode
/// and the page URI that initiates it (the SameSite initiator for
/// cross-origin credentialed hops).</summary>
/// <summary>The host's evaluator for one preflight response:
/// the transport sends the OPTIONS itself through
/// FetchPreflightAsync; deciding the grant stays with the host's
/// CORS policy (null fails the preflight closed).</summary>
public delegate (bool Ok, string Reason) EvaluatePreflightResponse(
    IReadOnlyList<KeyValuePair<string, string>> ResponseHeaders,
    string Method, IReadOnlyList<string> UnsafeHeaderNames, bool Credentialed);

/// <summary>One script fetch() request for the script transport:
/// the target, method, author headers (Content-Type travels
/// separately as the body's), the body bytes, the credentials mode
/// and the page URI that initiates it (the SameSite initiator for
/// cross-origin credentialed hops). The CORS state (surface 3):
/// the fetch mode (the loop denies cross-origin hops for
/// same-origin, taints opaque for no-cors, and CORS-evaluates for
/// cors), the serialised page origin (the Origin value and the
/// preflight identity), the fetch referrer policy (the non-cors
/// Origin degradation), and the host's preflight-response
/// evaluator.</summary>
public sealed record ScriptFetchRequest(Uri Uri, string Method, IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[]? Body, string? ContentType, ScriptCredentials Credentials, Uri? CookieInitiator,
    string Mode = "cors", string? SerializedOrigin = null, string ReferrerPolicy = "",
    EvaluatePreflightResponse? EvaluatePreflight = null);

/// <summary>Fetches pages as raw bytes. Decoding is the parser's job; the fetcher never interprets the body.</summary>
public class PageFetcher : IResourceFetcher
{
    private readonly HttpClient client;
    private readonly HttpClient? checkedClient;
    private readonly HttpClient? checkedNoCookiesClient;
    private readonly HttpClient downloadClient;
    private readonly bool rawNavigationTransport;

    /// <summary>When set, receives a successful attachment response and owns it if it returns true.</summary>
    public Func<Uri, HttpResponseMessage, bool, bool>? NavigationDownload { get; set; }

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

    /// <summary>The session's IndexedDB storage manager: one
    /// SQLite database per origin, in-memory unless the host
    /// replaces it with a directory-backed instance (the app
    /// does, at %LOCALAPPDATA%\NctBrowser\IndexedDB). It backs
    /// the indexedDB binding only; no transport reads it.</summary>
    public IndexedDb.IdbDatabaseManager IdbDatabases { get; set; } = new();

    /// <summary>The user-agent string every client of this fetcher
    /// sends. The script-visible navigator.userAgent returns the same
    /// string (DomBindings), so a page sees the identity the wire
    /// already presents.</summary>
    public const string UserAgentString = "NctBrowser/0.1";

    /// <summary>The Accept-Language every client of this fetcher
    /// sends (user ruling 2026-12-09, register LED-123): a constant
    /// en-US value matching the browser's build and test posture.
    /// Before this the fetcher composed User-Agent, Cookie and
    /// Origin but never Accept-Language, so language-negotiating
    /// servers (mozilla.org's bedrock) served their 48,529-byte
    /// language-selection document at the root URL instead of the
    /// 302 to the 113,342-byte /en-US/ homepage. A locale-derived
    /// value is a product feature for later (no locale-setting
    /// infrastructure exists); the constant is the ruled shape.</summary>
    public const string AcceptLanguageString = "en-US,en;q=0.9";

    /// <summary>Host-set override for the presented identity, or
    /// null (the default) to present UserAgentString. Headless
    /// tooling pins both engines to one user agent so a comparison
    /// measures rendering of the SAME served document rather than
    /// two different served variants; the override must be set
    /// before a fetcher is constructed (clients capture the string
    /// when they are built).</summary>
    public static string? UserAgentOverride { get; set; }

    /// <summary>The identity actually presented, on the wire and to
    /// scripts: the override when one is set, else UserAgentString.</summary>
    public static string EffectiveUserAgent => UserAgentOverride ?? UserAgentString;

    public PageFetcher() { client = CreateClient(true, Cookies); checkedClient = CreateCheckedClient(Cookies); checkedNoCookiesClient = CreateCheckedClient(null); downloadClient = CreateDownloadClient(Cookies); rawNavigationTransport = true; }
    public PageFetcher(HttpClient client) { this.client = client; downloadClient = client; }
    /// <summary>For an injected client, declare raw responses only when it does not auto-decompress.</summary>
    public PageFetcher(HttpClient client, bool rawResponses) : this(client) => rawNavigationTransport = rawResponses;
    /// <summary>The checked client must use a handler with automatic redirects disabled.</summary>
    public PageFetcher(HttpClient client, HttpClient checkedClient) { this.client = client; this.checkedClient = checkedClient; downloadClient = client; }
    private static HttpClient CreateDownloadClient(CookieJar cookies)
    {
        var result = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, AllowAutoRedirect = true, CookieContainer = cookies.Container, UseCookies = true });
        result.DefaultRequestHeaders.UserAgent.ParseAdd(EffectiveUserAgent);
        return result;
    }
    private static HttpClient CreateClient(bool allowRedirect, CookieJar cookies)
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, AllowAutoRedirect = allowRedirect, CookieContainer = cookies.Container, UseCookies = true });
        client.DefaultRequestHeaders.UserAgent.ParseAdd(EffectiveUserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", AcceptLanguageString);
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

    /// <summary>The checked handler. Cookies are NOT the handler's
    /// business on this transport (UseCookies = false): the fetch
    /// loops compose the Cookie header and store Set-Cookie values
    /// manually through the jar, per hop, with the request's
    /// initiator and kind known — that is what makes SameSite
    /// enforcement possible (see CookieJar). The two checked
    /// clients are therefore identical in configuration; both exist
    /// because the script-fetch path names them separately
    /// (credentials-carrying vs credentials-omitted hops), a
    /// distinction the loop now expresses through the header it
    /// composes rather than the client it picks.</summary>
    private static HttpClient CreateCheckedClient(CookieJar? cookies)
    {
        _ = cookies; // see above: the loops consult the jar, not the handler
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectCallback = ConnectCheckedAsync,
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(EffectiveUserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", AcceptLanguageString);
        return client;
    }

    /// <summary>Stores a response's Set-Cookie values (every hop,
    /// redirects included) through the jar's checked storage.</summary>
    private void StoreResponseCookies(Uri hopUri, HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var value in values) Cookies.SetCheckedCookies(hopUri, value);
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
    public virtual Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        => FetchCheckedAsync(uri, "GET", null, null, check, cancellationToken, cookieInitiator, cookieKind);

    public virtual async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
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
            // Cookies are composed manually (the handler's are off):
            // SameSite-filtered against the initiator for this hop.
            var cookieHeader = Cookies.GetCheckedCookieHeader(current, cookieInitiator, cookieKind, method);
            if (cookieHeader.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            if (body is not null)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
            }
            var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var transferred = false;
            try
            {
                StoreResponseCookies(current, response);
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
                // Only top-level checked navigations can become downloads. Subresources
                // and script fetches keep their ordinary checked-response semantics.
                if (cookieKind == CookieJar.RequestKind.TopLevel && response.IsSuccessStatusCode && IsAttachment(response) &&
                    NavigationDownload is { } handle && handle(current, response, false))
                {
                    transferred = true;
                    throw new DownloadStartedException(current);
                }
                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return new(current, status, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response), StatusText = response.ReasonPhrase ?? "" };
            }
            finally { if (!transferred) response.Dispose(); }
        }
    }

    /// <summary>The legacy script-fetch entry point (docs/cors-design.md):
    /// a plain GET in the same-origin credentials mode, kept for the
    /// callers and stub transports built on it (module scripts, the
    /// original fetch() subset). It delegates to the full request
    /// transport below.</summary>
    public virtual Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default) =>
        FetchForScriptRequestAsync(new ScriptFetchRequest(uri, "GET", [], null, null, ScriptCredentials.SameOrigin, null),
            isCrossOrigin, originHeader, check, cancellationToken);

    /// <summary>The full script-request transport (P3, CORS
    /// protocol in surface 3): the checked redirect loop with
    /// per-hop Fetch tainting, Origin and credentials. Each hop runs
    /// the caller's policy check before sending and takes the
    /// ambient address gate's pinned addresses. Tainting starts
    /// basic and sticks: the first hop that is not same-origin (as
    /// the caller classifies it) moves it to cors (cors mode) or
    /// opaque (no-cors mode); a same-origin-mode request to a
    /// cross-origin hop is a network error. Whether a hop is
    /// credentialed follows Fetch §4.6: include on every hop, or —
    /// with same-origin credentials — only while the tainting is
    /// still basic. A credentialed hop composes the jar's cookies
    /// (SameSite-filtered against the page initiator for cross-origin
    /// hops, unfiltered same-origin — same-origin is same-site) and
    /// stores the response's cookies; an uncredentialed hop does
    /// neither. The Origin value follows Fetch §3.2 from the sticky
    /// tainting (cors: always; basic non-GET/HEAD: referrer-policy
    /// degraded unless the mode is cors). An unsafe cors-mode hop is
    /// preceded by a preflight (§4.8) unless the preflight cache
    /// (§4.9) covers it. Redirects follow §4.5: credentialed targets
    /// fail, POST/303 rewrites drop the body and the request-body
    /// headers, and a hop that changes origin strips Authorization.
    /// CORS evaluation of the final response is the CALLER's job —
    /// this method returns the response with its headers either way,
    /// because a CORS failure means "sent but never exposed". Stub
    /// transports that override only the legacy GET entry point keep
    /// serving it; anything richer through a stub requires
    /// overriding this method.</summary>
    public virtual async Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest scriptRequest, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scriptRequest);
        ArgumentNullException.ThrowIfNull(isCrossOrigin);
        ArgumentNullException.ThrowIfNull(check);
        var withCookies = checkedClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        var withoutCookies = checkedNoCookiesClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        var method = scriptRequest.Method;
        byte[]? body = scriptRequest.Body;
        string? contentType = scriptRequest.ContentType;
        var authorHeaders = scriptRequest.Headers;
        var current = scriptRequest.Uri;
        var tainting = "basic";
        var origin = scriptRequest.SerializedOrigin ?? originHeader;
        for (var redirects = 0; ; redirects++)
        {
            check(current);
            IReadOnlyList<IPAddress>? pinned = null;
            if (CurrentAddressGate.Value is { } gate)
                pinned = await gate(current, cancellationToken);
            var cross = isCrossOrigin(current);
            if (tainting == "basic" && !cross)
            {
                // Main-fetch branch 1: same-origin first contact —
                // no mode check, no preflight, tainting stays basic.
            }
            else if (scriptRequest.Mode == "same-origin")
            {
                throw new HttpRequestException("fetch mode 'same-origin' forbids a chain that leaves same-origin; no request was sent.");
            }
            else if (scriptRequest.Mode == "no-cors")
            {
                tainting = "opaque";
            }
            else
            {
                tainting = "cors";
                await PreflightHopAsync(scriptRequest, method, authorHeaders, contentType, origin, current, check, cancellationToken);
            }
            var credentialed = scriptRequest.Credentials switch
            {
                ScriptCredentials.Omit => false,
                ScriptCredentials.Include => true,
                _ => tainting == "basic",
            };
            using var request = new HttpRequestMessage(new HttpMethod(method), current);
            if (pinned is not null) request.Options.Set(PinnedAddressesKey, pinned);
            if (ComputeOriginValue(tainting, method, scriptRequest.Mode, origin, scriptRequest.ReferrerPolicy, current, isCrossOrigin) is { } originValue)
                request.Headers.TryAddWithoutValidation("Origin", originValue);
            // Author headers split by .NET's header model: most are
            // request headers, but the entity headers (Content-Encoding,
            // Content-Language, ...) are CONTENT headers -- the request
            // collection refuses them (TryAddWithoutValidation returns
            // false) and they must be applied to the content below.
            // Dropping one silently is a live defect class: kevlar's
            // youtubei calls gzip their JSON body and say so with
            // Content-Encoding: gzip; without the header the server
            // received compressed bytes as plain JSON and answered
            // 400 "Invalid JSON payload received" (guide-400
            // diagnosis, 2026-12-05).
            List<KeyValuePair<string, string>>? contentHeaders = null;
            foreach (var (name, value) in authorHeaders)
            {
                if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue; // carried by the content, below
                if (!request.Headers.TryAddWithoutValidation(name, value))
                    (contentHeaders ??= new()).Add(new(name, value));
            }
            if (credentialed)
            {
                var initiator = cross ? scriptRequest.CookieInitiator ?? current : current;
                var cookieHeader = Cookies.GetCheckedCookieHeader(current, initiator, CookieJar.RequestKind.Subresource, method);
                if (cookieHeader.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            }
            if (body is not null)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
                if (contentHeaders is not null)
                    foreach (var (name, value) in contentHeaders)
                        request.Content.Headers.TryAddWithoutValidation(name, value);
            }
            using var response = await (credentialed ? withCookies : withoutCookies).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (credentialed) StoreResponseCookies(current, response);
            int status = (int)response.StatusCode;
            if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                if (redirects >= 20) throw new HttpRequestException("Too many redirects.");
                var next = new Uri(current, location);
                // Fetch §4.5: a redirect to a credentials-bearing URL
                // fails when the tainting is cors, or when the mode is
                // cors and the location origin differs from the request
                // origin (the caller classifies cross-origins).
                if (next.UserInfo.Length > 0
                    && (tainting == "cors" || (scriptRequest.Mode == "cors" && isCrossOrigin(next))))
                    throw new HttpRequestException("Redirect to a credentials-bearing URL is not allowed for a CORS request.");
                var originChanged = !string.Equals(next.Scheme, current.Scheme, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(next.Authority, current.Authority, StringComparison.OrdinalIgnoreCase);
                if ((status is 301 or 302 && method.Equals("POST", StringComparison.OrdinalIgnoreCase)) || (status == 303 && !method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)))
                {
                    method = "GET";
                    body = null;
                    contentType = null;
                    authorHeaders = StripHeaders(authorHeaders, JavaScript.FetchHeaderRules.IsRequestBodyHeaderName);
                }
                // Fetch §4.5: the moment another origin is seen, the
                // Authorization header is removed. Anything else rides
                // along. (The scheme + authority comparison is the
                // recorded approximation of same-origin; the canonical
                // origin comparison lives with the caller.)
                if (originChanged)
                    authorHeaders = StripHeaders(authorHeaders, JavaScript.FetchHeaderRules.IsCorsNonWildcardRequestHeaderName);
                current = next;
                continue;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new(current, status, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response), StatusText = response.ReasonPhrase ?? "" };
        }
    }

    /// <summary>The session's CORS-preflight cache (Fetch §4.9),
    /// consulted and populated by the script redirect loop.</summary>
    private readonly JavaScript.CorsPreflightCache preflightCache = new();

    /// <summary>The per-hop preflight gate (Fetch §4.4/§4.8): an
    /// unsafe cors-mode hop sends an OPTIONS preflight unless the
    /// cache covers the method and every unsafe header name. A
    /// failed preflight clears the (origin, URL) entries and is a
    /// network error — the actual request is never sent. A
    /// successful one stores its allow-list grants.</summary>
    private async Task PreflightHopAsync(ScriptFetchRequest scriptRequest, string method,
        IReadOnlyList<KeyValuePair<string, string>> authorHeaders, string? contentType,
        string? origin, Uri current, Action<Uri> check, CancellationToken cancellationToken)
    {
        var unsafeNames = JavaScript.FetchHeaderRules.CorsUnsafeRequestHeaderNames(EffectiveHeaders(authorHeaders, contentType));
        if (JavaScript.FetchHeaderRules.IsCorsSafelistedMethod(method) && unsafeNames.Count == 0) return;
        var credentialed = scriptRequest.Credentials == ScriptCredentials.Include;
        if (origin is null) throw new HttpRequestException("CORS preflight failed: the page has no establishable origin; the actual request was not sent.");
        var urlKey = current.GetLeftPart(UriPartial.Query);
        // Fetch §4.4: skip the preflight when the cache covers the
        // method (an entry match, or a safelisted method with the
        // use-preflight flag unset — always, here) and every unsafe
        // header name.
        if ((preflightCache.CoversMethod(origin, urlKey, credentialed, method)
                || JavaScript.FetchHeaderRules.IsCorsSafelistedMethod(method))
            && unsafeNames.All(name => preflightCache.CoversHeader(origin, urlKey, credentialed, name)))
            return;
        var preflight = await FetchPreflightAsync(current, method, unsafeNames, origin, check, cancellationToken);
        if (preflight.StatusCode is < 200 or > 299)
        {
            preflightCache.Clear(origin, urlKey);
            throw new HttpRequestException($"CORS preflight failed: the preflight response status was {preflight.StatusCode}; the actual request was not sent.");
        }
        var (ok, reason) = scriptRequest.EvaluatePreflight?.Invoke(preflight.Headers, method, unsafeNames, credentialed)
            ?? (false, "the preflight response cannot be evaluated by this transport.");
        if (!ok)
        {
            preflightCache.Clear(origin, urlKey);
            throw new HttpRequestException($"CORS preflight failed: {reason}; the actual request was not sent.");
        }
        preflightCache.Store(origin, urlKey, credentialed,
            SplitHeaderList(preflight.Headers, "Access-Control-Allow-Methods"),
            SplitHeaderList(preflight.Headers, "Access-Control-Allow-Headers"),
            JavaScript.CorsPreflightCache.ParseMaxAge(preflight.Headers));
    }

    /// <summary>The effective header set for the safelist
    /// computation: the author headers plus the body's content type
    /// (which travels beside the list), deduplicated.</summary>
    private static List<KeyValuePair<string, string>> EffectiveHeaders(
        IReadOnlyList<KeyValuePair<string, string>> authorHeaders, string? contentType)
    {
        var effective = authorHeaders.ToList();
        if (contentType is not null
            && !effective.Any(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
            effective.Add(new("Content-Type", contentType));
        return effective;
    }

    /// <summary>The per-hop Origin value (Fetch §3.2 "append a
    /// request Origin header"): tainting cors always sends the
    /// serialised origin; GET/HEAD sends none under any other
    /// tainting; otherwise (basic or opaque, non-GET/HEAD) the mode
    /// decides —
    /// cors sends the origin whole, any other mode degrades it per
    /// the fetch referrer policy (the empty policy resolves to
    /// strict-origin-when-cross-origin). A null page origin sends
    /// none.</summary>
    private static string? ComputeOriginValue(string tainting, string method, string mode,
        string? origin, string referrerPolicy, Uri current, Func<Uri, bool> isCrossOrigin)
    {
        if (origin is null) return null;
        if (tainting == "cors") return origin;
        if (method is "GET" or "HEAD") return null;
        if (mode == "cors") return origin;
        var value = origin;
        switch (referrerPolicy)
        {
            case "no-referrer":
                return "null";
            case "no-referrer-when-downgrade":
            case "strict-origin":
            case "strict-origin-when-cross-origin":
            case "":
                // The page scheme is not observable here; the
                // serialised origin carries it, so a downgrade is a
                // non-https target against an https page origin.
                if (origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    && !current.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                    return "null";
                break;
            case "same-origin":
                if (isCrossOrigin(current)) return "null";
                break;
        }
        return value;
    }

    private static List<KeyValuePair<string, string>> StripHeaders(
        IReadOnlyList<KeyValuePair<string, string>> headers, Func<string, bool> strip) =>
        headers.Where(h => !strip(h.Key)).ToList();

    private static List<string> SplitHeaderList(IReadOnlyList<KeyValuePair<string, string>> headers, string name) =>
        headers.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(h => h.Value.Split(',')).Select(v => v.Trim())
            .Where(v => v.Length > 0).ToList();

    /// <summary>A CORS preflight: one OPTIONS request, never
    /// credentialed, never redirected (a redirect or a non-2xx
    /// status is the caller's failure to report), carrying Origin,
    /// Accept: */* and the Access-Control-Request-* headers (Fetch
    /// §4.8 — the header names join with ",", deliberately not the
    /// combine form). The caller's policy check and the ambient
    /// address gate apply as for every checked request. Evaluating
    /// the response is the caller's job (the host's
    /// EvaluatePreflightResponse, or CorsPolicy.EvaluatePreflight).</summary>
    public virtual async Task<FetchedPage> FetchPreflightAsync(Uri uri, string requestMethod, IReadOnlyList<string> requestHeaderNames, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(check);
        var transport = checkedNoCookiesClient ?? throw new NotSupportedException("This transport cannot enforce redirect policy.");
        check(uri);
        IReadOnlyList<IPAddress>? pinned = null;
        if (CurrentAddressGate.Value is { } gate)
            pinned = await gate(uri, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Options, uri);
        if (pinned is not null) request.Options.Set(PinnedAddressesKey, pinned);
        if (originHeader is not null) request.Headers.TryAddWithoutValidation("Origin", originHeader);
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", requestMethod);
        if (requestHeaderNames.Count > 0)
            request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", string.Join(",", requestHeaderNames));
        using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new(uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response), StatusText = response.ReasonPhrase ?? "" };
    }
    public virtual async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        // With a download handler, retain the encoded representation until the
        // response is classified. Identity requests make byte-range resume safe.
        var raw = NavigationDownload is not null && rawNavigationTransport;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (raw) request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        var response = await (raw ? downloadClient : client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var transferred = false;
        try
        {
            var finalUri = response.RequestMessage?.RequestUri ?? uri;
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (response.IsSuccessStatusCode && IsAttachment(response) && NavigationDownload is { } handle && handle(finalUri, response, raw))
            {
                transferred = true;
                throw new DownloadStartedException(finalUri);
            }
            var (bytes, decoded) = raw ? await ReadDecodedContentAsync(response, cancellationToken) : (await response.Content.ReadAsByteArrayAsync(cancellationToken), false);
            var headers = CollectHeaders(response);
            if (decoded) headers = headers.Where(h => !h.Key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase) && !h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).ToArray();
            return new(finalUri, (int)response.StatusCode, mediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = headers, StatusText = response.ReasonPhrase ?? "" };
        }
        finally { if (!transferred) response.Dispose(); }
    }

    private static bool IsAttachment(HttpResponseMessage response) =>
        string.Equals(response.Content.Headers.ContentDisposition?.DispositionType, "attachment", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(response.Content.Headers.ContentType?.MediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase);

    private static async Task<(byte[] Bytes, bool Decoded)> ReadDecodedContentAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var encodings = response.Content.Headers.ContentEncoding.Where(e => !e.Equals("identity", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (encodings.Length == 0 || encodings.Any(e => !IsSupportedContentEncoding(e)))
            return (await response.Content.ReadAsByteArrayAsync(cancellationToken), false);
        await using var raw = await response.Content.ReadAsStreamAsync(cancellationToken);
        Stream decoded = raw;
        foreach (var encoding in encodings.Reverse()) decoded = WrapContentDecoder(decoded, encoding);
        await using (decoded)
        {
            using var buffer = new MemoryStream();
            await decoded.CopyToAsync(buffer, cancellationToken);
            return (buffer.ToArray(), true);
        }
    }

    public static bool IsSupportedContentEncoding(string encoding) => encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase) ||
        encoding.Equals("deflate", StringComparison.OrdinalIgnoreCase) || encoding.Equals("br", StringComparison.OrdinalIgnoreCase);

    public static Stream WrapContentDecoder(Stream source, string encoding) => encoding.ToLowerInvariant() switch
    {
        "gzip" => new GZipStream(source, CompressionMode.Decompress),
        "deflate" => new ZLibStream(source, CompressionMode.Decompress),
        "br" => new BrotliStream(source, CompressionMode.Decompress),
        _ => throw new NotSupportedException($"Unsupported content encoding: {encoding}")
    };

    /// <summary>Opens a user-initiated download response. Caller owns the response.</summary>
    public virtual async Task<HttpResponseMessage> OpenDownloadAsync(Uri uri, long? offset = null, string? validator = null, CancellationToken cancellationToken = default)
    {
        if (uri.Scheme is not ("http" or "https")) throw new NotSupportedException("Downloads require HTTP or HTTPS.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        if (offset is > 0)
        {
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
            if (!string.IsNullOrEmpty(validator)) request.Headers.TryAddWithoutValidation("If-Range", validator);
        }
        return await downloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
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
        return new(response.RequestMessage?.RequestUri ?? uri, (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentType?.CharSet, bytes) { Headers = CollectHeaders(response), StatusText = response.ReasonPhrase ?? "" };
    }
}
