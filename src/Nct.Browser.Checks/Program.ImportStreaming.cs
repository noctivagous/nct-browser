using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

internal partial class Program
{
    // ---- 320. streaming import equivalence (Stage 4 Step 3 Unit 2) ----
    // The production import path is the streaming chunk session; the
    // one-shot parser is the reference. Every document below must
    // import to the identical managed tree, compatibility mode and
    // diagnostics through either path. Scripts execute at their
    // parser boundary in the streaming path (Stage 4 Step 4) and in
    // the post-import pass in the reference.
    internal static void Section320()
    {
        if (!LexborHtmlParser.IsAvailable)
        {
            Console.WriteLine("320: skipped (no Lexbor)");
            return;
        }
        var documents = new (string Name, string Html)[]
        {
            ("empty", "<!doctype html><html><head><title>T</title></head><body></body></html>"),
            ("quirks", "<html><head></head><body><p>No doctype</p></body></html>"),
            ("nested", "<!doctype html><html><head></head><body><div class=\"a b\" id=\"d\"><span data-x=\"1&amp;2\">A&lt;B&gt;</span><!-- note --><p>tail</p></div></body></html>"),
            ("foster", "<!doctype html><html><head></head><body><table><tr><td id=\"cell\">C</td></tr></table><p>after</p></body></html>"),
            ("template", "<!doctype html><html><head></head><body><template id=\"t\"><p>Inert <b>content</b></p></template><p>live</p></body></html>"),
            ("svg", "<!doctype html><html><head></head><body><svg viewBox=\"0 0 10 10\"><foreignObject><div xmlns=\"http://www.w3.org/1999/xhtml\">x</div></foreignObject></svg></body></html>"),
            ("scripted", "<!doctype html><html><head><script>var a = 1;</script></head><body><p id=\"p\">P</p><script src=\"late.js\"></script></body></html>"),
        };
        foreach (var (name, html) in documents)
        {
            var bytes = Encoding.UTF8.GetBytes(html);
            var oneShot = new BrowserDocumentSlot().Load(new LexborHtmlParser(), bytes, "utf-8");
            var streamed = StreamingHtmlImport.Parse(new LexborHtmlParser(), bytes, "utf-8");
            Check(SerializeFor320(oneShot.Document) == SerializeFor320(streamed.Document),
                $"320: streaming import equivalence: {name} tree");
            Check(oneShot.Document.CompatMode == streamed.Document.CompatMode,
                $"320: streaming import equivalence: {name} compat mode");
            Check(string.Join("|", oneShot.Diagnostics) == string.Join("|", streamed.Diagnostics),
                $"320: streaming import equivalence: {name} diagnostics");
        }
        Check(LexborStreamingParser.LiveSessions() == 0 && LexborStreamingParser.LiveDocuments() == 0,
            "320: streaming import equivalence: no live sessions or documents leak");
        Console.WriteLine("320: streaming import equivalence checks passed");
    }

    // ---- 320b. gated prefix presentation (Stage 4 Step 3 Unit 3) ----
    // Prefixes present only for the scriptless-settled class: no script
    // elements, no unsettled external stylesheets, no non-plain style
    // elements. One prefix at most per import; later bytes invalidate
    // it; the final publication is unchanged. Pixels compare against a
    // one-shot reference view (NCT_ONE_SHOT_IMPORT forces the legacy
    // path for the reference only).
    internal static async Task Section320b()
    {
        if (!LexborHtmlParser.IsAvailable || !JavaScriptCoreEngine.IsAvailable)
        {
            Console.WriteLine("320: skipped prefix pins (no Lexbor or JSC)");
            return;
        }
        var savedPrefixMinimum = BrowserPageView.PrefixMinimumBytes;
        BrowserPageView.PrefixMinimumBytes = 0;
        try
        {
            await PrefixFlow320();
            await LateStyle320();
            await LateStructure320();
            await ScriptBoundary320();
            await LinkFallback320();
            await BelowFrontier320();
            await ScrollPins320();
            await ObserverPins320();
        }
        finally { BrowserPageView.PrefixMinimumBytes = savedPrefixMinimum; }
        Console.WriteLine("320: prefix presentation checks passed");
    }

