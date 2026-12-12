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

/// <summary>Section 78's fetcher: a parent page with one
/// same-origin iframe (a styled child document) and one
/// cross-origin iframe. The child rides the checked path.</summary>
/// <summary>Section 283's fetcher: a page exercising the iframe
/// block-out surface (same-origin, cross-origin, srcdoc,
/// src+srcdoc, self-URL, and a fully-attributed frame) plus a child
/// document with addressable content, a control, and a form.</summary>
sealed class IframeSurfaceFetcher : PageFetcher
{
    private const string ChildHtml =
        "<html><head><style>body { margin: 0 }</style></head><body>"
        + "<div id=\"box\">child text</div>"
        + "<input id=\"kid\" type=\"checkbox\">"
        + "<form id=\"frm\" action=\"/submit\"></form>"
        + "</body></html>";

    private const string PageHtml =
        "<html><body>"
        + "<iframe id=\"fr\" src=\"/child.html\" width=\"200\" height=\"100\"></iframe>"
        + "<iframe id=\"xo\" src=\"https://other.test/kid.html\"></iframe>"
        + "<iframe id=\"doc\" srcdoc='<p id=\"sd\">srcdoc text</p>'></iframe>"
        + "<iframe id=\"both\" src=\"/child.html\" srcdoc='<p id=\"bw\">wins</p>'></iframe>"
        + "<iframe id=\"self\" src=\"/\"></iframe>"
        + "<iframe id=\"meta\" src=\"/child.html\" name=\"kidframe\" allow=\"camera; microphone\" allowfullscreen"
        + " referrerpolicy=\"no-referrer\" loading=\"lazy\" sandbox=\"allow-scripts allow-same-origin\""
        + " width=\"300\" height=\"150\" align=\"left\" scrolling=\"no\" frameborder=\"0\""
        + " longdesc=\"/desc\" marginheight=\"5\" marginwidth=\"6\"></iframe>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/child.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(ChildHtml)),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

sealed class FrameFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body>"
            + "<iframe id=\"fr\" src=\"/child.html\" width=\"200\" height=\"100\"></iframe>"
            + "<iframe id=\"xo\" src=\"https://other.test/kid.html\" width=\"200\" height=\"100\"></iframe>"
            + "</body></html>")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/child.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
                "<html><head><style>body { margin: 0 } .box { background-color: rgb(0, 200, 0); height: 40px }</style></head>"
                + "<body><div class=\"box\"></div><p>child text</p></body></html>")),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>Section 77's fetcher: a canvas whose script fills
/// the left half with a fillRect and the right half with a path
/// fill, recording its fillStyle for the round-trip check.</summary>
sealed class DelayedFrameFetcher : PageFetcher
{
    public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body><iframe id='fr' src='/child.html' width='200' height='100'></iframe></body></html>")));
    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri); Requested.TrySetResult(); await Release.Task.WaitAsync(cancellationToken);
        return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><head><style>body { margin: 0 } .box { background-color: rgb(0,200,0); height: 40px }</style></head><body><div class='box'></div></body></html>"));
    }
}

internal partial class Program
{

