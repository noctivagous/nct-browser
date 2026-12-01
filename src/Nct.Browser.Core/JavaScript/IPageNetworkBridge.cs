namespace Nct.Browser.Core.JavaScript;

/// <summary>A completed page fetch: the checked transport's result,
/// with the final URL after redirects.</summary>
public sealed record PageFetchResult(int Status, string FinalUrl, string? ContentType, string? CharacterSet, byte[] Bytes);

/// <summary>A failed page fetch: a network or policy error, in
/// page-visible terms.</summary>
public sealed record PageFetchFailure(string Message);

/// <summary>
/// The page's network surface, implemented by the host (the page
/// view) for one page context: the bindings' fetch() starts requests
/// here so URL resolution, the capability grant, redirect policy and
/// cancellation stay with the context that owns them — the bindings
/// never touch a transport directly. The completion is invoked on
/// the engine's task queue, never inline; a page torn down before
/// completion simply never completes (its promise never settles).
/// </summary>
public interface IPageNetworkBridge
{
    void Fetch(string url, Action<PageFetchResult?, PageFetchFailure?> completion);
}
