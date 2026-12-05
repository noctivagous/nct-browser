namespace Nct.Browser.Core.JavaScript;

/// <summary>A completed page fetch: the checked transport's result,
/// with the final URL after redirects. Headers carries only the
/// SCRIPT-VISIBLE header set, already filtered by the host: all
/// response headers for a same-origin result, the CORS-exposed set
/// for a cross-origin one (docs/cors-design.md §3). Null when the
/// transport supplied no header set. StatusText is the final
/// response's reason phrase (empty over HTTP/2, which sends none);
/// Type is the Fetch response type the bindings expose ("basic",
/// "cors", "opaqueredirect", "error"); Redirected names whether the
/// final URL differs from the requested one.</summary>
public sealed record PageFetchResult(int Status, string FinalUrl, string? ContentType, string? CharacterSet, byte[] Bytes, IReadOnlyList<KeyValuePair<string, string>>? Headers = null, string StatusText = "", string Type = "basic", bool Redirected = false);

/// <summary>A failed page fetch: a network or policy error, in
/// page-visible terms.</summary>
public sealed record PageFetchFailure(string Message);

/// <summary>The outcome of a dynamic classic script fetch (DS2):
/// the checked transport's final status and URL and the response
/// bytes with their declared charset, unfiltered - a classic
/// script is not CORS-gated, so no header set is exposed or
/// evaluated and no origin grant is required for the source to
/// execute. The bindings decode the bytes through the shared
/// text-decoding boundary, exactly as the navigation pass does
/// for its own script fetches.</summary>
public sealed record PageScriptFetchResult(int Status, string FinalUrl, byte[] Bytes, string? CharacterSet);

/// <summary>The outcome of a dynamic module script fetch (DS3):
/// the module transport's final status and URL, the response
/// bytes with their declared charset, and the response's
/// content type. Unlike a classic script, a module script IS
/// CORS-gated: the host's module transport (the same one the
/// navigation pass's discovery uses) refuses a cross-origin
/// response without a CORS grant before it ever reaches this
/// record, so a result here is a response the page may use; the
/// bindings still decide resource success from the status and
/// the content type, as the pass's discovery does.</summary>
public sealed record PageModuleFetchResult(int Status, string FinalUrl, byte[] Bytes, string? CharacterSet, string? ContentType);

/// <summary>One fetch() call as the bindings parsed it (P3,
/// extended by the Tier-2 slice): the URL (unresolved — the bridge
/// resolves it against the page), the method, the author headers,
/// the string body bytes with their effective content type, the
/// credentials mode ("omit", "same-origin" or "include"), the fetch
/// mode ("cors" or "same-origin") and the redirect mode ("follow",
/// "error" or "manual"). Options outside the supported subset never
/// get here — the bindings reject them first.</summary>
public sealed record PageFetchRequest(string Url, string Method, IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[]? Body, string? ContentType, string Credentials, string Mode, string Redirect = "follow");

/// <summary>
/// The page's network surface, implemented by the host (the page
/// view) for one page context: the bindings' fetch() starts requests
/// here so URL resolution, the capability grant, CORS (including
/// preflight), redirect policy and cancellation stay with the
/// context that owns them — the bindings never touch a transport
/// directly. The completion is invoked on the engine's task queue,
/// never inline; a page torn down before completion simply never
/// completes (its promise never settles).
/// </summary>
public interface IPageNetworkBridge
{
    void Fetch(PageFetchRequest request, Action<PageFetchResult?, PageFetchFailure?> completion);

    /// <summary>Starts a dynamic classic script fetch (DS2): a
    /// GET through the host's checked transport (the per-hop
    /// policy check and the private-network address gate, with
    /// subresource cookies), with NO CORS evaluation - a classic
    /// script executes whatever the checked transport delivers,
    /// and the response's status alone decides resource success.
    /// The URL is unresolved; the host resolves it against the
    /// page, as for Fetch. The completion is invoked on the
    /// engine's task queue, never inline and never on a transport
    /// continuation thread; a page torn down before completion
    /// simply never completes. The default fails closed: a host
    /// that cannot serve classic scripts reports a resource
    /// failure for every request.</summary>
    void FetchClassicScript(string url, Action<PageScriptFetchResult?, PageFetchFailure?> completion)
        => completion(null, new PageFetchFailure("This host does not serve classic script fetches."));

    /// <summary>Starts a dynamic module script fetch (DS3): a
    /// GET through the host's module transport -- the checked
    /// transport in CORS mode (per-hop policy and the
    /// private-network address gate; a cross-origin response
    /// must carry a CORS grant for the page origin before its
    /// source is used), the same transport the navigation pass's
    /// module discovery uses. The URL is unresolved; the host
    /// resolves it against the page, as for Fetch. The
    /// completion is invoked on the engine's task queue, never
    /// inline and never on a transport continuation thread; a
    /// page torn down before completion simply never completes.
    /// The default fails closed: a host that cannot serve module
    /// scripts reports a resource failure for every request.
    /// </summary>
    void FetchModuleScript(string url, Action<PageModuleFetchResult?, PageFetchFailure?> completion)
        => completion(null, new PageFetchFailure("This host does not serve module script fetches."));
}
