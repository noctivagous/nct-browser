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

/// <summary>Serves the section 204 page: floated spans inside
/// paragraphs of Arial 20px/20px at 300px wide -- a leading float, a
/// float after a full line, after three lines, after six lines with
/// room on the sixth, floats on both sides, a float after a forced
/// break, and the section 185 link-wrapped image shape.</summary>
sealed class Float204Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; } p { width: 300px; margin: 0 0 8px; font-family: Arial; font-size: 20px; line-height: 20px; }" +
        ".fl { float: left; width: 50px; height: 30px; } .fr { float: right; width: 50px; height: 30px; }" +
        ".c { width: 300px; font-family: Arial; font-size: 20px; line-height: 20px; } .c p { margin: 0; }" +
        "</style></head><body>" +
        "<p id=\"pa\"><span class=\"fl\" id=\"fa\"></span>aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss tttt uuuu vvvv wwww xxxx yyyy zzzz</p>" +
        "<p id=\"pb\">aaaa bbbb cccc dddd eeee ffff <span class=\"fl\" id=\"fb\"></span>gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss tttt uuuu vvvv wwww xxxx yyyy zzzz</p>" +
        "<p id=\"pc\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss <span class=\"fl\" id=\"fc\"></span>tttt uuuu vvvv wwww xxxx yyyy zzzz aaaa bbbb cccc dddd eeee ffff gggg hhhh</p>" +
        "<p id=\"pd\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss tttt uuuu vvvv wwww xxxx yyyy zzzz aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll <span class=\"fl\" id=\"fd\"></span>mmmm nnnn oooo pppp qqqq rrrr ssss tttt uuuu vvvv wwww xxxx</p>" +
        "<p id=\"pe\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj <span class=\"fl\" id=\"fel\"></span>kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss tttt <span class=\"fr\" id=\"fer\"></span>uuuu vvvv wwww xxxx yyyy zzzz aaaa bbbb cccc dddd eeee ffff</p>" +
        "<p id=\"pf\">aaaa bbbb cccc dddd<br><span class=\"fl\" id=\"ff\"></span>eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp</p>" +
        "<div class=\"c\" id=\"pg\"><a href=\"#\"><img id=\"fg\" width=\"50\" height=\"30\" style=\"float:left\" alt=\"\"></a><p id=\"after\">after</p></div>" +
        "</body></html>";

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

/// <summary>Serves the section 268 page: an empty inline-block
/// under vertical-align: middle (the throwing shape), a
/// baseline-aligned empty control, and a 6px middle-aligned
/// inline-block shorter than the x-height, each on its own text
/// line.</summary>
sealed class Va268Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head></head><body>" +
        "<p id=\"p1\">before <span id=\"s1\" style=\"display:inline-block;width:80px;vertical-align:middle\"></span> after</p>" +
        "<p id=\"p2\">before <span id=\"s2\" style=\"display:inline-block;width:80px\"></span> after</p>" +
        "<p id=\"p3\">before <span id=\"s3\" style=\"display:inline-block;width:80px;height:6px;vertical-align:middle\"></span> after</p>" +
        "</body></html>";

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

/// <summary>Serves the section 210 page: a middle-aligned image
/// in a table cell (the kernel #latest button shape), two
/// middle-aligned logos of different heights (the #donors shape),
/// and a top-aligned control.</summary>
sealed class Va210Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        "#ta td { padding: 0; }" +
        "#lnk { display: block; }" +
        "#lnk img { vertical-align: middle; }" +
        "#don img { vertical-align: middle; }" +
        "#top img { vertical-align: top; }" +
        "</style></head><body>" +
        "<table id=\"ta\"><tr><td id=\"cell\"><a id=\"lnk\" href=\"#\"><img id=\"bim\" width=\"48\" height=\"48\" src=\"x.png\" alt=\"\"></a></td></tr></table>" +
        "<div id=\"don\"><img id=\"d1\" width=\"40\" height=\"30\" src=\"x.png\" alt=\"\"><img id=\"d2\" width=\"20\" height=\"20\" src=\"x.png\" alt=\"\"></div>" +
        "<div id=\"top\"><img id=\"tim\" width=\"20\" height=\"20\" src=\"x.png\" alt=\"\">Text</div>" +
        "</body></html>";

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

/// <summary>Serves the section 211 page: an anchor wrapping a
/// margined image (the kernel #donors shape), an anchor wrapping
/// a margined inline-block, and a marginless control.</summary>
sealed class Union211Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        "#don img { vertical-align: middle; margin: 0 8px; }" +
        "#ib { display: inline-block; width: 50px; height: 20px; margin: 0 10px; }" +
        "</style></head><body>" +
        "<div id=\"don\"><a id=\"a1\" href=\"#\"><img id=\"im1\" width=\"135\" height=\"55\" src=\"x.png\" alt=\"\"></a></div>" +
        "<div><a id=\"a2\" href=\"#\"><span id=\"ib\"></span></a></div>" +
        "<div><a id=\"a3\" href=\"#\"><img id=\"im3\" width=\"60\" height=\"20\" src=\"x.png\" alt=\"\"></a></div>" +
        "</body></html>";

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

