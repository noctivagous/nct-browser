using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The page-view a shell hosts. It owns the sequence of PageContexts: each
/// navigation builds its page inside a fresh context (fetch → import →
/// stylesheet, image and svg collection, every stage re-checking that its
/// generation is still the latest), and only a complete context is
/// published as the current page. Publishing disposes the previous context
/// — cancelling its token and releasing its JS engine and images — at the
/// replacement point.
///
/// Replacement and failure policy (decided with the PageContext slice):
/// the last displayed page stays live until the new one is ready to
/// publish. A failed or superseded navigation never clears, blanks or
/// half-overwrites the displayed page; the failure surfaces through the
/// navigation exception and LastNavigationError. Painting, layout, hit
/// testing and script dispatch all read the published context only, so
/// they can never touch another page's document or stale geometry.
/// </summary>
public sealed class BrowserPageView : IDisposable, IImageInfoProvider, IControlInfoProvider
{
    private readonly BrowserSession session;
    private readonly PageFetcher fetcher;
    private readonly HarfBuzzTextMeasurer measurer = new();
    private readonly IcuBidiResolver? bidiResolver = IcuBidiResolver.IsAvailable ? new IcuBidiResolver() : null;
    private readonly object gate = new();
    private PageContext? current;
    private PageContext? building;
    private int latestGeneration;

    private static readonly List<string> EmptyDiagnostics = [];

    public BrowserPageView(BrowserSession session, PageFetcher? fetcher = null)
    {
        this.session = session;
        this.fetcher = fetcher ?? new PageFetcher();
    }

    /// <summary>The viewport of the most recent layout (0 until the first).</summary>
    public double LastViewportWidth { get; private set; }
    public double LastViewportHeight { get; private set; }

    /// <summary>Author stylesheets collected for the current page (debug surface).</summary>
    public int AuthorSheetCount => current?.AuthorSheets.Count ?? 0;

    /// <summary>Images decoded for the current page (debug surface).</summary>
    public int ImageCount => current?.Images.Count ?? 0;

    /// <summary>Inline &lt;svg&gt; roots collected for the current page (debug surface).</summary>
    public int SvgCount => current?.SvgRoots.Count ?? 0;

    /// <summary>Diagnostics from the most recent RunScriptsAsync (debug surface).</summary>
    public IReadOnlyList<string> ScriptDiagnostics { get; private set; } = [];

    /// <summary>The published page context's generation (0 before any page).</summary>
    public int CurrentGeneration => current?.Generation ?? 0;

    /// <summary>Identifies the published layout snapshot (debug surface).</summary>
    public string LayoutSnapshotInfo => current?.LayoutSnapshotInfo ?? "no page";

    /// <summary>The message of the most recent failed navigation, if it was
    /// the latest one; a failed navigation leaves the displayed page live.</summary>
    public string? LastNavigationError { get; private set; }

    public Uri? CurrentUri => current?.Uri;
    public BrowserDocument? Document => current?.Document;
    public LayoutResult? Layout => current?.Layout;
    public IReadOnlyDictionary<string, ComputedStyle>? Styles => current?.Styles;
    /// <summary>Diagnostics from the current page's stylesheet collection.</summary>
    public List<string> StyleDiagnostics => current?.StyleDiagnostics ?? EmptyDiagnostics;

    /// <summary>Diagnostics from the current page's image collection.</summary>
    public List<string> ImageDiagnostics => current?.ImageDiagnostics ?? EmptyDiagnostics;

    // ---- Navigation ----