    static byte[] Pixels320(BrowserPageView view, int width, int height)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, height));
        view.Paint(surface.Canvas, width, new SkiaSharp.SKRect(0, 0, width, height));
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static async Task<IReadOnlyList<string>> LoadOneShotAsync(BrowserPageView view, byte[] bytes)
    {
        Environment.SetEnvironmentVariable("NCT_ONE_SHOT_IMPORT", "1");
        try { return await view.LoadBytesAsync(bytes); }
        finally { Environment.SetEnvironmentVariable("NCT_ONE_SHOT_IMPORT", null); }
    }

    static async Task PrefixFlow320()
    {
        var body = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>block {i}</div>"));
        var html = "<style>body{margin:0}</style>" + body;
        var bytes = Encoding.UTF8.GetBytes(html);
        byte[]? prefixPixels = null;
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        StreamingPrefixDriver.FrontierPresentedForChecks = (context, frontier) =>
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            if (view.PaintImportingPrefixForChecks(context, surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768)))
            {
                using var image = surface.Snapshot();
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                prefixPixels = data.ToArray();
            }
        };
        try
        {
            view.SetViewport(400, 768);
            await view.LoadBytesAsync(bytes);
        }
        finally { StreamingPrefixDriver.FrontierPresentedForChecks = null; }
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: long block flow presents exactly one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "320: long block flow invalidates the prefix as later bytes arrive");
        Check(prefixPixels is not null, "320: long block flow paints its prefix before EOF");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "320: long block flow final publication clears the prefix");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(reference.LastStreamingPresentationsForChecks.Count == 0, "320: one-shot reference presents no prefix");
        Check(prefixPixels is not null && prefixPixels.SequenceEqual(Pixels320(view, 400, 768)),
            "320: long block flow prefix pixels equal the final top viewport");
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "320: streaming final pixels equal the one-shot reference (no stale committed consumers)");
    }

    static async Task LateStyle320()
    {
        // Late below-fold style: top viewport identical, prefix invalidated.
        var top = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>top {i}</div>"));
        var html = "<style>body{margin:0}</style>" + top + "<style>#late{color:red;height:30px}</style><div id='late'>late</div>";
        var bytes = Encoding.UTF8.GetBytes(html);
        byte[]? prefixPixels = null;
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        StreamingPrefixDriver.FrontierPresentedForChecks = (context, frontier) =>
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            if (view.PaintImportingPrefixForChecks(context, surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768)))
            {
                using var image = surface.Snapshot();
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                prefixPixels = data.ToArray();
            }
        };
        try
        {
            view.SetViewport(400, 768);
            await view.LoadBytesAsync(bytes);
        }
        finally { StreamingPrefixDriver.FrontierPresentedForChecks = null; }
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: late below-fold style presents one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "320: late below-fold style invalidates the prefix");
        Check(prefixPixels is not null && prefixPixels.SequenceEqual(Pixels320(view, 400, 768)),
            "320: late below-fold style leaves the top viewport identical");
        // Late top-affecting style: the prefix is corrected, not kept.
        var topHtml = "<style>body{margin:0}</style>" + top + "<style>div{color:red}</style>";
        var topBytes = Encoding.UTF8.GetBytes(topHtml);
        byte[]? stalePixels = null;
        using var correcting = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        StreamingPrefixDriver.FrontierPresentedForChecks = (context, frontier) =>
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            if (correcting.PaintImportingPrefixForChecks(context, surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768)))
            {
                using var image = surface.Snapshot();
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                stalePixels = data.ToArray();
            }
        };
        try
        {
            correcting.SetViewport(400, 768);
            await correcting.LoadBytesAsync(topBytes);
        }
        finally { StreamingPrefixDriver.FrontierPresentedForChecks = null; }
        Check(correcting.LastStreamingInvalidatedForChecks, "320: late top-affecting style invalidates the prefix");
        Check(stalePixels is not null && !stalePixels.SequenceEqual(Pixels320(correcting, 400, 768)),
            "320: late top-affecting style corrects the stale prefix pixels");
    }

    static async Task LateStructure320()
    {
        var pad = string.Concat(Enumerable.Range(0, 2000).Select(i => $"<div style='height:30px'>pad {i}</div>"));
        var html = "<style>body{margin:0}</style><table><tr><td>A</td></tr>" + pad + "<tr><td id='late-cell'>B</td></tr></table>";
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: late table row presents one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "320: late table row invalidates the prefix");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "320: late table row final pixels equal the one-shot reference");
        Check(view.Document!.GetElementById("late-cell") is { } late && late.Name == "td",
            "320: late table row keeps the late node in the final document");
    }

    static async Task ScriptBoundary320()
    {
        // Step 4 contract evolution (was ScriptFallback320): a
        // blocking inline script executes at its parser boundary,
        // settling the frontier, so a prefix may present after it.
        // Full-import fallback now applies only to unsettled imports
        // (async/defer/module queued, unsettled sheets); see the
        // section 321 fallback pins.
        var body = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>s {i}</div>"));
        var html = "<style>body{margin:0}</style><script>globalThis.step3ran = 41 + 1;</script>" + body;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: executed blocking script presents one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "320: executed blocking script still invalidates as later bytes arrive");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "320: executed blocking script publishes its final page");
        Check(Convert.ToDouble(view.Evaluate("globalThis.step3ran")) == 42, "320: blocking script executes at its frontier");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "320: executed blocking script final pixels equal the one-shot reference");
    }

    static async Task LinkFallback320()
    {
        var body = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>l {i}</div>"));
        var html = "<style>body{margin:0}</style><link rel='stylesheet' href='test.css'>" + body;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 0, "320: unsettled link presents no prefix (full-import fallback)");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "320: unsettled link still publishes its final page");
    }

    static async Task BelowFrontier320()
    {
        var body = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>g {i}</div>"));
        var html = "<style>body{margin:0} #top{width:100px;height:40px}</style><div id='top'></div>" + body + "<div id='deep' style='height:41px'>deep</div>";
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(!view.HasProvisionalLayout, "320: below-frontier reads see no stale prefix");
        Check(Convert.ToDouble(view.Evaluate("document.getElementById('top').offsetWidth")) == 100,
            "320: below-frontier fence reads the final geometry");
        Check(Convert.ToDouble(view.Evaluate("document.getElementById('deep').offsetHeight")) == 41,
            "320: below-frontier late element reads the final geometry");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(Convert.ToDouble(reference.Evaluate("document.getElementById('deep').offsetHeight")) == 41,
            "320: one-shot reference agrees on the late geometry");
    }

    static async Task ScrollPins320()
    {
        // Scroll state follows the final document, never the
        // frontier: a tall scriptless import presents a prefix,
        // then scrolls deep and paints.
        var rows = string.Concat(Enumerable.Range(0, 3000).Select(i =>
            i == 1500 ? "<div id='mark' style='height:30px'>mark</div>" : $"<div style='height:30px'>row {i}</div>"));
        var html = "<style>body{margin:0}</style>" + rows;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: scrolled page presents one prefix during import");
        Check(view.LastStreamingInvalidatedForChecks, "320: scrolled page invalidates the prefix as later bytes arrive");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        view.SetScrollOffset(0, 30000);
        reference.SetScrollOffset(0, 30000);
        Check(Convert.ToDouble(view.Evaluate("scrollY")) == 30000,
            "320: scrollY follows the shell-reported offset after a streaming import");
        Check(Convert.ToDouble(view.Evaluate("document.getElementById('mark').getBoundingClientRect().y")) ==
              Convert.ToDouble(reference.Evaluate("document.getElementById('mark').getBoundingClientRect().y")),
            "320: a below-fold rect follows the scroll offset on the final layout");
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "320: scrolled paint equals the one-shot reference scrolled identically");
    }

    static async Task ObserverPins320()
    {
        // Observers attach after the streaming import completes and
        // see only the final tree: no frontier state is ever
        // delivered as final.
        var rows = string.Concat(Enumerable.Range(0, 3000).Select(i =>
            i == 0 ? "<div id='first' style='height:30px'>first</div>" :
            i == 2999 ? "<div id='last' style='height:30px'>last</div>" : $"<div style='height:30px'>row {i}</div>"));
        var html = "<style>body{margin:0}</style>" + rows;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "320: observed page presents one prefix during import");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "320: observed page publishes its final page");
        view.Evaluate("window.__log = []; window.__obs = new MutationObserver(rs => { for (const r of rs) window.__log.push(r.type + ':' + r.addedNodes.length); });" +
            "__obs.observe(document.body, { childList: true });" +
            "document.body.appendChild(document.createElement('p'));");
        view.PumpScriptTasks();
        Check((string?)view.Evaluate("__log.join(',')") == "childList:1",
            "320: MutationObserver on a streaming-imported document delivers the post-load mutation");
        view.Evaluate("window.__io = {}; var io = new IntersectionObserver(es => { for (var e of es) window.__io[e.target.id] = e.isIntersecting; });" +
            "io.observe(document.getElementById('first')); io.observe(document.getElementById('last'));");
        view.PumpScriptTasks();
        string? ioState = null;
        for (int i = 0; i < 300; i++)
        {
            if ((bool?)view.Evaluate("window.__io.first === true && window.__io.last === false") == true)
            {
                ioState = "split";
                break;
            }
            view.PumpScriptTasks();
            await Task.Delay(10);
        }
        Check(ioState == "split",
            "320: IntersectionObserver separates visible from below-fold on the streaming-imported layout");
    }

    internal static string SerializeFor320(BrowserDocument document)
    {
        var sb = new StringBuilder();
        sb.Append("compat=").Append(document.CompatMode).Append(';');
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            sb.Append(node.Kind).Append(':').Append(node.Name ?? "").Append(':').Append(node.Namespace ?? "").Append(':');
            foreach (var attr in node.Attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
                sb.Append(attr.Key).Append('=').Append(attr.Value).Append(';');
            sb.Append('|').Append(node.Text ?? "").Append('#');
        }
        return sb.ToString();
    }
}
