namespace Nct.Browser.Core.JavaScript;

/// <summary>A completed page fetch: the checked transport's result,
/// with the final URL after redirects. Headers carries only the
/// SCRIPT-VISIBLE header set, already filtered by the host: all
/// response headers for a same-origin result, the CORS-exposed set
/// for a cross-origin one (docs/cors-design.md §3). Null when the
/// transport supplied no header set. StatusText is the final
/// response's reason phrase (empty over HTTP/2, which sends none);
/// Type is the Fetch response type the bindings expose ("basic",
/// "cors", "opaque", "opaqueredirect", "error"); Redirected names
/// whether the final URL differs from the requested one (never for
/// opaque, whose URL list is empty).</summary>
public sealed record PageFetchResult(int Status, string FinalUrl, string? ContentType, string? CharacterSet, byte[] Bytes, IReadOnlyList<KeyValuePair<string, string>>? Headers = null, string StatusText = "", string Type = "basic", bool Redirected = false);

/// <summary>A failed page fetch: a network or policy error, in
/// page-visible terms.</summary>
public sealed record PageFetchFailure(string Message);

/// <summary>The outcome of a dynamic classic script fetch (DS2):
/// the transport's final status and URL and the response bytes
/// with their declared charset, unfiltered - no header set is
/// exposed to the page. When the request carried a CORS mode
/// (DS4), the host has already evaluated the grant: a result
/// here is a response the page may use, and a grant failure
/// arrives as a PageFetchFailure instead. The bindings decode
/// the bytes through the shared text-decoding boundary, exactly
/// as the navigation pass does for its own script fetches.</summary>
public sealed record PageScriptFetchResult(int Status, string FinalUrl, byte[] Bytes, string? CharacterSet, string? ContentType);

/// <summary>The CORS mode a dynamic classic script's fetch
/// resolves through (DS4): the element's crossorigin state,
/// snapshotted at preparation. None is no CORS mode at all --
/// the ordinary checked fetch, whose response executes
/// whatever the transport delivers. Anonymous is a CORS-mode
/// request with the same-origin credentials rule (an Origin header; cookies on same-origin hops only, none cross-origin);
/// UseCredentials is a CORS-mode request with credentials. In
/// both CORS modes a cross-origin response must carry a CORS
/// grant for the page origin before its source may execute --
/// a missing or invalid grant is a resource failure.</summary>
public enum PageScriptCorsMode { None, Anonymous, UseCredentials }

/// <summary>The one CORS-settings-attribute mapping for every
/// subresource loader (surface 4): the HTML CORS settings
/// attribute rule (HTML §2.5.4 — missing value default No CORS;
/// invalid and empty value default Anonymous; "use-credentials",
/// ASCII case-insensitive, is Use Credentials; anything else
/// present is Anonymous), shared by parser-inserted and dynamic
/// scripts, module scripts, stylesheets and images so no loader
/// re-derives it.</summary>
public static class SubresourceCorsMode
{
    public static PageScriptCorsMode FromCrossoriginAttribute(string? attribute) =>
        attribute is null ? PageScriptCorsMode.None
        : string.Equals(attribute, "use-credentials", StringComparison.OrdinalIgnoreCase) ? PageScriptCorsMode.UseCredentials
        : PageScriptCorsMode.Anonymous;
}

/// <summary>One dynamic classic script request as the
/// coordinator resolved it (DS4): the URL (unresolved -- the
/// host resolves it against the page, as for Fetch) and the
/// request configuration the fetch must use. This is the one
/// configuration object for classic script fetches: the host
/// resolves it through the same configuration path the module
/// transport uses, never a parallel classic-only path.</summary>
public sealed record PageClassicScriptRequest(string Url, PageScriptCorsMode CorsMode);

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
/// mode ("cors", "same-origin" or "no-cors"), the referrer policy
/// (for the non-cors Origin degradation) and the redirect mode
/// ("follow", "error" or "manual"). A serialised origin and a
/// preflight-response evaluator ride alongside for the CORS layers;
/// without an evaluator an unsafe hop fails closed. Options outside
/// the supported subset never get here — the bindings reject them
/// first.</summary>
public sealed record PageFetchRequest(string Url, string Method, IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[]? Body, string? ContentType, string Credentials, string Mode, string Redirect = "follow",
    string ReferrerPolicy = "", string? SerializedOrigin = null,
    EvaluatePreflightResponse? EvaluatePreflight = null);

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

    /// <summary>Starts a dynamic classic script fetch (DS2,
    /// configuration DS4): a GET whose request configuration the
    /// host resolves through the same configuration path the
    /// module transport uses. With no CORS mode it is the
    /// checked transport alone (the per-hop policy check and
    /// the private-network address gate, with subresource
    /// cookies) and NO CORS evaluation - the response's status
    /// alone decides resource success. With a CORS mode it is
    /// the script transport in CORS mode (Origin header, the
    /// mode's credentials rule, the same per-hop policy and
    /// address gate), and a cross-origin response without a
    /// CORS grant for the page origin is a resource failure
    /// before its source is used. The completion is invoked on
    /// the engine's task queue, never inline and never on a
    /// transport continuation thread; a page torn down before
    /// completion simply never completes. The default fails
    /// closed: a host that cannot serve classic scripts reports
    /// a resource failure for every request.</summary>
    void FetchClassicScript(PageClassicScriptRequest request, Action<PageScriptFetchResult?, PageFetchFailure?> completion)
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

    /// <summary>Notifies the host that a stylesheet-bearing
    /// element (a &lt;link&gt; or a &lt;style&gt;) may have changed
    /// state: inserted, removed, or its href/rel/text mutated.
    /// The bindings collect candidates from the mutation journal
    /// and forward them at the post-operation boundary (the DS1
    /// trigger model), validating nothing themselves -- the host
    /// reconciles the element against the document's CURRENT
    /// state and owns every consequence: fetching a newly
    /// connected stylesheet link through the checked transport,
    /// applying its sheet to the cascade at document position,
    /// retracting a sheet whose element left the document or
    /// stopped being a stylesheet link, and settling the
    /// element's load/error through the engine. The id may name
    /// a node that has since been released; the host cleans up
    /// by id. The default ignores the notification: a host with
    /// no cascade of its own has nothing to reconcile.</summary>
    void ReconcileStylesheetElement(string nodeId) { }

    /// <summary>Notifies the host that the page's adopted stylesheets
    /// changed (Stage 3 CSSOM lane, queue 8.2): an adoptedStyleSheets
    /// set, an in-place list mutation, or a replace()/replaceSync()/
    /// disabled/media change on an adopted sheet. The host re-reads
    /// the adopted lists and refreshes the cascade's derived state,
    /// as it does after any other sheet-set change. The default
    /// ignores the notification: a host with no cascade of its own
    /// has nothing to refresh.</summary>
    void AdoptedStyleSheetsChanged() { }

    /// <summary>Pushes a script-mutated document sheet's serialized
    /// text to the host (G2): a CSSOM insertRule/deleteRule or
    /// selector/name/media write on a &lt;style&gt; sheet. The host
    /// stores it as the element's override and applies it to the
    /// cascade synchronously, so the next computed-style read
    /// observes the mutation; a null text clears the override
    /// (the element's text changed, superseding script edits).
    /// The default ignores the notification.</summary>
    void SetDocumentSheetOverride(string nodeId, string? cssText) { }
}
