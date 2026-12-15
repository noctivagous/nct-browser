using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.IndexedDb;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using Nct.Layout.Browser;
using SkiaSharp;

/// <summary>All text under a document, space-joined (check helper).</summary>
internal static class FlightCheckHelpers
{
    public static string TextOfDoc(Nct.Layout.Browser.BrowserDocument document) =>
        string.Join(" ", document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == Nct.Layout.Browser.BrowserNodeKind.Text)
            .Select(n => n.Text));
}

/// <summary>The form page over the plain path; the submission (checked
/// path) lands on a page whose script rewrites its paragraph.</summary>
internal sealed class FormScriptFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("form:https://fs.test/land\nninput:q:v\nnsubmit:go:Go\nendform")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("text:before\nscript:document.querySelector('p').textContent = 'script ran'")));
    }
}

internal partial class Program
{

    // 307: script bindings must obtain fragment geometry through the fenced bridge.
    internal static Task Section307()
    {
// 307: script bindings must obtain fragment geometry through the fenced bridge.
{
    string? bindings = null;
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "src", "Nct.Browser.Core", "JavaScript");
        if (Directory.Exists(candidate)) { bindings = candidate; break; }
    }
    Check(bindings is not null, "307: geometry fence: locate script binding sources");
    foreach (var file in Directory.EnumerateFiles(bindings!, "*.cs", SearchOption.AllDirectories))
    {
        var source = File.ReadAllText(file);
        Check(!System.Text.RegularExpressions.Regex.IsMatch(source, @"\bcontext\s*\.\s*Layout\b|\.\s*Fragments\b"),
            "307: geometry fence: no direct fragment access in " + Path.GetFileName(file));
    }
}
        return Task.CompletedTask;
    }

    // ---- 307. Viewport-first prefix (WHATWG Stage 3 slice 1): provisional
    internal static async Task Section307b()
    {
// ---- 307. Viewport-first prefix (WHATWG Stage 3 slice 1): provisional
// prefix paint behind the completion fence; fenced geometry reads follow.
if (LexborHtmlParser.IsAvailable)
{
    var savedPrefixMinimum = BrowserPageView.PrefixMinimumBytes;
    BrowserPageView.PrefixMinimumBytes = 0;
    using var prefixView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    prefixView.SetViewport(400, 768);
    byte[]? provisionalPixels = null;
    bool prefixWasSeparate = false;
    prefixView.ContentChanged += () =>
    {
        if (!prefixView.HasProvisionalLayout || provisionalPixels is not null) return;
        prefixWasSeparate = prefixView.Layout is null && prefixView.LayoutCaptureSnapshot is null;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
        prefixView.Paint(surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        provisionalPixels = data.ToArray();
    };
    var prefixBody = string.Concat(Enumerable.Range(0, 120).Select(i => $"<div style='height:30px'>block {i}</div>"));
    await prefixView.LoadBytesAsync(Encoding.UTF8.GetBytes("<style>body{margin:0}</style>" + prefixBody));
    Check(provisionalPixels is not null && prefixWasSeparate, "307: viewport prefix: provisional paint leaves complete state unpublished");
    Check(!prefixView.HasProvisionalLayout && prefixView.Layout is not null, "307: viewport prefix: complete checkpoint clears provisional state");
    using var fullSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
    prefixView.Paint(fullSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
    using var fullImage = fullSurface.Snapshot();
    using var fullData = fullImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
    Check(provisionalPixels is not null && provisionalPixels.SequenceEqual(fullData.ToArray()),
        "307: viewport prefix: reduced live paint matches complete viewport pixels");
    using var earlyView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    earlyView.SetViewport(400, 768);
    bool earlyPrefixPainted = false;
    earlyView.PagePublished += () =>
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
        earlyView.Paint(surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
        earlyPrefixPainted = earlyView.HasProvisionalLayout && earlyView.Layout is null;
    };
    await earlyView.LoadBytesAsync(Encoding.UTF8.GetBytes("<style>body{margin:0}</style>" + prefixBody));
    Check(earlyPrefixPainted && earlyView.Layout is not null && !earlyView.HasProvisionalLayout,
        "307: viewport prefix: a paint immediately after publication precedes the complete checkpoint");
    BrowserPageView.PrefixMinimumBytes = savedPrefixMinimum;
}

if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedPrefixMinimum = BrowserPageView.PrefixMinimumBytes;
    BrowserPageView.PrefixMinimumBytes = 0;
    using var prefixFenceView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    prefixFenceView.SetViewport(400, 768);
    var blocks = string.Concat(Enumerable.Range(0, 120).Select(i => $"<div style='height:30px'>block {i}</div>"));
    await prefixFenceView.LoadBytesAsync(Encoding.UTF8.GetBytes("<style>body{margin:0} #top{width:100px;height:40px;border:3px solid}</style><div id='top'></div>" + blocks + "<div id='bottom' style='height:41px'></div>"));
    var prefixReads = new (string Name, string Expression)[]
    {
        ("getBoundingClientRect", "e.getBoundingClientRect().width === 106"),
        ("getClientRects", "e.getClientRects().length === 1 && e.getClientRects()[0].width === 106"),
        ("offsetWidth", "e.offsetWidth === 106"),
        ("offsetHeight", "document.getElementById('bottom').offsetHeight === 42"),
        ("clientWidth", "e.clientWidth === 100"),
        ("clientHeight", "e.clientHeight === 40"),
        ("clientLeft", "e.clientLeft === 3"),
        ("clientTop", "e.clientTop === 3"),
        ("elementFromPoint", "document.elementFromPoint(4,4) === e"),
        ("elementsFromPoint", "document.elementsFromPoint(4,4)[0] === e"),
    };
    var prefixBottomId = prefixFenceView.Document!.GetElementById("bottom")!.Id;
    foreach (var (name, expression) in prefixReads)
    {
        prefixFenceView.Evaluate("document.getElementById('bottom').style.height='41px'");
        prefixFenceView.Relayout(400, 768);
        var before = prefixFenceView.LayoutCaptureSnapshot;
        prefixFenceView.Evaluate("document.getElementById('bottom').style.height='42px'");
        Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: publish before " + name);
        Check(!prefixFenceView.ProvisionalContainsSourceForChecks(prefixBottomId),
            "307: viewport prefix: below-stop geometry is absent before " + name);
        var during = prefixFenceView.LayoutCaptureSnapshot;
        Check(before is { } b && during is { } d && ReferenceEquals(b.Committed, d.Committed),
            "307: viewport prefix: committed generation unchanged before " + name);
        var value = prefixFenceView.Evaluate("var e=document.getElementById('top'); " + expression);
        Check(value as bool? == true && !prefixFenceView.HasProvisionalLayout,
            "307: viewport prefix: " + name + " returns complete geometry and clears prefix");
    }
    var bailFixtures = new (string Name, string Markup)[]
    {
        ("float", "<div id='prefix-bail' style='float:left'>x</div>"),
        ("fixed", "<div id='prefix-bail' style='position:fixed'>x</div>"),
        ("absolute", "<div id='prefix-bail' style='position:absolute'>x</div>"),
        ("sticky", "<div id='prefix-bail' style='position:sticky'>x</div>"),
        ("transform", "<div id='prefix-bail' style='transform:translateY(1px)'>x</div>"),
        ("table", "<table id='prefix-bail'><tr><td>x</td></tr></table>"),
        ("flex", "<div id='prefix-bail' style='display:flex'><div>x</div></div>"),
        ("grid", "<div id='prefix-bail' style='display:grid'><div>x</div></div>"),
        ("multicol", "<div id='prefix-bail' style='column-count:2'>x</div>"),
        ("fragmentation", "<div id='prefix-bail' style='break-before:page'>x</div>"),
        ("overflow", "<div id='prefix-bail' style='overflow:hidden'>x</div>"),
        ("effects", "<div id='prefix-bail' style='opacity:0.5'>x</div>"),
        ("box-shadow", "<div id='prefix-bail' style='box-shadow:0 -3000px 0 20px red'>x</div>"),
        ("outline", "<div id='prefix-bail' style='outline:5px solid red'>x</div>"),
        ("border-radius", "<div id='prefix-bail' style='border-top-left-radius:50%'>x</div>"),
        ("negative-margin", "<div id='prefix-bail' style='margin-top:-1px'>x</div>"),
        ("transition-longhand", "<div id='prefix-bail' style='transition-property:all;transition-duration:1s'>x</div>"),
        ("generated-quote-before-stop", "<q id='prefix-bail'>quoted</q>"),
        ("preceding-counter-feeds-viewport", "<div id='prefix-bail' style='counter-increment:chapter'><style>#prefix-bail::before,#top::before{content:counter(chapter)}</style></div>"),
        ("overflow-ancestor", "<div id='prefix-bail' style='height:10px;overflow:hidden'><div style='height:80px'>clipped</div></div>"),
        ("overflow-after-stop", "<div id='prefix-bail'><div style='height:2000px'></div><div style='overflow:hidden;height:5px'>late</div></div>"),
        ("overflow-spill", "<div id='prefix-bail' style='overflow:hidden;height:10px'><div style='height:100px'>spill</div></div>"),
        ("overflow-scroll-container", "<div id='prefix-bail' style='overflow:auto;height:10px'><div style='height:100px'>scroll</div></div>"),
        ("overflow-display-contents", "<div id='prefix-bail' style='display:contents;overflow:hidden'><span>text</span></div>"),
        ("overflow-rule-pseudo", "<div id='prefix-bail'><style>#inner-rule::before{content:'x'}</style><hr id='inner-rule'></div>"),
        ("overflow-unlocatable", "<div id='prefix-bail' style='display:none;overflow:hidden'></div>"),
        ("overflow-zero-radius", "<hr id='prefix-bail' style='width:0;height:0;border-radius:50%'>"),
    };
    foreach (var (name, markup) in bailFixtures)
    {
        prefixFenceView.Evaluate("document.body.insertAdjacentHTML('afterbegin'," + System.Text.Json.JsonSerializer.Serialize(markup) + ")");
        var priorLog = BrowserDebugLog.Tail(1).LastOrDefault();
        Check(!prefixFenceView.PublishProvisionalForChecks() && !prefixFenceView.HasProvisionalLayout,
            "307: viewport prefix: " + name + " bails without publication");
        var logLines = BrowserDebugLog.Tail(100).ToList();
        var previousLine = priorLog is null ? -1 : logLines.LastIndexOf(priorLog);
        Check(logLines.Skip(previousLine + 1).Any(line => line.Contains("prefix bail-", StringComparison.Ordinal)),
            "307: viewport prefix: " + name + " logs its bail");
        Check(Convert.ToDouble(prefixFenceView.Evaluate("document.getElementById('bottom').offsetHeight")) == 42,
            "307: viewport prefix: " + name + " keeps the geometry fence functional");
        using (var singlePassView = new BrowserPageView(new BrowserSession(new LexborHtmlParser())))
        {
            singlePassView.SetViewport(400, 768);
            await singlePassView.LoadBytesAsync(Encoding.UTF8.GetBytes(
                "<style>body{margin:0} #top{width:100px;height:40px;border:3px solid}</style>" + markup +
                "<div id='top'></div>" + blocks + "<div id='bottom' style='height:42px'></div>"));
            Check(Convert.ToDouble(prefixFenceView.Evaluate("document.getElementById('bottom').offsetHeight")) ==
                  Convert.ToDouble(singlePassView.Evaluate("document.getElementById('bottom').offsetHeight")),
                "307: viewport prefix: " + name + " fallback geometry matches single-pass layout");
            using var bailedSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            using var singleSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            var priorSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
            try
            {
                BrowserPageView.SnapshotPaintEnabled = false;
                prefixFenceView.Paint(bailedSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
                singlePassView.Paint(singleSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            }
            finally { BrowserPageView.SnapshotPaintEnabled = priorSnapshotPaint; }
            using var bailedImage = bailedSurface.Snapshot();
            using var singleImage = singleSurface.Snapshot();
            using var bailedData = bailedImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var singleData = singleImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            Check(bailedData.ToArray().SequenceEqual(singleData.ToArray()),
                "307: viewport prefix: " + name + " fallback matches a single-pass viewport");
        }
        prefixFenceView.Evaluate("document.getElementById('prefix-bail').remove()");
        prefixFenceView.Relayout(400, 768);
    }
    // The only overflow exemption is a proven empty rule. Capture the
    // provisional frame before any geometry query forces completion.
    {
        var html = "<style>body{margin:0} #top{width:100px;height:40px}</style><hr id='empty-rule'><div id='top'></div>" + blocks + "<div id='bottom' style='height:42px'></div>";
        using var ruleView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        using var ruleControl = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        ruleView.SetViewport(400, 768); ruleControl.SetViewport(400, 768);
        await ruleView.LoadBytesAsync(Encoding.UTF8.GetBytes(html));
        await ruleControl.LoadBytesAsync(Encoding.UTF8.GetBytes(html));
        ruleView.Evaluate("document.getElementById('top').style.width='101px'");
        ruleControl.Evaluate("document.getElementById('top').style.width='101px'");
        Check(ruleView.PublishProvisionalForChecks() && ruleView.HasProvisionalLayout,
            "307: empty overflow rule publishes provisional layout");
        var savedSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
        try
        {
            BrowserPageView.SnapshotPaintEnabled = false;
            using var a = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            ruleView.Paint(a.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            Check(ruleView.HasProvisionalLayout, "307: empty overflow rule actually paints the provisional frame");
            using var ai = a.Snapshot(); using var ad = ai.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            const string geometry = "JSON.stringify([document.getElementById('top').offsetWidth,document.getElementById('bottom').offsetHeight])";
            var actual = ruleView.Evaluate(geometry) as string;
            var expected = ruleControl.Evaluate(geometry) as string;
            Check(actual == expected && actual == "[101,42]" && !ruleView.HasProvisionalLayout,
                "307: empty overflow rule preserves complete geometry");
            using var b = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            ruleControl.Paint(b.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            using var bi = b.Snapshot(); using var bd = bi.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            Check(ad.ToArray().SequenceEqual(bd.ToArray()), "307: empty overflow rule provisional pixels match full paint");
            ruleView.Evaluate("document.getElementById('top').style.width='102px'");
            Check(ruleView.PublishProvisionalForChecks(), "307: empty overflow rule publishes before mutation");
            ruleView.Evaluate("document.getElementById('empty-rule').appendChild(document.createElement('span'))");
            using var c = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            ruleView.Paint(c.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            Check(!ruleView.HasProvisionalLayout, "307: mutation between proof and paint discards the prefix");
            ruleControl.Evaluate("document.getElementById('top').style.width='102px'; document.getElementById('empty-rule').appendChild(document.createElement('span'))");
            Check((ruleView.Evaluate(geometry) as string) == (ruleControl.Evaluate(geometry) as string),
                "307: mutation fallback geometry matches single-pass layout");
            using var d = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            ruleControl.Paint(d.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            using var ci = c.Snapshot(); using var cd = ci.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var di = d.Snapshot(); using var dd = di.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            Check(cd.ToArray().SequenceEqual(dd.ToArray()), "307: mutation fallback pixels match single-pass paint");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshotPaint; }
    }
    // A generated-content diagnostic after the stop boundary may be
    // ignored only for this frame. Compare gated paint and both visible
    // and below-stop geometry against a full-layout control.
    foreach (var (name, lateMarkup) in new[]
    {
        ("quote", "<q id='late'>quoted</q>"),
        ("counter", "<div id='late' style='counter-increment:chapter'><style>#late::before{content:counter(chapter)}</style>late</div>"),
    })
    {
        var html = "<style>body{margin:0} #top{width:101px;height:40px;border:3px solid}</style>" +
            "<div id='top'></div>" + blocks + lateMarkup + "<div id='bottom' style='height:42px'></div>";
        using var scopedView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        using var completeView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        scopedView.SetViewport(400, 768);
        completeView.SetViewport(400, 768);
        await scopedView.LoadBytesAsync(Encoding.UTF8.GetBytes(html));
        await completeView.LoadBytesAsync(Encoding.UTF8.GetBytes(html));
        scopedView.Evaluate("document.getElementById('top').style.width='102px'");
        completeView.Evaluate("document.getElementById('top').style.width='102px'");
        Check(scopedView.PublishProvisionalForChecks() && scopedView.HasProvisionalLayout,
            "307: generated " + name + " after the prefix permits publication");
        var savedSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
        byte[] scopedPixels;
        byte[] completePixels;
        try
        {
            BrowserPageView.SnapshotPaintEnabled = false;
            using var provisionalSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            scopedView.Paint(provisionalSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            using var provisionalImage = provisionalSurface.Snapshot();
            using var provisionalData = provisionalImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            scopedPixels = provisionalData.ToArray();
            const string geometry = "JSON.stringify([document.getElementById('top').offsetWidth,document.getElementById('top').offsetHeight,document.getElementById('bottom').offsetHeight])";
            var scopedGeometry = scopedView.Evaluate(geometry) as string;
            var completeGeometry = completeView.Evaluate(geometry) as string;
            Check(scopedGeometry == completeGeometry && scopedGeometry == "[108,46,42]" && !scopedView.HasProvisionalLayout,
                "307: generated " + name + " preserves complete geometry across the prefix fence");
            using var completeSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
            completeView.Paint(completeSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
            using var completeImage = completeSurface.Snapshot();
            using var completeData = completeImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            completePixels = completeData.ToArray();
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshotPaint; }
        Check(scopedPixels.SequenceEqual(completePixels),
            "307: generated " + name + " after the prefix preserves viewport pixels");
    }
    prefixFenceView.Evaluate("document.body.insertAdjacentHTML('beforeend',\"<div id='prefix-bail' style='box-shadow:0 -3000px 0 20px red'>x</div>\")");
    Check(!prefixFenceView.PublishProvisionalForChecks() && !prefixFenceView.HasProvisionalLayout,
        "307: viewport prefix: an omitted box cannot cast a shadow into the viewport");
    prefixFenceView.Evaluate("document.getElementById('prefix-bail').remove()");
    prefixFenceView.Relayout(400, 768);
    prefixFenceView.SetScrollOffset(0, 10);
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='43px'");
    Check(!prefixFenceView.PublishProvisionalForChecks() && !prefixFenceView.HasProvisionalLayout,
        "307: viewport prefix: a nonzero scroll offset bails without publication");
    prefixFenceView.SetScrollOffset(0, 0);
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='42px'");
    prefixFenceView.Relayout(400, 768);
    BrowserPageView.PrefixMinimumBytes = int.MaxValue;
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='43px'");
    Check(!prefixFenceView.PublishProvisionalForChecks() && !prefixFenceView.HasProvisionalLayout,
        "307: viewport prefix: source below the engage threshold bails without publication");
    BrowserPageView.PrefixMinimumBytes = 0;
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='42px'");
    prefixFenceView.Relayout(400, 768);
    prefixFenceView.Evaluate("window.__pio=[]; window.__pro=[]; window.__prefixIo=new IntersectionObserver(es=>es.forEach(x=>__pio.push(String(x.isIntersecting)))); window.__prefixRo=new ResizeObserver(es=>es.forEach(x=>__pro.push(String(x.contentRect.width)))); __prefixIo.observe(document.getElementById('top')); __prefixRo.observe(document.getElementById('top'));");
    async Task<bool> PrefixWait(string expression)
    {
        for (int i = 0; i < 300; i++)
        {
            if (prefixFenceView.Evaluate(expression) as bool? == true) return true;
            prefixFenceView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return prefixFenceView.Evaluate(expression) as bool? == true;
    }
    Check(await PrefixWait("__pio.length > 0 && __pro.length > 0"), "307: viewport prefix: observers deliver their initial complete values");
    prefixFenceView.Evaluate("window.__pio=[]; window.__pro=[]; document.getElementById('top').style.width='120px'; document.body.insertAdjacentHTML('afterbegin',\"<div id='obs-spacer' style='height:900px'></div>\")");
    Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: observer fixture publishes provisional state");
    prefixFenceView.PumpScriptTasks();
    await Task.Delay(100);
    Check(prefixFenceView.Evaluate("__pio.length === 0 && __pro.length === 0") as bool? == true,
        "307: viewport prefix: provisional publication is silent to observers");
    prefixFenceView.Relayout(400, 768);
    var completeObserverDelivery = await PrefixWait("__pio.includes('false') && __pro.includes('126')");
    Check(completeObserverDelivery,
        "307: viewport prefix: complete publication delivers complete observer geometry: " +
        (prefixFenceView.Evaluate("JSON.stringify({io:__pio, ro:__pro, y:document.getElementById('top').getBoundingClientRect().y})") as string));
    prefixFenceView.Evaluate("document.getElementById('obs-spacer').remove(); document.getElementById('top').style.width='100px'");
    prefixFenceView.Relayout(400, 768);
    byte[] SnapshotPixels()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768));
        prefixFenceView.PaintSnapshotForChecks(surface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
    var snapshotBefore = SnapshotPixels();
    var layoutBefore = prefixFenceView.Layout;
    var hitBefore = prefixFenceView.HitTestLink(4, 4);
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='43px'");
    Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: snapshot fixture publishes provisional state");
    Check(ReferenceEquals(layoutBefore, prefixFenceView.Layout) && snapshotBefore.SequenceEqual(SnapshotPixels())
        && prefixFenceView.HitTestLink(4, 4) == hitBefore,
        "307: viewport prefix: snapshot paint and hit testing remain on the complete generation");
    Check(prefixFenceView.CompleteProvisionalForInput() && !prefixFenceView.HasProvisionalLayout
        && Convert.ToDouble(prefixFenceView.Evaluate("document.getElementById('bottom').offsetHeight")) == 43,
        "307: viewport prefix: host scroll input forces completion");
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='44px'");
    Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: stale fixture publishes provisional state");
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='45px'");
    // Gated paint: the snapshot fallback skips provisional handling by
    // design, so the discard assertion needs the gated path (as above).
    var savedStaleSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
    try
    {
        BrowserPageView.SnapshotPaintEnabled = false;
        using (var staleSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 768)))
            prefixFenceView.Paint(staleSurface.Canvas, 400, new SkiaSharp.SKRect(0, 0, 400, 768));
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedStaleSnapshotPaint; }
    Check(!prefixFenceView.HasProvisionalLayout && Convert.ToDouble(prefixFenceView.Evaluate("document.getElementById('bottom').offsetHeight")) == 45,
        "307: viewport prefix: stale provisional paint falls back to current complete layout");
    var belowY = Convert.ToDouble(prefixFenceView.Evaluate("document.getElementById('bottom').getBoundingClientRect().y"));
    prefixFenceView.Evaluate("document.getElementById('bottom').style.height='46px'");
    Check(prefixFenceView.PublishProvisionalForChecks() && !prefixFenceView.ProvisionalContainsSourceForChecks(prefixBottomId),
        "307: viewport prefix: below-stop hit target is absent from provisional fragments");
    Check(prefixFenceView.Evaluate($"document.elementFromPoint(4,{(belowY + 2).ToString(CultureInfo.InvariantCulture)}) === document.getElementById('bottom')") as bool? == true
        && !prefixFenceView.HasProvisionalLayout,
        "307: viewport prefix: elementFromPoint returns a below-stop target absent from the prefix");
    Check(prefixFenceView.Evaluate("document.elementFromPoint(4,4) === document.getElementById('top')") as bool? == true,
        "307: viewport prefix: old complete hit target is visible before sibling insertion");
    prefixFenceView.Evaluate("document.body.insertAdjacentHTML('afterbegin',\"<div id='fence-spacer' style='height:1800px'></div>\")");
    Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: sibling-position fixture publishes a prefix");
    Check(prefixFenceView.Evaluate("document.getElementById('top').getBoundingClientRect().y === 1800") as bool? == true
        && !prefixFenceView.HasProvisionalLayout, "307: viewport prefix: a below-stop element reports its completed sibling-shifted position");
    prefixFenceView.Evaluate("document.getElementById('fence-spacer').style.height='1801px'");
    Check(prefixFenceView.PublishProvisionalForChecks(), "307: viewport prefix: changed hit target fixture publishes a prefix");
    Check(prefixFenceView.Evaluate("document.elementFromPoint(4,4) === document.getElementById('fence-spacer')") as bool? == true
        && !prefixFenceView.HasProvisionalLayout, "307: viewport prefix: elementFromPoint returns the changed completed hit target");
    BrowserPageView.PrefixMinimumBytes = savedPrefixMinimum;
}

if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var oView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await oView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"box\" style=\"width: 200px; height: 40px\"></div><p id=\"out\">pending</p>" +
        "<script>document.getElementById('out').textContent = 'w=' + document.getElementById('box').offsetWidth + ' h=' + document.getElementById('box').offsetHeight;</script>"));
    await oView.RunScriptsAsync();
    Check(oView.Evaluate("document.getElementById('out').textContent") as string == "w=200 h=40",
        "offset sizes: a script reads the laid-out border box through the layout bridge (layout ensured before scripts run)");
    oView.Evaluate("document.getElementById('box').style.width = '120px';");
    Check(oView.Evaluate("document.getElementById('box').style.width") as string == "120px",
        "style object: a camelCase property write lands in the inline style and reads back");
    oView.Relayout(1024);
    Check((double)(oView.Evaluate("document.getElementById('box').offsetWidth") ?? 0.0) == 120.0,
        "style object: the written width applies at the next layout");
    Console.WriteLine("Browser offset-size checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - offset-size checks not run");

// A geometry read after a mutation must synchronously flush layout, even
// within the same script task and without a host checkpoint.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var fenceView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await fenceView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{margin:0} #target{width:100px;height:40px;border:3px solid}</style><div id='spacer' style='height:0'></div><div id='target'></div>"));
    await fenceView.RunScriptsAsync();
    fenceView.Relayout(400, 300);
    var reads = new (string Name, string Expression)[]
    {
        ("getBoundingClientRect", "e.getBoundingClientRect().width === 106"),
        ("getClientRects", "e.getClientRects().length === 1 && e.getClientRects()[0].width === 106"),
        ("offsetWidth", "e.offsetWidth === 106"),
        ("offsetHeight", "e.offsetHeight === 46"),
        ("clientWidth", "e.clientWidth === 100"),
        ("clientHeight", "e.clientHeight === 40"),
        ("clientLeft", "e.clientLeft === 3"),
        ("clientTop", "e.clientTop === 3"),
        ("elementFromPoint", "document.elementFromPoint(4,4) === e"),
        ("elementsFromPoint", "document.elementsFromPoint(4,4)[0] === e"),
    };
    foreach (var (name, expression) in reads)
    {
        fenceView.Evaluate("document.getElementById('target').style.display='none'");
        fenceView.Relayout(400, 300);
        var result = fenceView.Evaluate("var e=document.getElementById('target'); e.style.display='block'; " + expression);
        Check(result as bool? == true, "307: geometry fence: " + name + " flushes a same-task mutation");
        var snapshot = fenceView.LayoutCaptureSnapshot;
        Check(snapshot is { } committed && committed.LayoutEpoch == committed.Document.LayoutEpoch,
            "307: geometry fence: " + name + " publishes the current layout epoch");
    }
    Check(fenceView.Evaluate("document.getElementById('spacer').style.height='25px'; document.getElementById('target').getBoundingClientRect().y === 25") as bool? == true,
        "307: geometry fence: sibling mutation changes the target's position before its rect is read");
    Check(fenceView.Evaluate("document.getElementById('spacer').style.height='0px'; document.elementFromPoint(4,4) === document.getElementById('target')") as bool? == true,
        "307: geometry fence: hit testing sees the target after its preceding sibling shrinks");
    var priorEpochHook = BrowserPageView.RelayoutEnteredHook;
    int epochPasses = 0;
    BrowserPageView.RelayoutEnteredHook = _ => Interlocked.Increment(ref epochPasses);
    try
    {
        var detachedResult = fenceView.Evaluate("var d=document.createElement('div'); d.appendChild(document.createElement('span')); d.firstChild.setAttribute('class','detached'); document.getElementById('target').offsetWidth");
        Check(Convert.ToDouble(detachedResult) == 106 && epochPasses == 0,
            "307: layout epoch: detached creation and subtree mutation preserve current geometry without a pass");
        var connectedResult = fenceView.Evaluate("document.getElementById('target').style.width='120px'; document.getElementById('target').offsetWidth");
        Check(Convert.ToDouble(connectedResult) == 126 && epochPasses == 1,
            "307: layout epoch: connected mutation flushes exactly one pass and returns current geometry");
    }
    finally { BrowserPageView.RelayoutEnteredHook = priorEpochHook; }
    using (var inFlightEntered = new ManualResetEventSlim())
    using (var inFlightRelease = new ManualResetEventSlim())
    {
        int inFlightPasses = 0;
        fenceView.Evaluate("document.getElementById('target').style.width='140px'");
        var oldInFlightHook = BrowserPageView.RelayoutEnteredHook;
        BrowserPageView.RelayoutEnteredHook = _ => { if (Interlocked.Increment(ref inFlightPasses) == 1) { inFlightEntered.Set(); inFlightRelease.Wait(TimeSpan.FromSeconds(10)); } };
        try
        {
            var inFlightLayout = Task.Run(() => fenceView.Relayout(400, 300));
            Check(inFlightEntered.Wait(TimeSpan.FromSeconds(10)), "307: geometry fence: current layout entered before concurrent read");
            var read = Task.Run(() => fenceView.Evaluate("document.getElementById('target').offsetWidth"));
            await Task.Delay(100);
            inFlightRelease.Set();
            await inFlightLayout.WaitAsync(TimeSpan.FromSeconds(10));
            var value = await read.WaitAsync(TimeSpan.FromSeconds(10));
            Check(Convert.ToDouble(value) == 146 && inFlightPasses == 1,
                "307: geometry fence: read joins the current in-flight layout with one pass");
        }
        finally { inFlightRelease.Set(); BrowserPageView.RelayoutEnteredHook = oldInFlightHook; }
    }
    if (BrowserPageView.OwnerPumpEnabled)
    {
        var owner = fenceView.CurrentContext?.ExecutionOwner;
        for (var i = 0; i < 300 && owner?.HasClaimed != true; i++) await Task.Delay(10);
        Check(owner?.HasClaimed == true, "307: geometry fence: document owner claimed execution");
        var ownerResult = new TaskCompletionSource<(object? Value, string? Thread)>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner!.PostHostWork(() =>
        {
            try
            {
                var value = fenceView.Evaluate("var e=document.getElementById('target'); e.style.width='133px'; var until=Date.now()+100; while(Date.now()<until){}; e.offsetWidth");
                ownerResult.TrySetResult((value, Thread.CurrentThread.Name));
            }
            catch (Exception ex) { ownerResult.TrySetException(ex); }
        });
        var answer = await ownerResult.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(answer.Thread == "nct-document-owner" && Convert.ToDouble(answer.Value) == 139,
            "307: geometry fence: long-running owner task flushes without deadlock");
    }
    else Console.WriteLine("skip: owner pump disabled - 307 geometry owner reentrancy check not run");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - 307 geometry fence checks not run");
    }

    // 25. First flight: performance.now, window.location (bridge-driven
    internal static async Task Section025()
    {
// 25. First flight: performance.now, window.location (bridge-driven
// navigation, relative resolution), and <noscript> under scripting
// (lexbor parses its contents as inert text; the UA sheet hides the
// element; a style inside it must not reach the cascade).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var navView = new BrowserPageView(new BrowserSession(new FakeParser(), new NavStubFetcher()), pageCapabilities: networkGrant);
    await navView.NavigateAsync(new Uri("https://nav.test/start?x=1"));
    Check(navView.Evaluate("typeof performance.now()") as string == "number", "flight: performance.now exists");
    var now1 = (double)navView.Evaluate("performance.now()");
    var now2 = (double)navView.Evaluate("performance.now()");
    Check(now1 >= 0 && now2 >= now1, "flight: performance.now is monotonic");
    Check(navView.Evaluate("location.href") as string == "https://nav.test/start?x=1", "flight: location.href reads the final URL");
    Check(navView.Evaluate("location.pathname + location.search") as string == "/start?x=1", "flight: location parts");
    Check(navView.Evaluate("location.protocol + '//' + location.host") as string == "https://nav.test", "flight: location protocol and host");
    navView.Evaluate("location.assign('https://nav.test/two')");
    for (int i = 0; i < 40 && navView.CurrentUri?.ToString() != "https://nav.test/two"; i++) await Task.Delay(10);
    Check(navView.CurrentUri?.ToString() == "https://nav.test/two", "flight: location.assign navigates");
    navView.Evaluate("location.href = '/three'");
    for (int i = 0; i < 40 && navView.CurrentUri?.ToString() != "https://nav.test/three"; i++) await Task.Delay(10);
    Check(navView.CurrentUri?.ToString() == "https://nav.test/three", "flight: relative location.href resolves against the page URL");
    Console.WriteLine("flight location/performance checks passed");
    // Non-ASCII form data is UTF-8 percent-encoded (flight section 3).
    var encFetcher = new RecordingFetcher();
    using var encView = new BrowserPageView(new BrowserSession(new FakeParser(), encFetcher), encFetcher, networkGrant);
    await encView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/s\nninput:q:café ☕\nnsubmit:go:Go\nendform"));
    encView.Evaluate("document.querySelector('form').requestSubmit()");
    if (encView.LastSubmissionTask is { } encSubmission) await encSubmission;
    Check(encFetcher.Requests.Any(r => r.Url.Contains("q=caf%C3%A9+%E2%98%95")), "flight: non-ASCII query is UTF-8 percent-encoded");

    // Cookies (G12): the fetcher's jar backs document.cookie; scripts
    // set and read their own cookies, HttpOnly stays invisible to
    // script but present on the wire header.
    navView.Evaluate("document.cookie = 'nct=1; path=/'");
    Check(navView.Evaluate("document.cookie") as string == "nct=1", "flight: document.cookie round trip");
    Check(navView.Evaluate("navigator.cookieEnabled") as bool? == true, "flight: navigator.cookieEnabled");
    var navFetcher = new NavStubFetcher();
    Check(navFetcher.Cookies is not null, "flight: the fetcher owns a cookie jar");
    navFetcher.Cookies.SetCookies(new Uri("https://nav.test/"), "secret=abc; HttpOnly");
    Check(navFetcher.Cookies.GetCookieHeader(new Uri("https://nav.test/")).Contains("secret=abc"), "flight: HttpOnly cookie is in the wire header");
    Check(!navFetcher.Cookies.GetDocumentCookie(new Uri("https://nav.test/")).Contains("secret"), "flight: HttpOnly cookie is hidden from document.cookie");

    // A form submission's landing page runs its scripts through the
    // pipeline alone - no explicit RunScriptsAsync call.
    using var formScriptView = new BrowserPageView(new BrowserSession(new FakeParser(), new FormScriptFetcher()), pageCapabilities: networkGrant);
    await formScriptView.NavigateAsync(new Uri("https://fs.test/form"));
    formScriptView.Evaluate("document.querySelector('form').requestSubmit()");
    if (formScriptView.LastSubmissionTask is { } submission) await submission;
    Check(formScriptView.Document is not null && FlightCheckHelpers.TextOfDoc(formScriptView.Document).Contains("script ran"), "flight: the landing page's script ran via the pipeline");

}
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var nsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new NavStubFetcher()), pageCapabilities: networkGrant);
    await nsView.LoadBytesAsync(Encoding.UTF8.GetBytes("<html><body><noscript><style>p{display:none}</style><p>inside noscript</p></noscript><p id=\"real\">real content</p></body></html>"));
    var nsLayout = nsView.Relayout(400, 300);
    Check(nsLayout is not null && nsLayout.Fragments.Any(f => f.Text == "real"), "flight: content after noscript renders (its style stayed inert)");
    Check(nsLayout is not null && !nsLayout.Fragments.Any(f => f.Text == "inside"), "flight: noscript content does not render");
    Check(nsView.Evaluate("document.querySelector('noscript').textContent.includes('display:none')") as bool? == true, "flight: noscript text is preserved as text");
    Console.WriteLine("flight noscript checks passed");
}
    }

    // ---- 124. performance.timing (phase 8; the performance object
    internal static async Task Section124()
    {
// ---- 124. performance.timing (phase 8; the performance object
// itself is section 83's). The legacy PerformanceTiming fields
// are populated from the navigation pipeline's real stage
// milestones (fetch start/end, parse start/end, scripts end);
// milestones the pipeline does not produce (redirect, DNS,
// connect, request start, response start, unload) read 0 - see
// the phase-8 ledger record. Epoch milliseconds, integers.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ptFetch = new Dom8Fetcher();
    using var ptView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ptFetch), ptFetch, pageCapabilities: networkGrant);
    await ptView.NavigateAsync(new Uri("https://dom8.test/timing"));
    await ptView.RunScriptsAsync();
    string PEv(string s) => ptView.Evaluate(s) as string ?? "";
    bool PB(string s) => PEv(s) == "yes";
    Check(PB("typeof performance.timing === 'object' && performance.timing !== null ? 'yes' : 'no'"), "124: performance.timing exists");
    Check(PB("performance.timing.navigationStart > 0 && performance.timing.navigationStart === performance.timeOrigin ? 'yes' : 'no'"), "124: navigationStart is the epoch timeOrigin");
    Check(PB("performance.timing.fetchStart >= performance.timing.navigationStart && performance.timing.responseEnd >= performance.timing.fetchStart ? 'yes' : 'no'"), "124: fetch milestones are ordered and populated");
    Check(PB("performance.timing.domLoading >= performance.timing.responseEnd && performance.timing.domInteractive >= performance.timing.domLoading && performance.timing.domComplete >= performance.timing.domInteractive ? 'yes' : 'no'"), "124: DOM milestones are ordered and populated");
    Check(PB("performance.timing.loadEventStart >= performance.timing.domComplete && performance.timing.loadEventEnd >= performance.timing.loadEventStart && performance.timing.loadEventEnd > 0 ? 'yes' : 'no'"), "124: load-event milestones close the chain");
    Check(PB("performance.timing.redirectStart === 0 && performance.timing.redirectEnd === 0 && performance.timing.domainLookupStart === 0 && performance.timing.domainLookupEnd === 0 && performance.timing.connectStart === 0 && performance.timing.connectEnd === 0 && performance.timing.secureConnectionStart === 0 && performance.timing.requestStart === 0 && performance.timing.responseStart === 0 && performance.timing.unloadEventStart === 0 && performance.timing.unloadEventEnd === 0 ? 'yes' : 'no'"), "124: milestones the pipeline does not produce read 0 (no fabricated values)");
    Check(PB("(function(){ var t = performance.timing; var f = ['navigationStart','fetchStart','responseEnd','domLoading','domInteractive','domComplete','loadEventStart','loadEventEnd']; return f.every(function (k) { return Number.isInteger(t[k]); }) ? 'yes' : 'no'; })()"), "124: timing values are integer epoch milliseconds");
}
else Console.WriteLine("124: skipped (no Lexbor/JSC)");
    }

    internal static async Task Section323b()
    {
// ---- 311. Layer composite cost (G2 performance): animation frames on
// the compositor path repaint nothing, so the frame cost is the
// composite blit alone. Proven by the repaint counters.
if (LexborHtmlParser.IsAvailable)
{
    // Same determinism need as Section311: counter pins require the
    // gated paint path, never a contended-gate snapshot diversion.
    var savedSnapshot311b = BrowserPageView.SnapshotPaintEnabled;
    BrowserPageView.SnapshotPaintEnabled = false;
    try
    {
    var perfPage = """
        <html><head><style>
        body { margin: 0; background-color: rgb(255,255,255); }
        #slide { width: 300px; height: 80px; background-color: rgb(120,30,160); transform: translateY(0px); }
        #ghost { width: 300px; height: 80px; background-color: rgb(30,160,120); opacity: 0.6; }
        </style></head><body>
        <div id="slide"><p>sliding block</p></div>
        <div id="ghost"><p>fading block</p></div>
        </body></html>
        """;
    var perfFetch = new StorageFetcher();
    using var perfView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), perfFetch), perfFetch, networkGrant);
    await perfView.LoadBytesAsync(Encoding.UTF8.GetBytes(perfPage));
    perfView.Relayout(800, 600);
    using var perfSurf = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    perfView.Paint(perfSurf.Canvas, 800);
    perfSurf.Canvas.Flush();
    Check(perfView.Layers.LayerCount >= 3, $"323: transform and opacity subtrees layer off the base (count {perfView.Layers.LayerCount})");
    perfView.Evaluate("document.getElementById('slide').style.transform = 'translateY(40px)'; document.getElementById('ghost').style.opacity = '0.9';");
    perfView.Relayout(800, 600);
    perfView.Paint(perfSurf.Canvas, 800);
    perfSurf.Canvas.Flush();
    Check(perfView.Layers.LastCompositeOnly, "323: a combined transform+opacity animation frame repaints nothing (composite blit only)");
    Console.WriteLine("Browser layer composite checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot311b; }
}
else Console.WriteLine("skip: lexbor unavailable - layer composite checks not run");
    }
}
