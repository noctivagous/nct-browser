using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The page-view session a shell hosts: one BrowserSession plus the render
/// pipeline state (author stylesheets, computed styles, current layout) for
/// the loaded page. Navigate fetches and imports, then collects the page's
/// author stylesheets — &lt;style&gt; element text and linked sheets, in
/// document order — and parses them with the engine's CSS parser. RunScripts
/// executes the page's scripts against the DOM bindings. Relayout runs
/// cascade → boxes → layout at a viewport width; style invalidation is
/// whole-document, matching the engine's contract: any document version
/// change makes the cached layout stale.
/// </summary>
public sealed class BrowserPageView : IDisposable, IImageInfoProvider
{
    private readonly BrowserSession session;
    private readonly PageFetcher fetcher = new();
    private readonly HarfBuzzTextMeasurer measurer = new();
    private List<CssStylesheet> authorSheets = [];
    private readonly Dictionary<string, SKImage> images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Width, double Height)> imageSizes = new(StringComparer.Ordinal);
    private JavaScriptCoreEngine? jsEngine;
    private IReadOnlyDictionary<string, ComputedStyle>? styles;
    private LayoutResult? layout;
    private long laidOutVersion = -1;
    private double laidOutWidth;
    private double laidOutHeight;

    public BrowserPageView(BrowserSession session) => this.session = session;

    /// <summary>The viewport of the most recent layout (0 until the first).</summary>
    public double LastViewportWidth { get; private set; }
    public double LastViewportHeight { get; private set; }

    /// <summary>Author stylesheets collected for the current page (debug surface).</summary>
    public int AuthorSheetCount => authorSheets.Count;

    /// <summary>Images decoded for the current page (debug surface).</summary>
    public int ImageCount => images.Count;

    /// <summary>Diagnostics from the most recent RunScriptsAsync (debug surface).</summary>
    public IReadOnlyList<string> ScriptDiagnostics { get; private set; } = [];

    public Uri? CurrentUri => session.CurrentUri;
    public BrowserDocument? Document => session.Documents.Current;
    public LayoutResult? Layout => layout;
    public IReadOnlyDictionary<string, ComputedStyle>? Styles => styles;
    /// <summary>Diagnostics from the last stylesheet collection (parse problems, failed fetches).</summary>
    public List<string> StyleDiagnostics { get; } = [];

    public async Task<IReadOnlyList<string>> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ResetPageState();
        var result = await session.NavigateAsync(uri, cancellationToken);
        await CollectAuthorStylesAsync(session.CurrentUri, cancellationToken);
        await CollectImagesAsync(session.CurrentUri, cancellationToken);
        return result.Diagnostics;
    }

    /// <summary>Loads a page from bytes (files, tests): style elements apply;
    /// linked sheets and external scripts need a base URI and are diagnosed.</summary>
    public async Task<IReadOnlyList<string>> LoadBytesAsync(byte[] bytes, string? encodingOverride = null)
    {
        ResetPageState();
        var result = session.LoadBytes(bytes, encodingOverride);
        await CollectAuthorStylesAsync(null, default);
        await CollectImagesAsync(null, default);
        return result.Diagnostics;
    }

    private void ResetPageState()
    {
        jsEngine?.Dispose();
        jsEngine = null;
        foreach (var image in images.Values) image.Dispose();
        images.Clear();
        imageSizes.Clear();
        styles = null;
        layout = null;
    }

    /// <summary>Diagnostics from the last image collection (failed fetches/decodes).</summary>
    public List<string> ImageDiagnostics { get; } = [];

    private async Task CollectImagesAsync(Uri? baseUri, CancellationToken cancellationToken)
    {
        ImageDiagnostics.Clear();
        var document = Document;
        if (document is null) return;
        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            if (!string.Equals(element.Name, "img", StringComparison.OrdinalIgnoreCase)) continue;
            if (images.ContainsKey(element.Id)) continue;
            if (element.GetAttribute("src") is not { Length: > 0 } src) continue;
            if (baseUri is null) { ImageDiagnostics.Add($"image not fetched (no base URI): {src}"); continue; }
            try
            {
                var fetched = await fetcher.FetchAsync(new Uri(baseUri, src), cancellationToken);
                var image = SKImage.FromEncodedData(fetched.Bytes);
                if (image is null) { ImageDiagnostics.Add($"image did not decode: {src}"); continue; }
                images[element.Id] = image;
                imageSizes[element.Id] = (image.Width, image.Height);
            }
            catch (Exception ex) { ImageDiagnostics.Add($"image fetch failed ({src}): {ex.Message}"); }
        }
        BrowserDebugLog.Log("image", $"collected {images.Count} image(s), {ImageDiagnostics.Count} diagnostic(s)");
        foreach (var diagnostic in ImageDiagnostics) BrowserDebugLog.Log("image", diagnostic);
    }

    public (double Width, double Height)? GetIntrinsicSize(string sourceNodeId) =>
        imageSizes.TryGetValue(sourceNodeId, out var size) ? size : null;

    private async Task CollectAuthorStylesAsync(Uri? baseUri, CancellationToken cancellationToken)
    {
        authorSheets = [];
        StyleDiagnostics.Clear();
        var document = Document;
        if (document is null) return;
        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            if (string.Equals(element.Name, "style", StringComparison.OrdinalIgnoreCase))
            {
                authorSheets.Add(CssStylesheetParser.Parse(TextOf(element)));
            }
            else if (string.Equals(element.Name, "link", StringComparison.OrdinalIgnoreCase)
                     && (element.GetAttribute("rel")?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) ?? false)
                     && element.GetAttribute("href") is { Length: > 0 } href)
            {
                if (baseUri is null) { StyleDiagnostics.Add($"linked stylesheet not fetched (no base URI): {href}"); continue; }
                try
                {
                    var fetched = await fetcher.FetchAsync(new Uri(baseUri, href), cancellationToken);
                    authorSheets.Add(CssStylesheetParser.Parse(Decode(fetched)));
                }
                catch (Exception ex) { StyleDiagnostics.Add($"stylesheet fetch failed ({href}): {ex.Message}"); }
            }
        }
        foreach (var sheet in authorSheets) StyleDiagnostics.AddRange(sheet.Diagnostics);
        BrowserDebugLog.Log("style", $"collected {authorSheets.Count} author sheet(s), {authorSheets.Sum(sh => sh.Rules.Count)} rule(s), {StyleDiagnostics.Count} diagnostic(s)");
        foreach (var diagnostic in StyleDiagnostics) BrowserDebugLog.Log("style", diagnostic);
    }

    /// <summary>
    /// Executes the page's scripts in document order against the DOM bindings:
    /// inline script text, and src scripts fetched relative to the page URI.
    /// defer/async are not honoured in v1 — everything runs after parsing, in
    /// order. A failing script is diagnosed and the rest still run. Returns the
    /// diagnostics. Layout goes stale automatically via the document version.
    /// </summary>
    public async Task<IReadOnlyList<string>> RunScriptsAsync(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var document = Document;
        if (document is null) return diagnostics;
        if (!JavaScriptCoreEngine.IsAvailable)
        {
            diagnostics.Add("JavaScriptCore is not present in this build; scripts skipped.");
            return diagnostics;
        }
        var scripts = document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "script", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (scripts.Length == 0) { ScriptDiagnostics = diagnostics; return diagnostics; }
        var engine = EnsureEngine(document);
        BrowserDebugLog.Log("script", $"running {scripts.Length} script(s)");
        int index = 0;
        foreach (var script in scripts)
        {
            index++;
            string source;
            if (script.GetAttribute("src") is { Length: > 0 } src)
            {
                if (session.CurrentUri is null) { diagnostics.Add($"script {index}: src not fetched (no base URI): {src}"); continue; }
                try { source = Decode(await fetcher.FetchAsync(new Uri(session.CurrentUri, src), cancellationToken)); }
                catch (Exception ex) { diagnostics.Add($"script {index}: fetch failed ({src}): {ex.Message}"); continue; }
            }
            else source = TextOf(script);
            if (string.IsNullOrWhiteSpace(source)) continue;
            try { engine.Evaluate(source); }
            catch (JavaScriptException ex) { diagnostics.Add($"script {index}: {ex.Message}"); BrowserDebugLog.Log("script", $"script {index} threw: {ex.Message}"); }
        }
        // Scripts may have inserted <style> or <img> elements (example.com's
        // script inserts its logo/paragraph styling exactly this way), so
        // both collections run again over the mutated document; the document
        // version has moved, so the next relayout recomputes the cascade.
        await CollectAuthorStylesAsync(session.CurrentUri, cancellationToken);
        await CollectImagesAsync(session.CurrentUri, cancellationToken);
        ScriptDiagnostics = diagnostics;
        return diagnostics;
    }

    private JavaScriptCoreEngine EnsureEngine(BrowserDocument document)
    {
        if (jsEngine is null)
        {
            jsEngine = new JavaScriptCoreEngine();
            BrowserDebugLog.Log("script", "JavaScriptCore engine created");
        }
        jsEngine.BindDocument(document);
        return jsEngine;
    }

    /// <summary>Evaluates a script in the page's engine (debug tooling). Returns
    /// the result's managed form, like IJsEngine.Evaluate.</summary>
    public object? Evaluate(string script)
    {
        var document = Document ?? throw new InvalidOperationException("No page is loaded.");
        if (!JavaScriptCoreEngine.IsAvailable) throw new NotSupportedException("JavaScriptCore is not present in this build.");
        return EnsureEngine(document).Evaluate(script);
    }

    /// <summary>Runs the pipeline if the document, width or height changed since
    /// the last layout. Returns the current layout, or null when no page is loaded.</summary>
    public LayoutResult? Relayout(double viewportWidth, double viewportHeight = 768)
    {
        var document = Document;
        if (document is null) return null;
        if (layout is not null && laidOutVersion == document.Version && Math.Abs(laidOutWidth - viewportWidth) < 0.5 && Math.Abs(laidOutHeight - viewportHeight) < 0.5) return layout;
        var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
        sheets.AddRange(authorSheets);
        styles = Cascade.Compute(document, sheets, new CssMediaContext(viewportWidth, viewportHeight));
        var boxes = BoxGeneration.Generate(document, styles, this);
        layout = DocumentLayout.Layout(boxes, styles, viewportWidth, viewportHeight, measurer);
        laidOutVersion = document.Version;
        laidOutWidth = viewportWidth;
        laidOutHeight = viewportHeight;
        LastViewportWidth = viewportWidth;
        LastViewportHeight = viewportHeight;
        BrowserDebugLog.Log("layout", $"viewport {viewportWidth}x{viewportHeight} docVersion={document.Version} fragments={layout.Fragments.Count} contentHeight={layout.ContentHeight:F1}");
        foreach (var diagnostic in boxes.Diagnostics) BrowserDebugLog.Log("layout", $"box: {diagnostic}");
        foreach (var diagnostic in layout.Diagnostics) BrowserDebugLog.Log("layout", diagnostic);
        return layout;
    }

    /// <summary>Dispatches a click at a layout point: hit-tests, fires the
    /// listeners (bubbling) through the persistent script engine, and returns
    /// true when a listener prevented the default action.</summary>
    public bool DispatchClick(double x, double y)
    {
        var document = Document;
        if (layout is null || document is null || jsEngine is null) return false;
        var fragment = layout.HitTest(x, y);
        if (fragment?.SourceNodeId is not { } nodeId) return false;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
        return node is not null && jsEngine.DispatchClick(node);
    }

    /// <summary>The page's canvas background: the html element's computed
    /// background-color, propagated to the whole canvas per CSS (the body's
    /// when html has none), white when the page sets neither.</summary>
    public SKColor PageBackground()
    {
        var document = Document;
        if (document is null || styles is null) return SKColors.White;
        var root = document.DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        if (root is not null && ColorOf(root) is { } rootColor) return rootColor;
        var body = document.Descendants(document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase));
        return body is not null && ColorOf(body) is { } bodyColor ? bodyColor : SKColors.White;

        SKColor? ColorOf(BrowserDocument.Node element)
        {
            if (styles.TryGetValue(element.Id, out var style) && style.Get("background-color") is { } raw
                && CssColor.TryParse(raw, out var color) && color.A > 0)
                return new SKColor((byte)(color.R * 255), (byte)(color.G * 255), (byte)(color.B * 255), (byte)(color.A * 255));
            return null;
        }
    }

    /// <summary>Paints at the given viewport width, relayouting first if needed.</summary>
    public void Paint(SKCanvas canvas, double viewportWidth)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (Relayout(viewportWidth) is { } current && styles is not null)
            FragmentPainter.Paint(canvas, current, styles, images: nodeId => images.TryGetValue(nodeId, out var image) ? image : null, background: PageBackground());
        else canvas.Clear(SKColors.White);
    }

    /// <summary>Renders the current page to a PNG at the given width (export/tests).
    /// The bitmap is at least the last known viewport height tall, filled with
    /// the page background, so it compares against a browser viewport shot.</summary>
    public byte[] RenderPng(double viewportWidth)
    {
        var current = Relayout(viewportWidth) ?? throw new InvalidOperationException("No page is loaded.");
        return FragmentPainter.RenderPng(current, styles!, viewportWidth, images: nodeId => images.TryGetValue(nodeId, out var image) ? image : null,
            background: PageBackground(), minHeight: LastViewportHeight);
    }

    /// <summary>If the point hits a fragment whose node is inside an anchor with
    /// an href, returns the absolute target URI; otherwise null.</summary>
    public string? HitTestLink(double x, double y)
    {
        var document = Document;
        if (layout is null || document is null) return null;
        var fragment = layout.HitTest(x, y);
        if (fragment is null) return null;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == fragment.SourceNodeId)
                   ?? (document.DocumentNode.Id == fragment.SourceNodeId ? document.DocumentNode : null);
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current.Kind == BrowserNodeKind.Element
                && string.Equals(current.Name, "a", StringComparison.OrdinalIgnoreCase)
                && current.GetAttribute("href") is { Length: > 0 } href)
                return session.CurrentUri is null ? href : new Uri(session.CurrentUri, href).ToString();
        }
        return null;
    }

    private static string TextOf(BrowserDocument.Node element)
    {
        var builder = new StringBuilder();
        foreach (var child in element.Children)
            if (child.Kind == BrowserNodeKind.Text) builder.Append(child.Text);
        return builder.ToString();
    }

    private static string Decode(FetchedPage page)
    {
        if (page.CharacterSet is { Length: > 0 } charset)
        {
            try { return Encoding.GetEncoding(charset).GetString(page.Bytes); }
            catch (ArgumentException) { /* fall through to UTF-8 */ }
        }
        return Encoding.UTF8.GetString(page.Bytes);
    }

    public void Dispose()
    {
        jsEngine?.Dispose();
        foreach (var image in images.Values) image.Dispose();
        images.Clear();
        measurer.Dispose();
    }
}
