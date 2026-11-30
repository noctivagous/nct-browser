using Nct.Layout.Browser;

namespace Nct.Browser.Core;

/// <summary>
/// One tab's navigation state: a document slot plus a generation counter.
/// A fetch that completes after a newer navigation started is discarded, never published.
/// </summary>
public sealed class BrowserSession(IHtmlByteParser parser, PageFetcher? fetcher = null)
{
    private readonly PageFetcher fetcher = fetcher ?? new PageFetcher();
    public BrowserDocumentSlot Documents { get; } = new();
    public int Generation { get; private set; }
    public Uri? CurrentUri { get; private set; }

    public async Task<HtmlImportResult> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var generation = ++Generation;
        var page = await fetcher.FetchAsync(uri, cancellationToken);
        if (generation != Generation) throw new OperationCanceledException("Navigation was superseded by a newer one.");
        var result = Documents.Load(parser, page.Bytes, page.CharacterSet);
        CurrentUri = page.FinalUri;
        return result;
    }

    /// <summary>Imports already-fetched bytes as the current navigation (used for local files and tests).</summary>
    public HtmlImportResult LoadBytes(ReadOnlyMemory<byte> bytes, string? encodingOverride = null)
    {
        Generation++;
        return Documents.Load(parser, bytes, encodingOverride);
    }
}
