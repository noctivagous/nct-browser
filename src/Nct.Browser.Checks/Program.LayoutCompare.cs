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

/// <summary>Serves the section-50 fixture: an auto-height column
/// flex container whose first item grows, over fixed-height items,
/// followed by a plain block.</summary>
sealed class ViewportlessCheckpointFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<style>body{margin:0} #target{width:50vw}</style><div id='target'>x</div><script>window.__checkpointWidth=document.getElementById('target').offsetWidth</script>")));
}

/// <summary>Section 106e: like FontFaceFetcher but registers the
/// family 'SwapFace106' at font106.test, so two contexts can hold
/// the same family name from different bytes at once.</summary>
sealed class FontFace106Fetcher(string fontFile) : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'SwapFace106'; src: url('https://font106.test/swapface.ttf') format('truetype'); }"
        + "p { font-size: 32px; } .web { font-family: 'SwapFace106'; } .sys { font-family: Arial; } .tnr { font-family: 'Times New Roman'; }"
        + "</style></head><body>"
        + "<p class=\"web\">QQ</p><p class=\"sys\">QQ</p><p class=\"tnr\">QQ</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        if (uri.AbsolutePath == "/swapface.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile)));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()));
    }

    // Surface 4: fonts ride the script transport (always-cors,
    // same-origin credentials) -- same shape as the 119/276
    // stubs. Same-origin finals skip the grant test.
    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        if (uri.AbsolutePath == "/swapface.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile)));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()));
    }
}

sealed class Gate269Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><script>window.__gate269 = 1;</script></head><body><p id=\"g269\">gate</p></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Section 105b: serves one HTML page whose &lt;img&gt; bytes
/// can be swapped mid-test (red PNG, then a blue PNG at a cache-busted
/// URL), for image-replacement-against-a-snapshot evidence.</summary>
sealed class SwappableImageFetcher : PageFetcher
{
    private static readonly byte[] RedPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
    private static readonly byte[] BluePng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAI0lEQVR4nGNgMD4zMGjU4lGLRy0etXjU4lGLRy0etXjkWAwA40AdDozVSBMAAAAASUVORK5CYII=");
    private volatile byte[] current = RedPng;
    public void SwapToBlue() => current = BluePng;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("<style>body{background:#ffffff}</style><img src='https://img2.test/pic.png' width='40' height='20'>")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, current));
    }
}

sealed class Svg262Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; }
svg { display: block; }
</style></head><body>
<svg id="s1" width="500" height="300" xmlns="http://www.w3.org/2000/svg">
  <path id="p1" d="M10,10 L110,10 L110,60 L10,60 Z"/>
  <rect id="r1" x="130" y="10" width="100" height="50"/>
  <polygon id="pg1" points="250,10 310,10 310,60 250,60"/>
  <polyline id="pl1" points="300,100 350,160 400,100 450,160"/>
  <circle id="c1" cx="370" cy="35" r="25"/>
  <line id="l1" x1="10" y1="100" x2="110" y2="160"/>
  <ellipse id="e1" cx="180" cy="130" rx="50" ry="30"/>
  <rect id="rzero" x="250" y="100" width="0" height="40"/>
  <g id="gempty"></g>
</svg>
<svg id="s2" width="500" height="300" xmlns="http://www.w3.org/2000/svg">
  <defs>
    <path id="defp" d="M0,0 L60,0 L60,40 L0,40 Z"/>
    <rect id="defr" x="0" y="0" width="30" height="30"/>
    <g id="defg"><circle id="defc" cx="15" cy="15" r="15"/></g>
    <text id="deft" x="0" y="0" font-size="16">label</text>
  </defs>
  <use id="u1" href="#defp" x="10" y="10"/>
  <use id="u2" href="#defr" x="100" y="10"/>
  <use id="u3" href="#defg" x="150" y="10"/>
  <use id="uxl" xmlns:xlink="http://www.w3.org/1999/xlink" xlink:href="#defr" x="200" y="10"/>
  <use id="ubad" href="#no-such-id" x="250" y="10"/>
  <use id="utext" href="#deft" x="300" y="10"/>
  <path id="pdn" style="display:none" d="M0,0 L10,0 L10,10 Z"/>
</svg>
<svg id="s3" width="500" height="300" xmlns="http://www.w3.org/2000/svg">
  <g id="g1">
    <rect id="gr1" x="10" y="10" width="80" height="40"/>
    <g id="g2" transform="translate(100,0)">
      <circle id="gc1" cx="40" cy="30" r="20"/>
      <path id="gp1" d="M0,70 L60,70 L30,100 Z"/>
    </g>
  </g>
  <svg id="ns1" x="300" y="10" width="40" height="40" viewBox="0 0 10 10"><rect id="nr1" x="0" y="0" width="10" height="10"/></svg>
</svg>
<svg id="s4" width="400" height="200" xmlns="http://www.w3.org/2000/svg">
  <text id="t1" x="10" y="50" font-size="20">Hello <tspan id="ts1">World</tspan><tspan id="ts2"> Again</tspan></text>
  <defs><path id="tcurve" d="M10,150 C100,50 300,50 390,150"/></defs>
  <text id="t2" font-size="16"><textPath id="tp1" href="#tcurve">Curved label here</textPath></text>
