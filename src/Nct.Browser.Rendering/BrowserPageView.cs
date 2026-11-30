using Nct.Browser.Core;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The page-view session a shell hosts: one BrowserSession plus the render
/// pipeline state (computed styles, current layout) for the loaded page.
/// Navigate fetches and imports; Relayout runs cascade → boxes → layout at a
/// viewport width; Paint draws the current fragments onto any canvas. Style
/// invalidation is whole-document, matching the engine's current contract:
/// any document version change makes the cached layout stale.
/// </summary>
public sealed class BrowserPageView : IDisposable
{
    private readonly BrowserSession session;
    private readonly HarfBuzzTextMeasurer measurer = new();
    private IReadOnlyDictionary<string, ComputedStyle>? styles;
    private LayoutResult? layout;
    private long laidOutVersion = -1;
    private double laidOutWidth;

    public BrowserPageView(BrowserSession session) => this.session = session;

    public Uri? CurrentUri => session.CurrentUri;
    public BrowserDocument? Document => session.Documents.Current;
    public LayoutResult? Layout => layout;
    public IReadOnlyDictionary<string, ComputedStyle>? Styles => styles;

    public async Task<IReadOnlyList<string>> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var result = await session.NavigateAsync(uri, cancellationToken);
        styles = null;
        layout = null;
        return result.Diagnostics;
    }

    /// <summary>Runs the pipeline if the document or width changed since the last
    /// layout. Returns the current layout, or null when no page is loaded.</summary>
    public LayoutResult? Relayout(double viewportWidth)
    {
        var document = Document;
        if (document is null) return null;
        if (layout is not null && laidOutVersion == document.Version && Math.Abs(laidOutWidth - viewportWidth) < 0.5) return layout;
        styles = Cascade.Compute(document, CssStylesheet.CreateUserAgent());
        var boxes = BoxGeneration.Generate(document, styles);
        layout = DocumentLayout.Layout(boxes, styles, viewportWidth, measurer);
        laidOutVersion = document.Version;
        laidOutWidth = viewportWidth;
        return layout;
    }

    /// <summary>Paints at the given viewport width, relayouting first if needed.</summary>
    public void Paint(SKCanvas canvas, double viewportWidth)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        canvas.Clear(SKColors.White);
        if (Relayout(viewportWidth) is { } current && styles is not null)
            FragmentPainter.Paint(canvas, current, styles);
    }

    /// <summary>Renders the current page to a PNG at the given width (export/tests).</summary>
    public byte[] RenderPng(double viewportWidth)
    {
        var current = Relayout(viewportWidth) ?? throw new InvalidOperationException("No page is loaded.");
        return FragmentPainter.RenderPng(current, styles!, viewportWidth);
    }

    public void Dispose() => measurer.Dispose();
}