/// <summary>Serves the section 214 page: a floated div after
/// inline content on both sides (the cppreference shape), a
/// float after a block sibling as control, and a float after an
/// overflowing unbreakable line.</summary>
sealed class Float214Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }" +
        ".c { width: 800px; }" +
        ".fr { float: right; width: 150px; height: 20px; }" +
        ".fl { float: left; width: 150px; height: 20px; }" +
        ".blk { height: 30px; }" +
        "</style></head><body>" +
        "<div class=\"c\" id=\"ca\"><span id=\"ta\">Title text here</span><div class=\"fr\" id=\"fa\"></div><p id=\"pa\">Following paragraph.</p></div>" +
        "<div class=\"c\" id=\"cb\"><span id=\"tb\">Title text here</span><div class=\"fl\" id=\"fb\"></div></div>" +
        "<div class=\"c\" id=\"cc\"><div class=\"blk\" id=\"bk\"></div><div class=\"fr\" id=\"fc\"></div></div>" +
        "<div class=\"c\" id=\"cd\"><span id=\"td\">aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa</span><div class=\"fr\" id=\"fd\"></div></div>" +
        "</body></html>";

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

/// <summary>Serves the section 233 page: a clearing break with
/// content after it, and a trailing clearing break (the sqlite.org
/// shape).</summary>
sealed class ClearBr233Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }"
        + ".fl { float: right; width: 200px; height: 300px; margin: 10px; background: #ddd; }"
        + ".fl3 { float: right; width: 200px; height: 300px; margin: 10px; background: #ddd; }"
        + "#c1 p, #c3 p { margin: 0; }"
        + "</style></head><body>"
        + "<div id=\"c1\"><div class=\"fl\"></div><p>Short content.</p><br id=\"b1\" clear=\"both\"><span id=\"a1\">after</span></div>"
        + "<div id=\"c3\"><div class=\"fl3\"></div><p>Short content.</p><br id=\"b3\" clear=\"both\"></div>"
        + "</body></html>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Serves the section 232 page: text-indent in its length,
/// percentage and negative forms, plus a positioned span nested inside
/// an anchor (the visually-hidden label shape).</summary>
sealed class TextIndent232Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }"
        + "#t1 { width: 300px; text-indent: 50px; }"
        + "#t2 { width: 300px; text-indent: -999999px; }"
        + "#outer { width: 400px; }"
        + "#t3 { text-indent: 25%; }"
        + ".vh { position: absolute; width: 1px; height: 1px; overflow: hidden; }"
        + "</style></head><body>"
        + "<div id=\"t1\"><span id=\"w1\">Alpha</span> <span id=\"w2\">beta</span> <span id=\"w3\">gamma</span> <span id=\"w4\">delta</span> <span id=\"w5\">epsilon</span> <span id=\"w6\">zeta</span> <span id=\"w7\">eta</span> <span id=\"w8\">theta</span> <span id=\"w9\">iota</span> <span id=\"w10\">kappa</span> <span id=\"w11\">lambda</span> <span id=\"w12\">mu</span></div>"
        + "<div id=\"t2\"><span id=\"lg\">Slashdot</span></div>"
        + "<div id=\"outer\"><div id=\"t3\"><span id=\"p1\">Percent</span> <span id=\"p2\">indent</span> <span id=\"p3\">line</span> <span id=\"p4\">wraps</span> <span id=\"p5\">here</span> <span id=\"p6\">today</span></div></div>"
        + "<div id=\"nav\"><a id=\"na\" href=\"#\">Home <span class=\"vh\" id=\"h1\"></span> section</a></div>"
        + "</body></html>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

internal partial class Program
{