</svg>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 24. Preflight: snapshot contract, invalidation, coordinates,
    internal static async Task Section024()
    {
// ---- 24. Preflight: snapshot contract, invalidation, coordinates,
// event-loop details -----------------------------------------------
// The typed snapshot names the published layout's inputs; painting
// and hit testing read the same LayoutResult it describes.
{
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await pView.NavigateAsync(new Uri("https://f.test/"));
    pView.Relayout(400, 300);
    var snap = pView.GetSnapshot();
    Check(snap is not null && snap.Uri!.Contains("f.test") && snap.ViewportWidth == 400 && snap.FragmentCount == pView.Layout!.Fragments.Count && Math.Abs(snap.ContentHeight - pView.Layout.ContentHeight) < 0.01 && snap.DocumentVersion == pView.Document!.Version && snap.StyleRevision == 0 && snap.ImageRevision == 0, "snapshot: empty style and image collections leave revisions unchanged");
    var nodeIds = new HashSet<string>(pView.Document.Descendants(pView.Document.DocumentNode).Select(n => n.Id));
    Check(pView.Layout.Fragments.All(f => f.SourceNodeId is null || nodeIds.Contains(f.SourceNodeId)), "snapshot: every fragment with a source maps to a node of the current document");
    Check(pView.Layout.Fragments.Where(f => f.Text is not null).All(f => f.SourceNodeId is not null && nodeIds.Contains(f.SourceNodeId)), "snapshot: every text fragment carries its text node's id");
    var before = pView.GetSnapshot()!;
    try { await pView.NavigateAsync(new Uri("https://missing.test/")); } catch (HttpRequestException) { }
    var afterFail = pView.GetSnapshot()!;
    Check(afterFail.Generation == before.Generation && afterFail.Uri == before.Uri, "snapshot: a failed navigation preserves the published snapshot");

    // Resize is a layout input: a narrower viewport re-wraps.
    using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:one two three four five six seven eight nine ten eleven twelve"));
    var wide = rView.Relayout(400, 300)!;
    var narrow = rView.Relayout(120, 300)!;
    Check(rView.GetSnapshot()!.ViewportWidth == 120 && narrow.Lines.Count > wide.Lines.Count, "invalidation: resize re-wraps (lines " + wide.Lines.Count + " -> " + narrow.Lines.Count + ")");
}

// A gated image: publication no longer waits for it (progressive
// presentation). The page publishes with the image outstanding;
// when the gate releases and the background pass lands it, its
// intrinsic size drives the published geometry.
{
    var imgFetch = new GatedImageFetcher();
    using var iView = new BrowserPageView(new BrowserSession(new FakeParser(), imgFetch), imgFetch, networkGrant);
    var nav = iView.NavigateAsync(new Uri("https://img.test/"));
    await nav;
    Check(iView.CurrentUri is not null && iView.ImageCount == 0, "progressive: the page publishes while its image is still gated");
    var imgNode = iView.Document!.Descendants(iView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "img");
    // Lay out BEFORE arrival (the live app's first paint does this):
    // the snapshot must not pin the page to the no-image geometry.
    iView.Relayout(400, 300);
    var earlyFragment = iView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    Check(Math.Abs(earlyFragment.BorderBox.Width - 40) > 1, "progressive: pre-arrival geometry has no intrinsic size yet (" + earlyFragment.BorderBox.Width + "x" + earlyFragment.BorderBox.Height + ")");
    imgFetch.Release();
    for (int i = 0; i < 100 && iView.ImageCount == 0; i++) await Task.Delay(50);
    Check(iView.ImageCount == 1, "progressive: the gated image lands in the published page after release");
    iView.Relayout(400, 300);
    var imgFragment = iView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    Check(Math.Abs(imgFragment.BorderBox.Width - 40) < 0.6 && Math.Abs(imgFragment.BorderBox.Height - 20) < 0.6, "progressive: the late image's intrinsic size drives geometry (" + imgFragment.BorderBox.Width + "x" + imgFragment.BorderBox.Height + ")");
}

// Coordinates: hit testing reads the same snapshot the painter
// uses, and a display:none target leaves the hit surface.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var hView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:first para\ntext:second para"));
    hView.Relayout(400, 300);
    var p1 = hView.Document!.Descendants(hView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
    var textId = p1.Children[0].Id;
    var frag = hView.Layout!.Fragments.First(f => f.SourceNodeId == textId);
    var cx = frag.BorderBox.X + frag.BorderBox.Width / 2;
    var cy = frag.BorderBox.Y + frag.BorderBox.Height / 2;
    Check(hView.Layout.HitTest(cx, cy)?.SourceNodeId == textId, "coordinates: hit test at a fragment's centre returns its node");
    hView.Evaluate("document.querySelector('p').style.display = 'none'");
    hView.Relayout(400, 300);
    Check(!hView.Layout!.Fragments.Any(f => f.SourceNodeId == textId) && hView.Layout.HitTest(cx, cy)?.SourceNodeId != textId, "coordinates: a display:none target is not hittable");
}

// Event loop: nested microtasks drain fully at the checkpoint
// before any timer runs; an unhandled rejection neither throws
// nor breaks the engine.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await mView.NavigateAsync(new Uri("https://f.test/"));
    mView.Evaluate("window.__o = []; Promise.resolve().then(() => { window.__o.push('m1'); queueMicrotask(() => window.__o.push('m2')); Promise.resolve().then(() => window.__o.push('m3')); }); setTimeout(() => window.__o.push('t'), 0);");
    // Regime-aware (Tier-3 reconciliation): the instantaneous
    // readback assumed the microtask checkpoint drains inside
    // Evaluate; with the owner claimed the drain runs on the owner
    // and a readback can beat it. Wait (bounded) for the drained
    // state, asserting the order contract throughout: m1,m2,m3
    // first - a timer entry anywhere before them fails the wait.
    var mDrained = false;
    for (var i = 0; i < 300 && !mDrained; i++)
    {
        var mJoined = mView.Evaluate("window.__o.join(',')") as string;
        mDrained = mJoined == "m1,m2,m3" || (mJoined is not null && mJoined.StartsWith("m1,m2,m3,", StringComparison.Ordinal));
        if (!mDrained) await Task.Delay(10);
    }
    Check(mDrained, "event loop: nested microtasks drain at the checkpoint, before timers");
    // Regime-aware (Gate D completion, Report 9): with the owner
    // claimed, the pump only signals it and the task runs on the
    // owner asynchronously; in the synchronous regime the pump is
    // the executor. Either way, wait (bounded) for the observable
    // outcome before asserting it.
    mView.PumpScriptTasks();
    var mT = false;
    for (var i = 0; i < 300 && !mT; i++) { mT = mView.Evaluate("window.__o.join(',')") as string == "m1,m2,m3,t"; if (!mT) await Task.Delay(10); }
    Check(mT, "event loop: the timer runs after the checkpoint");
    Check(mView.Evaluate("Promise.reject(new Error('boom')); 1") is double one && one == 1, "event loop: an unhandled rejection does not throw out of evaluation");
    Check(mView.Evaluate("1 + 1") is double two && two == 2, "event loop: the engine still works after an unhandled rejection");
}
Console.WriteLine("Browser preflight checks passed");
    }

    // ---- 102. Snapshot paint prototype (scrolling programme, Report 2):
    internal static async Task Section102()
    {
// ---- 102. Snapshot paint prototype (scrolling programme, Report 2):
// with the engine gate held by a long evaluation on another thread, a
// gated paint blocks (the baseline), while a snapshot paint renders
// the last committed state immediately and identically; after the
// gate releases, the gated paint recovers with the same pixels.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot102 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    using var snapView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await snapView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#336699;width:300px;height:120px\"></div><p>snapshot probe</p>"));
    await snapView.RunScriptsAsync();
    snapView.Relayout(800, 600);
    SkiaSharp.SKColor PixelAt(BrowserPageView v)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200));
        v.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(20, 20);
    }
    var gatedPixel = PixelAt(snapView);
    Check(Math.Abs(gatedPixel.Red - 0x33) <= 10 && Math.Abs(gatedPixel.Green - 0x66) <= 10 && Math.Abs(gatedPixel.Blue - 0x99) <= 10,
        "102: the gated paint renders the probe div");
    var hold = Task.Run(() => snapView.Evaluate("var __e = Date.now() + 2500; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
    await Task.Delay(400);
    BrowserPageView.SnapshotPaintEnabled = false;
    var blockedPaint = Task.Run(() => PixelAt(snapView));
    Check(!blockedPaint.Wait(TimeSpan.FromMilliseconds(700)),
        "102: with the gate held, the gated paint blocks (the baseline the prototype removes)");
    BrowserPageView.SnapshotPaintEnabled = true;
    var snapWatch = System.Diagnostics.Stopwatch.StartNew();
    var snapPixel = PixelAt(snapView);
    Check(snapWatch.ElapsedMilliseconds < 700 && snapPixel == gatedPixel,
        "102: the snapshot paint renders the committed state promptly, without the gate, with identical pixels");
    BrowserPageView.SnapshotPaintEnabled = false;
    await hold;
    Check(blockedPaint.Result == gatedPixel,
        "102: the blocked gated paint recovers with the same pixels once the gate releases");
    Console.WriteLine("Browser snapshot-paint checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot102; }
}
else Console.WriteLine("102: skipped (no Lexbor/JSC)");
    }

    // ---- 103. (Removed 2026-12-03) The cascade subproblem memo was
    internal static Task Section103()
    {
// ---- 103. (Removed 2026-12-03) The cascade subproblem memo was
// prototyped in this section and in the layout engine; the measured
// evidence showed no benefit (full-pass match cost rose; drag-layout
// match was unchanged), so per the advisor's disposition it was
// removed rather than landed. Evidence: tasks-lists/
// scrolling-and-paint-performance.md, Report 2 completion record.
// Section number retired, not reused.
        return Task.CompletedTask;
    }

    // ---- 104. Heavy-document layout regression (scrolling programme,
    internal static async Task Section104()
    {
// ---- 104. Heavy-document layout regression (scrolling programme,
// Report 3): a layout must complete promptly on a large document with
// the snapshot prototype DISABLED. The Report-2 committed-state
// capture originally derived fieldset legend gaps by walking the
// whole document per fragment (O(fragments x nodes)); at 73k
// fragments a single layout never finished, so heavy pages never
// settled. The capture is now flag-gated and the derivation is O(N).
// This section times a ~45k-fragment layout on the production path,
// and verifies end-to-end that the snapshot paint of a fieldset page
// (which reads the captured legend gaps) matches the gated paint
// (which derives them live) pixel for pixel.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot104 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    BrowserPageView.SnapshotPaintEnabled = false;
    using var heavyView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var heavy = new StringBuilder();
    heavy.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    for (int i = 0; i < 6500; i++)
        heavy.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await heavyView.LoadBytesAsync(Encoding.UTF8.GetBytes(heavy.ToString()));
    await heavyView.RunScriptsAsync();
    var heavyWatch = System.Diagnostics.Stopwatch.StartNew();
    var heavyLayout = heavyView.Relayout(1084, 768);
    heavyWatch.Stop();
    Check(heavyLayout is not null && heavyLayout.Fragments.Count > 40000,
        "104: heavy document lays out (fragment count)");
    Check(heavyWatch.ElapsedMilliseconds < 30000,
        $"104: heavy layout completes promptly with snapshot paint disabled ({heavyWatch.ElapsedMilliseconds}ms < 30000ms; the O(fragments x nodes) derivation took minutes)");

    using var fsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await fsView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff} fieldset{border:4px solid #cc0000}</style><fieldset><legend>Legend</legend><p>inside the fieldset</p></fieldset>"));
    await fsView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    fsView.Relayout(800, 600);
    SkiaSharp.SKBitmap RenderFs(BrowserPageView v)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200));
        v.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    using var gatedBmp = RenderFs(fsView);
    var fsHold = Task.Run(() => fsView.Evaluate("var __e2 = Date.now() + 2000; var __y = 0; while (Date.now() < __e2) { __y += Math.sqrt(__y + 1); } __y"));
    await Task.Delay(350);
    using var snapBmp = RenderFs(fsView);
    await fsHold;
    BrowserPageView.SnapshotPaintEnabled = false;
    var fsEqual = gatedBmp.Width == snapBmp.Width && gatedBmp.Height == snapBmp.Height;
    if (fsEqual)
        for (int y = 0; y < gatedBmp.Height && fsEqual; y += 3)
            for (int x = 0; x < gatedBmp.Width; x += 3)
                if (gatedBmp.GetPixel(x, y) != snapBmp.GetPixel(x, y)) { fsEqual = false; break; }
    Check(fsEqual, "104: snapshot paint of a fieldset page matches the gated paint (captured legend gaps equivalent)");
    Console.WriteLine("Heavy-document layout regression checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot104; }
}
else Console.WriteLine("104: skipped (no Lexbor/JSC)");
    }

    // ---- 105. Snapshot coverage tranche 1 (scrolling programme,
    internal static async Task Section105()
    {
// ---- 105. Snapshot coverage tranche 1 (scrolling programme,
// Report 3): the advisor's P0 invariants at Checks level.
// (a) Navigation isolation: retiring a document while its committed
//     snapshot exists must never let the old document's pixels reach
//     the replacement — snapshot paints after navigation render the
//     NEW committed state.
// (b) Resource lifetime: replacing an image's bytes while snapshot
//     painting is enabled must surface the new image in both gated
//     and snapshot paints, with no disposed-resource failure (the
//     paint lease defers the retired context's teardown until
//     paints drain).
// (c) Resize during an outstanding evaluation: a snapshot paint at
//     a new width while the gate is held renders the committed state
//     without blocking; after release, the gated relayout records
//     the new width exactly.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot105 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    SkiaSharp.SKColor PaintPixel105(BrowserPageView v, int width, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, 200));
        v.Paint(surface.Canvas, width);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    // (a) navigation isolation
    using var navView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await navView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#cc0000;width:300px;height:120px\"></div>"));
    await navView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    navView.Relayout(800, 600);
    var redPixel = PaintPixel105(navView, 800, 20, 20);
    Check(Math.Abs(redPixel.Red - 0xCC) <= 10 && redPixel.Green <= 40,
        "105a: page A committed state paints red");
    var navHold = Task.Run(() => navView.Evaluate("var __e3 = Date.now() + 2500; var __z = 0; while (Date.now() < __e3) { __z += Math.sqrt(__z + 1); } __z"));
    await Task.Delay(350);
    var snapDuringHold = PaintPixel105(navView, 800, 20, 20);
    Check(snapDuringHold == redPixel,
        "105a: snapshot paint during the gate hold renders page A's committed state");
    await navView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#0033cc;width:300px;height:120px\"></div>"));
    await navView.RunScriptsAsync();
    await navHold;
    navView.Relayout(800, 600);
    var bluePixel = PaintPixel105(navView, 800, 20, 20);
    Check(Math.Abs(bluePixel.Blue - 0xCC) <= 10 && bluePixel.Red <= 40,
        "105a: after navigation, paints render page B (no retired-document pixels)");
    var navHold2 = Task.Run(() => navView.Evaluate("var __e4 = Date.now() + 2000; var __w = 0; while (Date.now() < __e4) { __w += Math.sqrt(__w + 1); } __w"));
    await Task.Delay(350);
    var snapB = PaintPixel105(navView, 800, 20, 20);
    Check(snapB == bluePixel,
        "105a: snapshot paint after navigation renders page B's committed state, not the retired page's");
    await navHold2;
    // (c) resize during an outstanding evaluation
    var resizeHold = Task.Run(() => navView.Evaluate("var __e5 = Date.now() + 2000; var __v = 0; while (Date.now() < __e5) { __v += Math.sqrt(__v + 1); } __v"));
    await Task.Delay(350);
    var resizeWatch = System.Diagnostics.Stopwatch.StartNew();
    var narrowPixel = PaintPixel105(navView, 400, 20, 20);
    Check(resizeWatch.ElapsedMilliseconds < 700 && narrowPixel == bluePixel,
        "105c: snapshot paint at a new width during a gate hold does not block and renders the committed state");
    await resizeHold;
    navView.Relayout(400, 600);
    Check(Math.Abs(navView.LastViewportWidth - 400) < 0.5,
        "105c: gated relayout after release records the new width exactly");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (b) image replacement against a live snapshot
    var swapFetch = new SwappableImageFetcher();
    using var imgView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), swapFetch), swapFetch, networkGrant);
    await imgView.NavigateAsync(new Uri("https://img2.test/"));
    await imgView.RunScriptsAsync();
    for (int i = 0; i < 100 && (imgView.GetSnapshot()?.ImageRevision ?? 0) < 1; i++) await Task.Delay(20);
    BrowserPageView.SnapshotPaintEnabled = true;
    imgView.Relayout(400, 300);
    var imgNode = imgView.Document!.Descendants(imgView.Document.DocumentNode).First(nd => nd.Kind == BrowserNodeKind.Element && nd.Name == "img");
    var imgFrag = imgView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    int imgX = (int)(imgFrag.BorderBox.X + imgFrag.BorderBox.Width / 2);
    int imgY = (int)(imgFrag.BorderBox.Y + imgFrag.BorderBox.Height / 2);
    var imgRed = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgRed.Red > 150 && imgRed.Blue < 90,
        $"105b: initial image paints red (got {imgRed})");
    var imgHold = Task.Run(() => imgView.Evaluate("var __e6 = Date.now() + 2000; var __u = 0; while (Date.now() < __e6) { __u += Math.sqrt(__u + 1); } __u"));
    await Task.Delay(350);
    var imgSnapRed = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgSnapRed == imgRed,
        "105b: snapshot paint during a gate hold renders the referenced image (lease keeps it alive)");
    await imgHold;
    var revBefore = imgView.GetSnapshot()?.ImageRevision ?? 0;
    swapFetch.SwapToBlue();
    imgView.Evaluate("document.querySelector('img').src = 'https://img2.test/pic.png?v=2'");
    for (int i = 0; i < 200 && (imgView.GetSnapshot()?.ImageRevision ?? 0) <= revBefore; i++)
    { await Task.Delay(20); if (i % 5 == 4) { imgView.PumpScriptTasks(); imgView.Relayout(400, 300); } }
    Check((imgView.GetSnapshot()?.ImageRevision ?? 0) > revBefore,
        $"105b: replacing the image source lands as a new image revision (src now {imgView.Evaluate("document.querySelector('img').src")}; image diagnostics: {string.Join(" | ", imgView.ImageDiagnostics)})");
    imgView.Relayout(400, 300);
    var imgBlue = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgBlue.Blue > 120 && imgBlue.Red < 90,
        $"105b: gated paint after replacement renders the new image (got {imgBlue})");
    var imgHold2 = Task.Run(() => imgView.Evaluate("var __e7 = Date.now() + 2000; var __t = 0; while (Date.now() < __e7) { __t += Math.sqrt(__t + 1); } __t"));
    await Task.Delay(350);
    var imgSnapBlue = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgSnapBlue == imgBlue,
        "105b: snapshot paint after replacement renders the new image, not the retired bytes");
    await imgHold2;
    BrowserPageView.SnapshotPaintEnabled = false;
    Console.WriteLine("Snapshot coverage tranche-1 checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot105; }
}
else Console.WriteLine("105: skipped (no Lexbor/JSC)");
    }

    // ---- 106. Snapshot coverage tranche 2 (scrolling programme,
    internal static async Task Section106()
    {
// ---- 106. Snapshot coverage tranche 2 (scrolling programme,
// Report 4): the remaining advisor invariants at Checks level.
// (a) Committed-state immutability + invalidation recovery: the
//     live document mutates DURING a gate hold (the mutation runs
//     inside the holding evaluation itself); snapshot paints must
//     keep rendering the committed generation, and the first gated
//     paint after release must render the mutated state.
// (b) Hit testing against committed geometry: during the same
//     hold, hit tests answer from the committed (laid-out)
//     geometry, not the live document's new positions.
// (c) Newly exposed content: a snapshot paint of a band far below
//     the initially painted viewport renders committed content
//     that was never in the first band.
// (d) Bounded memory: repeated committed generations (mutate,
//     relayout, snapshot paint under a hold) do not accumulate
//     managed memory beyond a bounded allowance.
// (e) Font-resource lifetime: a snapshot referencing a fetched
//     @font-face typeface renders identically during a gate hold;
//     a second context registering the same family from different
//     bytes does not disturb the first context's committed
//     rendering (the registry is process-global per family —
//     first registration wins while both owners live, documented
//     in FontResolver) and takes over only when the first owner
//     retires.
// Fixed/sticky positioning is NOT covered: the engine has no
// consumer of the position property's fixed/sticky values at all
// (platform gap, recorded in the programme list), so there is no
// fixed/sticky behaviour for a snapshot paint to preserve.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot106 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    SkiaSharp.SKColor PaintPixel106(BrowserPageView v, int width, int x, int y, double translateY = 0, SkiaSharp.SKRect? visible = null)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, 400));
        if (translateY != 0) surface.Canvas.Translate(0, (float)-translateY);
        v.Paint(surface.Canvas, width, visible);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    string BusyMutate106(int ms) =>
        $"var __e = Date.now() + {ms}; var __x = 0; var __m = false; while (Date.now() < __e) {{ __x += Math.sqrt(__x + 1); if (!__m && Date.now() > __e - {ms * 3 / 5}) {{ var a = document.getElementById('lnk'); a.setAttribute('style', 'display:block;background:#00cc00;width:300px;height:120px;margin-top:300px'); __m = true; }} }} __x";

    // (a) + (b): immutability, hit testing, recovery
    using var mutView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await mutView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><a id=\"lnk\" href=\"https://example.com/target\" style=\"display:block;background:#cc0000;width:300px;height:120px\">go</a><p>filler</p>"));
    await mutView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    mutView.Relayout(800, 600);
    var committedRed = PaintPixel106(mutView, 800, 20, 20);
    Check(Math.Abs(committedRed.Red - 0xCC) <= 10 && committedRed.Green <= 40,
        "106a: committed state paints the link red at its laid-out position");
    Check(mutView.HitTestLink(20, 20) == "https://example.com/target",
        "106b: hit test at the committed position finds the link before the hold");
    var mutHold = Task.Run(() => mutView.Evaluate(BusyMutate106(3000)));
    await Task.Delay(1900); // the in-evaluation mutation fires at ~1.2s
    var snapDuring = PaintPixel106(mutView, 800, 20, 20);
    Check(snapDuring == committedRed,
        "106a: snapshot paint during the hold still renders the committed generation (live mutation invisible)");
    Check(mutView.HitTestLink(20, 20) == "https://example.com/target" && mutView.HitTestLink(20, 320) is null,
        "106b: hit testing during the hold answers from committed geometry, not the mutated live positions");
    await mutHold;
    mutView.Relayout(800, 600);
    var recoveredTop = PaintPixel106(mutView, 800, 20, 20);
    var recoveredMoved = PaintPixel106(mutView, 800, 20, 320);
    Check(recoveredTop.Red > 240 && recoveredTop.Green > 240 && Math.Abs(recoveredMoved.Green - 0xCC) <= 10 && recoveredMoved.Red <= 40,
        "106a: after release, the gated paint renders the mutated state (invalidation recovery)");
    Check(mutView.HitTestLink(20, 320) == "https://example.com/target" && mutView.HitTestLink(20, 20) is null,
        "106b: after relayout, hit testing answers from the new geometry");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (c): newly exposed content below the first band
    using var tallView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await tallView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#336699;height:800px\"></div><div style=\"background:#cc6600;height:400px\"></div>"));
    await tallView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    tallView.Relayout(800, 600);
    var firstBand = PaintPixel106(tallView, 800, 20, 20, 0, new SkiaSharp.SKRect(0, 0, 800, 400));
    Check(Math.Abs(firstBand.Red - 0x33) <= 10 && Math.Abs(firstBand.Blue - 0x99) <= 10,
        "106c: the first band paints the top block");
    var tallHold = Task.Run(() => tallView.Evaluate("var __e2 = Date.now() + 2500; var __y = 0; while (Date.now() < __e2) { __y += Math.sqrt(__y + 1); } __y"));
    await Task.Delay(400);
    tallView.SetScrollOffset(0, 900);
    var exposed = PaintPixel106(tallView, 800, 20, 50, 900, new SkiaSharp.SKRect(0, 900, 800, 1300));
    Check(Math.Abs(exposed.Red - 0xCC) <= 10 && Math.Abs(exposed.Green - 0x66) <= 10 && exposed.Blue <= 40,
        "106c: snapshot paint during a hold renders committed content in a band never painted before (scroll offset 900)");
    await tallHold;
    var exposedGated = PaintPixel106(tallView, 800, 20, 50, 900, new SkiaSharp.SKRect(0, 900, 800, 1300));
    Check(exposedGated == exposed,
        "106c: the gated paint of the same band after release matches the snapshot paint");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (d): bounded memory across committed generations
    using var memView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var memHtml = new StringBuilder();
    memHtml.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style><div id=\"cap\" style=\"background:#111111;width:200px;height:60px\"></div>");
    for (int i = 0; i < 300; i++)
        memHtml.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await memView.LoadBytesAsync(Encoding.UTF8.GetBytes(memHtml.ToString()));
    await memView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    async Task Generation106(int i)
    {
        memView.Evaluate($"document.getElementById('cap').setAttribute('style', 'background:#{(i * 20 % 200 + 30):x2}3030;width:200px;height:60px')");
        memView.Relayout(800, 600);
        var h = Task.Run(() => memView.Evaluate("var __e3 = Date.now() + 450; var __z = 0; while (Date.now() < __e3) { __z += Math.sqrt(__z + 1); } __z"));
        await Task.Delay(120);
        _ = PaintPixel106(memView, 800, 20, 20);
        await h;
    }
    for (int i = 0; i < 3; i++) await Generation106(i);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var memBefore = GC.GetTotalMemory(true);
    for (int i = 3; i < 15; i++) await Generation106(i);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var memAfter = GC.GetTotalMemory(true);
    Check(memAfter - memBefore < 20_000_000,
        $"106d: managed memory stays bounded across 12 committed generations (delta {(memAfter - memBefore) / 1048576.0:F1} MB < 20 MB)");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (e): font-resource lifetime (system-font fixtures, as in section 55)
    if (File.Exists(@"C:\Windows\Fonts\arial.ttf") && File.Exists(@"C:\Windows\Fonts\times.ttf"))
    {
        long BandChecksum106(BrowserPageView v, int y0)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(600, 200));
            v.Paint(surface.Canvas, 600);
            using var img = surface.Snapshot();
            using var bmp = SkiaSharp.SKBitmap.FromImage(img);
            long sum = 0;
            for (int y = y0; y < y0 + 40; y += 2)
                for (int x = 0; x < 200; x += 2)
                { var p = bmp.GetPixel(x, y); sum += p.Red + p.Green * 3 + p.Blue * 7; }
            return sum;
        }
        double WebWidth106(BrowserPageView v)
        {
            var layout106 = v.Relayout(600, 300)!;
            var p = v.Document!.Descendants(v.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
            var tid = p.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            return layout106.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
        }
        var fontFetchA = new FontFace106Fetcher(@"C:\Windows\Fonts\arial.ttf");
        using var fontViewA = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetchA), fontFetchA, networkGrant);
        await fontViewA.NavigateAsync(new Uri("https://font106.test/"));
        double arialWidth = 0, timesWidth = 0;
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewA);
            var ps = fontViewA.Document!.Descendants(fontViewA.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
            var layout106 = fontViewA.Layout!;
            double W(int idx) { var tid = ps[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id; return layout106.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width; }
            arialWidth = W(1); timesWidth = W(2);
            if (Math.Abs(w - arialWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewA) - arialWidth) < 0.01,
            "106e: the first context's web font measures like its Arial bytes");
        BrowserPageView.SnapshotPaintEnabled = true;
        fontViewA.Relayout(600, 300);
        var fontBandY = 0;
        {
            var p0 = fontViewA.Document!.Descendants(fontViewA.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
            var tid0 = p0.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            fontBandY = (int)fontViewA.Layout!.Fragments.First(f => f.SourceNodeId == tid0).BorderBox.Y;
        }
        var gatedChecksum = BandChecksum106(fontViewA, fontBandY);
        Check(gatedChecksum != 0, "106e: the web-font text band renders ink in the gated paint");
        var fontHold = Task.Run(() => fontViewA.Evaluate("var __e4 = Date.now() + 2000; var __w = 0; while (Date.now() < __e4) { __w += Math.sqrt(__w + 1); } __w"));
        await Task.Delay(350);
        var snapChecksum = BandChecksum106(fontViewA, fontBandY);
        Check(snapChecksum == gatedChecksum,
            "106e: snapshot paint during a hold renders the fetched typeface identically (resource alive under the lease)");
        await fontHold;
        // A second context registers the same family from different bytes.
        var fontFetchB = new FontFace106Fetcher(@"C:\Windows\Fonts\times.ttf");
        using var fontViewB = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetchB), fontFetchB, networkGrant);
        await fontViewB.NavigateAsync(new Uri("https://font106.test/"));
        // Documented registry semantics (FontResolver): the web-font
        // registry is process-global per family — two live contexts
        // registering the same family share the FIRST registration.
        // So while A lives, B measures with A's Arial bytes, not its
        // own Times bytes; the lifetime invariant that matters for
        // snapshots is that B's registration cannot disturb A's
        // committed rendering, and that B's registration takes over
        // only when A's registration retires with its owner.
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewB);
            if (Math.Abs(w - arialWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewB) - arialWidth) < 0.01,
            "106e: while both contexts live, the second context shares the first registration (documented registry limit)");
        var fontHold2 = Task.Run(() => fontViewA.Evaluate("var __e5 = Date.now() + 2000; var __v = 0; while (Date.now() < __e5) { __v += Math.sqrt(__v + 1); } __v"));
        await Task.Delay(350);
        var snapChecksum2 = BandChecksum106(fontViewA, fontBandY);
        Check(snapChecksum2 == gatedChecksum,
            "106e: the first context's committed rendering is undisturbed by the second context's font registration");
        await fontHold2;
        BrowserPageView.SnapshotPaintEnabled = false;
        fontViewA.Dispose();
        // A fresh navigation forces a fresh layout in B (its cached
        // layout cannot observe A's retirement on its own — no
        // revision in B changes when another context is disposed).
        await fontViewB.NavigateAsync(new Uri("https://font106.test/"));
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewB);
            if (Math.Abs(w - timesWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewB) - timesWidth) < 0.01 && Math.Abs(WebWidth106(fontViewB) - arialWidth) > 0.5,
            "106e: once the first owner retires, the surviving context's registration takes over (replacement lands at owner lifetime, not before)");
        Console.WriteLine("Snapshot coverage tranche-2 checks passed");
    }
    else Console.WriteLine("106e: skipped (no system font fixtures)");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot106; }
}
else Console.WriteLine("106: skipped (no Lexbor/JSC)");
    }

    // ---- 108. Spatial fragment index prototype (scrolling programme,
    internal static async Task Section108()
    {
// ---- 108. Spatial fragment index prototype (scrolling programme,
// Report 5, WS2): candidates in paint order, pixel equality against
// the un-indexed painter (the gate), visited-count reduction,
// construction cost and spanning behaviour.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var idxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var heavy108 = new StringBuilder();
    heavy108.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    for (int i = 0; i < 6500; i++)
        heavy108.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await idxView.LoadBytesAsync(Encoding.UTF8.GetBytes(heavy108.ToString()));
    await idxView.RunScriptsAsync();
    var layoutWatch108 = System.Diagnostics.Stopwatch.StartNew();
    var idxLayout = idxView.Relayout(1084, 768)!;
    layoutWatch108.Stop();
    var idxStyles = idxView.Styles!;
    var index108 = FragmentBandIndex.Build(idxLayout, idxStyles, null, FragmentPainter.ComputeShadowNodes(idxStyles));
    Check(idxLayout.Fragments.Count > 40000, "108: heavy document lays out (fragment count)");
    Check(index108.BuildMilliseconds < layoutWatch108.ElapsedMilliseconds,
        $"108: index construction ({index108.BuildMilliseconds}ms) is small relative to layout ({layoutWatch108.ElapsedMilliseconds}ms)");
    Check(index108.IndexedEntries < idxLayout.Fragments.Count * 3,
        $"108: spanning duplication is bounded (entries={index108.IndexedEntries} for {idxLayout.Fragments.Count} fragments)");
    var band108 = new SkiaSharp.SKRect(0, 20000, 1084, 20768);
    var candidates108 = index108.Candidates(band108);
    Check(candidates108.Count * 10 < idxLayout.Fragments.Count,
        $"108: a viewport band visits {candidates108.Count} of {idxLayout.Fragments.Count} fragments (>90% reduction)");
    var ascending108 = true;
    for (int i = 1; i < candidates108.Count; i++) if (candidates108[i] <= candidates108[i - 1]) ascending108 = false;
    Check(ascending108, "108: candidates are in original paint order, deduplicated");
    // Pixel equality, three bands, indexed vs traversal painter.
    SkiaSharp.SKBitmap Paint108(SkiaSharp.SKRect cull, bool useIndex)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
        surface.Canvas.Translate(0, -cull.Top);
        FragmentPainter.Paint(surface.Canvas, idxLayout, idxStyles, cullRect: cull, bandIndex: useIndex ? index108 : null);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    foreach (var top108 in new[] { 0f, 20000f, 60000f })
    {
        using var plain108 = Paint108(new SkiaSharp.SKRect(0, top108, 1084, top108 + 768), false);
        using var indexed108 = Paint108(new SkiaSharp.SKRect(0, top108, 1084, top108 + 768), true);
        var equal108 = plain108.Width == indexed108.Width && plain108.Height == indexed108.Height;
        if (equal108)
            for (int y = 0; y < plain108.Height && equal108; y++)
                for (int x = 0; x < plain108.Width; x++)
                    if (plain108.GetPixel(x, y) != indexed108.GetPixel(x, y)) { equal108 = false; break; }
        Check(equal108, $"108: indexed paint is pixel-identical to traversal paint at band y={top108}");
    }
    // Exclusive paint duration, same band, median of 5.
    long TimePaint108(bool useIndex)
    {
        var times = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
            surface.Canvas.Translate(0, -20000);
            var w = System.Diagnostics.Stopwatch.StartNew();
            FragmentPainter.Paint(surface.Canvas, idxLayout, idxStyles, cullRect: band108, bandIndex: useIndex ? index108 : null);
            w.Stop();
            times.Add(w.ElapsedMilliseconds);
        }
        times.Sort();
        return times[2];
    }
    var traversalMs108 = TimePaint108(false);
    var indexedMs108 = TimePaint108(true);
    Check(indexedMs108 <= traversalMs108,
        $"108: indexed exclusive paint ({indexedMs108}ms) does not lose to traversal ({traversalMs108}ms) on the heavy fixture");
    Console.WriteLine($"108 measurements: fragments={idxLayout.Fragments.Count} candidates={candidates108.Count} buildMs={index108.BuildMilliseconds} layoutMs={layoutWatch108.ElapsedMilliseconds} traversalPaintMs={traversalMs108} indexedPaintMs={indexedMs108} entries={index108.IndexedEntries} always={index108.AlwaysCount}");
    Console.WriteLine("Spatial fragment index checks passed");
}
else Console.WriteLine("108: skipped (no Lexbor/JSC)");
    }

    // ---- 111. Spatial index extended acceptance (scrolling programme,
    internal static async Task Section111()
    {
// ---- 111. Spatial index extended acceptance (scrolling programme,
// Report 6, WS4): pixel equality beyond section 108's plain bands -
// a shadow that lands in a band its caster does not occupy, a
// transformed element, a clipped child, a document-spanning element
// (always set), horizontal and diagonal cull rects - plus the
// always-set composition and the vertical-only candidate behaviour.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var idxView111 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var doc111 = new StringBuilder();
    doc111.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    doc111.Append("<div style=\"width:200px;height:100px;background:#336699;box-shadow:0 900px 0 #cc0000\"></div>");
    doc111.Append("<div style=\"width:200px;height:200px;background:#00aa00;transform:translate(500px,3000px)\"></div>");
    doc111.Append("<div style=\"overflow:hidden;width:300px;height:150px\"><div style=\"width:900px;height:900px;background:#ff00ff\"></div></div>");
    for (int i = 0; i < 300; i++)
        doc111.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    doc111.Append("<div style=\"width:100px;height:20000px;background:#dddddd\"></div>");
    await idxView111.LoadBytesAsync(Encoding.UTF8.GetBytes(doc111.ToString()));
    await idxView111.RunScriptsAsync();
    var layout111 = idxView111.Relayout(1084, 768)!;
    var styles111 = idxView111.Styles!;
    var transforms111 = CssTransform.ComposeMap(idxView111.Document!, styles111, layout111);
    var shadows111 = FragmentPainter.ComputeShadowNodes(styles111);
    var index111 = FragmentBandIndex.Build(layout111, styles111, transforms111, shadows111);
    Check(shadows111.Count >= 1, $"111: the shadow caster is detected ({shadows111.Count} shadow node(s))");
    Check(index111.AlwaysCount >= shadows111.Count + 1,
        $"111: always set holds the shadow carrier(s) and the spanning element (always={index111.AlwaysCount}, shadows={shadows111.Count})");
    SkiaSharp.SKBitmap Paint111(SkiaSharp.SKRect cull, bool useIndex)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
        surface.Canvas.Translate(-cull.Left, -cull.Top);
        FragmentPainter.Paint(surface.Canvas, layout111, styles111, cullRect: cull, shadowNodes: shadows111, composedTransforms: transforms111, bandIndex: useIndex ? index111 : null);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    bool Equal111(SkiaSharp.SKRect cull)
    {
        using var plain = Paint111(cull, false);
        using var indexed = Paint111(cull, true);
        if (plain.Width != indexed.Width || plain.Height != indexed.Height) return false;
        for (int y = 0; y < plain.Height; y++)
            for (int x = 0; x < plain.Width; x++)
                if (plain.GetPixel(x, y) != indexed.GetPixel(x, y)) return false;
        return true;
    }
    Check(Equal111(new SkiaSharp.SKRect(0, 0, 1084, 768)), "111: pixel-identical at the top band (shadow caster box)");
    Check(Equal111(new SkiaSharp.SKRect(0, 900, 1084, 1668)), "111: pixel-identical at the shadow-only band (the caster is an always-candidate)");
    Check(Equal111(new SkiaSharp.SKRect(0, 300, 1084, 1068)), "111: pixel-identical at the clipped-child band");
    Check(Equal111(new SkiaSharp.SKRect(0, 3100, 1084, 3868)), "111: pixel-identical at the transformed element's painted band");
    Check(Equal111(new SkiaSharp.SKRect(500, 3100, 1584, 3868)), "111: pixel-identical at a diagonal (x+y offset) cull rect");
    Check(Equal111(new SkiaSharp.SKRect(0, 15000, 1084, 15768)), "111: pixel-identical inside the spanning element");
    var candV111 = index111.Candidates(new SkiaSharp.SKRect(0, 900, 1084, 1668));
    var candH111 = index111.Candidates(new SkiaSharp.SKRect(4000, 900, 5084, 1668));
    Check(candV111.Count == candH111.Count,
        $"111: a purely horizontal cull shift changes no candidates (vertical banding; the painter culls horizontally per candidate): {candV111.Count} == {candH111.Count}");
    long TimePaint111(bool useIndex)
    {
        var times = new List<long>();
        var band = new SkiaSharp.SKRect(0, 900, 1084, 1668);
        for (int i = 0; i < 5; i++)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
            surface.Canvas.Translate(0, -900);
            var w = System.Diagnostics.Stopwatch.StartNew();
            FragmentPainter.Paint(surface.Canvas, layout111, styles111, cullRect: band, shadowNodes: shadows111, composedTransforms: transforms111, bandIndex: useIndex ? index111 : null);
            w.Stop();
            times.Add(w.ElapsedMilliseconds);
        }
        times.Sort();
        return times[2];
    }
    var traversalMs111 = TimePaint111(false);
    var indexedMs111 = TimePaint111(true);
    Check(indexedMs111 <= traversalMs111 + 2,
        $"111: indexed exclusive paint ({indexedMs111}ms) does not lose to traversal ({traversalMs111}ms) on the mixed fixture (2ms allowance: both figures are whole-millisecond medians - Report 9's 2ms-vs-1ms flake was timer resolution, not a performance signal)");
    Console.WriteLine($"111 measurements: fragments={layout111.Fragments.Count} always={index111.AlwaysCount} entries={index111.IndexedEntries} buildMs={index111.BuildMilliseconds} candidatesAt900={candV111.Count} traversalPaintMs={traversalMs111} indexedPaintMs={indexedMs111}");
    Console.WriteLine("Spatial index extended checks passed");
}
else Console.WriteLine("111: skipped (no Lexbor/JSC)");
    }

    // ---- 112. Horizontal scrolling extended correctness (scrolling
    internal static async Task Section112()
    {
// ---- 112. Horizontal scrolling extended correctness (scrolling
// programme, Report 6, WS5): both axes overflowing together,
// combined-offset paint and hit testing, content shrink and
// viewport expansion. The border-box union's known divergences
// from CSS scrollable overflow (transformed extent, clipped
// descendants, root overflow restrictions) are MEASURED and
// printed below, not asserted: they are recorded as explicit
// open items in the programme record.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var bothView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var bothDoc112 = new StringBuilder();
    bothDoc112.Append("<style>body{background:#ffffff}</style>");
    bothDoc112.Append("<div id='wide112' style=\"width:2400px;height:60px;background:#336699\"></div>");
    for (int i = 0; i < 50; i++) bothDoc112.Append("<div style=\"height:50px\">row</div>");
    bothDoc112.Append("<a href=\"https://example.com/both\" style=\"display:block;width:200px;height:50px;background:#cc0000;margin-left:1800px\">both link</a>");
    await bothView112.LoadBytesAsync(Encoding.UTF8.GetBytes(bothDoc112.ToString()));
    await bothView112.RunScriptsAsync();
    var bothLayout112 = bothView112.Relayout(800, 600)!;
    Check(bothLayout112.ScrollableOverflow.Width >= 2400 && bothLayout112.ScrollableOverflow.Height >= 2500,
        $"112: both axes overflow together (w={bothLayout112.ScrollableOverflow.Width:0} >= 2400, h={bothLayout112.ScrollableOverflow.Height:0} >= 2500)");
    Check(bothView112.HitTestLink(1900, 2580) == "https://example.com/both",
        "112: hit testing finds the link at a combined nonzero X and Y document position");
    SkiaSharp.SKColor BothPixel112(double scrollX, double scrollY, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, (float)-scrollY);
        bothView112.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, (float)scrollY, (float)scrollX + 800, (float)scrollY + 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var bothPx112 = BothPixel112(1600, 2400, 300, 180);
    Check(bothPx112.Red >= 180 && bothPx112.Green <= 60,
        "112: after a combined (1600, 2400) scroll the link paints at the shifted position (pixel-verified)");
    bothView112.Evaluate("document.getElementById('wide112').remove(); 'removed'");
    var shrunk112 = bothView112.Relayout(800, 600)!;
    Check(shrunk112.ScrollableOverflow.Width >= 2000 && shrunk112.ScrollableOverflow.Width < 2400,
        $"112: after the wide bar is removed the horizontal range shrinks to the link's extent ({shrunk112.ScrollableOverflow.Width:0} in [2000, 2400))");
    using var expandView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await expandView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:2400px;height:60px;background:#336699\"></div>"));
    await expandView112.RunScriptsAsync();
    var expandLayout112 = expandView112.Relayout(2600, 600)!;
    Check(expandLayout112.ScrollableOverflow.Width >= 2400 && expandLayout112.ScrollableOverflow.Width <= 2600,
        $"112: at a 2600px viewport the 2400px content fits (overflow width {expandLayout112.ScrollableOverflow.Width:0} <= viewport, so no horizontal range)");
    // The three Report 6 divergences, corrected in Report 7 (WS3)
    // and asserted from here on.
    using var xfView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await xfView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:400px;height:60px;background:#336699;transform:translateX(2000px)\"></div>"));
    await xfView112.RunScriptsAsync();
    var xfLayout112 = xfView112.Relayout(800, 600)!;
    Check(xfLayout112.ScrollableOverflow.Width >= 2400,
        $"112: D1 transformed content is scroll-reachable (overflow width {xfLayout112.ScrollableOverflow.Width:0} >= the transformed extent 2400)");
    using var clipView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await clipView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"overflow:hidden;width:300px;height:100px\"><div style=\"width:2000px;height:50px;background:#336699\"></div></div>"));
    await clipView112.RunScriptsAsync();
    var clipLayout112 = clipView112.Relayout(800, 600)!;
    Check(clipLayout112.ScrollableOverflow.Width <= 800,
        $"112: D2 overflow trapped by clipping does not inflate the root range (overflow width {clipLayout112.ScrollableOverflow.Width:0} leaves no horizontal range at an 800 viewport; the pre-correction union reported 2008)");
    var clipNarrow112 = clipView112.Relayout(250, 600)!;
    Check(clipNarrow112.ScrollableOverflow.Width > 300 && clipNarrow112.ScrollableOverflow.Width < 400,
        $"112: D2 at a 250 viewport the range ends at the clipping parent's extent ({clipNarrow112.ScrollableOverflow.Width:0} in (300, 400)), not the child's 2000");
    using var rootView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await rootView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>html{overflow-x:hidden}</style><div style=\"width:2400px;height:60px;background:#336699\"></div>"));
    await rootView112.RunScriptsAsync();
    var rootLayout112 = rootView112.Relayout(800, 600)!;
    Check(rootLayout112.ScrollableOverflow.Width <= 800 && rootLayout112.UnrestrictedScrollableOverflow.Width >= 2400,
        $"112: D3 root overflow-x:hidden clamps the user range to the viewport ({rootLayout112.ScrollableOverflow.Width:0} <= 800) while the unrestricted extent keeps the content ({rootLayout112.UnrestrictedScrollableOverflow.Width:0} >= 2400)");
    // D3's programmatic half: painting at a programmatic offset
    // outside the clamped user range still presents the content
    // there - the view's paint path never clamps offsets; the user
    // range lives in ScrollableOverflow and the shell's extent.
    SkiaSharp.SKColor RootPixel112(double scrollX, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, 0);
        rootView112.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, 0, (float)scrollX + 800, 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var rootPx112 = RootPixel112(1600, 100, 30);
    Check(rootPx112.Red is >= 0x30 and <= 0x36 && rootPx112.Green is >= 0x63 and <= 0x69 && rootPx112.Blue is >= 0x96 and <= 0x9c,
        $"112: D3 a programmatic paint at offset 1600 (outside the clamped user range) still presents the wide bar (got {rootPx112})");
    Console.WriteLine("Horizontal extended checks passed");
}
else Console.WriteLine("112: skipped (no Lexbor/JSC)");

