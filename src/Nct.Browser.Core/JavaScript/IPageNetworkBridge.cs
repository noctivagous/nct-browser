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
}