    // 158e: inline elements wrapping inline-level atomic boxes.
    internal static async Task Section158e()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158e: inline elements wrapping inline-level atomic boxes.
    using var server158e = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158e.SetRoot("""
        <html><head><title>158e</title><style>
        body { margin: 0; font-size: 10px; font-family: Arial; }
        #wrap { width: 300px; }
        #outer { font-size: 10px; }
        #inner { display: inline-flex; height: 20px; padding-top: 18px; padding-bottom: 18px; width: 93px; }
        #wrap2 { width: 300px; }
        #outer2 { font-size: 10px; }
        #inner2 { display: inline-flex; height: 20px; padding-top: 18px; padding-bottom: 18px; width: 93px; }
        #direct { display: inline-flex; height: 20px; padding-top: 18px; padding-bottom: 18px; width: 40px; }
        </style></head><body>
        <div id="wrap"><span id="outer"><span id="inner"></span></span></div>
        <div id="wrap2"><span id="outer2">x<span id="inner2"></span></span></div>
        <div id="wrap3">y<span id="direct"></span></div>
        </body></html>
        """);
    var fetcher158e = new PageFetcher();
    using var view158e = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158e), fetcher158e, networkGrant);
    await view158e.NavigateAsync(new Uri($"http://127.0.0.1:{server158e.Port}/"));
    await view158e.RunScriptsAsync();
    view158e.Relayout(1024, 800);
    double G158e(string expr) => view158e.Evaluate(expr) is double v ? v : -999;
    Check(G158e("document.getElementById('inner').offsetHeight") == 56,
        "158e: the inline-flex child keeps its own box (56)");
    Check(Math.Abs(G158e("document.getElementById('outer').offsetHeight") - 11) < 2.5,
        "158e: an inline wrapping only an inline-flex reports its own font box (11, Chrome-measured; pre-fix the 56 block box)");
    Check(G158e("document.getElementById('outer').offsetWidth") == 93,
        "158e: the inline's width is its content width on the line (93; pre-fix the 300 containing width)");
    Check(Math.Abs(G158e("document.getElementById('outer2').offsetHeight") - 11) < 2.5 && G158e("document.getElementById('outer2').offsetWidth") == 98,
        "158e: text plus an inline-flex inside one inline stay on one line (11 tall, 98 wide incl. the text; Chrome-measured)");
    Check(G158e("document.getElementById('inner2').offsetTop") - G158e("document.getElementById('wrap2').offsetTop") < 12,
        "158e: the inline-flex sits ON the line, not stacked below the text (pre-fix it stacked at +11)");
    Check(G158e("document.getElementById('direct').offsetTop") - G158e("document.getElementById('wrap3').offsetTop") < 12 && G158e("document.getElementById('direct').offsetHeight") == 56,
        "158e: a direct inline-flex child of a block joins the line as an atomic box (pre-fix it stacked as a block)");
    }
    }

    // ---- 185. A float inside inline content takes the float
    internal static async Task Section185()
    {
// ---- 185. A float inside inline content takes the float
// path (simple-first geometry stage, step 2, cluster K3: the
// SQLite logo). Box generation gives a floated replaced
// element inside an inline element an inline-block box, and
// the run collector placed it as a line item: the <a> wrapping
// SQLite's floated logo image grew a phantom in-flow box that
// pushed the following block (and with it the whole header)
// down the page, while Chrome generates no box for the <a> at
// all. The run collector now routes a floated element out of
// the line: laid out as a box, placed into the run's float
// context, contributing no line item; an inline element left
// holding only the float registers no parts and reports no
// fragment. Values fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher185 = new K3PageFetcher();
    using var view185 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher185), fetcher185, networkGrant);
    await view185.NavigateAsync(new Uri("https://k3-185.test/"));
    view185.Relayout(1280, 800);
    double Rect185(string id, string dim) => double.Parse((string)view185.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect185("logo", "left") - 8) < 0.6 && Math.Abs(Rect185("logo", "top") - 8) < 0.6 && Math.Abs(Rect185("logo", "width") - 200) < 0.6 && Math.Abs(Rect185("logo", "height") - 101) < 0.6,
        $"185: the floated image inside the link is placed as a float (got {Rect185("logo", "left")},{Rect185("logo", "top")} {Rect185("logo", "width")}x{Rect185("logo", "height")}, want 8,8 200x101)");
    Check(Math.Abs(Rect185("below", "top") - 8) < 0.6,
        $"185: no phantom link box pushes the following block down (below top {Rect185("below", "top")}, want 8)");
    Check(Math.Abs(Rect185("awrap2", "left") - 208) < 0.6 && Rect185("awrap2", "width") > 10 && Rect185("awrap2", "width") < 60,
        $"185: a link wrapping a float and text reports only the text (left {Rect185("awrap2", "left")}, width {Rect185("awrap2", "width")}, want 208 and a text width)");
    Console.WriteLine("float inside inline content checks passed");
}
else Console.WriteLine("185: skipped (no Lexbor/JSC)");
    }

    // 204: a float inside inline content takes its line's position
    internal static async Task Section204()
    {
// 204: a float inside inline content takes its line's position
// (simple-first geometry stage, block step 5; family D; the section
// 185 revisit the gate fixture-pinned). The gate's shape: a float
// surfacing after ~3 lines of text sat at y16 in NCT against y56 in
// Chrome, the paragraph height identical -- NCT placed the float by
// splitting the run at the floated child and putting it on the block
// cursor, i.e. at the preceding run's BOTTOM, while Chrome anchors a
// float to the line it is encountered on: that line's top when the
// float fits in the line's remaining width, the next line's top when
// it does not (it behaves as an item that wraps). The fix routes a
// floated inline-level child (a span, an image) into the run it sits
// in -- floated block-level children keep the block-cursor path --
// and Collect anchors the placement by laying out the items
// collected so far provisionally (the run's own layout call, this
// float not yet in the context). Fixture-pinned against Chrome
// (fx204, Arial 20px/20px, 300px paragraph, 50x30 floats): leading
// float at the top; after 6 words (a full line, no room) at +20;
// after 19 words at +60; after 38 words (room on the sixth line) at
// +100 where the run-bottom rule read +120; floats on both sides at
// +20/+60 with the paragraph at 120 (was 140); after a <br> at +20;
// the section 185 link-wrapped shape unchanged.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var float204Fetcher = new Float204Fetcher();
    using var float204View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), float204Fetcher), float204Fetcher, networkGrant);
    await float204View.NavigateAsync(new Uri("http://float204.test/"));
    double Top204(string id) => double.Parse((string)float204View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H204(string id) => double.Parse((string)float204View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Top204("fa") - Top204("pa")) < 0.01 && Math.Abs(H204("pa") - 100) < 0.01,
        $"204: page: a float leading its paragraph sits at the paragraph's top (float {Top204("fa")}, paragraph {Top204("pa")})");
    Check(Math.Abs(Top204("fb") - Top204("pb") - 20) < 0.01,
        $"204: page: a float after one full line (no room left on it) sits on the next line at +20 (got {Top204("fb") - Top204("pb")})");
    Check(Math.Abs(Top204("fc") - Top204("pc") - 60) < 0.01,
        $"204: page: a float after three lines with no room on the third sits at +60 (got {Top204("fc") - Top204("pc")})");
    Check(Math.Abs(Top204("fd") - Top204("pd") - 100) < 0.01,
        $"204: page: a float after six lines WITH room on the sixth sits on that line at +100 (got {Top204("fd") - Top204("pd")}; the run-bottom rule read +120)");
    Check(Math.Abs(Top204("fel") - Top204("pe") - 20) < 0.01 && Math.Abs(Top204("fer") - Top204("pe") - 60) < 0.01 && Math.Abs(H204("pe") - 120) < 0.01,
        $"204: page: floats on both sides mid-run sit at +20 and +60 and the paragraph reads 120 (got {Top204("fel") - Top204("pe")}/{Top204("fer") - Top204("pe")}/{H204("pe")}; was 40/80/140)");
    Check(Math.Abs(Top204("ff") - Top204("pf") - 20) < 0.01,
        $"204: page: a float right after a forced break starts the new line at +20 (got {Top204("ff") - Top204("pf")})");
    Check(Math.Abs(H204("pg") - 20) < 0.01 && Math.Abs(Top204("fg") - Top204("pg")) < 0.01,
        $"204: page: the section 185 shape is unchanged -- a link wrapping only a floated image leaves the container at its following block's 20 (got {H204("pg")})");
}
else Console.WriteLine("204: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 210: vertical-align: middle for atomic inline items (simple-
    internal static async Task Section210()
    {
// 210: vertical-align: middle for atomic inline items (simple-
// first geometry stage, block step 6 item 3(i); gate family A).
// Fixture-first verdict: Collect mapped vertical-align only for
// top/bottom and treated everything else as baseline, so a
// middle-aligned image sat its bottom margin edge on the
// baseline and the line grew by the strut's descent beneath it:
// the kernel #latest button cell read 52 against Chrome's 48,
// and the #donors logos' centres missed each other by 5 (34
// against 30 for the pair's line). Per CSS 2.1 10.8.1 the box's
// vertical midpoint sits on the line's baseline shifted up by
// half the parent's x-height; in the line builder's
// ascent/descent model that is a synthetic baseline of half the
// item's margin-box height plus half the x-height, which places
// the centre exactly there and grows the line by the item's
// extents above and below that point. Collect now substitutes
// that baseline for middle-aligned atomic items (inline-blocks
// and replaced elements). vertical-align on text-bearing inline
// elements, and the text-top/text-bottom/sub/super/length
// values, remain unmodelled -- recorded remainders.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var va210Fetcher = new Va210Fetcher();
    using var va210View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), va210Fetcher), va210Fetcher, networkGrant);
    await va210View.NavigateAsync(new Uri("http://va210.test/"));
    double Y210(string id) => double.Parse((string)va210View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H210(string id) => double.Parse((string)va210View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H210("cell") - 48) < 0.6 && Math.Abs(Y210("bim") - Y210("cell")) < 0.6,
        $"210: page: a middle-aligned 48px image gives its cell its own height (cell {H210("cell")})");
    Check(Math.Abs(H210("don") - 30) < 0.6 && Math.Abs(Y210("d2") + 10 - Y210("d1") - 15) < 0.6,
        $"210: page: two middle-aligned logos share a centre (line {H210("don")}, centre offset {Y210("d2") + 10 - Y210("d1") - 15})");
    Check(Math.Abs(H210("top") - 20) < 0.6,
        $"210: page: a top-aligned image still takes the line's top (container {H210("top")})");
}
else Console.WriteLine("210: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 211: an inline element's union spans a child atomic box's
    internal static async Task Section211()
    {
// 211: an inline element's union spans a child atomic box's
// margin box (simple-first geometry stage, block step 6 item
// 3(iii-b); gate family A). Fixture-first verdict: the union loop
// in LayoutRun converted an atomic part's placed rect -- its
// margin box -- down to the border box before taking the
// element's horizontal extents, so an anchor wrapping a margined
// image reported the image's border width and started at its
// border edge: every kernel #donors anchor read 16 narrow and 6
// right of Chrome (their logos carry 8px side margins; Chrome's
// anchor spans the full margin box, 151 for a 135 logo). The
// conversion is gone: the margin box is the extent, for replaced
// and inline-block children alike. The element's vertical extent
// remains its own font box, as before.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var union211Fetcher = new Union211Fetcher();
    using var union211View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), union211Fetcher), union211Fetcher, networkGrant);
    await union211View.NavigateAsync(new Uri("http://union211.test/"));
    double X211(string id) => double.Parse((string)union211View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double W211(string id) => double.Parse((string)union211View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W211("a1") - W211("im1") - 16) < 0.01 && Math.Abs(X211("a1") - X211("im1") + 8) < 0.01,
        $"211: page: an anchor spans its image's margin box (anchor {W211("a1")} from {X211("a1")}, image {W211("im1")} from {X211("im1")})");
    Check(Math.Abs(W211("a2") - W211("ib") - 20) < 0.01 && Math.Abs(X211("a2") - X211("ib") + 10) < 0.01,
        $"211: page: an anchor spans an inline-block child's margin box too (anchor {W211("a2")}, child {W211("ib")})");
    Check(Math.Abs(W211("a3") - W211("im3")) < 0.01 && Math.Abs(X211("a3") - X211("im3")) < 0.01,
        $"211: page: a marginless child still gives the anchor its border box exactly (anchor {W211("a3")})");
}
else Console.WriteLine("211: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 214: a floated block-level box after inline content shares its
    internal static async Task Section214()
    {
// 214: a floated block-level box after inline content shares its
// line (simple-first geometry stage, block step 6 item 4; the
// leads investigation's cppreference item). Fixture-first
// verdict: section 204 routed floated INLINE-level children into
// the run they sit in, but a floated block-level child (a div)
// still took the block path and was placed at the preceding run's
// bottom -- one line too low (the cppreference title floats:
// y 26 against Chrome's 8), and the run's text never narrowed
// around it. The block path remains right when no run precedes
// (a float after a block sibling starts at the cursor). The
// run-collection loop now accepts a floated candidate of any
// kind: Collect's float placement is kind-agnostic, so the float
// anchors to its line's position and the run's lines shorten
// around it through the shared float context, exactly as for an
// inline-level float. A left float after text shifts the text
// right of itself, as Chrome does. And because box generation
// wraps a mixed container's inline runs in anonymous boxes --
// which used to strand the float outside the run as its sibling
// -- WrapInlineRuns now wraps a floated block-level box WITH
// the run it sits in (out-of-flow positioned boxes never join),
// so the sequence reaches the run collection whole in block
// containers too, not just in unwrapped contexts like cells.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var float214Fetcher = new Float214Fetcher();
    using var float214View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), float214Fetcher), float214Fetcher, networkGrant);
    await float214View.NavigateAsync(new Uri("http://float214.test/"));
    double X214(string id) => double.Parse((string)float214View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y214(string id) => double.Parse((string)float214View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H214(string id) => double.Parse((string)float214View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Y214("fa") - Y214("ca")) < 0.01 && Math.Abs(X214("fa") - X214("ca") - 650) < 0.01,
        $"214: page: a right float after text shares the text's line (float at {Y214("fa") - Y214("ca")}, {X214("fa") - X214("ca")})");
    Check(Math.Abs(Y214("fb") - Y214("cb")) < 0.01 && Math.Abs(X214("tb") - X214("cb") - 150) < 0.01,
        $"214: page: a left float after text shares the line and the text shifts right of it (float at {Y214("fb") - Y214("cb")}, text at {X214("tb") - X214("cb")})");
    Check(Math.Abs(Y214("fc") - Y214("cc") - 30) < 0.01,
        $"214: page: a float after a block sibling still starts at the cursor (float at {Y214("fc") - Y214("cc")})");
    Check(Math.Abs(Y214("fd") - Y214("cd") - 40) < 0.01 && Math.Abs(H214("cd") - 40) < 0.01,
        $"214: page: a float that cannot fit beside an overflowing line still drops below it (float at {Y214("fd") - Y214("cd")})");
}
else Console.WriteLine("214: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // Section 232: text-indent applies to a block container's first line
    internal static async Task Section232()
    {
// Section 232: text-indent applies to a block container's first line
// (length, percentage of the containing width, and the negative
// image-replacement form), and a positioned box nested inside an
// inline element takes its static position at its in-flow point (the
// visually-hidden label shape). Chrome-pinned (simple-first geometry
// stage, step 9 residue S9-4).
// ---------------------------------------------------------------------
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ti232Fetcher = new TextIndent232Fetcher();
    using var ti232View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ti232Fetcher), ti232Fetcher, networkGrant);
    await ti232View.NavigateAsync(new Uri("http://ti232.test/"));
    ti232View.Relayout(1280, 800);
    double X232(string id) => double.Parse((string)ti232View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y232(string id) => double.Parse((string)ti232View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double W232(string id) => double.Parse((string)ti232View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(X232("w1") - X232("t1") - 50) < 0.6,
        $"232: page: the first line is indented by text-indent (w1 dx {X232("w1") - X232("t1")}, want 50)");
    Check(Math.Abs(X232("w6") - X232("t1")) < 0.6,
        $"232: page: the second line is not indented (w6 dx {X232("w6") - X232("t1")}, want 0)");
    Check(Math.Abs(X232("lg") + 999999) < 1,
        $"232: page: a negative text-indent shifts the first line off-screen (lg x {X232("lg")}, want -999999)");
    Check(Math.Abs(X232("p1") - X232("outer") - 100) < 0.6,
        $"232: page: a percentage text-indent resolves against the containing width (p1 dx {X232("p1") - X232("outer")}, want 100)");
    Check(Math.Abs(X232("h1") - X232("nav") - 47.12) < 0.75 && Math.Abs(Y232("h1") - Y232("nav")) < 0.6,
        $"232: page: a positioned span inside an anchor sits at its in-flow point (h1 at {X232("h1") - X232("nav")},{Y232("h1") - Y232("nav")}, want 47.12,0)");
    Check(Math.Abs(W232("h1") - 1) < 0.6,
        $"232: page: the hidden label keeps its size (h1 w {W232("h1")}, want 1)");
}
else Console.WriteLine("232: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // Section 233: a clearing line break pushes the following line below
    internal static async Task Section233()
    {
// Section 233: a clearing line break pushes the following line below
// the floats it clears, and extends its container when it is the last
// content. Chrome-pinned (simple-first geometry stage, step 9 residue
// S9-6: the sqlite.org trailing <br clear="both">).
// ---------------------------------------------------------------------
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var cb233Fetcher = new ClearBr233Fetcher();
    using var cb233View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), cb233Fetcher), cb233Fetcher, networkGrant);
    await cb233View.NavigateAsync(new Uri("http://cb233.test/"));
    cb233View.Relayout(1280, 800);
    double X233(string id) => double.Parse((string)cb233View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y233(string id) => double.Parse((string)cb233View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double H233(string id) => double.Parse((string)cb233View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H233("c1") - 340) < 0.6,
        $"233: page: the container extends over the cleared line (c1 h {H233("c1")}, want 340)");
    Check(Math.Abs(Y233("a1") - Y233("c1") - 321) < 0.6,
        $"233: page: the line after a clearing break sits at the floats' margin-box bottom (a1 dy {Y233("a1") - Y233("c1")}, want 321)");
    Check(Math.Abs(H233("c3") - 320) < 0.6,
        $"233: page: a trailing clearing break extends its container to the floats' bottom (c3 h {H233("c3")}, want 320)");
}
else Console.WriteLine("233: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 268: a zero-height atomic inline with vertical-align: middle no
    internal static async Task Section268()
    {
// 268: a zero-height atomic inline with vertical-align: middle no
// longer aborts layout (layout-compare exception item, signature
// 3; source: the exception investigation, which reproduced the
// throw deterministically). Collect's middle branch substitutes a
// synthetic baseline of half the margin-box height plus half the
// x-height, but did not re-grow the item's height to contain it:
// an atomic shorter than the x-height -- an empty inline-block, a
// replaced element at height 0 before its load, a 6px box under a
// 7.156px x-height -- became (width, height, baseline above
// height), and the line builder's entry validation threw
// "Invalid or duplicate line item", aborting the whole run
// (fx-slashdot box203 at baseline 3.111, the live rust-lang box8
// at 6.551). The atomic construction now re-applies the plain
// path's containment after the middle substitution; the element's
// own fragment keeps its border box -- only the line item grows.
// The replaced member of the family is not pinned here: in this
// harness a failed or src-less img takes NCT's default replaced
// sizing (~150 tall) rather than height 0 -- a separate,
// pre-existing divergence; the pending-load height-0 state that
// fired live is the same construction and branch these pins
// exercise. Chrome 158 measures for the fixture page (16px
// default font, x-height 7.156): every line is the 18px strut
// height; the empty middle span's top sits 10.422 below its
// paragraph's top (the 14px baseline minus half the x-height),
// the baseline-aligned control's at 14 (its bottom margin edge on
// the baseline), the 6px middle span's at 7.422 (its midpoint on
// baseline minus half x-height, less its half height).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var va268Fetcher = new Va268Fetcher();
    using var va268View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), va268Fetcher), va268Fetcher, networkGrant);
    await va268View.NavigateAsync(new Uri("http://vam268.test/"));
    double Y268(string id) => double.Parse((string)va268View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H268(string id) => double.Parse((string)va268View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double W268(string id) => double.Parse((string)va268View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H268("p1") - 18) < 0.6 && Math.Abs(H268("s1")) < 0.01 && Math.Abs(W268("s1") - 80) < 0.01,
        $"268: an empty middle-aligned inline-block lays out instead of throwing (line {H268("p1")}, span {W268("s1")}x{H268("s1")})");
    Check(Math.Abs(Y268("s1") - Y268("p1") - 10.422) < 0.6,
        $"268: the empty middle span's top sits at baseline minus half x-height (offset {Y268("s1") - Y268("p1")})");
    Check(Math.Abs(H268("p2") - 18) < 0.6 && Math.Abs(Y268("s2") - Y268("p2") - 14) < 0.6,
        $"268: the baseline-aligned empty control is unchanged (offset {Y268("s2") - Y268("p2")})");
    Check(Math.Abs(H268("p3") - 18) < 0.6 && Math.Abs(H268("s3") - 6) < 0.01 && Math.Abs(Y268("s3") - Y268("p3") - 7.422) < 0.6,
        $"268: a middle atomic shorter than the x-height keeps its border box and centres (offset {Y268("s3") - Y268("p3")}, span height {H268("s3")})");
}
else Console.WriteLine("268: skipped (native engines unavailable)");


