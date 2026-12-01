using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Resources;
using Nct.Layout.Browser;

namespace Nct.Browser.Core;

/// <summary>
/// One tab's navigation state: a document slot plus a generation counter.
/// A fetch that completes after a newer navigation started is discarded, never published.
/// </summary>
public sealed class BrowserSession(IHtmlByteParser parser, IResourceFetcher? fetcher = null)
{
    private readonly IResourceFetcher fetcher = fetcher ?? new PageFetcher();

    /// <summary>The session's host transport, also used for page resources by default.</summary>
    public IResourceFetcher ResourceFetcher => fetcher;

    /// <summary>The byte parser navigations import through (exposed so a
    /// page-context pipeline can import into its own document slot).</summary>
    public IHtmlByteParser Parser => parser;
    public BrowserDocumentSlot Documents { get; } = new();
    public int Generation { get; private set; }
    public Uri? CurrentUri { get; private set; }

    public async Task<HtmlImportResult> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var generation = ++Generation;
        BrowserDebugLog.Log("nav", $"fetch {uri}");
        var page = await fetcher.FetchAsync(uri, cancellationToken);
        if (generation != Generation) throw new OperationCanceledException("Navigation was superseded by a newer one.");
        var result = Documents.Load(parser, page.Bytes, page.CharacterSet);
        CurrentUri = page.FinalUri;
        BrowserDebugLog.Log("nav", $"loaded {page.FinalUri} status={page.StatusCode} bytes={page.Bytes.Length} charset={page.CharacterSet ?? "-"} diagnostics={result.Diagnostics.Count}");
        foreach (var diagnostic in result.Diagnostics) BrowserDebugLog.Log("import", diagnostic);
        return result;
    }

    /// <summary>Imports already-fetched bytes as the current navigation (used for local files and tests).</summary>
    public HtmlImportResult LoadBytes(ReadOnlyMemory<byte> bytes, string? encodingOverride = null)
    {
        Generation++;
        return Documents.Load(parser, bytes, encodingOverride);
    }
}