    // ---- 78. Iframe pilot (P7): a same-origin child document is
    internal static async Task Section078()
    {
// ---- 78. Iframe pilot (P7): a same-origin child document is
// fetched through the checked transport, styled with its own
// sheets, laid out in the iframe's content box and painted
// composited into the parent. A cross-origin child is diagnosed
// and left empty; the child's realm is not exposed.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var frameView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new FrameFetcher()), pageCapabilities: networkGrant);
    await frameView.NavigateAsync(new Uri("https://frame.test/"));
    for (int i = 0; i < 100 && frameView.ChildFrameCount < 1; i++) await Task.Delay(50);
    Check(frameView.ChildFrameCount == 1, $"iframe: the same-origin child loaded (count {frameView.ChildFrameCount})");
    Check(frameView.FrameDiagnostics.Any(d => d.Contains("cross-origin")), "iframe: the cross-origin child was refused with a diagnostic");
    Check(frameView.Evaluate("document.getElementById('fr').contentDocument !== null && document.getElementById('fr').contentWindow === null") as bool? == true,
        "iframe: contentDocument is the loaded child document while contentWindow stays null (block-out: no realm, no WindowProxy)");
    frameView.Relayout(800, 600);
    var frNode = frameView.Document!.Descendants(frameView.Document.DocumentNode).First(n => n.GetAttribute("id") == "fr");
    var frBox = frameView.Layout!.Fragments.First(f => f.SourceNodeId == frNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(frBox.Width - 204) < 0.6 && Math.Abs(frBox.Height - 104) < 0.6, $"iframe: the element lays out at its attribute size plus the default border (box {frBox.Width}x{frBox.Height}, want 204x104 -- Chrome's measure for this construction, section 264)");
    using var frSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    frameView.Paint(frSurface.Canvas, 800);
    frSurface.Canvas.Flush();
    using var frSnapshot = frSurface.Snapshot();
    using var frBitmap = SkiaSharp.SKBitmap.FromImage(frSnapshot);
    var childPx = frBitmap.GetPixel((int)(frBox.X + 10), (int)(frBox.Y + 10));
    Check(childPx.Green > 180 && childPx.Red < 80 && childPx.Blue < 80, $"iframe: the child's styled content paints inside the frame (pixel {childPx})");
    // A delayed child changes the child frame only: the already current
    // parent layout must remain the same object, yet the child must paint.
    var delayedFetcher = new DelayedFrameFetcher();
    using var delayedView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), delayedFetcher), delayedFetcher, networkGrant);
    await delayedView.NavigateAsync(new Uri("https://frame.test/"));
    await delayedFetcher.Requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
    await Task.Delay(250); // allow the unrelated initial resource collectors to settle
    var oldParent = delayedView.Relayout(800, 768)!;
    var fullPasses = 0;
    var oldLayoutHook = BrowserPageView.RelayoutEnteredHook;
    BrowserPageView.RelayoutEnteredHook = _ => Interlocked.Increment(ref fullPasses);
    try
    {
        delayedFetcher.Release.TrySetResult();
        for (int i = 0; i < 200 && delayedView.ChildFrameCount == 0; i++) await Task.Delay(10);
        Check(delayedView.ChildFrameCount == 1, "284: frame scope: delayed child arrived");
        var afterChild = delayedView.Relayout(800, 768)!;
        Check(ReferenceEquals(oldParent, afterChild) && fullPasses == 0,
            "284: frame scope: child arrival reuses the current parent layout");
        var iframe = delayedView.Document!.Descendants(delayedView.Document.DocumentNode).First(n => n.GetAttribute("id") == "fr");
        var bounds = afterChild.Fragments.First(f => f.SourceNodeId == iframe.Id && f.Text is null).BorderBox;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 768));
        delayedView.Paint(surface.Canvas, 800);
        using var image = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        var px = bitmap.GetPixel((int)(bounds.X + 10), (int)(bounds.Y + 10));
        Check(px.Green > 180 && px.Red < 80 && px.Blue < 80, $"284: frame scope: newly arrived child is laid out and painted ({px})");
        delayedView.Document.SetAttribute(iframe, "width", "300");
        var changedParent = delayedView.Relayout(800, 768)!;
        Check(!ReferenceEquals(afterChild, changedParent) && fullPasses > 0,
            "284: frame scope: parent DOM changes still force a full parent pass");
        var resized = changedParent.Fragments.First(f => f.SourceNodeId == iframe.Id && f.Text is null).BorderBox;
        Check(Math.Abs(resized.Width - 304) < 0.6, "284: frame scope: changed parent dimensions propagate to the frame box");
    }
    finally { delayedFetcher.Release.TrySetResult(); BrowserPageView.RelayoutEnteredHook = oldLayoutHook; }
    Console.WriteLine("Browser iframe checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - iframe checks not run");
    }

    // ---- 291. Iframe block-out: the browsing-context bridge and the
    internal static async Task Section291()
    {
// ---- 291. Iframe block-out: the browsing-context bridge and the
// HTMLIFrameElement surface. Same-origin children load through the
// bridge's policy; contentDocument is the real loaded child document
// object (SameObject, instanceof Document, child-scoped members);
// contentWindow stays null (no realm, no WindowProxy -- flag F2).
// sandbox parses to a live token list; src/srcdoc/name/allow/
// referrerPolicy/loading and the obsolete members reflect;
// cross-origin and self-URL children are refused with diagnostics.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var surfaceView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new IframeSurfaceFetcher()), pageCapabilities: networkGrant);
    await surfaceView.NavigateAsync(new Uri("https://surface.test/"));
    for (int i = 0; i < 100 && surfaceView.ChildFrameCount < 4; i++) await Task.Delay(50);
    Check(surfaceView.ChildFrameCount == 4, $"291: four children load (fr, doc, both, meta; count {surfaceView.ChildFrameCount})");
    Check(surfaceView.FrameDiagnostics.Any(d => d.Contains("cross-origin")), "291: the cross-origin child was refused with a diagnostic");
    Check(surfaceView.FrameDiagnostics.Any(d => d.Contains("own page URL")), "291: the self-URL child was refused with a diagnostic");
    bool S291(string js) => surfaceView.Evaluate(js) as bool? == true;
    Check(S291("document.getElementById('fr').contentDocument !== null"), "291: contentDocument is non-null for a loaded same-origin child");
    Check(S291("document.getElementById('fr').contentDocument instanceof Document"), "291: the child document is instanceof Document");
    Check(S291("var f = document.getElementById('fr'); f.contentDocument === f.contentDocument"), "291: contentDocument is SameObject");
    Check(S291("document.getElementById('fr').contentDocument.nodeName === '#document'"), "291: child document nodeName");
    Check(S291("document.getElementById('fr').contentDocument.documentElement.tagName === 'HTML'"), "291: child documentElement");
    Check(S291("document.getElementById('fr').contentDocument.getElementById('box').textContent === 'child text'"), "291: child getElementById searches the child store");
    Check(S291("document.getElementById('fr').contentDocument.querySelector('div').textContent === 'child text'"), "291: child querySelector searches the child store");
    Check(S291("var d = document.getElementById('fr').contentDocument; d.getElementById('box').ownerDocument === d"), "291: child ownerDocument resolves to the child document");
    Check(surfaceView.Evaluate("document.getElementById('fr').contentDocument.URL") as string == "https://surface.test/child.html", "291: child document.URL is the child's final URI");
    Check(S291("var d = document.getElementById('fr').contentDocument; d.documentElement.getRootNode() === d"), "291: getRootNode returns the canonical child wrapper");
    Check(S291("document.getElementById('fr').contentWindow === null"), "291: contentWindow is null for a loaded child (no WindowProxy)");
    Check(S291("document.getElementById('fr').contentDocument.defaultView === null"), "291: child defaultView is null (no Window)");
    Check(S291("document.getElementById('fr').contentDocument.activeElement === null"), "291: child activeElement is null (focus is per page)");
    Check(S291("document.getElementById('fr').contentDocument.hasFocus() === false"), "291: child hasFocus is false");
    Check(S291("document.getElementById('fr').contentDocument.getElementById('box').clientWidth === 0"), "291: child metrics read the spec's empty (no cross-viewport composition)");
    Check(S291("document.getElementById('xo').contentDocument === null && document.getElementById('xo').contentWindow === null"), "291: refused cross-origin child reads null/null");
    Check(S291("document.getElementById('self').contentDocument === null"), "291: refused self-URL child reads null");
    Check(S291("var s = document.getElementById('meta').sandbox; s.length === 2 && s.contains('allow-scripts') && s[0] === 'allow-scripts' && s[1] === 'allow-same-origin'"), "291: sandbox parses to a token list");
    Check(S291("document.getElementById('meta').sandbox.value === 'allow-scripts allow-same-origin'"), "291: sandbox value round-trips");
    Check(S291("var a = document.getElementById('meta').sandbox; var b = document.getElementById('meta').sandbox; a === b"), "291: sandbox is SameObject");
    Check(S291("var s = document.getElementById('meta').sandbox; s.add('allow-forms'); s.contains('allow-forms') && s.length === 3"), "291: sandbox add writes the attribute live");
    Check(S291("var s = document.getElementById('meta').sandbox; s.remove('allow-forms'); !s.contains('allow-forms') && s.length === 2"), "291: sandbox remove writes the attribute live");
    Check(S291("var m = document.getElementById('meta'); m.sandbox.value = 'allow-forms'; m.sandbox.length === 1 && m.sandbox.contains('allow-forms')"), "291: sandbox PutForwards=value writes the attribute");
    Check(S291("document.getElementById('doc').contentDocument.querySelector('p').textContent === 'srcdoc text'"), "291: srcdoc parses and loads as a child document");
    Check(surfaceView.Evaluate("document.getElementById('doc').contentDocument.URL") as string == "https://surface.test/", "291: srcdoc child records the parent URI (flag F7)");
    Check(S291("document.getElementById('both').contentDocument.querySelector('p').textContent === 'wins'"), "291: srcdoc wins over src");
    Check(S291("var m = document.getElementById('meta'); m.name === 'kidframe' && m.allow === 'camera; microphone' && m.allowFullscreen === true"), "291: name/allow/allowFullscreen reflect");
    Check(S291("var m = document.getElementById('meta'); m.allowFullscreen = false; m.getAttribute('allowfullscreen') === null && m.allowFullscreen === false"), "291: allowFullscreen=false removes the attribute");
    Check(S291("var m = document.getElementById('meta'); m.referrerPolicy === 'no-referrer' && m.loading === 'lazy'"), "291: referrerPolicy/loading reflect");
    Check(S291("var m = document.getElementById('meta'); m.loading = 'bogus'; m.loading === 'eager'"), "291: loading falls back to eager on an unknown value (section 288's registration governs this member; the candidate's '' reading was superseded at port)");
    Check(S291("var m = document.getElementById('meta'); m.referrerPolicy = 'bogus'; m.referrerPolicy === ''"), "291: referrerPolicy is limited to known values");
    Check(S291("var m = document.getElementById('meta'); m.align === 'left' && m.scrolling === 'no' && m.frameBorder === '0' && m.longDesc === '/desc' && m.marginHeight === '5' && m.marginWidth === '6'"), "291: obsolete members reflect");
    Check(S291("try { document.getElementById('fr').contentDocument.appendChild(document.createElement('div')); false; } catch (e) { true; }"), "291: cross-store append fails closed (no silent misinsertion)");
    Check(S291("var box = document.getElementById('fr').contentDocument.getElementById('box'); var fired = false; box.addEventListener('click', function () { fired = true; }); box.click(); fired === true"), "291: listeners on child nodes fire (namespaced keys)");
    Check(S291("var k = document.getElementById('fr').contentDocument.getElementById('kid'); k.checked = true; k.checked === true"), "291: child control state round-trips without touching the page");
    Check(S291("var f = document.getElementById('fr').contentDocument; f.getElementById('frm').submit(); f.getElementById('box') !== null"), "291: child form submit is refused (page intact)");
    Check(surfaceView.FrameDiagnostics.Any(d => d.Contains("outside the pilot")), "291: the refused submit is diagnosed");
    Check(S291("var d = document.getElementById('fr').contentDocument; var e = d.createElement('div'); e.tagName === 'DIV' && e.ownerDocument === d"), "291: child createElement makes child-store nodes");
    Check(S291("var n = document.importNode(document.getElementById('fr').contentDocument.getElementById('box'), true); n.textContent === 'child text' && n.ownerDocument === document"), "291: importNode clones child content into the page");
    Check(S291("try { document.adoptNode(document.getElementById('fr').contentDocument.getElementById('box')); false; } catch (e) { true; }"), "291: cross-store adopt fails closed");
    Check(S291("(document.body.compareDocumentPosition(document.getElementById('fr').contentDocument.getElementById('box')) & 1) === 1"), "291: cross-store nodes compare disconnected");
    Check(S291("document.body.contains(document.getElementById('fr').contentDocument.getElementById('box')) === false"), "291: cross-store contains is false");
    Console.WriteLine("Browser iframe block-out checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - iframe block-out checks not run");
    }
}