// ---------------------------------------------------------------------
    }

    // Section 282: a baseline below its line box (negative leading). When
    internal static async Task Section282()
    {
// Section 282: a baseline below its line box (negative leading). When
// an element's used line-height is SMALLER than its font's natural
// height, CSS splits the negative leading evenly above and below the
// content area, so the baseline sits OUTSIDE the line-height box --
// below its bottom when the descent goes negative -- while the line
// box keeps the used line-height. The kernel.org banner is the live
// shape: normalize.css sets line-height: 130% on the root, which
// computes to a 20.8px LENGTH there and inherits as that length into
// the 48px Oswald banner heading (natural height 73px); Chrome places
// the heading's link by the unclamped baseline (y = 18 at a 45px line
// top), while the engine clamped every baseline into [0, line-height]
// (StrutFrom, ApplyLineHeight and the line builders' item contracts)
// and placed the link 9.2px high (y = 8.797) with the line box itself
// correct in both engines. The clamp is gone end to end: StrutFrom and
// ApplyLineHeight return the half-leading baseline unclamped, and
// LineBuilder / FlowScaffold / InlineFormatting accept baselines
// outside [0, height] and take true ascent/descent maxima (a
// below-box baseline contributes a negative descent instead of
// flooring the line height at the baseline). The fixture generalises
// the banner in the shared font environment (Arial): a 48px link
// under the root's inherited 130% line-height length. Arial at 48px
// measures ascent 43, descent 10, gap 2 (natural height 55), so the
// true baseline sits at 43 + (20.8 - 55) / 2 = 25.9 inside the 20.8px
// line box and the link's box top lands at 25.9 - 43 = -17.1 relative
// to the line top; the clamped engine put it at 20.8 - 43 = -22.2.
// Chrome 158 measured on this fixture (kernel-probe/fixture279.html):
// wrap height 20.797, link top -17.0, link height 53, mixed height
// 31.797, following block at +20.797, control line 55 -- the pins
// below hold their 0.75 tolerance against those numbers and the
// engine's own (identical but for the mixed height, 31.3 against
// Chrome's 31.797, and the link top, -17.1 against -17.0). The one
// loose pin is the control link's top: Chrome puts it at +1.0 where
// the engine puts 0, a 1px ascent-source difference at 48px in this
// environment, not the placement mechanism this section pins. The
// fixture has no doctype, so it runs in quirks mode (as the suite's
// other fixtures do; kernel.org itself is standards-mode, where the
// clamp was the whole defect): the quirks line-growth term in
// DocumentLayout also floored a quirks content line's descent at 0
// where the quirk means the strut term is ABSENT, which alone
// inflated this fixture's first line box to its baseline (25.9 in
// place of 20.8) -- that term is now negative infinity, and the
// first pin below covers it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var lhPage = """
        <html><head><style>
        html { line-height: 130%; }
        body { margin: 0; font-family: Arial; }
        #wrap { font-size: 48px; width: 400px; }
        #after { height: 5px; }
        #mix { width: 400px; }
        #mix a { font-size: 48px; }
        #normal { line-height: normal; width: 400px; }
        #normal a { font-size: 48px; }
        </style></head><body>
        <div id="wrap"><a id="big" href="#">Ag</a></div>
        <div id="after"></div>
        <div id="mix">x <a id="mixbig" href="#">Ag</a></div>
        <div id="normal"><a id="normalbig" href="#">Ag</a></div>
        </body></html>
        """;
    var lhFetch = new StorageFetcher();
    using var lhView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), lhFetch), lhFetch, networkGrant);
    await lhView.LoadBytesAsync(Encoding.UTF8.GetBytes(lhPage));
    lhView.Relayout(800, 600);
    (double W, double H, double X, double Y) LhBox(string id)
    {
        var node = lhView.Document!.Descendants(lhView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = lhView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.Width, box.Height, box.X, box.Y);
    }
    bool LhNear(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    bool LhNearLoose(double actual, double expected) => Math.Abs(actual - expected) <= 1.25;
    Check(LhNear(LhBox("wrap").H, 20.8),
        $"282: the line box keeps the inherited line-height length (130% of the 16px root = 20.8) under a 48px font whose natural height is 55 (wrap h={LhBox("wrap").H:F3})");
    Check(LhNear(LhBox("big").H, 53),
        $"282: the link's content height is the font's ascent + descent (43 + 10 = 53), not the line-height (link h={LhBox("big").H:F3})");
    Check(LhNear(LhBox("big").Y - LhBox("wrap").Y, -17.1),
        $"282: the link is placed by the unclamped baseline -- top = baseline 25.9 - ascent 43 = -17.1 rel the line top (got {LhBox("big").Y - LhBox("wrap").Y:F3}; the clamped engine gave -22.2)");
    Check(LhNear(LhBox("after").Y - LhBox("wrap").Y, 20.8),
        $"282: the following block is not pushed by the overflowing content (after y rel = {LhBox("after").Y - LhBox("wrap").Y:F3})");
    Check(LhNear(LhBox("mix").H, 31.3),
        $"282: on a mixed line the 16px strut's descent (20.8 - 15.4 = 5.4) extends the line box below the big link's negative descent -- height = 25.9 + 5.4 = 31.3 (got {LhBox("mix").H:F3})");
    Check(LhNear(LhBox("mixbig").Y - LhBox("mix").Y, -17.1),
        $"282: the big link on the mixed line is placed by the same unclamped baseline (top rel = {LhBox("mixbig").Y - LhBox("mix").Y:F3})");
    Check(LhNear(LhBox("normal").H, 55) && LhNearLoose(LhBox("normalbig").Y - LhBox("normal").Y, 0),
        $"282: control -- line-height: normal is unchanged: the line takes the natural height 55 and the link sits at its top (h={LhBox("normal").H:F3}, top rel = {LhBox("normalbig").Y - LhBox("normal").Y:F3})");
    Console.WriteLine("Browser negative-leading baseline checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - negative-leading checks not run");
    }

    // ---- 308. Scanline-census fixes (the item's own step-3 pins) ----
    // 308a: intrinsic min-content under nowrap with a forced break
    // (the en.wikipedia.org failure; LED-137's mechanism). A
    // sister-projects list item is an inline-block with
    // white-space:nowrap holding a logo div and a caption div with
    // a <br> between its segments. The max-content walk flushes its
    // run at the break (148.4 here) but the min-content walk
    // concatenated across it (217.7), so the shrink-wrap fit threw
    // ArgumentException and the whole compare died with zero paired
    // boxes. The fix flushes the min run at forced breaks (and
    // restarts the nowrap sum there), mirroring the max walk.
    internal static async Task Section308a()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    var scan308Fetcher = new Scan308Fetcher();
    using var scan308View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), scan308Fetcher), scan308Fetcher, networkGrant);
    await scan308View.NavigateAsync(new Uri("http://scan308.test/"));
    scan308View.Relayout(1280, 800);
    double Rect308(string id, string dim) => double.Parse((string)scan308View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect308("spl", "width") - 1200) < 1.0,
        $"308a: the fixture flex list lays out instead of throwing (spl width {Rect308("spl", "width")}, want 1200)");
    Check(Rect308("sliMin", "width") < Rect308("sliConcat", "width") - 1.0,
        $"308a: the forced break splits the nowrap min-content run (br {Rect308("sliMin", "width")} vs space {Rect308("sliConcat", "width")})");
    Check(Math.Abs(Rect308("sliMin", "width") - Rect308("sliLongest", "width")) < 0.6,
        $"308a: the min-content width is the longest forced-break segment ({Rect308("sliMin", "width")} vs longest-only {Rect308("sliLongest", "width")})");
    Console.WriteLine("scanline 308a intrinsic forced-break checks passed");
    }
    else Console.WriteLine("308: skipped (no Lexbor/JSC)");
    }
// ---------------------------------------------------------------------

    // 368: max-content counts a content-less inline's own width.
    // A float (or any shrink-wrap context) whose content is only an
    // empty padded/bordered inline measured min = padding+border via
    // InlineMinWidth's own-extras floor but max = 0: both max-content
    // walks dropped InlineInfo.Width whenever Content was false, so
    // a 5.1875px padded-but-empty inline contributed nothing, min
    // exceeded max, and the IntrinsicWidths guard threw --
    // aborting the script pass and the whole layout-compare on
    // slashdot (front-info tranche T2). The fix counts Width > 0
    // content-less nodes at both Content-gated accumulation sites
    // (InlineInfo's child loop and MaxContentOuterCore's inline
    // branch), mirroring the min walk; joining is unchanged
    // (Lead/Trail still drive, pend still only carries spacing).
    // Fixture-pinned (f1: empty padded float; f2: whitespace plus
    // empty padded; f3/f3b: padded-vs-unpadded text delta;
    // f4: borders; f5: unpadded empty control). The live page's
    // nested relative-block shape renders through the same sites
    // crash-free (re-capture), but its float fills (1280) where a
    // split inline would shrink-wrap (5): a fill-vs-shrink
    // divergence for the widths tranches, not this guard.
    internal static async Task Section368()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    var pad368Fetcher = new Pad368Fetcher();
    using var pad368View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pad368Fetcher), pad368Fetcher, networkGrant);
    await pad368View.NavigateAsync(new Uri("http://pad368.test/"));
    pad368View.Relayout(1280, 800);
    double Rect368(string id) => double.Parse((string)pad368View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect368("f1") - 5) < 0.01,
        $"368: an empty padded inline shrink-wraps its float to the padding (f1 width {Rect368("f1")}, want 5)");
    Check(Math.Abs(Rect368("f2") - 5) < 0.01,
        $"368: surrounding whitespace does not change the padded-empty measure (f2 width {Rect368("f2")}, want 5)");
    Check(Math.Abs((Rect368("f3") - Rect368("f3b")) - 8) < 0.01,
        $"368: padded text still measures content plus padding (delta {Rect368("f3") - Rect368("f3b")}, want 8)");
    Check(Math.Abs(Rect368("f4") - 4) < 0.01,
        $"368: borders count like padding on an empty inline (f4 width {Rect368("f4")}, want 4)");
    Check(Math.Abs(Rect368("f5") - 0) < 0.01,
        $"368: an unpadded empty inline still measures zero (f5 width {Rect368("f5")}, want 0)");
    Console.WriteLine("intrinsic padded-empty checks passed");
    }
    else Console.WriteLine("368: skipped (no Lexbor/JSC)");
    }
}

/// <summary>Serves the section 368 page: floats over empty
/// padded/bordered inlines (the slashdot T2 throwing shapes),
/// a padded-vs-unpadded text pair, and an unpadded empty
/// control.</summary>
sealed class Pad368Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; } p { margin: 0; }" +
        "</style></head><body>" +
        "<p>lead <span id=\"f1\" style=\"float:right\"><span style=\"padding: 0 2.5px;\"></span></span> trail</p>" +
        "<p>lead <span id=\"f2\" style=\"float:right\"><span> </span><span style=\"padding-left:2.5px;padding-right:2.5px;\"></span><span> </span></span> trail</p>" +
        "<p>lead <span id=\"f3\" style=\"float:right\"><span style=\"padding: 0 4px;\">ab</span></span> trail</p>" +
        "<p>lead <span id=\"f3b\" style=\"float:right\"><span>ab</span></span> trail</p>" +
        "<p>lead <span id=\"f4\" style=\"float:right\"><span style=\"border-left:2px solid black;border-right:2px solid black;\"></span></span> trail</p>" +
        "<p>lead <span id=\"f5\" style=\"float:right\"><span></span></span> trail</p>" +
        "</body></html>";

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
