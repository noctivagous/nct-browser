namespace Nct.Browser.Core.Resources;

/// <summary>
/// Host resource transport returning buffered bytes and response metadata.
/// Cancellation is passed through to the operation. This contract does not
/// implement Fetch, origin checks, credentials policy, or streaming.
/// </summary>
public interface IResourceFetcher
{
    Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default);
    Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default);
    /// <summary>GET with policy checked before every request, including redirects. Implementations must not auto-follow redirects outside this check. The cookie arguments name the request's initiator and kind so the transport can enforce SameSite when it manages cookies; the defaults (no initiator, subresource) preserve the pre-SameSite behavior for callers without page context.</summary>
    Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot enforce redirect policy."));
    /// <summary>Checked request; redirect handling must validate each target before sending it.</summary>
    Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot enforce redirect policy."));
    /// <summary>Script fetch() transport: per-hop policy checks, cross-origin hops (per the caller's predicate) sent without credentials and with an Origin header, final response returned with its headers for the caller's CORS evaluation. The default fails closed.</summary>
    Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot carry script fetch."));
    /// <summary>The full script-request transport (P3): an explicit method, author headers, body and credentials mode, with the same per-hop checks and caller-side CORS evaluation. The default fails closed.</summary>
    Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest request, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot carry script requests."));
    /// <summary>A CORS preflight: one uncredentialed OPTIONS request carrying the Origin and Access-Control-Request-* headers, returned with its headers for the caller's evaluation. The default fails closed.</summary>
    Task<FetchedPage> FetchPreflightAsync(Uri uri, string requestMethod, IReadOnlyList<string> requestHeaderNames, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        => Task.FromException<FetchedPage>(new NotSupportedException("This transport cannot carry preflight requests."));
}