// Relayout-waste regression: a held first layout must be reused by the
// script checkpoint at the actual host viewport, and script geometry must
// describe that viewport, not the historic 1024px fallback.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var viewportlessFetcher = new ViewportlessCheckpointFetcher();
    var defaultViewport = AppContext.GetData("Nct.Browser.InitialViewport");
    AppContext.SetData("Nct.Browser.InitialViewport", null);
    BrowserPageView viewportless;
    try { viewportless = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), viewportlessFetcher), viewportlessFetcher, networkGrant); }
    finally { AppContext.SetData("Nct.Browser.InitialViewport", defaultViewport); }
    using (viewportless)
    {
        var navigation = viewportless.NavigateAsync(new Uri("https://viewportless.test/"));
        await navigation.WaitAsync(TimeSpan.FromSeconds(30));
        Check(Convert.ToDouble(viewportless.Evaluate("window.__checkpointWidth")) == 512,
            "relayout waste: a viewport-less host completes navigation and scripts see the 1024px fallback");
        viewportless.Relayout(800, 600);
        Check(Convert.ToDouble(viewportless.Evaluate("document.getElementById('target').offsetWidth")) == 400,
            "relayout waste: a later reported viewport replaces fallback geometry");
    }
    using var reuseView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    reuseView.SetViewport(1084, 768);
    using var entered = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();
    int layoutCalls = 0;
    var oldHook = BrowserPageView.RelayoutEnteredHook;
    BrowserPageView.RelayoutEnteredHook = _ =>
    {
        if (Interlocked.Increment(ref layoutCalls) == 1) { entered.Set(); release.Wait(TimeSpan.FromSeconds(30)); }
    };
    Task? layoutTask = null;
    reuseView.PagePublished += () =>
    {
        layoutTask = Task.Run(() => reuseView.Relayout(1084, 768));
        if (!entered.Wait(TimeSpan.FromSeconds(30))) throw new Exception("first layout did not enter");
    };
    try
    {
        var load = Task.Run(() => reuseView.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<style>body{margin:0} #target{width:50vw}</style><div id='target'>x</div><script>window.__checkpointWidth=document.getElementById('target').offsetWidth</script>")));
        Check(entered.Wait(TimeSpan.FromSeconds(30)), "relayout waste: first real-viewport layout entered");
        await Task.Delay(100);
        release.Set();
        await load.WaitAsync(TimeSpan.FromSeconds(30));
        await layoutTask!;
        Check(layoutCalls == 1, $"relayout waste: checkpoint reused one in-flight layout (passes={layoutCalls})");
        Check(Convert.ToDouble(reuseView.Evaluate("window.__checkpointWidth")) == 542,
            "relayout waste: script geometry uses the 1084px viewport");
        var beforeRecollection = reuseView.GetSnapshot()!;
        Check(beforeRecollection.StyleRevision == 1 && beforeRecollection.ImageRevision == 0,
            "relayout waste: identical styles and empty fonts/images do not advance revisions");
        var collect = typeof(BrowserPageView).GetMethod("CollectAuthorStylesAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        async Task CollectAgain() => await (Task)collect.Invoke(reuseView, new object?[] { reuseView.CurrentContext!, null, CancellationToken.None, false })!;
        await CollectAgain();
        Check(reuseView.GetSnapshot()!.StyleRevision == beforeRecollection.StyleRevision,
            "relayout waste: unchanged stylesheet recollection preserves revision");
        var doc = reuseView.Document!;
        var extra = doc.CreateElement("style");
        doc.Insert(extra, doc.CreateText("#target { color: red }"));
        doc.Insert(doc.DocumentNode.Children[0], extra);
        await CollectAgain();
        Check(reuseView.GetSnapshot()!.StyleRevision == beforeRecollection.StyleRevision + 1,
            "relayout waste: changed stylesheet recollection advances revision");

    }
    finally { release.Set(); BrowserPageView.RelayoutEnteredHook = oldHook; }
}
    }

    // 262: SVG dump emission (R7, emit arm). NCT's layout boxes the
    internal static async Task Section262()
    {
// 262: SVG dump emission (R7, emit arm). NCT's layout boxes the
// SVG-internal classes its geometry provider evaluates -- shapes,
// g-unions, nested-svg unions and boxable uses -- and the layout
// dump emits each as the union of its fragments by source node,
// like any other box. Pinned here at the dump's inputs (the
// fragments) and at the dump's selection rule (the union mirror),
// so a future change that silently drops an emitted class fails.
// Text and textPath make no fragment (the provider has no text
// case); zero-area fill geometry, empty containers, defs
// originals, style-display:none subtrees, dangling uses and uses
// of text make none either. Those classes are the compare's
// coverage taxonomy, pinned in section 263.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var svg262Fetcher = new Svg262Fetcher();
    using var view262 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), svg262Fetcher), svg262Fetcher, networkGrant);
    await view262.NavigateAsync(new Uri("http://svg262.test/"));
    await view262.RunScriptsAsync();
    view262.Relayout(1280, 800);
    bool B262(string s) => (view262.Evaluate(s) as string ?? "") == "yes";
    Nct.Layout.Rect Frag262(string id)
    {
        var node = view262.Document!.GetElementById(id)!;
        return view262.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
    }
    bool HasFrag262(string id)
    {
        var node = view262.Document!.GetElementById(id);
        return node is not null && view262.Layout!.Fragments.Any(f => f.SourceNodeId == node.Id && f.Text is null);
    }
    bool Near262(double a, double b) => Math.Abs(a - b) < 0.6;
    bool Box262(string id, double x, double y, double w, double h)
    {
        var r = Frag262(id);
        return Near262(r.X, x) && Near262(r.Y, y) && Near262(r.Width, w) && Near262(r.Height, h);
    }
    Check(Box262("p1", 10, 10, 100, 50), "262: a path fragments at its geometry bounds (p1 100x50 at 10,10)");
    Check(Box262("r1", 130, 10, 100, 50), "262: a rect fragments at its attribute box (r1 100x50 at 130,10)");
    Check(Box262("pg1", 250, 10, 60, 50), "262: a polygon fragments at its points union (pg1 60x50 at 250,10)");
    Check(Box262("pl1", 300, 100, 150, 60), "262: a polyline fragments at its points union (pl1 150x60 at 300,100)");
    Check(Box262("c1", 345, 10, 50, 50), "262: a circle fragments at its bounding square (c1 50x50 at 345,10)");
    Check(Box262("l1", 10, 100, 100, 60), "262: a diagonal line fragments at its endpoints union (l1 100x60 at 10,100)");
    Check(Box262("e1", 130, 100, 100, 60), "262: an ellipse fragments at its bounding box (e1 100x60 at 130,100)");
    Check(Box262("u1", 10, 310, 60, 40) && Box262("u2", 100, 310, 30, 30) && Box262("uxl", 200, 310, 30, 30),
        "262: a use fragments at its target bounds plus x/y, through href and xlink:href alike (u1 60x40, u2/uxl 30x30)");
    Check(Box262("u3", 150, 310, 30, 30), "262: a use of a g fragments at the referenced union (u3 30x30 at 150,310)");
    Check(Box262("g1", 10, 610, 150, 90) && Box262("g2", 100, 610, 60, 90),
        "262: a g fragments as the union of its children, transforms composed (g1 150x90, g2 60x90)");
    Check(Box262("gc1", 120, 610, 40, 40) && Box262("gp1", 100, 670, 60, 30),
        "262: children under a translated g carry the translation (gc1 40x40 at 120,610; gp1 60x30 at 100,670)");
    Check(Box262("ns1", 300, 610, 40, 40) && Box262("nr1", 300, 610, 40, 40),
        "262: a nested svg with filling content fragments at the mapped union, child with it (ns1/nr1 40x40 at 300,610)");
    Check(Box262("s1", 0, 0, 500, 300) && Box262("s2", 0, 300, 500, 300)
        && Box262("s3", 0, 600, 500, 300) && Box262("s4", 0, 900, 400, 200),
        "262: the svg roots fragment at their viewports (s1/s2/s3 500x300, s4 400x200)");
    // The dump's selection rule, mirrored: keep one entry per
    // source node that owns a positive-area, non-marker fragment
    // (text runs, markers, the root element and zero-area boxes
    // never reach the dump's element walk). The emitted set is
    // exactly the emitted classes above -- nothing unboxable leaks
    // in, nothing emitted drops out.
    var all262 = view262.Document!.Descendants(view262.Document!.DocumentNode)
        .Where(n => n.Kind == BrowserNodeKind.Element).ToList();
    var bySid262 = new Dictionary<string, BrowserDocument.Node>();
    foreach (var n in all262) bySid262[n.Id] = n;
    var rootSid262 = all262[0].Id;
    var emittedIds262 = new HashSet<string>();
    foreach (var frag in view262.Layout!.Fragments)
    {
        if (frag.SourceNodeId is not { } sid) continue;
        // Text runs key by their text node and markers by theirs:
        // the dump's element walk passes over both, as it does
        // over the root element and zero-area boxes.
        if (frag.Text is not null) continue;
        if (frag.MarkerText is not null || frag.MarkerGlyph != Nct.Layout.Browser.ListMarkerGlyph.None) continue;
        var r = frag.BorderBox;
        if (r.Width <= 0 || r.Height <= 0) continue;
        if (!bySid262.TryGetValue(sid, out var nd)) continue;
        if (sid == rootSid262) continue;
        emittedIds262.Add(nd.GetAttribute("id") ?? "<" + nd.Name + ">");
    }
    var wantIds262 = new HashSet<string> { "<body>", "s1", "s2", "s3", "s4", "p1", "r1", "pg1", "pl1", "c1", "l1", "e1",
        "u1", "u2", "u3", "uxl", "g1", "gr1", "g2", "gc1", "gp1", "ns1", "nr1" };
    Check(emittedIds262.SetEquals(wantIds262),
        "262: the dump rule emits exactly the emitted classes (missing: " +
        string.Join(",", wantIds262.Except(emittedIds262)) + "; extra: " + string.Join(",", emittedIds262.Except(wantIds262)) + ")");
    Check(!HasFrag262("t1") && !HasFrag262("ts1") && !HasFrag262("ts2") && !HasFrag262("t2") && !HasFrag262("tp1") && !HasFrag262("deft"),
        "262: text, tspan and textPath make no fragment (the provider has no text case)");
    Check(!HasFrag262("gempty") && !HasFrag262("defp") && !HasFrag262("pdn") && !HasFrag262("ubad") && !HasFrag262("utext"),
        "262: empty containers, defs originals, display:none subtrees, dangling uses and uses of text make no fragment");
    var rzNode262 = view262.Document!.GetElementById("rzero")!;
    Check(view262.Layout!.Fragments.Where(f => f.SourceNodeId == rzNode262.Id && f.Text is null)
        .All(f => f.BorderBox.Width <= 0 || f.BorderBox.Height <= 0),
        "262: a zero-area shape contributes no positive-area fragment, so the dump rule skips it");
    Check(B262("(function(){ var r = document.getElementById('p1').getBoundingClientRect(); return (r.x === 10 && r.y === 10 && r.width === 100 && r.height === 50) ? 'yes' : 'no'; })()"),
        "262: the script surface reads the emitted path box (p1 100x50 at 10,10)");
    Check(B262("(function(){ var r = document.getElementById('u1').getBoundingClientRect(); var g = document.getElementById('g1').getBoundingClientRect(); return (r.x === 10 && r.y === 310 && r.width === 60 && g.width === 150) ? 'yes' : 'no'; })()"),
        "262: the script surface reads the emitted use and g-union boxes (u1 60 wide, g1 150 wide)");
    Console.WriteLine("svg dump emission checks passed");
}
else Console.WriteLine("262: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 263: SVG coverage classes (R7, classify arm). Unpaired SVG-internal
    internal static Task Section263()
    {
// 263: SVG coverage classes (R7, classify arm). Unpaired SVG-internal
// boxes route to text / use-shadow / shape by tag; anything else
// stays divergence. Pinned here against SvgCoverage itself -- the
// exact unit the layout-compare instrument calls -- so a future
// change that silently re-folds a coverage class into divergence
// fails. Pure Core contract: no page, no natives needed.
Check(SvgCoverage.ClassFor("tspan") == "text" && SvgCoverage.ClassFor("TEXT") == "text"
    && SvgCoverage.ClassFor("textPath") == "text" && SvgCoverage.ClassFor("TEXTPATH") == "text",
    "263: text, tspan and textPath (any case) are the text coverage class");
Check(SvgCoverage.ClassFor("use") == "use-shadow" && SvgCoverage.ClassFor("USE") == "use-shadow",
    "263: use (any case) is the use-shadow coverage class");
Check(SvgCoverage.ClassFor("svg") == "shape" && SvgCoverage.ClassFor("g") == "shape"
    && SvgCoverage.ClassFor("path") == "shape" && SvgCoverage.ClassFor("RECT") == "shape"
    && SvgCoverage.ClassFor("polygon") == "shape" && SvgCoverage.ClassFor("Polyline") == "shape"
    && SvgCoverage.ClassFor("circle") == "shape" && SvgCoverage.ClassFor("ELLIPSE") == "shape"
    && SvgCoverage.ClassFor("line") == "shape" && SvgCoverage.ClassFor("G") == "shape",
    "263: svg, g and the geometry leaves (any case) are the shape coverage class");
Check(SvgCoverage.ClassFor("div") is null && SvgCoverage.ClassFor("SPAN") is null && SvgCoverage.ClassFor("a") is null
    && SvgCoverage.ClassFor("BUTTON") is null && SvgCoverage.ClassFor("img") is null
    && SvgCoverage.ClassFor("") is null && SvgCoverage.ClassFor(null) is null,
    "263: HTML tags, the empty tag and a missing tag are not coverage (they stay divergence)");
{
    var chrome263 = new List<(string StableId, string? Tag)>
    {
        ("id:t1", "text"), ("id:ts1", "TSPAN"), ("id:tp1", "textPath"),
        ("id:u1", "use"), ("id:p1", "path"), ("id:g1", "G"), ("id:s1", "svg"),
        ("id:d1", "div"), ("id:a1", "A"), ("id:x1", null),
    };
    var nct263 = new List<(string StableId, string? Tag)>
    {
        ("id:g2", "g"), ("id:r2", "RECT"), ("id:b2", "button"),
    };
    var part263 = SvgCoverage.Partition(chrome263, nct263);
    Check(part263.Chrome.Text.Count == 3 && part263.Chrome.Text[0] == "id:t1"
        && part263.Chrome.Text[1] == "id:ts1" && part263.Chrome.Text[2] == "id:tp1",
        "263: chrome-side text boxes land in the text bucket in input order");
    Check(part263.Chrome.UseShadow.Count == 1 && part263.Chrome.UseShadow[0] == "id:u1",
        "263: a chrome-side use lands in the use-shadow bucket");
    Check(part263.Chrome.Shape.Count == 3 && part263.Chrome.Shape[0] == "id:p1"
        && part263.Chrome.Shape[1] == "id:g1" && part263.Chrome.Shape[2] == "id:s1",
        "263: chrome-side svg, g and path land in the shape bucket in input order");
    Check(part263.Chrome.Divergence.Count == 3 && part263.Chrome.Divergence[0] == "id:d1"
        && part263.Chrome.Divergence[1] == "id:a1" && part263.Chrome.Divergence[2] == "id:x1",
        "263: HTML and untagged chrome-side boxes stay divergence in input order");
    Check(part263.Nct.Shape.Count == 2 && part263.Nct.Shape[0] == "id:g2" && part263.Nct.Shape[1] == "id:r2"
        && part263.Nct.Divergence.Count == 1 && part263.Nct.Divergence[0] == "id:b2"
        && part263.Nct.Text.Count == 0 && part263.Nct.UseShadow.Count == 0,
        "263: the nct side partitions symmetrically (g/rect to shape, button to divergence)");
    var empty263 = SvgCoverage.Partition([], []);
    Check(empty263.Chrome.Text.Count == 0 && empty263.Chrome.UseShadow.Count == 0 && empty263.Chrome.Shape.Count == 0
        && empty263.Chrome.Divergence.Count == 0 && empty263.Nct.Divergence.Count == 0,
        "263: empty unpaired sets partition to empty buckets");
}
Console.WriteLine("svg coverage classification checks passed");
// ---------------------------------------------------------------------
        return Task.CompletedTask;
    }

    // 269: the layout-capture walk race (layout-compare exception
    internal static async Task Section269()
    {
// 269: the layout-capture walk race (layout-compare exception
// item, signatures 1-2; source: the exception investigation,
// which reproduced the family live on en.wikipedia.org at 5/20
// under load). BuildNctDump enumerates the live document while
// the page's script thread mutates it under the engine gate; the
// ungated walk met collections mid-mutation -- "Collection was
// modified" from the enumerators, the concurrent-dictionary
// corruption from the wrapper store, "Node is not active in
// this document" for a wrapper whose node a mutation removed --
// and each aborted the capture outright, because the generation
// bracket only converts mutations that complete BETWEEN
// enumerations into its retryable IncoherentCaptureException.
// The walk now runs under the gate (BrowserPageView.WithEngineGate,
// the Relayout/Paint serializer), and the App's capture retry
// classifies the raw signatures as retryable alongside it
// (BrowserPageView.IsDocumentWalkRace). The gate itself is a
// threading property -- its proof is the live Wikipedia series in
// the tranche record; what pins here is the classification
// contract and the gate helper's passthrough behaviour.
{
    // The genuine runtime enumerator failure, caught from a real
    // mutation during an enumeration.
    Exception? enumRace269 = null;
    var list269 = new List<int> { 1, 2, 3 };
    try { foreach (var item269 in list269) list269.Add(item269); }
    catch (Exception ex) { enumRace269 = ex; }
    Check(enumRace269 is not null && BrowserPageView.IsDocumentWalkRace(enumRace269),
        "269: a real enumerator 'Collection was modified' classifies as a walk race");
    Check(BrowserPageView.IsDocumentWalkRace(new InvalidOperationException(
        "Operations that change non-concurrent collections must have exclusive access. A concurrent update was performed on this collection and corrupted its state. The collection's state is no longer correct.")),
        "269: the concurrent-dictionary corruption message classifies as a walk race");
    Check(BrowserPageView.IsDocumentWalkRace(new ArgumentException("Node is not active in this document.")),
        "269: the document store's stale-node ArgumentException classifies as a walk race");
    Check(!BrowserPageView.IsDocumentWalkRace(new InvalidOperationException("No page was laid out.")),
        "269: an unrelated InvalidOperationException does not classify as a walk race");
    Check(!BrowserPageView.IsDocumentWalkRace(new ArgumentException("Node is not active in this document. (extra)")),
        "269: the stale-node classification is an exact match, not a prefix");
    Check(!BrowserPageView.IsDocumentWalkRace(new Exception("Collection was modified; enumeration operation may not execute.")),
        "269: the enumerator message on the wrong exception type does not classify");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var gate269View = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    Check(gate269View.WithEngineGate(() => 42) == 42,
        "269: WithEngineGate returns the delegate's value with no page loaded");
    var marker269 = new InvalidOperationException("delegate failure");
    Exception? propagated269 = null;
    try { gate269View.WithEngineGate<int>(() => throw marker269); }
    catch (Exception ex) { propagated269 = ex; }
    Check(ReferenceEquals(propagated269, marker269),
        "269: WithEngineGate propagates the delegate's exception unchanged");
    var gate269Fetcher = new Gate269Fetcher();
    using var gate269Page = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gate269Fetcher), gate269Fetcher, networkGrant);
    await gate269Page.NavigateAsync(new Uri("http://gate269.test/"));
    Check(gate269Page.WithEngineGate(() => gate269Page.Document is not null),
        "269: WithEngineGate runs the delegate under the gate on a loaded page");
}
else Console.WriteLine("269: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }
}