    public async Task<IReadOnlyList<string>> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var context = BeginContext(uri);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, context.Token);
            BrowserDebugLog.Log("nav", $"fetch {uri} (gen {context.Generation})");
            var page = await fetcher.FetchAsync(uri, linked.Token);
            ThrowIfSuperseded(context);
            var result = new BrowserDocumentSlot().Load(session.Parser, page.Bytes, page.CharacterSet);
            context.Document = result.Document;
            context.Uri = page.FinalUri;
            BrowserDebugLog.Log("nav", $"loaded {page.FinalUri} status={page.StatusCode} bytes={page.Bytes.Length} charset={page.CharacterSet ?? "-"} diagnostics={result.Diagnostics.Count}");
            foreach (var diagnostic in result.Diagnostics) BrowserDebugLog.Log("import", diagnostic);
            await CollectAuthorStylesAsync(context, page.FinalUri, linked.Token);
            ThrowIfSuperseded(context);
            await CollectImagesAsync(context, page.FinalUri, linked.Token);
            ThrowIfSuperseded(context);
            CollectSvgRoots(context);
            Publish(context);
            LastNavigationError = null;
            return result.Diagnostics;
        }
        catch (Exception ex)
        {
            AbandonContext(context);
            if (ex is OperationCanceledException)
            {
                BrowserDebugLog.Log("nav", $"navigation gen={context.Generation} aborted (superseded or cancelled)");
                throw;
            }
            if (IsLatest(context)) LastNavigationError = ex.Message;
            throw;
        }
    }

    /// <summary>Loads a page from bytes (files, tests): style elements apply;
    /// linked sheets and external scripts need a base URI and are diagnosed.
    /// Same publish policy as a network navigation.</summary>
    public async Task<IReadOnlyList<string>> LoadBytesAsync(byte[] bytes, string? encodingOverride = null)
    {
        var context = BeginContext(null);
        try
        {
            var result = new BrowserDocumentSlot().Load(session.Parser, bytes, encodingOverride);
            context.Document = result.Document;
            await CollectAuthorStylesAsync(context, null, context.Token);
            ThrowIfSuperseded(context);
            await CollectImagesAsync(context, null, context.Token);
            ThrowIfSuperseded(context);
            CollectSvgRoots(context);
            Publish(context);
            LastNavigationError = null;
            return result.Diagnostics;
        }
        catch (Exception ex)
        {
            AbandonContext(context);
            if (ex is not OperationCanceledException && IsLatest(context)) LastNavigationError = ex.Message;
            throw;
        }
    }

    /// <summary>Unregisters and disposes a context whose pipeline failed or
    /// was superseded, so the next BeginContext never sees it as building.</summary>
    private void AbandonContext(PageContext context)
    {
        lock (gate)
        {
            if (ReferenceEquals(building, context)) building = null;
        }
        context.Dispose();
    }

    /// <summary>Starts a navigation: a fresh context with the next
    /// generation. The previously building context (if any) is cancelled so
    /// its fetches abort promptly; the displayed page is not touched.</summary>
    private PageContext BeginContext(Uri? uri)
    {
        PageContext? previous;
        PageContext context;
        lock (gate)
        {
            context = new PageContext(++latestGeneration, uri);
            previous = building;
            building = context;
        }
        previous?.Cancel();
        return context;
    }

    private bool IsLatest(PageContext context)
    {
        lock (gate) return context.Generation == latestGeneration;
    }

    private void ThrowIfSuperseded(PageContext context)
    {
        if (!IsLatest(context) || context.Token.IsCancellationRequested)
            throw new OperationCanceledException("Navigation was superseded by a newer one.");
    }

    /// <summary>The replacement point: the complete context becomes the
    /// current page, and the previous page's context is disposed (its token
    /// cancelled, its JS engine and images released).</summary>
    private void Publish(PageContext context)
    {
        PageContext? old;
        lock (gate)
        {
            if (context.Generation != latestGeneration)
                throw new OperationCanceledException("Navigation was superseded by a newer one.");
            old = current;
            current = context;
            if (ReferenceEquals(building, context)) building = null;
        }
        BrowserDebugLog.Log("nav", $"published page context gen={context.Generation} uri={context.Uri}");
        old?.Dispose();
    }

    // ---- Resource collection (into the navigation's own context) ----

    /// <summary>Collects the inline &lt;svg&gt; elements the painter can paint
    /// into their replaced boxes, keyed by node id. Runs again after scripts,
    /// which may have inserted the svg (example.com's logo arrives that way).</summary>
    private static void CollectSvgRoots(PageContext context)
    {
        context.SvgRoots.Clear();
        var document = context.Document;
        if (document is null) return;
        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
            if (string.Equals(element.Name, "svg", StringComparison.OrdinalIgnoreCase))
                context.SvgRoots[element.Id] = element;
        if (context.SvgRoots.Count > 0) BrowserDebugLog.Log("paint", $"collected {context.SvgRoots.Count} inline svg root(s)");
    }

    private async Task CollectImagesAsync(PageContext context, Uri? baseUri, CancellationToken cancellationToken)
    {
        context.ImageDiagnostics.Clear();
        var document = context.Document;
        if (document is null) return;
        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            if (context.Token.IsCancellationRequested) return;
            if (!string.Equals(element.Name, "img", StringComparison.OrdinalIgnoreCase)) continue;
            if (context.Images.ContainsKey(element.Id)) continue;
            if (element.GetAttribute("src") is not { Length: > 0 } src) continue;
            if (baseUri is null) { context.ImageDiagnostics.Add($"image not fetched (no base URI): {src}"); continue; }
            try
            {
                var fetched = await fetcher.FetchAsync(new Uri(baseUri, src), cancellationToken);
                var image = SKImage.FromEncodedData(fetched.Bytes);
                if (image is null) { context.ImageDiagnostics.Add($"image did not decode: {src}"); continue; }
                context.Images[element.Id] = image;
                context.ImageSizes[element.Id] = (image.Width, image.Height);
            }
            catch (Exception ex) { context.ImageDiagnostics.Add($"image fetch failed ({src}): {ex.Message}"); }
        }
        BrowserDebugLog.Log("image", $"collected {context.Images.Count} image(s), {context.ImageDiagnostics.Count} diagnostic(s)");
        foreach (var diagnostic in context.ImageDiagnostics) BrowserDebugLog.Log("image", diagnostic);
    }

    public (double Width, double Height)? GetIntrinsicSize(string sourceNodeId) =>
        current is { } context && context.ImageSizes.TryGetValue(sourceNodeId, out var size) ? size : null;

    // ---- The control host contract, host side ----

    /// <summary>Intrinsic size for a control, from the engine's control
    /// contract. Also CREATES the control's state on first sight (value
    /// from the attribute, label from the element) — states live in the
    /// page context, so a relayout reuses them and navigation drops them.</summary>
    public ControlMetrics? GetControlMetrics(string sourceNodeId, ControlKind kind, double fontSize, FontFace face)
    {
        var context = current;
        if (context?.Document is not { } document) return null;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == sourceNodeId);
        if (node is null) return null;
        if (!context.Controls.TryGetValue(sourceNodeId, out var state))
        {
            state = new ControlState
            {
                NodeId = sourceNodeId,
                Kind = kind,
                Value = node.GetAttribute("value") ?? "",
                Placeholder = node.GetAttribute("placeholder"),
                Label = LabelOf(node),
            };
            state.Caret = state.Value.Length;
            context.Controls[sourceNodeId] = state;
        }
        state.FontSize = fontSize;
        state.Face = face;
        double textHeight = measurer.Measure("Ag", fontSize, face).Size.Height;
        if (kind == ControlKind.TextInput)
        {
            int size = 20;
            if (node.GetAttribute("size") is { } sizeAttr && int.TryParse(sizeAttr, out var parsed)) size = Math.Clamp(parsed, 1, 512);
            double charWidth = measurer.Measure("0", fontSize, face).Size.Width;
            if (charWidth <= 0) charWidth = fontSize * 0.6;
            return new ControlMetrics(size * charWidth + 10, textHeight + 9);
        }
        double labelWidth = state.Label.Length > 0 ? measurer.Measure(state.Label, fontSize, face).Size.Width : 0;
        return new ControlMetrics(Math.Max(24, labelWidth + 20), textHeight + 11);
    }

    private static string LabelOf(BrowserDocument.Node node)
    {
        if (string.Equals(node.Name, "input", StringComparison.OrdinalIgnoreCase))
        {
            if (node.GetAttribute("value") is { } value) return value;
            return (node.GetAttribute("type") ?? "").ToLowerInvariant() switch { "submit" => "Submit", "reset" => "Reset", _ => "" };
        }
        var parts = new List<string>();
        void Walk(BrowserDocument.Node n)
        {
            if (n.Kind == BrowserNodeKind.Text && n.Text is { } t) parts.Add(t);
            foreach (var child in n.Children) Walk(child);
        }
        Walk(node);
        return string.Join(" ", string.Join("", parts).Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static ControlPaintInfo? ControlPaintOf(PageContext context, string nodeId) =>
        context.Controls.TryGetValue(nodeId, out var state)
            ? new ControlPaintInfo(state.Kind, state.Value, state.Placeholder, state.Label, context.FocusedControlId == nodeId, state.Caret, state.FontSize, state.Face)
            : null;

    /// <summary>The current page's focused control, if any.</summary>
    public string? FocusedControlId => current?.FocusedControlId;

    /// <summary>Whether the focused control is a text input (the shell
    /// routes character input differently for text inputs and buttons).</summary>
    public bool FocusedIsTextInput =>
        current?.FocusedControlId is { } id && current.Controls.TryGetValue(id, out var state) && state.Kind == ControlKind.TextInput;

    public bool FocusControl(string nodeId)
    {
        var context = current;
        if (context is null || !context.Controls.ContainsKey(nodeId)) return false;
        context.FocusedControlId = nodeId;
        return true;
    }

    /// <summary>The page's controls as outside consumers see them (debug
    /// tools; the same records an accessibility tree would expose).</summary>
    public IReadOnlyList<ControlInfo> GetControls()
    {
        var context = current;
        if (context?.Document is not { } document) return [];
        var result = new List<ControlInfo>();
        foreach (var state in context.Controls.Values)
        {
            var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == state.NodeId);
            var box = context.Layout?.Fragments.FirstOrDefault(f => f.SourceNodeId == state.NodeId)?.BorderBox;
            string name = node?.GetAttribute("aria-label")
                ?? (state.Kind == ControlKind.Button ? state.Label : node?.GetAttribute("name") ?? node?.GetAttribute("placeholder") ?? "");
            result.Add(new ControlInfo(state.NodeId, state.Kind.ToString(), state.Kind == ControlKind.TextInput ? "textbox" : "button", name, state.Value, context.FocusedControlId == state.NodeId, box));
        }
        return result;
    }

    /// <summary>Inserts text at the focused text input's caret and fires
    /// the input event, as typing and paste do.</summary>
    public bool InsertText(string text)
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state) || state.Kind != ControlKind.TextInput) return false;
        state.Value = state.Value[..state.Caret] + text + state.Value[state.Caret..];
        state.Caret += text.Length;
        DispatchControlEvent(context, id, "input");
        return true;
    }

    /// <summary>One key against the focused control. Text inputs take
    /// editing keys (Backspace, Delete, arrows, Home, End) and single
    /// characters; a focused button takes Enter or Space as activation
    /// (its click event). Returns true when the key was consumed.</summary>
    public bool SendKey(string key)
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state)) return false;
        if (state.Kind == ControlKind.Button)
        {
            if (key is "Enter" or " " && context.Document is { } doc && context.JsEngine is { } engine
                && doc.Descendants(doc.DocumentNode).FirstOrDefault(n => n.Id == id) is { } node)
                return engine.DispatchClick(node);
            return false;
        }
        switch (key)
        {
            case "Backspace":
                if (state.Caret == 0) return false;
                state.Value = state.Value[..(state.Caret - 1)] + state.Value[state.Caret..];
                state.Caret--;
                break;
            case "Delete":
                if (state.Caret >= state.Value.Length) return false;
                state.Value = state.Value[..state.Caret] + state.Value[(state.Caret + 1)..];
                break;
            case "ArrowLeft": state.Caret = Math.Max(0, state.Caret - 1); return true;
            case "ArrowRight": state.Caret = Math.Min(state.Value.Length, state.Caret + 1); return true;
            case "Home": state.Caret = 0; return true;
            case "End": state.Caret = state.Value.Length; return true;
            default:
                if (key.Length == 1) return InsertText(key);
                return false;
        }
        DispatchControlEvent(context, id, "input");
        return true;
    }

    private static void DispatchControlEvent(PageContext context, string nodeId, string type)
    {
        if (context.JsEngine is not { } engine || context.Document is not { } document) return;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
        if (node is not null) engine.DispatchEvent(node, type);
    }

    private async Task CollectAuthorStylesAsync(PageContext context, Uri? baseUri, CancellationToken cancellationToken)
    {
        context.AuthorSheets.Clear();
        context.StyleDiagnostics.Clear();
        var document = context.Document;
        if (document is null) return;
        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            if (context.Token.IsCancellationRequested) return;
            if (string.Equals(element.Name, "style", StringComparison.OrdinalIgnoreCase))
            {
                context.AuthorSheets.Add(CssStylesheetParser.Parse(TextOf(element)));
            }
            else if (string.Equals(element.Name, "link", StringComparison.OrdinalIgnoreCase)
                     && (element.GetAttribute("rel")?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) ?? false)
                     && element.GetAttribute("href") is { Length: > 0 } href)
            {
                if (baseUri is null) { context.StyleDiagnostics.Add($"linked stylesheet not fetched (no base URI): {href}"); continue; }
                try
                {
                    var fetched = await fetcher.FetchAsync(new Uri(baseUri, href), cancellationToken);
                    context.AuthorSheets.Add(CssStylesheetParser.Parse(Decode(fetched)));
                }
                catch (Exception ex) { context.StyleDiagnostics.Add($"stylesheet fetch failed ({href}): {ex.Message}"); }
            }
        }
        foreach (var sheet in context.AuthorSheets) context.StyleDiagnostics.AddRange(sheet.Diagnostics);
        BrowserDebugLog.Log("style", $"collected {context.AuthorSheets.Count} author sheet(s), {context.AuthorSheets.Sum(sh => sh.Rules.Count)} rule(s), {context.StyleDiagnostics.Count} diagnostic(s)");
        foreach (var diagnostic in context.StyleDiagnostics) BrowserDebugLog.Log("style", diagnostic);
    }

    // ---- Scripts ----

    /// <summary>
    /// Executes the current page's scripts in document order against the DOM
    /// bindings: inline script text, and src scripts fetched relative to the
    /// page URI. defer/async are not honoured in v1 — everything runs after
    /// parsing, in order. A failing script is diagnosed and the rest still
    /// run. The run belongs to the context that was current when it started:
    /// if a newer navigation publishes meanwhile, the run's remaining work
    /// and its re-collection are discarded rather than written anywhere.
    /// </summary>
    public async Task<IReadOnlyList<string>> RunScriptsAsync(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var context = current;
        if (context?.Document is not { } document) return diagnostics;
        if (!JavaScriptCoreEngine.IsAvailable)
        {
            diagnostics.Add("JavaScriptCore is not present in this build; scripts skipped.");
            return diagnostics;
        }
        var scripts = document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "script", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (scripts.Length == 0) { ScriptDiagnostics = diagnostics; return diagnostics; }
        var engine = EnsureEngine(context, document);
        // Scripts may read layout (offsetWidth and friends): make sure
        // a snapshot exists at the shell's width before the first one
        // runs. Script mutations bump the document version, so the
        // next paint relayouts from the mutated document as usual.
        if (context.Layout is null && ReferenceEquals(current, context))
            Relayout(LastViewportWidth > 0 ? LastViewportWidth : 1024);
        BrowserDebugLog.Log("script", $"running {scripts.Length} script(s) in page context gen={context.Generation}");
        int index = 0;
        foreach (var script in scripts)
        {
            index++;
            string source;
            if (script.GetAttribute("src") is { Length: > 0 } src)
            {
                if (context.Uri is null) { diagnostics.Add($"script {index}: src not fetched (no base URI): {src}"); continue; }
                try { source = Decode(await fetcher.FetchAsync(new Uri(context.Uri, src), cancellationToken)); }
                catch (Exception ex) { diagnostics.Add($"script {index}: fetch failed ({src}): {ex.Message}"); continue; }
                if (!ReferenceEquals(current, context))
                {
                    diagnostics.Add("page was replaced while scripts ran; remaining scripts and results discarded");
                    return diagnostics;
                }
            }
            else source = TextOf(script);
            if (string.IsNullOrWhiteSpace(source)) continue;
            try { engine.Evaluate(source); }
            catch (JavaScriptException ex) { diagnostics.Add($"script {index}: {ex.Message}"); BrowserDebugLog.Log("script", $"script {index} threw: {ex.Message}"); }
            catch (ObjectDisposedException) { diagnostics.Add($"script {index}: the page's script context was disposed (page replaced)"); return diagnostics; }
        }
        if (!ReferenceEquals(current, context))
        {
            diagnostics.Add("page was replaced while scripts ran; results discarded");
            return diagnostics;
        }
        // Scripts may have inserted <style> or <img> elements (example.com's
        // script inserts its logo/paragraph styling exactly this way), so
        // both collections run again over the mutated document, into the
        // same context; the document version has moved, so the next
        // relayout recomputes the cascade.
        await CollectAuthorStylesAsync(context, context.Uri, cancellationToken);
        await CollectImagesAsync(context, context.Uri, cancellationToken);
        CollectSvgRoots(context);
        ScriptDiagnostics = diagnostics;
        return diagnostics;
    }

    /// <summary>Pumps the current page's script task queue (due timers and
    /// posted tasks, a microtask checkpoint after each) — the shell calls
    /// this on its own timer. Returns how many tasks ran.</summary>
    public int PumpScriptTasks(int maxTasks = 64) => current?.JsEngine?.RunTasks(maxTasks) ?? 0;

    /// <summary>Measures text with the view's measurer — the same numbers
    /// layout used. Exposed for the debug/comparison tooling.</summary>
    public TextMeasure MeasureText(string text, double fontSize, FontFace face) => measurer.Measure(text, fontSize, face);

    /// <summary>Errors thrown by the current page's tasks and timer callbacks.</summary>
    public IReadOnlyList<string> ScriptTaskErrors => current?.JsEngine?.TaskErrors ?? [];

    private static JavaScriptCoreEngine EnsureEngine(PageContext context, BrowserDocument document)
    {
        if (context.JsEngine is null)
        {
            context.JsEngine = new JavaScriptCoreEngine();
            BrowserDebugLog.Log("script", $"JavaScriptCore engine created for page context gen={context.Generation}");
        }
        context.JsEngine.BindDocument(document, new ControlBridge(context), new LayoutBridge(context));
        return context.JsEngine;
    }

    /// <summary>The script bindings' path back to this context's control
    /// states: element.value, element.focus() and document.activeElement
    /// all read and write the same states the painter and the shell use.</summary>
    private sealed class ControlBridge(PageContext context) : IControlBridge
    {
        public string? GetControlValue(string nodeId) =>
            context.Controls.TryGetValue(nodeId, out var state) ? state.Value : null;

        public void SetControlValue(string nodeId, string value)
        {
            if (context.Controls.TryGetValue(nodeId, out var state))
            {
                state.Value = value;
                state.Caret = Math.Min(state.Caret, value.Length);
            }
        }

        public string? FocusedControlId => context.FocusedControlId;

        public void FocusControl(string nodeId)
        {
            if (context.Controls.ContainsKey(nodeId)) context.FocusedControlId = nodeId;
        }
    }

    /// <summary>The layout bridge script reads offset sizes through:
    /// the union of the element's fragments in this context's current
    /// layout snapshot.</summary>
    private sealed class LayoutBridge(PageContext context) : IElementLayoutBridge
    {
        public (double Width, double Height)? GetOffsetSize(string nodeId)
        {
            if (context.Layout is not { } layout) return null;
            double left = double.PositiveInfinity, top = double.PositiveInfinity;
            double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
            foreach (var fragment in layout.Fragments)
            {
                if (fragment.SourceNodeId != nodeId) continue;
                var box = fragment.BorderBox;
                left = Math.Min(left, box.X); top = Math.Min(top, box.Y);
                right = Math.Max(right, box.X + box.Width); bottom = Math.Max(bottom, box.Y + box.Height);
            }
            return double.IsFinite(left) ? (right - left, bottom - top) : null;
        }
    }

    /// <summary>Evaluates a script in the current page's engine (debug
    /// tooling). Returns the result's managed form, like IJsEngine.Evaluate.</summary>
    public object? Evaluate(string script)
    {
        var context = current ?? throw new InvalidOperationException("No page is loaded.");
        var document = context.Document ?? throw new InvalidOperationException("No page is loaded.");
        if (!JavaScriptCoreEngine.IsAvailable) throw new NotSupportedException("JavaScriptCore is not present in this build.");
        return EnsureEngine(context, document).Evaluate(script);
    }

    // ---- Layout, paint, interaction (published context only) ----

    /// <summary>Runs the pipeline if the document, width or height changed since
    /// the last layout. Returns the current layout, or null when no page is loaded.</summary>
    public LayoutResult? Relayout(double viewportWidth, double viewportHeight = 768)
    {
        var context = current;
        if (context?.Document is not { } document) return null;
        if (context.Layout is not null && context.LaidOutVersion == document.Version && Math.Abs(context.LaidOutWidth - viewportWidth) < 0.5 && Math.Abs(context.LaidOutHeight - viewportHeight) < 0.5) return context.Layout;
        var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
        sheets.AddRange(context.AuthorSheets);
        context.Styles = Cascade.Compute(document, sheets, new CssMediaContext(viewportWidth, viewportHeight));
        var boxes = BoxGeneration.Generate(document, context.Styles, this, this);
        context.Layout = DocumentLayout.Layout(boxes, context.Styles, viewportWidth, viewportHeight, measurer, bidiResolver);
        context.LaidOutVersion = document.Version;
        context.LaidOutWidth = viewportWidth;
        context.LaidOutHeight = viewportHeight;
        LastViewportWidth = viewportWidth;
        LastViewportHeight = viewportHeight;
        BrowserDebugLog.Log("layout", $"viewport {viewportWidth}x{viewportHeight} gen={context.Generation} docVersion={document.Version} fragments={context.Layout.Fragments.Count} contentHeight={context.Layout.ContentHeight:F1}");
        foreach (var diagnostic in boxes.Diagnostics) BrowserDebugLog.Log("layout", $"box: {diagnostic}");
        foreach (var diagnostic in context.Layout.Diagnostics) BrowserDebugLog.Log("layout", diagnostic);
        return context.Layout;
    }

    /// <summary>Dispatches a click at a layout point: hit-tests the published
    /// context's snapshot, fires the listeners (bubbling) through that same
    /// context's script engine, and returns true when a listener prevented
    /// the default action. Layout and engine always come from one context,
    /// so a click can never land on another page's geometry or script.</summary>
    public bool DispatchClick(double x, double y)
    {
        var context = current;
        if (context?.Layout is not { } layout || context.Document is not { } document) return false;
        var fragment = layout.HitTest(x, y);
        if (fragment?.SourceNodeId is not { } nodeId) return false;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
        if (node is null) return false;
        // Control host: clicking a control focuses it (a text input's
        // caret goes to the end of its value); clicking anywhere else
        // moves focus off the controls. A button's activation IS the
        // click event dispatched below — form submission on activation
        // is not implemented in this slice.
        if (context.Controls.TryGetValue(nodeId, out var state))
        {
            context.FocusedControlId = nodeId;
            if (state.Kind == ControlKind.TextInput) state.Caret = state.Value.Length;
        }
        else context.FocusedControlId = null;
        return context.JsEngine is { } engine && engine.DispatchClick(node);
    }

    /// <summary>The page's canvas background: the html element's computed
    /// background-color, propagated to the whole canvas per CSS (the body's
    /// when html has none), white when the page sets neither.</summary>
    public SKColor PageBackground()
    {
        var context = current;
        if (context?.Document is not { } document || context.Styles is not { } styles) return SKColors.White;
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
        if (Relayout(viewportWidth) is { } laidOut && current is { } context && context.Styles is not null)
            FragmentPainter.Paint(canvas, laidOut, context.Styles, images: nodeId => context.Images.TryGetValue(nodeId, out var image) ? image : null, background: PageBackground(), svgRoots: context.SvgRoots, document: context.Document, controls: nodeId => ControlPaintOf(context, nodeId));
        else canvas.Clear(SKColors.White);
    }

    /// <summary>Renders the current page to a PNG at the given width (export/tests).
    /// The bitmap is at least the last known viewport height tall, filled with
    /// the page background, so it compares against a browser viewport shot.</summary>
    public byte[] RenderPng(double viewportWidth)
    {
        var currentLayout = Relayout(viewportWidth) ?? throw new InvalidOperationException("No page is loaded.");
        var context = current!;
        return FragmentPainter.RenderPng(currentLayout, context.Styles!, viewportWidth, images: nodeId => context.Images.TryGetValue(nodeId, out var image) ? image : null,
            background: PageBackground(), minHeight: LastViewportHeight, svgRoots: context.SvgRoots, document: context.Document, controls: nodeId => ControlPaintOf(context, nodeId));
    }

    /// <summary>If the point hits a fragment whose node is inside an anchor with
    /// an href, returns the absolute target URI; otherwise null.</summary>
    public string? HitTestLink(double x, double y)
    {
        var context = current;
        if (context?.Layout is not { } layout || context.Document is not { } document) return null;
        var fragment = layout.HitTest(x, y);
        if (fragment is null) return null;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == fragment.SourceNodeId)
                   ?? (document.DocumentNode.Id == fragment.SourceNodeId ? document.DocumentNode : null);
        for (var node2 = node; node2 is not null; node2 = node2.Parent)
        {
            if (node2.Kind == BrowserNodeKind.Element
                && string.Equals(node2.Name, "a", StringComparison.OrdinalIgnoreCase)
                && node2.GetAttribute("href") is { Length: > 0 } href)
                return context.Uri is null ? href : new Uri(context.Uri, href).ToString();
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
        lock (gate)
        {
            current?.Dispose();
            current = null;
            building?.Dispose();
            building = null;
        }
        measurer.Dispose();
    }
}
