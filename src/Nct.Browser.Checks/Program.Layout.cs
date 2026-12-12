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

/// <summary>Serves the section-58 srcset page and a 1x1 PNG for
/// every image URL, recording the image requests so the test can
/// assert which candidate each img actually loaded.</summary>
sealed class SrcsetFetcher : PageFetcher
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    private const string Html = "<html><body>"
        + "<img src=\"d0.png\" srcset=\"d1.png 1x, d2.png 2x\">"
        + "<img srcset=\"w400.png 400w, w800.png 800w, w1600.png 1600w\" sizes=\"(max-width: 1200px) 50vw, 300px\">"
        + "<picture><source media=\"(max-width: 1200px)\" srcset=\"pic-small.png\"><source media=\"(min-width: 2000px)\" srcset=\"pic-big.png\"><img src=\"pic-own.png\"></picture>"
        + "<picture><source type=\"image/x-future-format\" srcset=\"future.png\"><img src=\"img4.png\"></picture>"
        + "<img srcset=\"bad.png 0w, good.png 600w\">"
        + "<img src=\"fallback.png\" srcset=\"only.png 300w\" sizes=\"300px\">"
        + "<img src=\"img7.png\">"
        + "</body></html>";

    // Image fetches run in parallel on scheduler threads; a plain
    // List.Add race here lost entries intermittently and made this
    // section flaky (a fetch landed but its record vanished — the
    // 2026-12-02 §58 flake, a harness bug, not a pipeline bug).
    private readonly object requestsGate = new();
    private readonly List<string> imageRequests = [];
    public List<string> ImageRequests { get { lock (requestsGate) return [.. imageRequests]; } }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (requestsGate) imageRequests.Add(uri.OriginalString);
        return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, Png));
    }
}

/// <summary>Section 65's fetcher: a page with two SVG-file images
/// (one attribute-sized, one viewBox-only) and one undecodable
/// resource.</summary>
sealed class SvgImgFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<img src=\"icon.svg\">"
        + "<img src=\"ratio.svg\">"
        + "<img src=\"bad.png\">"
        + "</body></html>";
    private const string IconSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\"><rect width=\"40\" height=\"20\" fill=\"#ff0000\"/></svg>";
    private const string RatioSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><rect width=\"100\" height=\"100\" fill=\"#00ff00\"/></svg>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/icon.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(IconSvg)),
            "/ratio.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(RatioSvg)),
            _ => new FetchedPage(uri, 200, "image/png", null, Encoding.UTF8.GetBytes("this is not an image")),
        });
    }
}

/// <summary>Section 193's fetcher: the sqlite.org menubar shape
/// (floated li, block link, padding in ex) with the live page's
/// texts, in isolation.</summary>
sealed class Menu193Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>"
        + "body{margin:0;font-family:Verdana,sans-serif}"
        + ".menu ul{margin:0;list-style-type:none;padding:0;overflow:hidden;background-color:#044a64}"
        + ".menu ul li{float:left}"
        + ".menu ul li a{display:block;color:white;text-align:center;padding:0.7ex 1.4ex;text-decoration:none}"
        + "</style></head><body>"
        + "<div class=\"menu mainmenu\"><ul>"
        + "<li><a id=\"m1\" href=\"#\">Home</a></li>"
        + "<li><a id=\"m2\" href=\"#\">About</a></li>"
        + "<li><a id=\"m3\" href=\"#\">Documentation</a></li>"
        + "<li><a id=\"m4\" href=\"#\">Download</a></li>"
        + "</ul></div></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section 203 page: the legacy line-clamp
/// combination over one shared text (Arial 20px/25px, 200px wide, five
/// natural lines) -- clamp counts 1/2/3, short and exact content, a
/// flex row with a stretching sibling, padding and border, the inert
/// variants (no orient, horizontal orient, no box display, clamp
/// none), a clamp without overflow:hidden, and a single over-wide
/// word.</summary>
sealed class Clamp203Fetcher : PageFetcher
{
    private const string Words = "aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss tttt";
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; }" +
        ".t { display: -webkit-box; -webkit-box-orient: vertical; overflow: hidden; width: 200px; font-family: Arial; font-size: 20px; line-height: 25px; }" +
        "#a { -webkit-line-clamp: 1; } #b { -webkit-line-clamp: 2; } #c { -webkit-line-clamp: 3; }" +
        "#d { -webkit-line-clamp: 3; } #e { -webkit-line-clamp: 3; } #k { -webkit-line-clamp: 2; overflow: visible; }" +
        "#l { -webkit-line-clamp: 1; } #m { -webkit-line-clamp: none; }" +
        "#g { -webkit-line-clamp: 2; padding: 10px; border: 2px solid #000; }" +
        "#h { display: -webkit-box; -webkit-line-clamp: 2; overflow: hidden; width: 200px; font-family: Arial; font-size: 20px; line-height: 25px; }" +
        "#i { display: -webkit-box; -webkit-box-orient: horizontal; -webkit-line-clamp: 2; overflow: hidden; width: 200px; font-family: Arial; font-size: 20px; line-height: 25px; }" +
        "#j { display: block; -webkit-line-clamp: 2; overflow: hidden; width: 200px; font-family: Arial; font-size: 20px; line-height: 25px; }" +
        ".row { display: flex; } #fa { -webkit-line-clamp: 2; } .sib { width: 100px; }" +
        "</style></head><body>" +
        "<div class=\"t\" id=\"a\">" + Words + "</div>" +
        "<div class=\"t\" id=\"b\">" + Words + "</div>" +
        "<div class=\"t\" id=\"c\">aaaa bbbb</div>" +
        "<div class=\"t\" id=\"d\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm</div>" +
        "<div class=\"t\" id=\"e\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn</div>" +
        "<div class=\"row\"><div class=\"t\" id=\"fa\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp</div><div class=\"sib\" id=\"fs\"></div></div>" +
        "<div class=\"t\" id=\"g\">" + Words + "</div>" +
        "<div id=\"h\">" + Words + "</div>" +
        "<div id=\"i\">" + Words + "</div>" +
        "<div id=\"j\">" + Words + "</div>" +
        "<div class=\"t\" id=\"k\">" + Words + "</div>" +
        "<div class=\"t\" id=\"l\">aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa bbbb cccc</div>" +
        "<div class=\"t\" id=\"m\">" + Words + "</div>" +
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

/// <summary>Serves the section 269 page: a trivial document
/// with an inline script, so the loaded page has an engine and
/// the gate path (not the engineless passthrough) is what the
/// section's WithEngineGate pin runs.</summary>
sealed class G270Fetcher : PageFetcher
{
    private const string StandardsHtml = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
.row { clear: both; }
</style></head><body>
<div class="row"><div id="a1" style="float:left"><span id="a1i" style="display:inline-block;box-sizing:border-box;width:12px;padding:0 8px;height:10px"></span><span style="display:inline-block;width:50px;height:10px"></span></div></div>
<div class="row"><div id="a2" style="float:left"><span style="display:inline-block;box-sizing:content-box;width:12px;padding:0 8px;height:10px"></span><span style="display:inline-block;width:50px;height:10px"></span></div></div>
<div class="row"><div id="a3" style="float:left"><span style="display:inline-block;box-sizing:border-box;width:20px;padding:0 8px;height:10px"></span><span style="display:inline-block;width:50px;height:10px"></span></div></div>
<div class="row"><div id="a4" style="float:left"><span id="a4i" style="display:inline-block;box-sizing:border-box;width:30px;max-width:10px;padding:0 8px;height:10px"></span><span style="display:inline-block;width:50px;height:10px"></span></div></div>
<div class="row" style="width:400px"><table id="b1" style="margin-left:auto;margin-right:auto;border-collapse:collapse"><tbody><tr><td style="padding:0"><div style="width:10px;height:10px"></div></td></tr></tbody></table></div>
<div class="row" style="width:400px"><table id="b2" style="margin-left:auto;border-collapse:collapse"><tbody><tr><td style="padding:0"><div style="width:10px;height:10px"></div></td></tr></tbody></table></div>
<div class="row" style="width:400px"><table id="b3" style="width:110px;margin-left:auto;margin-right:auto;border-collapse:collapse"><tbody><tr><td style="padding:0"><div style="width:10px;height:10px"></div></td></tr></tbody></table></div>
<div class="row" id="f1w"><form id="f1" style="font-size:16px"><div style="height:10px"></div></form><div id="f1s" style="height:5px"></div></div>
</body></html>
""";
    private const string QuirksHtml = """
<html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
</style></head><body>
<div id="r1" style="font-size:10px">small text</div>
<div id="r5"><img width="20" height="10" alt=""></div>
<div id="r2">line<br><br></div>
<div id="r7" style="font-size:10px">one<br>two</div>
<div id="e1w"><form id="e1" style="font-size:16px"><div style="height:10px"></div></form><div id="e1s" style="height:5px"></div></div>
<div id="e3w"><form id="e3" style="font-size:16px;margin:0"><div style="height:10px"></div></form><div id="e3s" style="height:5px"></div></div>
<div id="e5w" style="font-size:10px"><form id="e5" style="font-size:20px"><div style="height:10px"></div></form><div id="e5s" style="height:5px"></div></div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(uri.Host.StartsWith("g270q", StringComparison.Ordinal) ? QuirksHtml : StandardsHtml)));
}

/// <summary>Serves the section 213 page: clearance against a
/// float with a smaller top margin (the kernel footer shape), a
/// no-float control, a no-clear control, and a margin larger
/// than the float -- each in its own BFC wrapper so the shapes
/// stay independent.</summary>
sealed class Clear213Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        ".w { overflow: hidden; }" +
        ".fl { float: left; width: 100px; height: 100px; }" +
        ".fl40 { float: left; width: 100px; height: 40px; }" +
        ".clr { clear: both; margin-top: 32px; height: 10px; }" +
        ".big { clear: both; margin-top: 64px; height: 10px; }" +
        ".nc { margin-top: 32px; height: 10px; }" +
        "</style></head><body>" +
        "<div class=\"w\" id=\"w1\"><div class=\"fl\" id=\"f1\"></div><div class=\"clr\" id=\"c1\"></div></div>" +
        "<div class=\"w\" id=\"w2\"><div class=\"clr\" id=\"c2\"></div></div>" +
        "<div class=\"w\" id=\"w3\"><div class=\"fl\" id=\"f3\"></div><div class=\"nc\" id=\"c3\"></div></div>" +
        "<div class=\"w\" id=\"w4\"><div class=\"fl40\" id=\"f4\"></div><div class=\"big\" id=\"c4\"></div></div>" +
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

/// <summary>Serves the section 215 page: no-inset absolutely
/// positioned descendants inside a flex item (deep and direct),
/// a block-flow control, a grid item, and a table cell.</summary>
sealed class Pos215Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { font-family: Arial; font-size: 16px; }" +
        "#flex { display: flex; }" +
        ".i1 { width: 100px; }" +
        ".in { height: 50px; }" +
        ".in20 { height: 20px; }" +
        ".ab { position: absolute; width: 20px; height: 20px; }" +
        "#grid { display: grid; grid-template-columns: 100px 100px; }" +
        "#tab td { padding: 0; }" +
        "</style></head><body>" +
        "<div id=\"flex\"><div class=\"i1\" id=\"i1\"><div><div class=\"in\"></div><div class=\"ab\" id=\"p1\"></div></div></div><div class=\"i1\" id=\"i2\"><div class=\"ab\" id=\"p2\"></div></div></div>" +
        "<div id=\"wrap\"><div class=\"in20\"></div><div class=\"ab\" id=\"p3\"></div></div>" +
        "<div id=\"grid\"><div id=\"g0\"></div><div id=\"g1\"><div class=\"in20\"></div><div class=\"ab\" id=\"p4\"></div></div></div>" +
        "<table id=\"tab\"><tr><td id=\"t0\" style=\"width:30px\">x</td><td id=\"t1\"><div class=\"in20\"></div><div class=\"ab\" id=\"p5\"></div></td></tr></table>" +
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

sealed class Layer198Fetcher : PageFetcher
{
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

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/q3.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><title>q3</title>" +
            "<style>@layer { #t { width: 100px; } }</style>" +
            "<style>@layer named { #t { width: 150px; } } @layer { #t { width: 200px; } }</style>" +
            "<style>#t { height: 10px; }</style></head>" +
            "<body><div id=\"t\"></div></body></html>")),
        "/q3link.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><title>q3link</title>" +
            "<style>@layer { #t { width: 100px; } }</style>" +
            "<link rel=\"stylesheet\" href=\"/css/s2.css\">" +
            "<style>#t { height: 10px; }</style></head>" +
            "<body><div id=\"t\"></div></body></html>")),
        "/css/s2.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
            "@layer named { #t { width: 150px; } } @layer { #t { width: 200px; } }")),
        "/imp.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><title>imp</title>" +
            "<style>@import \"/css/imp1.css\"; @layer mid { #u { width: 45px; } }</style>" +
            "<style>@import \"/css/imp2.css\";</style></head>" +
            "<body><div id=\"u\"></div></body></html>")),
        "/css/imp1.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
            "@layer { #u { width: 30px; } }")),
        "/css/imp2.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
            "@layer { #u { width: 60px; } }")),
        _ => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body></body></html>")),
    };
}

sealed class Scope196Fetcher : PageFetcher
{
    private static string Page(string style, string body) =>
        "<!DOCTYPE html><html><head><style>" + style + "</style></head><body>" + body + "</body></html>";

    private static readonly System.Collections.Generic.Dictionary<string, string> Pages = new()
    {
        ["ctl"] = Page(
            "#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"wrap\"><p id=\"tx\">Plain flow text.</p><span id=\"ab\"></span></div>"),
        ["q4a"] = Page(
            "#wrap{width:800px}#fl{float:left;width:200px;height:100px}#bfc{overflow:hidden}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"wrap\"><div id=\"fl\"></div><div id=\"bfc\"><p id=\"tx\">Some text inside the block formatting context that sits beside the float here.</p><span id=\"ab\"></span></div></div>"),
        ["q4b"] = Page(
            "#wrap{width:800px}#fl{float:left;width:200px;height:100px}#bfc{overflow:hidden;width:300px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"wrap\"><div id=\"fl\"></div><div id=\"bfc\"><p id=\"tx\">Some text inside the definite width block beside the float.</p><span id=\"ab\"></span></div></div>"),
        ["q4e"] = Page(
            "#wrap{width:800px}#fl{float:left;width:200px;height:100px}#bfc{overflow:hidden;width:700px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"wrap\"><div id=\"fl\"></div><div id=\"bfc\"><p id=\"tx\">Text in the wide block that must drop below the float to fit.</p><span id=\"ab\"></span></div></div>"),
        ["f1"] = Page(
            "#fx{display:flex;flex-direction:column;width:300px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"fx\"><div id=\"item\"><p id=\"tx\">Text in the column item.</p><span id=\"ab\"></span></div></div>"),
        ["f2"] = Page(
            "#fx{display:flex;flex-direction:column;width:300px}#ib{display:inline-block;width:60px;height:20px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"fx\"><span id=\"run\"><span id=\"ib\"><span id=\"ab\"></span></span></span></div>"),
        ["f3"] = Page(
            "#fx{display:flex;width:300px;height:100px}#item{width:100px}#in{height:20px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"fx\"><div id=\"item\"><div id=\"in\"></div><span id=\"ab\"></span></div></div>"),
        ["f4"] = Page(
            "#g{display:grid;grid-template-columns:200px;grid-template-rows:100px;width:200px}#in{height:20px}#ab{position:absolute;width:50px;height:30px}",
            "<div id=\"g\"><div id=\"item\"><div id=\"in\"></div><span id=\"ab\"></span></div></div>"),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var key = uri.AbsolutePath.Trim('/');
        return Task.FromResult(Pages.TryGetValue(key, out var html)
            ? new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html))
            : new FetchedPage(uri, 404, "text/html", "utf-8", Encoding.UTF8.GetBytes("")));
    }
}

/// <summary>Serves the section 216 page: the arXiv header-link
/// shape (a flex link whose only child is a viewBox-only SVG img
/// at a CSS height), a raster flex control, a grid child, and the
/// block-container contrast.</summary>
sealed class Flex216Fetcher : PageFetcher
{
    private static byte[] Png(int w, int h)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; }</style></head><body>"
        + "<a id=\"fa\" style=\"display:flex\" href=\"#\"><img id=\"ia\" src=\"/logo.svg\" style=\"height:39px\"></a>"
        + "<div id=\"fb\" style=\"display:flex\"><img id=\"ib\" src=\"/logo.png\" style=\"height:39px\"></div>"
        + "<div id=\"fc\" style=\"display:grid\"><img id=\"ic\" width=\"30\" height=\"35\" src=\"/logo.png\"></div>"
        + "<div id=\"fd\"><img id=\"id\" src=\"/logo.svg\" style=\"height:39px\"></div>"
        + "</body></html>";

    private const string SvgViewBoxOnly = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 246.98 111.12\"><rect width=\"246.98\" height=\"111.12\" fill=\"#c00\"/></svg>";

    private static FetchedPage Serve(Uri uri)
    {
        if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html));
        if (uri.AbsolutePath == "/logo.svg") return new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SvgViewBoxOnly));
        if (uri.AbsolutePath == "/logo.png") return new FetchedPage(uri, 200, "image/png", null, Png(300, 134));
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
    }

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

/// <summary>Serves the section 217 page: picture shapes where the
/// cascade's section 179 mirror and the host's file selection
/// disagreed (an unsupported type, a srcset with no valid
/// candidate), plus the section 179 control. Records the image
/// requests so the test can assert which files the selection
/// actually fetched.</summary>
sealed class Pic217Fetcher : PageFetcher
{
    private static byte[] Png(int w, int h)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<picture><source type=\"image/x-future-format\" srcset=\"/future.png\" width=\"88\" height=\"31\"><img id=\"q1\" src=\"/own.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source srcset=\"/bad.png 0w\" width=\"88\" height=\"31\"><source srcset=\"/second.png\" width=\"60\" height=\"20\"><img id=\"q2\" src=\"/own.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source media=\"(min-width: 500px)\" srcset=\"/third.png\" width=\"88\" height=\"31\"><img id=\"q3\" src=\"/own.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source type=\"image/x-future-format\" srcset=\"/future.png\" width=\"88\" height=\"31\"><source srcset=\"/second.png\" width=\"60\" height=\"20\"><img id=\"q4\" src=\"/own.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source srcset=\"/bad.png 0w\" width=\"88\" height=\"31\"><img id=\"q5\" src=\"/own.png\" width=\"25\" height=\"25\"></picture>"
        + "</body></html>";

    private readonly object requestsGate = new();
    private readonly List<string> imageRequests = [];
    public List<string> ImageRequests { get { lock (requestsGate) return [.. imageRequests]; } }

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        "/own.png" => new FetchedPage(uri, 200, "image/png", null, Png(50, 50)),
        "/second.png" => new FetchedPage(uri, 200, "image/png", null, Png(120, 40)),
        "/third.png" => new FetchedPage(uri, 200, "image/png", null, Png(176, 62)),
        "/future.png" => new FetchedPage(uri, 200, "image/png", null, Png(176, 62)),
        "/bad.png" => new FetchedPage(uri, 200, "image/png", null, Png(100, 100)),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (requestsGate) imageRequests.Add(uri.OriginalString);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Serves the section 218 page: a bare viewBox-only SVG
/// img in two container widths, the governed controls (dimension
/// attributes, a CSS width, a CSS height), an inline-wrapped img,
/// and a one-absolute-dimension SVG control.</summary>
sealed class Ratio218Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; }</style></head><body>"
        + "<div><img id=\"r1\" src=\"/vb.svg\"></div>"
        + "<div style=\"width:400px\"><img id=\"r2\" src=\"/vb.svg\"></div>"
        + "<div><img id=\"r3\" src=\"/vb.svg\" width=\"100\" height=\"45\"></div>"
        + "<div><img id=\"r4\" src=\"/vb.svg\" style=\"width:200px\"></div>"
        + "<div><img id=\"r5\" src=\"/vb.svg\" style=\"height:39px\"></div>"
        + "<div><span><img id=\"r6\" src=\"/vb.svg\"></span></div>"
        + "<div><img id=\"r7\" src=\"/one.svg\"></div>"
        + "</body></html>";

    private const string SvgViewBoxOnly = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 246.98 111.12\"><rect width=\"246.98\" height=\"111.12\" fill=\"#c00\"/></svg>";
    private const string SvgOneDimension = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" viewBox=\"0 0 200 100\"><rect width=\"200\" height=\"100\" fill=\"#00c\"/></svg>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        "/vb.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SvgViewBoxOnly)),
        "/one.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SvgOneDimension)),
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

/// <summary>Serves the section 234 page: positioned spans inside
/// anchors inside inline-block list items (icon-first, alone, and
/// after text).</summary>
sealed class InlineBlockPos234Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }"
        + ".sr { position: absolute; width: 1px; height: 1px; overflow: hidden; }"
        + "ul { list-style: none; margin: 0; padding: 0; }"
        + "li { display: inline-block; }"
        + ".ic { display: inline-block; width: 20px; height: 20px; background: #888; }"
        + "</style></head><body>"
        + "<ul id=\"u1\"><li><a id=\"a1\" href=\"#\"><i class=\"ic\"></i><span class=\"sr\" id=\"s1\">RSS</span></a></li><li><a id=\"a2\" href=\"#\"><span class=\"sr\" id=\"s2\">FB</span></a></li><li><a id=\"a3\" href=\"#\">Text <span class=\"sr\" id=\"s3\">TW</span></a></li></ul>"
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

/// <summary>Serves the section 231 page: an inline span
/// holding text and an absolutely positioned display:block
/// badge (the Slashdot comment count), and a
/// position:relative inline span holding the same badge
/// before its count text.</summary>
sealed class BlockInInline231Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }"
        + ".ab { position: absolute; display: block; left: 11px; bottom: -3px; width: 6px; height: 6px; }"
        + ".rel { position: relative; }"
        + ".ab2 { position: absolute; left: 11px; bottom: -3px; width: 6px; height: 6px; }"
        + "</style></head><body>"
        + "<div id=\"w\" style=\"width:252px\"><span id=\"sp1\">116<span class=\"ab\" id=\"sl1\"></span></span> <a id=\"a1\" href=\"#\">Cop Pulled Over a Mom And Two Teens At Gunpoint After Another Mistaken Flock Alert</a></div>"
        + "<div id=\"w2\" style=\"width:252px\"><span class=\"rel\" id=\"sp2\"><span class=\"ab2\" id=\"sl2\"></span><span id=\"cnt2\">116</span></span> <a id=\"a2\" href=\"#\">Cop Pulled Over</a></div>"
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

/// <summary>Serves the section 229 page: a padded details
/// bar holding a positioned byline span after inline text,
/// after a block, and as a first child (the Slashdot
/// article-head shapes).</summary>
sealed class AbsStatic229Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + ".details { padding: 5px 20px; font-size: 13.6px; line-height: 22.4px; width: 600px; }"
        + ".byline { position: absolute; height: 20px; padding-left: 10px; }"
        + ".blk { height: 30px; }"
        + "</style></head><body>"
        + "<div class=\"details\" id=\"d1\"><span id=\"s1\">Posted by <span>editor</span> on Monday</span><span class=\"byline\" id=\"b1\">by Jane Doe</span></div>"
        + "<div class=\"details\" id=\"d2\"><div class=\"blk\"></div><span class=\"byline\" id=\"b2\">after a block</span></div>"
        + "<div class=\"details\" id=\"d3\"><span class=\"byline\" id=\"b3\">first child</span><span id=\"s3\">trailing text here</span></div>"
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

/// <summary>Serves the section 227 page: floated lists of
/// floated items (the Vector footer-icons shape) in a
/// 600px wrapper.</summary>
sealed class FloatRun227Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + "#wrap { width: 600px; }"
        + "#icons { float: right; margin: 0; padding: 0; list-style: none; }"
        + "#icons li { float: left; margin-left: 8px; }"
        + "#icons2 { float: right; margin: 0; padding: 0; list-style: none; clear: right; }"
        + "#icons2 li { float: left; margin-left: 8px; }"
        + "</style></head><body>"
        + "<div id=\"wrap\">"
        + "<ul id=\"icons\"><li id=\"ia\"><div style=\"width:102px;height:56px\"></div></li><li id=\"ib\"><div style=\"width:106px;height:56px\"></div></li></ul>"
        + "<ul id=\"icons2\"><li id=\"i2a\"><div style=\"width:60px;height:20px\"></div></li><li id=\"i2b\"><div style=\"width:40px;height:20px\"></div></li><li id=\"i2c\"><div style=\"width:50px;height:20px\"></div></li></ul>"
        + "</div>"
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

/// <summary>Serves the section 225 page: floated wrappers
/// whose last child is a zero-height footer (margin-bottom
/// 10px) after a sibling with a 20px bottom margin -- the
/// footer's in-flow content varies across the five cases
/// (clearfix ::after, empty div, floats plus ::after, empty
/// ::after, a line-box child).</summary>
sealed class SelfCollapse225Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + ".bodym { height: 100px; margin-bottom: 20px; }"
        + ".fl { float: left; width: 100%; }"
        + "footer { margin: 0 0 10px; }"
        + ".cfx:after { content: \".\"; display: block; clear: both; visibility: hidden; line-height: 0; height: 0; }"
        + ".cfxe:after { content: \"\"; display: block; clear: both; visibility: hidden; line-height: 0; height: 0; }"
        + ".fl-l { float: left; } .fl-r { float: right; }"
        + ".z { line-height: 0; height: 0; font-size: 0; }"
        + ".clear { clear: both; }"
        + "</style></head><body>"
        + "<div class=\"fl\" id=\"w1\"><div class=\"bodym\"></div><footer class=\"cfx\"></footer></div><div class=\"clear\"></div>"
        + "<div class=\"fl\" id=\"w2\"><div class=\"bodym\"></div><footer><div></div></footer></div><div class=\"clear\"></div>"
        + "<div class=\"fl\" id=\"w3\"><div class=\"bodym\"></div><footer class=\"cfx\"><div class=\"fl-l\"></div><div class=\"fl-r\"><span></span></div></footer></div><div class=\"clear\"></div>"
        + "<div class=\"fl\" id=\"w4\"><div class=\"bodym\"></div><footer class=\"cfxe\"></footer></div><div class=\"clear\"></div>"
        + "<div class=\"fl\" id=\"w5\"><div class=\"bodym\"></div><footer><div class=\"z\">x</div></footer></div><div class=\"clear\"></div>"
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

/// <summary>Serves the section 222 page: the archives.gov logo
/// replica (a border-box block at height:0 whose height is a
/// percentage padding-top), the px/percentage variants on both
/// axes, the border-sum and min/max cases, and the content-box /
/// auto-height controls.</summary>
sealed class Floor222Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "* { box-sizing: border-box; } body { margin: 0; font-family: Arial; font-size: 16px; }"
        + "#logo-wrapper { width: 640px; padding: 0 15px; }"
        + "#logo { padding: 25px 20% 25px 15px; }"
        + "#logo a { display: block; width: 100%; height: 0; padding-top: 13.1124%; text-indent: -9000px; }"
        + "#b { width: 400px; } #b a { display: block; width: 200px; height: 0; padding-top: 25%; }"
        + "#c { width: 400px; } #c a { display: block; box-sizing: content-box; width: 200px; height: 0; padding-top: 25%; }"
        + "#d { width: 400px; } #d a { display: block; width: 200px; padding-top: 25%; }"
        + "#e { width: 400px; } #e a { display: block; width: 200px; height: 0; padding-top: 50px; }"
        + "#w1 { width: 0; padding: 0 30px; height: 10px; }"
        + "#w2 { width: 50px; padding-left: 80px; height: 10px; }"
        + "#h1 { height: 0; border-top: 30px solid #000; padding-top: 40px; width: 100px; }"
        + "#h2 { height: 20px; padding-top: 40px; width: 100px; }"
        + "#h3 { height: 0; padding-top: 40px; min-height: 10px; width: 100px; }"
        + "#h4 { height: 0; padding-top: 40px; max-height: 30px; width: 100px; }"
        + "</style></head><body>"
        + "<div id=\"logo-wrapper\"><div id=\"logo\"><a id=\"a1\" href=\"/\">The U.S. National Archives Home</a></div></div>"
        + "<div id=\"b\"><a id=\"a2\" href=\"/\">x</a></div>"
        + "<div id=\"c\"><a id=\"a3\" href=\"/\">x</a></div>"
        + "<div id=\"d\"><a id=\"a4\" href=\"/\">x</a></div>"
        + "<div id=\"e\"><a id=\"a5\" href=\"/\">x</a></div>"
        + "<div id=\"w1\"></div><div id=\"w2\"></div>"
        + "<div id=\"h1\"></div><div id=\"h2\"></div><div id=\"h3\"></div><div id=\"h4\"></div>"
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

sealed class Skip253Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; }
.sk { display: block; padding: 10px 15px; font-size: 16px; }
.sk:not(:active):not(:focus):not(.\:focus) { position: absolute !important; width: 1px !important; height: 1px !important; margin: 0 !important; padding: 0 !important; overflow: hidden !important; clip: rect(0 0 0 0) !important; clip-path: inset(50%) !important; border: 0 !important; white-space: nowrap !important; }
#after { height: 50px; }
</style></head><body>
<a class="sk" id="skip" href="#main">Skip to main content</a>
<div id="after">After</div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Gut254Fetcher : PageFetcher
{
    private const string Gutter = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
html { scrollbar-gutter: stable; }
body { margin: 0; }
#full { width: 100%; height: 20px; }
#vw { width: 100vw; height: 20px; }
#mq { width: 10px; height: 20px; }
@media (min-width: 1270px) { #mq { width: 111px; } }
#tall { height: 2000px; width: 50px; }
</style></head><body>
<div id="full"></div>
<div id="vw"></div>
<div id="mq"></div>
<div id="tall"></div>
</body></html>
""";
    private const string Plain = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; }
#full { width: 100%; height: 20px; }
#tall { height: 2000px; width: 50px; }
</style></head><body>
<div id="full"></div>
<div id="tall"></div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(uri.AbsoluteUri.EndsWith("/plain") ? Plain : Gutter)));
}

/// <summary>Serves the section 256 page: the block-in-inline
/// splitting cases (CSS 2.1 section 9.2.1.1) -- the s93k shape,
/// multiple blocks in one inline, nested split inlines, a bordered
/// and padded split inline, empty before/after parts, a relative
/// split inline, and a split inside a shrink-to-fit parent.</summary>
sealed class SplitInline256Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }
.w300 { width: 300px; }
.blk { display: block; background: #fc9; }
#psp { padding: 0 10px; border: 3px solid #333; margin: 0 5px; background: #def; }
#rsp { position: relative; left: 7px; top: 4px; background: #def; }
#sib { display: inline-block; background: #eee; }
#sbl { width: 120px; }
</style></head><body>
<div class="w300" id="kw"><span id="kpre">before</span> <span id="ksp">aa <span class="blk" id="kbl">BLOCK</span> cc</span> <a id="klk" href="#">after</a></div>
<div class="w300" id="mw"><span id="msp">aa <span class="blk" id="mb1">ONE</span> bb <span class="blk" id="mb2">TWO</span> cc</span></div>
<div class="w300" id="nw"><span id="nout">xx <span id="nin">aa <span class="blk" id="nbl">BLOCK</span> cc</span> yy</span></div>
<div class="w300" id="pw">pre <span id="psp">aa <span class="blk" id="pbl">BLOCK</span> cc</span> post</div>
<div class="w300" id="ew1"><span id="es1"><span class="blk" id="eb1">FIRST</span> tail</span></div>
<div class="w300" id="ew2"><span id="es2">head <span class="blk" id="eb2">LAST</span></span></div>
<div class="w300" id="ew3"><span id="es3"><span class="blk" id="eb3">ONLY</span></span></div>
<div class="w300" id="rw"><span id="rsp">aa <span class="blk" id="rbl">BLOCK</span> cc</span></div>
<div id="sw"><span id="sib"><span id="ssp">aa <span class="blk" id="sbl">BLOCK</span> cc</span></span></div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class S94Remainders259Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; } .blk { width: 300px; } #zh { text-indent: 50px hanging; } #ze { text-indent: 50px each-line; } #zx { text-indent: 50px hanging each-line; } #zo { width: 400px; } #zi { width: 200px; text-indent: 25%; } #zr { direction: rtl; text-indent: 50px hanging; } #zrp { direction: rtl; text-indent: 50px; } #zrn { direction: rtl; } .fl { float: right; width: 200px; height: 300px; margin: 10px; background: #ddd; } .fl2 { float: right; width: 200px; height: 100px; margin: 10px; background: #ddd; } p { margin: 0; } .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; } ul { list-style: none; margin: 0; padding: 0; } li { display: inline-block; } .tiny { font-size: 10px; }</style></head><body><div class=\"blk\" id=\"zh\"><span id=\"zh1\">Alpha</span> <span id=\"zh2\">beta</span> <span id=\"zh3\">gamma</span> <span id=\"zh4\">delta</span> <span id=\"zh5\">epsilon</span> <span id=\"zh6\">zeta</span> <span id=\"zh7\">eta</span> <span id=\"zh8\">theta</span> <span id=\"zh9\">iota</span> <span id=\"zh10\">kappa</span> <span id=\"zh11\">lambda</span> <span id=\"zh12\">mu</span> <span id=\"zh13\">nu</span> <span id=\"zh14\">xi</span></div> <div class=\"blk\" id=\"ze\"><span id=\"ze1\">Alpha</span> <span id=\"ze2\">beta</span> <span id=\"ze3\">gamma</span> <span id=\"ze4\">delta</span> <span id=\"ze5\">epsilon</span><br><span id=\"zb1\">After</span> <span id=\"zb2\">break</span> <span id=\"zb3\">words</span> <span id=\"zb4\">follow</span> <span id=\"zb5\">here</span> <span id=\"zb6\">today</span> <span id=\"zb7\">onward</span> <span id=\"zb8\">forward</span></div> <div class=\"blk\" id=\"zx\"><span id=\"zx1\">Alpha</span> <span id=\"zx2\">beta</span> <span id=\"zx3\">gamma</span> <span id=\"zx4\">delta</span> <span id=\"zx5\">epsilon</span><br><span id=\"zy1\">After</span> <span id=\"zy2\">break</span> <span id=\"zy3\">words</span> <span id=\"zy4\">follow</span> <span id=\"zy5\">here</span> <span id=\"zy6\">today</span> <span id=\"zy7\">more</span> <span id=\"zy8\">text</span> <span id=\"zy9\">wraps</span> <span id=\"zy10\">onward</span></div> <div id=\"zo\"><div id=\"zi\"><span id=\"zw1\">Percent</span> <span id=\"zw2\">indent</span> <span id=\"zw3\">line</span> <span id=\"zw4\">wraps</span> <span id=\"zw5\">here</span> <span id=\"zw6\">today</span> <span id=\"zw7\">onward</span></div></div> <div class=\"blk\" id=\"zr\"><span id=\"zq1\">Alpha</span> <span id=\"zq2\">beta</span> <span id=\"zq3\">gamma</span> <span id=\"zq4\">delta</span> <span id=\"zq5\">epsilon</span> <span id=\"zq6\">zeta</span> <span id=\"zq7\">eta</span> <span id=\"zq8\">theta</span> <span id=\"zq9\">iota</span> <span id=\"zq10\">kappa</span> <span id=\"zq11\">lambda</span> <span id=\"zq12\">mu</span></div> <div class=\"blk\" id=\"zrp\"><span id=\"zrp1\">Alpha</span> <span id=\"zrp2\">beta</span> <span id=\"zrp3\">gamma</span></div> <div class=\"blk\" id=\"zrn\"><span id=\"zrn1\">Alpha</span> <span id=\"zrn2\">beta</span> <span id=\"zrn3\">gamma</span></div> <div id=\"zc\" style=\"width:600px\"><div class=\"fl\"></div><p id=\"zp\"><span id=\"zl1\">Lead</span> <span id=\"zl2\">in</span> <span id=\"zl3\">words</span> <span id=\"zl4\">beside</span> <span id=\"zl5\">the</span> <span id=\"zl6\">float</span> <span id=\"zl7\">come</span> <span id=\"zl8\">first</span> <span id=\"zl9\">in</span> <span id=\"zl10\">this</span> <span id=\"zl11\">paragraph</span> <br clear=\"both\"><span id=\"zt1\">First</span> <span id=\"zt2\">words</span> <span id=\"zt3\">after</span> <span id=\"zt4\">the</span> <span id=\"zt5\">clearing</span> <span id=\"zt6\">break</span> <span id=\"zt7\">keep</span> <span id=\"zt8\">going</span> <span id=\"zt9\">across</span> <span id=\"zt10\">the</span> <span id=\"zt11\">full</span> <span id=\"zt12\">width</span> <span id=\"zt13\">of</span> <span id=\"zt14\">the</span> <span id=\"zt15\">paragraph</span> <span id=\"zt16\">now</span> <span id=\"zt17\">that</span> <span id=\"zt18\">the</span> <span id=\"zt19\">float</span> <span id=\"zt20\">is</span> <span id=\"zt21\">behind</span> <span id=\"zt22\">us</span> <span id=\"zt23\">and</span> <span id=\"zt24\">every</span> <span id=\"zt25\">line</span> <span id=\"zt26\">can</span> <span id=\"zt27\">use</span> <span id=\"zt28\">all</span> <span id=\"zt29\">six</span> <span id=\"zt30\">hundred</span> <span id=\"zt31\">pixels</span> <span id=\"zt32\">without</span> <span id=\"zt33\">narrowing</span> <span id=\"zt34\">at</span> <span id=\"zt35\">all</span> <span id=\"zt36\">today</span> <span id=\"zt37\">or</span> <span id=\"zt38\">tomorrow</span></p></div> <div id=\"zc2\" style=\"width:600px\"><div class=\"fl2\"></div><p id=\"zp2\"><span id=\"zm1\">Lead</span> <span id=\"zm2\">in</span> <span id=\"zm3\">words</span> <span id=\"zm4\">beside</span> <span id=\"zm5\">the</span> <span id=\"zm6\">float</span> <span id=\"zm7\">come</span> <span id=\"zm8\">first</span> <span id=\"zm9\">in</span> <span id=\"zm10\">this</span> <span id=\"zm11\">paragraph</span> <br clear=\"both\"><span class=\"sr\" id=\"zmk\"></span><span id=\"zn1\">First</span> <span id=\"zn2\">words</span> <span id=\"zn3\">after</span> <span id=\"zn4\">the</span> <span id=\"zn5\">clearing</span> <span id=\"zn6\">break</span> <span id=\"zn7\">keep</span> <span id=\"zn8\">going</span> <span id=\"zn9\">across</span> <span id=\"zn10\">the</span> <span id=\"zn11\">full</span> <span id=\"zn12\">width</span></p></div> <div id=\"zc3\" style=\"width:400px\"><span class=\"tiny\"><span id=\"ztiny\">small words</span><br></span><span id=\"znext\">Next</span> <span class=\"sr\" id=\"zp2m\"></span></div> <ul id=\"zul\"><li><a id=\"za3\" href=\"#\">Text <span class=\"sr\" id=\"zs3\">TW</span></a></li></ul> <div id=\"zd2\">Two <span class=\"sr\" id=\"zs5\">T</span> <span class=\"sr\" id=\"zs6\">U</span></div> <ul id=\"zul2\"><li style=\"width:200px\"><a id=\"za4\" href=\"#\">Text <span class=\"sr\" id=\"znt\">T</span> more</a></li></ul></body></html>";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class RunSplit260Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; } .blk { width: 300px; } .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; } .srb { position: absolute; width: 10px; height: 10px; } p { margin: 0; }</style></head><body><div class=\"blk\" id=\"ra\">Alpha <span class=\"sr\" id=\"ram\"></span><span id=\"ra2\">bravo</span> <span id=\"ra3\">charlie</span> <span id=\"ra4\">delta</span></div><div class=\"blk\" id=\"rb\">Alpha <span class=\"sr\" id=\"rbm\"></span><br><span id=\"rb2\">bravo</span> charlie</div><div class=\"blk\" id=\"rc\"><span id=\"rc1\">Text</span> <span class=\"sr\" id=\"rcm\"></span><span id=\"rc2\">more</span> words here</div><div class=\"blk\" id=\"rd\">Alpha <span class=\"srb\" id=\"rdm\"></span><span id=\"rd2\">bravo</span> charlie delta</div><div class=\"blk\" id=\"re\"><span class=\"sr\" id=\"rem\"></span><span id=\"re2\">Alpha</span> bravo charlie</div><div class=\"blk\" id=\"rf\"><span id=\"rf1\">Alpha</span> bravo <span class=\"sr\" id=\"rfm\"></span></div><div class=\"blk\" id=\"rg\"><span id=\"rg1\">Alpha</span> <span class=\"sr\" id=\"rgm\"></span></div><div class=\"blk\" id=\"rh\">Alpha <span class=\"sr\" id=\"rhm\"></span> <span id=\"rh2\">bravo</span> charlie</div><div class=\"blk\" id=\"rk\"><span class=\"sr\" id=\"rkm\"></span> <span id=\"rk2\">bravo</span> charlie</div><div class=\"blk\" id=\"rj\">Alpha <span class=\"sr\" id=\"rj1\"></span><span class=\"sr\" id=\"rj2\"></span> <span id=\"rj3\">bravo</span> charlie</div></body></html>";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class SlashdotResidue264Fetcher : PageFetcher
{
    private const string Html = "<!doctype html><html><head><style>body { margin: 0; font-family: Arial; font-size: 13px; line-height: 1.5; } #fw { width: 400px; } #fl { float: left; width: 100px; height: 30px; background: #ccc; } #fnav, #fnav ul, #fnav li { display: inline; } #fnav ul { margin: 0 16px 0 0; padding: 0; } #fnav li { float: left; width: 50px; height: 20px; background: #ddd; } #pf { width: 252px; } #pf label { display: inline-block; width: 100%; padding: 4px 28px; line-height: 19.2px; margin-bottom: 5px; box-sizing: border-box; background: #eee; } #w50 { width: 252px; } #ib50 { display: inline-block; width: 50%; }</style></head><body><div id=\"fw\"><div id=\"fl\"></div><nav id=\"fnav\"><ul id=\"ful\"><li>1</li><li>2</li></ul></nav></div><form id=\"pf\">\n<input type=\"hidden\" name=\"a\" value=\"1\">\n<input type=\"hidden\" name=\"b\" value=\"2\">\n<label id=\"pl1\">First option</label>\n<label id=\"pl2\">Second option that wraps</label>\n</form><div id=\"w50\">\n<input type=\"hidden\" name=\"c\" value=\"3\">\n<span id=\"ib50\">half</span>\n</div><iframe id=\"iat\" width=\"10\" height=\"10\"></iframe><iframe id=\"ib0\" width=\"1\" height=\"1\" style=\"border:0\"></iframe><script>var f = document.createElement('iframe'); f.width = 1; f.height = 1; f.id = 'idl'; document.body.appendChild(f);</script></body></html>";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class G267Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
.panel267 { position: absolute; top: 40px; min-width: 200px; background: white; overflow: hidden; }
.panel267 a { color: black; padding: 10px 16px; display: block; font-weight: bold; font-size: 14px; text-decoration: none; }
</style></head><body>
<div id="f1a" style="display:flex;align-items:center;padding:20px;border:1px solid #000;width:400px;font-size:20px;line-height:1.6">History</div>
<div id="f1b" style="display:flex;align-items:center;padding:20px;border:1px solid #000;width:400px;font-size:20px;line-height:1.0">History</div>
<div id="f1c" style="display:flex;align-items:center;padding:20px;border:1px solid #000;width:400px;font-size:20px;line-height:2.0">History</div>
<div id="f1d" style="padding:20px;border:1px solid #000;width:400px;font-size:20px;line-height:1.6">History</div>
<div style="line-height:1.6"><div id="f1e" style="display:flex;align-items:center;padding:20px;border:1px solid #000;width:400px;font-size:20px">History</div></div>
<div id="f1f" style="display:grid;width:400px;font-size:20px;line-height:1.6">History</div>
<div id="f1g" style="display:flex;flex-direction:column;width:400px;font-size:20px;line-height:1.6">History<div>More</div></div>
<div id="f1h" style="display:flex;align-items:center;padding:20px;border:1px solid #000;width:400px;font-size:20px;line-height:1.6"><svg width="26" height="26" viewBox="0 0 24 24"><path d="M3 22h18"/></svg>History</div>
<div style="display:flex;width:600px"><div id="f3a" style="flex:0 0 280px;padding:20px;border:1px solid #000">x</div></div>
<div style="display:flex;width:600px"><div id="f3b" style="flex:0 0 280px;padding:20px;border:1px solid #000;box-sizing:border-box">x</div></div>
<div style="display:flex;flex-direction:column;height:400px"><div id="f3c" style="flex:0 0 100px;padding:10px;border:1px solid #000">x</div></div>
<div style="display:flex;flex-direction:column;height:400px"><div id="f3d" style="flex:0 0 100px;padding:10px;border:1px solid #000;box-sizing:border-box">x</div></div>
<div style="display:flex"><form id="f4a" style="margin:0">
<input type="hidden" name="a" value="1">
<input type="hidden" name="b" value="2">
<span style="display:inline-block;width:74px;height:21px"></span>
</form></div>
<div style="display:flex"><form id="f4b" style="margin:0"><input type="hidden" name="a" value="1"><input type="hidden" name="b" value="2"><span style="display:inline-block;width:74px;height:21px"></span></form></div>
<div id="f4c" style="display:inline-block"><input type="hidden" name="a" value="1"> <span style="display:inline-block;width:40px;height:10px"></span></div>
<div style="position:relative;width:90px;height:40px"><div class="panel267" id="f5a" style="left:-9999px"><a href="#">About Project Gutenberg</a><a href="#" id="f5a2">Reading Options &amp; Kindle</a><a href="#">Search and browse</a><a href="#">FAQ</a></div></div>
<div style="position:relative;width:90px;height:40px"><div class="panel267" id="f5b" style="left:0"><a href="#">About Project Gutenberg</a><a href="#" id="f5b2">Reading Options &amp; Kindle</a><a href="#">Search and browse</a><a href="#">FAQ</a></div></div>
<div style="position:relative;width:500px;height:40px"><div class="panel267" id="f5c" style="left:-9999px"><a href="#">About Project Gutenberg</a><a href="#">Reading Options &amp; Kindle</a><a href="#">Search and browse</a><a href="#">FAQ</a></div></div>
<div id="f6a" style="width:500px;line-height:1.6"><div style="display:inline-block;width:200px"><div style="display:flex;height:100px"><div style="flex:1 0 100px"><div style="height:70px"></div>item text</div></div></div></div>
<div id="f6b" style="width:500px;line-height:1.6"><div style="display:inline-block;width:200px"><div style="display:flex;height:100px"><div style="flex:1 0 100px">only text</div></div></div></div>
<div id="f6c" style="width:500px;line-height:1.6"><div style="display:inline-block;width:200px"><div style="height:80px"></div>base text</div></div>
<table id="f7a" style="border-collapse:collapse;padding:20px;margin:0"><tbody id="f7a2"><tr><td style="padding:0"><div style="width:100px;height:100px"></div></td></tr></tbody></table>
<table id="f7b" style="border-collapse:separate;padding:20px;margin:0"><tbody id="f7b2"><tr><td style="padding:0"><div style="width:100px;height:100px"></div></td></tr></tbody></table>
<table id="f7c" style="border-collapse:collapse;padding:20px;margin:0"><tbody><tr><td style="padding:0"><div style="width:100px;height:50px"></div></td></tr><tr id="f7c2"><td style="padding:0"><div style="width:100px;height:50px"></div></td></tr></tbody></table>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 32. Relayout revision capture: a layout that runs WHILE an
    internal static async Task Section032()
    {
// ---- 32. Relayout revision capture: a layout that runs WHILE an
// image is accepted must not record the new revision as laid out —
// its boxes never saw the image, and pinning the revision would
// freeze the pre-arrival geometry as current (the gated-probe flake
// of 2026-12-01: fast_pre stayed 0x0 whenever acceptance landed
// mid-layout). Stress the interleaving; the settled layout must
// always carry the intrinsic size.
{
    for (int iter = 0; iter < 25; iter++)
    {
        var raceFetch = new GatedImageFetcher();
        using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), raceFetch), raceFetch, networkGrant);
        await rView.NavigateAsync(new Uri("https://img.test/"));
        using var stop = new CancellationTokenSource();
        var spin = Task.Run(() => { while (!stop.IsCancellationRequested) rView.Relayout(400, 300); });
        raceFetch.Release();
        for (int i = 0; i < 200 && rView.ImageCount == 0; i++) await Task.Delay(5);
        stop.Cancel();
        await spin;
        var settled = rView.Relayout(400, 300)!;
        var rImg = rView.Document!.Descendants(rView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "img");
        var frag = settled.Fragments.First(f => f.SourceNodeId == rImg.Id);
        Check(Math.Abs(frag.BorderBox.Width - 40) < 0.6, $"relayout race (iter {iter}): the settled layout carries the intrinsic size, never a revision-pinned stale one");
    }
    Console.WriteLine("Browser relayout-race checks passed");
}
    }

    // ---- 58. <picture>/<source>/srcset (Tom's Hardware task: 94
    internal static async Task Section058()
    {
// ---- 58. <picture>/<source>/srcset (Tom's Hardware task: 94
// pictures, 188 srcset attributes): the URL an img loads is the
// selection, not necessarily its src. Asserted on the fetcher's
// recorded requests — the observable end of the pipeline — at the
// pre-layout snapshot viewport (1024, the collection default).
if (LexborHtmlParser.IsAvailable)
{
    var srcsetFetch = new SrcsetFetcher();
    using var s58View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), srcsetFetch), srcsetFetch, networkGrant);
    await s58View.NavigateAsync(new Uri("https://srcset.test/"));
    for (int i = 0; i < 100 && s58View.ImageCount < 7; i++) await Task.Delay(50);
    Check(s58View.ImageCount == 7, $"srcset: all seven images land (count {s58View.ImageCount})");
    var got58 = srcsetFetch.ImageRequests;
    Check(got58.Contains("https://srcset.test/d1.png") && !got58.Contains("https://srcset.test/d2.png"), "srcset: density candidates pick the smallest density >= 1 (1x over 2x)");
    Check(got58.Contains("https://srcset.test/w800.png") && !got58.Contains("https://srcset.test/w400.png") && !got58.Contains("https://srcset.test/w1600.png"), "srcset: width candidates resolve sizes (50vw of 1024 = 512 -> 800w)");
    Check(got58.Contains("https://srcset.test/pic-small.png") && !got58.Contains("https://srcset.test/pic-big.png") && !got58.Contains("https://srcset.test/pic-own.png"), "picture: the first source whose media matches supplies the image");
    Check(got58.Contains("https://srcset.test/img4.png") && !got58.Contains("https://srcset.test/future.png"), "picture: a source with an unsupported type is passed over");
    Check(got58.Contains("https://srcset.test/good.png") && !got58.Contains("https://srcset.test/bad.png"), "srcset: an invalid candidate (0w) is dropped; the largest wins when none meets the need");
    Check(got58.Contains("https://srcset.test/only.png") && !got58.Contains("https://srcset.test/fallback.png"), "srcset: the img's own srcset beats its src");
    Console.WriteLine("Browser srcset checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - srcset checks not run");
    }

    // ---- 62. CSS transforms (Slashdot task): layout boxes stay put;
    internal static async Task Section062()
    {
// ---- 62. CSS transforms (Slashdot task): layout boxes stay put;
// painting applies each element's transform about its origin,
// composed through ancestors, and hit testing inverse-maps the
// point through the same matrices. Verified by painted pixels and
// by link hit testing at transformed positions.
if (LexborHtmlParser.IsAvailable)
{
    var transformPage = """
        <html><head><style>
        .box { width: 100px; height: 100px; margin-bottom: 60px; }
        #t1 { transform: translate(50px, 20px); background-color: rgb(255,0,0); }
        #t2 { transform: rotate(45deg); background-color: rgb(0,0,255); }
        #t3 { width: 50px; height: 50px; transform: scale(2); background-color: rgb(0,200,0); }
        #p { transform: translate(100px, 0px); width: 200px; height: 100px; }
        #c { width: 50px; height: 50px; background-color: rgb(255,0,0); }
        </style></head><body>
        <div id="t1" class="box"></div><div id="t2" class="box"></div><div id="t3" class="box"></div>
        <div id="p"><div id="c"></div></div>
        </body></html>
        """;
    var transformFetch = new StorageFetcher();
    using var tView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), transformFetch), transformFetch, networkGrant);
    await tView.LoadBytesAsync(Encoding.UTF8.GetBytes(transformPage));
    tView.Relayout(800, 900);
    using var tSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 900));
    tView.Paint(tSurface.Canvas, 800);
    tSurface.Canvas.Flush();
    using var tSnapshot = tSurface.Snapshot();
    using var tBitmap = SkiaSharp.SKBitmap.FromImage(tSnapshot);
    (Nct.Layout.Rect Box, SkiaSharp.SKColor At) Probe(string id, double dx, double dy)
    {
        var node = tView.Document!.Descendants(tView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = tView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box, tBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy)));
    }
    bool TNear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(TNear(Probe("t1", 100, 70).At, 255, 0, 0) && TNear(Probe("t1", 25, 10).At, 255, 255, 255), "transform: translate moves the painted box by the offset (and vacates the origin corner)");
    var t2Box = Probe("t2", 50, -15);
    Check(TNear(t2Box.At, 0, 0, 255) && TNear(Probe("t2", 3, 3).At, 255, 255, 255) && TNear(Probe("t2", 50, 50).At, 0, 0, 255), "transform: rotate(45deg) paints the diamond (vertex above the box, corner vacated, center covered)");
    Check(TNear(Probe("t3", 65, 25).At, 0, 200, 0) && TNear(Probe("t3", 85, 25).At, 255, 255, 255), "transform: scale(2) about the center doubles the painted extent");
    Check(TNear(Probe("c", 125, 25).At, 255, 0, 0) && TNear(Probe("c", 25, 25).At, 255, 255, 255), "transform: an ancestor's transform composes onto descendants");
    // Hit testing follows the painted geometry.
    var linkPage = """
        <html><body>
        <a id="lnk" href="https://example.com/target" style="display: block; width: 100px; height: 50px; transform: translate(200px, 30px)">go</a>
        </body></html>
        """;
    using var hView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), transformFetch), transformFetch, networkGrant);
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(linkPage));
    hView.Relayout(800, 600);
    var linkNode = hView.Document!.Descendants(hView.Document.DocumentNode).First(n => n.GetAttribute("id") == "lnk");
    var linkBox = hView.Layout!.Fragments.First(f => f.SourceNodeId == linkNode.Id && f.Text is null).BorderBox;
    Check(hView.HitTestLink(linkBox.X + 250, linkBox.Y + 55) == "https://example.com/target", "transform: hit testing finds the link at its translated position");
    Check(hView.HitTestLink(linkBox.X + 50, linkBox.Y + 25) is null, "transform: hit testing misses the link at its untransformed position");
    Console.WriteLine("Browser transform checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - transform checks not run");
    }

    // ---- 65. SVG files as <img> resources (Tom's Hardware residual):
    internal static async Task Section065()
    {
// ---- 65. SVG files as <img> resources (Tom's Hardware residual):
// Skia has no SVG codec, so fetched SVGs "did not decode" while
// inline <svg> painted. The decode path now falls back to
// rasterizing the file with the inline painter (SvgImageRasterizer):
// the root's width/height give the intrinsic size; a viewBox-only
// SVG's RASTER fits the default object size (300x150) preserving
// ratio -- but it has no natural size, so since section 218 its
// BOX fills the containing block's width with the height through
// the ratio (the ratio-only default sizing), not the fitted size.
// A genuinely undecodable resource still reports the diagnostic.
if (LexborHtmlParser.IsAvailable)
{
    var svgImgFetch = new SvgImgFetcher();
    using var svgImgView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), svgImgFetch), svgImgFetch, networkGrant);
    await svgImgView.NavigateAsync(new Uri("https://svgimg.test/"));
    for (int i = 0; i < 100 && svgImgView.ImageCount < 2; i++) await Task.Delay(50);
    Check(svgImgView.ImageCount == 2, $"svg-img: both SVG images land (count {svgImgView.ImageCount})");
    Check(!svgImgView.ImageDiagnostics.Any(d => d.Contains("did not decode") && (d.Contains("icon.svg") || d.Contains("ratio.svg"))), "svg-img: no did-not-decode diagnostic for the SVG files");
    Check(svgImgView.ImageDiagnostics.Any(d => d.Contains("did not decode") && d.Contains("bad.png")), "svg-img: a non-SVG undecodable image still reports did-not-decode");
    svgImgView.Relayout(800, 600);
    var iconNode = svgImgView.Document!.Descendants(svgImgView.Document.DocumentNode).First(n => n.GetAttribute("src") == "icon.svg");
    var ratioNode = svgImgView.Document!.Descendants(svgImgView.Document.DocumentNode).First(n => n.GetAttribute("src") == "ratio.svg");
    var iconBox = svgImgView.Layout!.Fragments.First(f => f.SourceNodeId == iconNode.Id && f.Text is null).BorderBox;
    var ratioBox = svgImgView.Layout!.Fragments.First(f => f.SourceNodeId == ratioNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(iconBox.Width - 40) < 0.6 && Math.Abs(iconBox.Height - 20) < 0.6, $"svg-img: width/height attributes give the intrinsic size (box {iconBox.Width}x{iconBox.Height})");
    Check(Math.Abs(ratioBox.Width - 784) < 0.6 && Math.Abs(ratioBox.Height - 784) < 0.6, $"svg-img: a viewBox-only SVG has no natural size -- the box fills the containing width, height through the ratio (section 218; box {ratioBox.Width}x{ratioBox.Height})");
    using var svgSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    svgImgView.Paint(svgSurface.Canvas, 800);
    svgSurface.Canvas.Flush();
    using var svgSnapshot = svgSurface.Snapshot();
    using var svgBitmap = SkiaSharp.SKBitmap.FromImage(svgSnapshot);
    var iconPx = svgBitmap.GetPixel((int)(iconBox.X + 5), (int)(iconBox.Y + 5));
    var ratioPx = svgBitmap.GetPixel((int)(ratioBox.X + 75), (int)(ratioBox.Y + 75));
    Check(iconPx.Red > 200 && iconPx.Green < 60 && iconPx.Blue < 60, $"svg-img: the attribute-sized SVG paints its rect (pixel {iconPx})");
    Check(ratioPx.Green > 200 && ratioPx.Red < 60 && ratioPx.Blue < 60, $"svg-img: the viewBox SVG paints its rect (pixel {ratioPx})");
    Console.WriteLine("Browser SVG-image checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - SVG-image checks not run");
    }

    // ---- 153. Guide-400 / home-feed diagnosis fixes (YouTube
    internal static async Task Section153()
    {
// ---- 153. Guide-400 / home-feed diagnosis fixes (YouTube
// parity programme, 2026-12-05). (A) The script transport
// dropped author ENTITY headers: kevlar gzips its youtubei
// bodies and says so with Content-Encoding: gzip; .NET
// classifies that as a content header, the request-header
// collection refused it, and the server answered 400
// "Invalid JSON payload received" to compressed bytes sent
// as plain JSON. (B) CharacterData's data / length left the
// shared element class table for a dedicated character-data
// class plus registered accessors on CharacterData.prototype:
// in the table they claimed the names for every node, so
// `element.data = rendererData` -- kevlar's renderer-data
// idiom -- was silently swallowed on any element whose class
// chain defines no data accessor, and the renderer subtree
// under it (ytd-two-column-browse-results-renderer and the
// home feed below it) never stamped.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // (A) A fetch() POST whose author headers include an entity
    // header must arrive WITH that header and its exact body.
    using var server153 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok153"));
    server153.SetRoot("""
        <html><head><title>153</title></head><body><script>
        window.__r153 = {};
        (async () => {
          try {
            var r = await fetch('/probe', { method: 'POST', headers: { 'Content-Encoding': 'gzip', 'X-Probe': 'yes' }, body: 'probe-body' });
            window.__r153.status = r.status;
          } catch (e) { window.__r153.status = -1; }
        })();
        </script></body></html>
        """);
    var fetcher153 = new PageFetcher();
    using var view153 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher153), fetcher153, networkGrant);
    await view153.NavigateAsync(new Uri($"http://127.0.0.1:{server153.Port}/"));
    for (int i = 0; i < 200 && view153.Evaluate("window.__r153 && window.__r153.status") is not double; i++)
    { view153.PumpScriptTasks(); await Task.Delay(25); }
    Check(view153.Evaluate("window.__r153 && window.__r153.status") is double st153 && st153 == 200,
        "153A: a fetch POST carrying an author Content-Encoding header resolves");
    var probe153 = server153.Requests.Where(r => r.Path == "/probe").ToList();
    Check(probe153.Count == 1 && probe153[0].Headers.TryGetValue("Content-Encoding", out var ce153) && ce153 == "gzip",
        "153A: the author Content-Encoding header reached the server - a content header is applied to the content, not dropped at composition");
    Check(probe153.Count == 1 && probe153[0].Headers.TryGetValue("X-Probe", out var xp153) && xp153 == "yes",
        "153A: ordinary author request headers travel as before");
    Check(probe153.Count == 1 && System.Text.Encoding.UTF8.GetString(probe153[0].Body ?? []) == "probe-body",
        "153A: the request body bytes are unchanged");

    // (B) The data / length migration, at the plat-probe shapes
    // the diagnosis isolated.
    using var server153b = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok153"));
    server153b.SetRoot("""
        <html><head><title>153b</title></head><body>
        <div id="d"></div>
        <script>
        window.__b = {};
        var probe = { marker: 'probe153' };
        var d = document.getElementById('d');
        d.data = probe;
        window.__b.divReadback = (d.data === probe) ? 1 : 0;
        var dd = Object.getOwnPropertyDescriptor(d, 'data');
        window.__b.divDesc = (dd && dd.writable === true && !dd.get && dd.value === probe) ? 1 : 0;
        window.__b.divLength = (function () { d.length = 7; return d.length === 7 ? 1 : 0; })();
        window.__b.elementProtoData = Object.getOwnPropertyDescriptor(Element.prototype, 'data') ? 1 : 0;
        var cdDesc = Object.getOwnPropertyDescriptor(CharacterData.prototype, 'data');
        window.__b.cdProtoData = (cdDesc && cdDesc.get && cdDesc.set) ? 1 : 0;
        var t = document.createTextNode('hi');
        window.__b.textBefore = t.data;
        window.__b.textLen = t.length;
        t.data = 'bye!';
        window.__b.textAfter = t.data + ':' + t.length + ':' + t.nodeValue;
        try { t.length = 99; } catch (e) { }
        window.__b.textLenAfter = t.length;
        var holder153 = document.createElement('div');
        holder153.innerHTML = '<!--note-->';
        var c = holder153.firstChild;
        window.__b.commentData = c.data;
        window.__b.commentLen = c.length;
        class WithData extends HTMLElement { get data() { return this._d; } set data(v) { this._d = v; } }
        customElements.define('x-with-data', WithData);
        var w = document.createElement('x-with-data');
        w.data = probe;
        window.__b.customAccessor = (w._d === probe && w.data === probe && !Object.prototype.hasOwnProperty.call(w, 'data')) ? 1 : 0;
        class Plain extends HTMLElement { }
        customElements.define('x-plain', Plain);
        var pl = document.createElement('x-plain');
        pl.data = probe;
        window.__b.customPlain = (pl.data === probe) ? 1 : 0;
        </script></body></html>
        """);
    var fetcher153b = new PageFetcher();
    using var view153b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher153b), fetcher153b, networkGrant);
    await view153b.NavigateAsync(new Uri($"http://127.0.0.1:{server153b.Port}/"));
    await view153b.RunScriptsAsync();
    double B153(string key) => view153b.Evaluate($"window.__b.{key}") is double v ? v : -1;
    string BS153(string key) => view153b.Evaluate($"window.__b.{key}") as string ?? "";
    Check(B153("divReadback") == 1,
        "153B: element.data = object lands as an expando and reads back identical (the renderer-data idiom)");
    Check(B153("divDesc") == 1,
        "153B: after assignment the element's own data descriptor is a plain writable data descriptor, as in a browser");
    Check(B153("divLength") == 1,
        "153B: element.length assignment likewise creates a readable expando (no table claim remains)");
    Check(B153("elementProtoData") == 0,
        "153B: Element.prototype carries no data member - the name is unclaimed outside CharacterData");
    Check(B153("cdProtoData") == 1,
        "153B: CharacterData.prototype carries the genuine data accessor (get + set)");
    Check(BS153("textBefore") == "hi" && B153("textLen") == 2,
        "153B: text.data / text.length read through the dedicated character-data class chain");
    Check(BS153("textAfter") == "bye!:4:bye!",
        "153B: text.data assignment writes the node data (and nodeValue/length follow)");
    Check(B153("textLenAfter") == 4,
        "153B: text.length is read-only - an assignment attempt does not change it");
    Check(BS153("commentData") == "note" && B153("commentLen") == 4,
        "153B: comment.data / comment.length read through the same chain (a parsed comment - document.createComment on the main Document is a separately recorded gap, not this fix's scope)");
    Check(B153("customAccessor") == 1,
        "153B: a custom element whose class declares a data accessor keeps it - the class setter runs, no own property shadows it");
    Check(B153("customPlain") == 1,
        "153B: a custom element with no data accessor takes the expando (the ytd-two-column shape)");
    Console.WriteLine("Guide-400 / home-feed fix checks passed");
}
else Console.WriteLine("153: skipped (no Lexbor/JSC)");
    }

    // ---- 154. Rich-grid contents / player insertion diagnosis
    internal static async Task Section154()
    {
// ---- 154. Rich-grid contents / player insertion diagnosis
// fixes (YouTube parity programme, 2026-12-05). Three bounded
// platform defects, each isolated against Chrome on the live
// kevlar page before it was fixed:
// (A) CSSStyleDeclaration's method surface read as "": the
// style wrapper's dynamic getter answered EVERY name from the
// declaration store, so setProperty / getPropertyValue /
// removeProperty / getPropertyPriority / item were empty
// strings and any caller invoking one threw -- kevlar's
// renderer stamper calls el.style.setProperty while stamping
// and aborted the stamp mid-construction. The method surface
// (plus length / parentRule / indexed names) now resolves
// before the named declaration lookup, host-backed through
// realm-level shims; the computed-style wrapper's remaining
// method names are stubbed the same way (it already shimmed
// getPropertyValue alone).
// (B) clientWidth / clientHeight / clientLeft / clientTop did
// not exist (undefined): kevlar's rich grid gates its whole
// reflow on hostElement.clientWidth -- refreshGridLayout
// computes containerWidth from it and returns early when it
// is falsy -- so the grid never populated shownItems and its
// contents never stamped, though data, registry and the
// section element itself were all proven good. The layout
// engine's fragments now carry the padding box layout itself
// computed, and the bridge answers the client geometry from
// it (no scrollbar space is reserved inside element boxes by
// this layout, so none is deducted).
// (C) A stylesheet link's load/error never fired: the style
// collection settled every fetch silently. Kevlar's player
// bootstrap Promise.all()s the player script's load (which
// fired) with the player-css link's load (which never did),
// so the player never initialized. The collection now settles
// each link through the engine and the bindings deliver the
// non-bubbling event on the page scheduler, once per
// (element, href). Scope: links the pass-era collections fetch
// (parser-inserted and pass-script-inserted). A link inserted
// after the pass is not yet collected at all -- no post-pass
// stylesheet collection exists; that is the recorded
// follow-on, not this fix.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // (A) The style method surface, at the shapes the diagnosis
    // isolated (a fresh element with no style attribute is the
    // stamper's case).
    using var server154a = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok154"));
    server154a.SetRoot("""
        <html><head><title>154a</title></head><body>
        <div id="a" style="top: 1px"></div>
        <script>
        window.__a = {};
        var el = document.getElementById('a');
        window.__a.types = [typeof el.style.setProperty, typeof el.style.getPropertyValue,
          typeof el.style.getPropertyPriority, typeof el.style.removeProperty, typeof el.style.item].join(',');
        el.style.setProperty('color', 'red');
        window.__a.readback = el.style.getPropertyValue('color');
        el.style.setProperty('margin-top', '3px', 'important');
        window.__a.prio = el.style.getPropertyPriority('margin-top');
        window.__a.prioValue = el.style.getPropertyValue('margin-top');
        window.__a.len = el.style.length;
        window.__a.items = el.style.item(0) + '|' + el.style.item(1) + '|' + el.style.item(2) + '|' + el.style.item(9);
        window.__a.indexed = el.style[0] + '|' + el.style[1];
        window.__a.namedRead = el.style.marginTop;
        window.__a.parentRule = el.style.parentRule === null ? 'null' : typeof el.style.parentRule;
        window.__a.removed = el.style.removeProperty('color');
        window.__a.afterRemove = el.style.getPropertyValue('color') + ':' + el.style.length;
        el.style.color = 'blue';
        window.__a.namedWrite = el.style.getPropertyValue('color');
        var fresh = document.createElement('div');
        window.__a.freshType = typeof fresh.style.setProperty;
        fresh.style.setProperty('width', '10px');
        window.__a.freshRead = fresh.style.getPropertyValue('width') + ':' + fresh.style.cssText;
        var cs = getComputedStyle(el);
        window.__a.computedTypes = [typeof cs.setProperty, typeof cs.removeProperty,
          typeof cs.getPropertyPriority, typeof cs.item, typeof cs.getPropertyValue].join(',');
        window.__a.computedRead = cs.getPropertyValue('top');
        </script></body></html>
        """);
    var fetcher154a = new PageFetcher();
    using var view154a = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher154a), fetcher154a, networkGrant);
    await view154a.NavigateAsync(new Uri($"http://127.0.0.1:{server154a.Port}/"));
    await view154a.RunScriptsAsync();
    string AS154(string key) => view154a.Evaluate($"window.__a.{key}") as string ?? "";
    double AN154(string key) => view154a.Evaluate($"window.__a.{key}") is double v ? v : -1;
    Check(AS154("types") == "function,function,function,function,function",
        "154A: the CSSStyleDeclaration methods are functions, not empty strings (the stamper's crash)");
    Check(AS154("readback") == "red",
        "154A: setProperty stores and getPropertyValue reads back");
    Check(AS154("prio") == "important" && AS154("prioValue") == "3px",
        "154A: setProperty with priority records it; getPropertyValue returns the value without the flag");
    Check(AN154("len") == 3 && AS154("items") == "top|color|margin-top|",
        "154A: length counts the declarations and item(i) names them in order (out of range is empty)");
    Check(AS154("indexed") == "top|color",
        "154A: indexed access answers the declaration name, as in a browser");
    Check(AS154("namedRead") == "3px",
        "154A: camelCase named access still reads the declaration (the pre-existing dynamic path)");
    Check(AS154("parentRule") == "null",
        "154A: parentRule is null for an element style declaration");
    Check(AS154("removed") == "red" && AS154("afterRemove") == ":2",
        "154A: removeProperty returns the old value and the declaration is gone");
    Check(AS154("namedWrite") == "blue",
        "154A: a named write (style.color =) lands in the same store the methods read");
    Check(AS154("freshType") == "function" && AS154("freshRead") == "10px:width: 10px",
        "154A: a fresh element with no style attribute takes setProperty (the stamper's exact case)");
    Check(AS154("computedTypes") == "function,function,function,function,function",
        "154A: the computed-style declaration's method names are functions too (same defect class, sibling wrapper)");
    Check(AS154("computedRead") == "1px",
        "154A: computed getPropertyValue still answers through its bridge (the parsed top: 1px)");

    // (B) Client geometry from the layout's own padding boxes.
    using var server154b = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok154"));
    server154b.SetRoot("""
        <html><head><title>154b</title><style>
        #a { width: 100px; height: 50px; padding: 10px; border: 5px solid black; }
        #b { box-sizing: border-box; width: 130px; height: 80px; padding: 10px; border: 5px solid black; }
        #c { width: 77px; height: 33px; }
        #d { display: none; width: 44px; }
        </style></head><body>
        <div id="a"></div><div id="b"></div><div id="c"></div><div id="d"></div>
        </body></html>
        """);
    var fetcher154b = new PageFetcher();
    using var view154b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher154b), fetcher154b, networkGrant);
    await view154b.NavigateAsync(new Uri($"http://127.0.0.1:{server154b.Port}/"));
    await view154b.RunScriptsAsync();
    view154b.Relayout(1024);
    double G154(string expr) => view154b.Evaluate(expr) is double v ? v : -999;
    Check(G154("document.getElementById('a').offsetWidth") == 130 && G154("document.getElementById('a').offsetHeight") == 80,
        "154B: offset size is the border box (control for the client assertions)");
    Check(G154("document.getElementById('a').clientWidth") == 120 && G154("document.getElementById('a').clientHeight") == 70,
        "154B: clientWidth/clientHeight are the padding box (border box minus border) - the grid's gate value");
    Check(G154("document.getElementById('a').clientLeft") == 5 && G154("document.getElementById('a').clientTop") == 5,
        "154B: clientLeft/clientTop are the border widths");
    Check(G154("document.getElementById('b').clientWidth") == 120 && G154("document.getElementById('b').offsetWidth") == 130
        && G154("document.getElementById('b').clientHeight") == 70 && G154("document.getElementById('b').clientLeft") == 5,
        "154B: border-box sizing answers the same padding box");
    Check(G154("document.getElementById('c').clientWidth") == 77 && G154("document.getElementById('c').clientHeight") == 33
        && G154("document.getElementById('c').clientLeft") == 0,
        "154B: a borderless element's client size equals its offset size");
    Check(G154("document.getElementById('d').clientWidth") == 0,
        "154B: a display:none element answers 0, as in a browser");
    Check(view154b.Evaluate("typeof document.getElementById('c').clientWidth") as string == "number",
        "154B: clientWidth is a number, never undefined (the exact gate kevlar reads)");

    // (C) Link load/error settle, for the links the pass-era
    // collections fetch: two links a pass script inserts (the
    // post-script recollection settles those; a parser-inserted
    // link settles through the same apply loop, with the same
    // race a browser has -- a listener attached after the event
    // is delivered misses it). The error case is a refused
    // connection -- an unambiguous fetch failure in any engine.
    using var server154c = new MiniHttpServer(path => path switch
    {
        "/ok.css" => (200, "Content-Type: text/css", ".c154 { margin-top: 17px; }"),
        _ => (404, "Content-Type: text/plain", "nope"),
    });
    server154c.SetRoot("""
        <html><head><title>154c</title>
        <script>
        window.__l = { okLoad: 0, okError: 0, badLoad: 0, badError: 0, fired: 0 };
        </script></head><body>
        <div class="c154" id="tgt154"></div>
        <script>
        var rp = document.createElement('link');
        rp.rel = 'stylesheet'; rp.href = '/ok.css';
        window.__l.relAttr = rp.getAttribute('rel');
        window.__l.hrefAttr = rp.getAttribute('href');
        window.__l.hrefProp = rp.href;
        var l1 = document.createElement('link');
        l1.rel = 'stylesheet'; l1.href = '/ok.css';
        l1.addEventListener('load', function () { window.__l.okLoad++; window.__l.fired++; });
        l1.addEventListener('error', function () { window.__l.okError++; window.__l.fired++; });
        document.head.appendChild(l1);
        var l2 = document.createElement('link');
        l2.rel = 'stylesheet'; l2.href = 'http://127.0.0.1:1/nope.css';
        l2.addEventListener('load', function () { window.__l.badLoad++; window.__l.fired++; });
        l2.addEventListener('error', function () { window.__l.badError++; window.__l.fired++; });
        document.head.appendChild(l2);
        </script></body></html>
        """);
    var fetcher154c = new PageFetcher();
    using var view154c = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher154c), fetcher154c, networkGrant);
    await view154c.NavigateAsync(new Uri($"http://127.0.0.1:{server154c.Port}/"));
    await view154c.RunScriptsAsync();
    for (int i = 0; i < 240; i++)
    {
        if (view154c.Evaluate("window.__l && window.__l.fired") is double f154 && f154 >= 2) break;
        view154c.PumpScriptTasks(); await Task.Delay(25);
    }
    double L154(string key) => view154c.Evaluate($"window.__l.{key}") is double v ? v : -1;
    Check(view154c.Evaluate("window.__l.relAttr") as string == "stylesheet"
        && view154c.Evaluate("window.__l.hrefAttr") as string == "/ok.css",
        "154C: link.rel / link.href property writes reflect into the attributes (without this the collection cannot see the link at all)");
    Check((view154c.Evaluate("window.__l.hrefProp") as string ?? "").EndsWith("/ok.css"),
        "154C: the link.href getter answers the resolved absolute URL, as in a browser");
    Check(L154("okLoad") == 1 && L154("okError") == 0,
        "154C: a pass-script-inserted stylesheet link fires load (the player-css shape)");
    Check(L154("badError") == 1 && L154("badLoad") == 0,
        "154C: a stylesheet link whose fetch fails fires error, not load");
    view154c.Relayout(1024);
    Check(view154c.Evaluate("getComputedStyle(document.getElementById('tgt154')).marginTop") as string == "17px",
        "154C: the dynamically inserted sheet is also applied to the cascade by the recollection (read after the recompute the pass's publication performs)");
    Console.WriteLine("Rich-grid / player diagnosis fix checks passed");
}
else Console.WriteLine("154: skipped (no Lexbor/JSC)");
    }

    // 158a: the ICB and percentage heights (viewport 1024x800).
    internal static async Task Section158a()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158a: the ICB and percentage heights (viewport 1024x800).
    using var server158a = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158a.SetRoot("""
        <html><head><title>158a</title><style>
        body { margin: 0; }
        #f { position: fixed; top: -120px; bottom: -120px; left: 0; width: 100px; }
        #a { position: absolute; top: 0; bottom: 0; left: 120px; width: 50px; }
        #m { position: absolute; top: 0; left: 200px; width: 50px; min-height: 100%; }
        #p { position: fixed; top: 0; left: 300px; width: 50px; height: 100%; }
        #parent { height: 300px; width: 200px; }
        #kid { height: 100%; }
        #kid50 { height: 50%; }
        #kidmin { min-height: 100%; }
        #autoparent { width: 200px; }
        #kidauto { height: 100%; }
        #kidauto div { height: 40px; }
        </style></head><body>
        <div id="f"></div><div id="a"></div><div id="m"></div><div id="p"></div>
        <div id="parent"><div id="kid"></div><div id="kid50"></div><div id="kidmin"></div></div>
        <div id="autoparent"><div id="kidauto"><div></div></div></div>
        </body></html>
        """);
    var fetcher158a = new PageFetcher();
    using var view158a = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158a), fetcher158a, networkGrant);
    await view158a.NavigateAsync(new Uri($"http://127.0.0.1:{server158a.Port}/"));
    await view158a.RunScriptsAsync();
    view158a.Relayout(1024, 800);
    double H158a(string id) => view158a.Evaluate($"document.getElementById('{id}').offsetHeight") is double v ? v : -999;
    Check(H158a("f") == 1040,
        "158a: a fixed element stretched between top/bottom -120px takes the viewport height plus its insets (1040, Chrome-measured; pre-fix 240 against a content-height ICB)");
    Check(H158a("a") == 800,
        "158a: an absolute inset-0 overlay fills the viewport height (800; pre-fix 0)");
    Check(H158a("m") == 800,
        "158a: min-height:100% on an ICB-anchored element resolves against the viewport (800; pre-fix content height)");
    Check(H158a("p") == 800,
        "158a: height:100% on a fixed element resolves against the viewport (800; pre-fix 0)");
    Check(H158a("kid") == 300 && H158a("kid50") == 150,
        "158a: percentage heights resolve against a definite parent's content height (300 / 150; pre-fix auto)");
    Check(H158a("kidmin") == 300,
        "158a: min-height:100% resolves against a definite parent (300; pre-fix auto)");
    Check(H158a("kidauto") == 40,
        "158a: height:100% of an INDEFINITE parent still falls back to auto (40, the content height; Chrome agrees)");
    }
    }

    // 158b: the percentage chain through html/body.
    internal static async Task Section158b()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158b: the percentage chain through html/body.
    using var server158b = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158b.SetRoot("""
        <html><head><title>158b</title><style>
        html, body { height: 100%; margin: 0; }
        #l1 { height: 100%; }
        #l2 { height: 50%; }
        </style></head><body>
        <div id="l1"><div id="l2"></div></div>
        </body></html>
        """);
    var fetcher158b = new PageFetcher();
    using var view158b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158b), fetcher158b, networkGrant);
    await view158b.NavigateAsync(new Uri($"http://127.0.0.1:{server158b.Port}/"));
    await view158b.RunScriptsAsync();
    view158b.Relayout(1024, 800);
    Check((view158b.Evaluate("document.getElementById('l1').offsetHeight") is double l1 ? l1 : -999) == 800,
        "158b: a height:100% chain through html/body reaches the viewport height (800; pre-fix the chain collapsed to 0)");
    Check((view158b.Evaluate("document.getElementById('l2').offsetHeight") is double l2 ? l2 : -999) == 400,
        "158b: height:50% below the chain resolves against the parent's resolved height (400)");
    }
    }

    // 161: margin collapsing through an anonymous wrapper. Box
    internal static async Task Section161()
    {
// 161: margin collapsing through an anonymous wrapper. Box
// generation wraps inline-level children in anonymous block
// boxes; a position:fixed, display:inline-block child therefore
// sits inside such a wrapper. The margin chain that walks a
// collapses-through parent's children used to terminate at the
// wrapper (its only content is out-of-flow), so the next in-flow
// sibling's margin-top applied nowhere. Kevlar's shape exactly:
// #content's children are the fixed mini-guide (inline-block, in
// its wrapper) and then ytd-page-manager with margin-top:56px --
// NCT placed the whole app stack at y=0 where Chrome places it
// at 56 (the page-manager dy -56 residual). The chain now looks
// through anonymous wrappers that hold nothing in flow; a
// wrapper with in-flow inline content still ends the chain.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server161 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok161"));
    server161.SetRoot("""
        <html><head><title>161</title><style>
        body { margin: 0; }
        #fx161 { position: fixed; display: inline-block; left: 0; top: 56px; width: 72px; height: 400px; }
        #pm161 { display: flex; margin-top: 56px; height: 100px; }
        #ctl161 { display: flex; margin-top: 56px; height: 100px; }
        #ib161 { display: inline-block; width: 72px; height: 40px; }
        #pm161c { display: flex; margin-top: 56px; height: 100px; }
        </style></head><body>
        <div id="app161"><div id="content161"><div id="fx161"></div><div id="pm161"></div></div></div>
        <div id="app161b"><div id="content161b"><div id="ctl161"></div></div></div>
        <div id="app161c"><div id="content161c"><span id="ib161"></span><div id="pm161c"></div></div></div>
        </body></html>
        """);
    var fetcher161 = new PageFetcher();
    using var view161 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher161), fetcher161, networkGrant);
    await view161.NavigateAsync(new Uri($"http://127.0.0.1:{server161.Port}/"));
    await view161.RunScriptsAsync();
    string S161(string s) => view161.Evaluate(s) as string ?? "";
    bool B161(string s) => S161(s) == "yes";
    Check(B161("(function(){ var pm = document.getElementById('pm161'); var c = document.getElementById('content161'); return (pm.getBoundingClientRect().y === 56 && c.getBoundingClientRect().y === 56) ? 'yes' : 'no'; })()"),
        "161: the margin chain passes the anonymous wrapper holding only the fixed inline-block (pre-fix: both at y=0)");
    Check(B161("document.getElementById('fx161').getBoundingClientRect().y === 56 ? 'yes' : 'no'"),
        "161: the fixed element itself still sits at its top offset");
    Check(B161("document.getElementById('ctl161').getBoundingClientRect().y === 212 ? 'yes' : 'no'"),
        "161: the plain control chain (no wrapper in the way) collapses as before");
    Check(B161("(function(){ var pm = document.getElementById('pm161c'); var c = document.getElementById('content161c'); return (pm.getBoundingClientRect().y - c.getBoundingClientRect().y === 96) ? 'yes' : 'no'; })()"),
        "161: in-flow inline content still ends the chain (the margin applies inside the parent, below the 40px line box: 40 + 56 = 96 below the parent's top; corrected at section 270 -- this document is quirks-mode and Chrome 158 sizes the line by its content alone, the inline-block's own 40; the 44 the pin previously expected was the strut-included value)");

    Console.WriteLine("margin-chain anonymous wrapper checks passed");
}
else Console.WriteLine("161: skipped (no Lexbor/JSC)");
    }

    // 162: box generation for the two replaced-leaf subtrees. (A) SVG
    internal static async Task Section162()
    {
// 162: box generation for the two replaced-leaf subtrees. (A) SVG
// descendants: an <svg>'s children generate geometry boxes through
// the host's geometry provider (SvgGeometry, the paint layer's own
// evaluation) -- each element's box is its fill-geometry bounds
// mapped by the viewBox->viewport mapping, its transform attribute,
// and ancestor transforms; containers (g, nested svg) box as the
// union of their children; defs content, display:none subtrees and
// zero-area geometry make no box, visibility:hidden does. (B)
// Button internals: a <button>'s children generate boxes as normal
// flow content; the button sizes by its content (the host metrics
// remain the childless button's size), grows around taller
// content, and centres its block-flow content stack vertically;
// the host paints the button's chrome only, never its label.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server162 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok162"));
    server162.SetRoot("""
        <html><head><title>162</title><style>
        body { margin: 0; }
        .srow { height: 100px; }
        #flexrow162 { display: flex; min-height: 56px; }
        </style></head><body>
        <div class="srow"><svg id="sv1" width="96" height="96" viewBox="0 0 24 24"><path id="p162a" d="M4,4 L20,4 L20,20 L4,20 Z"/></svg></div>
        <div class="srow"><svg id="sv2" width="24" height="24" viewBox="0 0 24 24"><path id="p162b" d="M2,20 C2,4 22,4 22,20"/></svg></div>
        <div class="srow"><svg id="sv3" width="100" height="100"><g id="g162" transform="translate(5,6) scale(2)"><path id="p162c" d="M0,0 L5,0 L5,5 Z"/><rect id="r162c" x="10" y="0" width="5" height="5"/></g></svg></div>
        <div class="srow"><svg id="sv4" width="100" height="100"><defs><path id="d162" d="M0,0 L8,0 L8,6 Z"/></defs><use id="u162" href="#d162" x="10" y="20"/></svg></div>
        <div class="srow"><svg id="sv5" width="100" height="100"><path id="p162dn" style="display:none" d="M0,0 L10,0 L10,10 Z"/><path id="p162vh" style="visibility:hidden" d="M20,20 L30,20 L30,30 Z"/></svg></div>
        <div class="srow"><svg id="sv6" width="100" height="100"><svg id="ns162" x="10" y="10" width="40" height="40" viewBox="0 0 10 10"><rect id="r162n" x="0" y="0" width="5" height="5"/></svg></svg></div>
        <div class="srow"><svg id="sv7" width="100" height="100"><circle id="c162" cx="50" cy="50" r="10"/><path id="p162z" d="M10,90 L90,90" stroke-width="6"/></svg></div>
        <div class="srow"><svg id="sv8" width="100" height="50" viewBox="0 0 10 10" preserveAspectRatio="none"><rect id="r162p" x="0" y="0" width="10" height="10"/></svg></div>
        <div><button id="bt162a"><span id="ic162a" style="display:inline-block;width:24px;height:24px"><svg width="24" height="24" viewBox="0 0 24 24"><path id="ip162a" d="M4,4 L20,4 L20,20 L4,20 Z"/></svg></span><span id="lb162a">Label</span></button></div>
        <div><button id="bt162b"><div id="dv162b" style="height:36px"></div></button></div>
        <div><button id="bt162c" style="height:48px"><span id="sp162c">Hi</span></button></div>
        <div><button id="bt162d" style="width:80px"><span id="sp162d">Alpha beta gamma delta epsilon zeta</span></button></div>
        <div><button id="bt162e" style="padding:0;border:none"><div id="dv162e" style="margin-top:10px;height:20px"></div></button></div>
        <div><button id="bt162f"></button></div>
        <div id="flexrow162"><button id="bt162g"><div id="dv162g" style="width:30px;height:36px"></div></button></div>
        <div><button id="bt162h" style="display:flex"><span id="sa162h">Left</span><span id="sb162h">Right</span></button></div>
        </body></html>
        """);
    var fetcher162 = new PageFetcher();
    using var view162 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher162), fetcher162, networkGrant);
    await view162.NavigateAsync(new Uri($"http://127.0.0.1:{server162.Port}/"));
    await view162.RunScriptsAsync();
    string S162(string s) => view162.Evaluate(s) as string ?? "";
    bool B162(string s) => S162(s) == "yes";
    string R162(string id) => $"(function(){{ var r = document.getElementById('{id}').getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; }})()";
    Check(B162($"(function(){{ var a = {R162("p162a")}; return (a[0] === 16 && a[1] === 16 && a[2] === 64 && a[3] === 64) ? 'yes' : 'no'; }})()"),
        "162: an svg path boxes at its geometry bounds mapped through the viewBox (96px viewport over a 24 viewBox scales x4)");
    Check(B162($"(function(){{ var a = {R162("p162b")}; return (a[0] === 2 && a[1] === 108 && a[2] === 20 && a[3] === 12) ? 'yes' : 'no'; }})()"),
        "162: path bounds are the tight curve bounds (the cubic apex sits at y=8, not the control points' y=4)");
    Check(B162($"(function(){{ var p = {R162("p162c")}; var r = {R162("r162c")}; var g = {R162("g162")}; return (p[0] === 5 && p[1] === 206 && p[2] === 10 && p[3] === 10 && r[0] === 25 && r[1] === 206 && g[0] === 5 && g[1] === 206 && g[2] === 30 && g[3] === 10) ? 'yes' : 'no'; }})()"),
        "162: a g boxes as the union of its children, its transform attribute composed onto each child");
    Check(B162($"(function(){{ var u = {R162("u162")}; var d = {R162("d162")}; return (u[0] === 10 && u[1] === 320 && u[2] === 8 && u[3] === 6 && d[2] === 0 && d[3] === 0) ? 'yes' : 'no'; }})()"),
        "162: a use boxes at the referenced element's bounds plus its x/y; the defs original makes no box");
    Check(B162($"(function(){{ var dn = {R162("p162dn")}; var vh = {R162("p162vh")}; return (dn[2] === 0 && dn[3] === 0 && vh[0] === 20 && vh[1] === 420 && vh[2] === 10 && vh[3] === 10) ? 'yes' : 'no'; }})()"),
        "162: display:none geometry makes no box; visibility:hidden geometry keeps its box");
    Check(B162($"(function(){{ var n = {R162("ns162")}; var r = {R162("r162n")}; return (r[0] === 10 && r[1] === 510 && r[2] === 20 && r[3] === 20 && n[0] === 10 && n[1] === 510 && n[2] === 20 && n[3] === 20) ? 'yes' : 'no'; }})()"),
        "162: a nested svg's children map through its x/y and its own viewBox; the nested svg's box is the union, not its viewport rect");
    Check(B162($"(function(){{ var c = {R162("c162")}; var z = {R162("p162z")}; return (c[0] === 40 && c[1] === 640 && c[2] === 20 && c[3] === 20 && z[3] === 0) ? 'yes' : 'no'; }})()"),
        "162: shape geometry boxes (circle by centre and radius); zero-area fill geometry (a stroked line) makes no box");
    Check(B162($"(function(){{ var r = {R162("r162p")}; return (r[0] === 0 && r[1] === 700 && r[2] === 100 && r[3] === 50) ? 'yes' : 'no'; }})()"),
        "162: preserveAspectRatio=none maps the viewBox non-uniformly onto the viewport");
    Check(B162($"(function(){{ var b = {R162("bt162a")}; var i = {R162("ic162a")}; var l = {R162("lb162a")}; return (Math.abs(b[2] - (24 + l[2] + 16)) < 0.75 && l[0] > i[0] && b[3] < 40) ? 'yes' : 'no'; }})()"),
        "162: a button sizes by its content -- icon + label + the UA padding and border -- and the label stays on the icon's line");
    Check(B162($"(function(){{ var p = {R162("ip162a")}; var b = {R162("bt162a")}; return (p[2] === 16 && p[3] === 16 && Math.abs(p[0] - b[0] - 12) < 0.01) ? 'yes' : 'no'; }})()"),
        "162: an svg inside a button boxes its descendants too (the path sits at the content origin plus its viewBox offset)");
    Check(B162($"(function(){{ var b = {R162("bt162b")}; return (b[3] === 42) ? 'yes' : 'no'; }})()"),
        "162: a button grows around taller content (a 36px child plus the 6px of vertical extras)");
    Check(B162($"(function(){{ var b = {R162("bt162c")}; var s = {R162("sp162c")}; return (Math.abs((s[1] - b[1]) - (b[1] + b[3] - s[1] - s[3])) < 1.5) ? 'yes' : 'no'; }})()"),
        "162: a definite-height button centres its content stack vertically");
    Check(B162($"(function(){{ var b = {R162("bt162d")}; return (b[3] > 30) ? 'yes' : 'no'; }})()"),
        "162: text that wraps inside a fixed-width button grows the button past its one-line metrics height");
    Check(B162($"(function(){{ var b = {R162("bt162e")}; var d = {R162("dv162e")}; return (d[1] - b[1] === 10 && b[3] === 30) ? 'yes' : 'no'; }})()"),
        "162: a child margin applies inside a button, never collapsing through it (10px margin + 20px child = the button's 30px)");
    Check(B162($"(function(){{ var b = {R162("bt162f")}; return (b[2] === 16 && b[3] === 6) ? 'yes' : 'no'; }})()"),
        "162: a childless button keeps its host-metrics size (no content line: the UA padding and border alone, 16x6)");
    Check(B162($"(function(){{ var b = {R162("bt162g")}; var d = {R162("dv162g")}; return (b[3] === 56 && d[1] - b[1] === 10) ? 'yes' : 'no'; }})()"),
        "162: a button stretched by its flex row centres its content in the stretched height (row 56, child 36: (50 - 36) / 2 + 3 = 10)");
    Check(B162($"(function(){{ var a = {R162("sa162h")}; var c = {R162("sb162h")}; return (Math.abs(c[0] - a[0] - a[2]) < 0.75 && Math.abs(a[1] - c[1]) < 1) ? 'yes' : 'no'; }})()"),
        "162: a display:flex button lays its children out as flex items (adjacent, one line)");

    Console.WriteLine("svg descendants + button internals checks passed");
}
else Console.WriteLine("162: skipped (no Lexbor/JSC)");
    }

    // ---- 175. img width/height attributes are dimension
    internal static async Task Section175()
    {
// ---- 175. img width/height attributes are dimension
// presentational hints (simple-first geometry stage, step 2,
// cluster K1 signature 1: the Wikipedia overscale). The cascade's
// hint table mapped width/height only for td/th/table/col, so an
// img's attributes never reached its computed style and layout
// sized every image from the decoded file's natural size -- a
// thumbnail declared 400x267 rendered at its 960x640 natural
// size (or at the 2x srcset candidate's). HTML's rendering rules
// map the img dimension attributes to width/height exactly like
// the table tags'. Fixture-pinned against Chrome 158: attrs alone
// give the attribute size; a CSS width overrides the width hint
// while the height hint stands (no ratio re-derivation between
// two specified dimensions).
{
    var doc175 = new BrowserDocument();
    var body175 = doc175.CreateElement("body");
    doc175.Insert(doc175.DocumentNode, body175);
    var img175 = doc175.CreateElement("img");
    doc175.SetAttribute(img175, "width", "400");
    doc175.SetAttribute(img175, "height", "267");
    doc175.Insert(body175, img175);
    var imgPct175 = doc175.CreateElement("img");
    doc175.SetAttribute(imgPct175, "width", "50%");
    doc175.Insert(body175, imgPct175);
    ComputedStyle Style175(string css, BrowserDocument.Node node)
    {
        var sheets = new[] { CssStylesheet.CreateUserAgent(), CssStylesheetParser.Parse(css) };
        return Cascade.Compute(doc175, sheets)[node.Id];
    }
    Check(Style175("", img175).Get("width") == "400px" && Style175("", img175).Get("height") == "267px",
        "175: img width/height attributes compute to px lengths");
    Check(Style175("img { width: 200px }", img175).Get("width") == "200px" && Style175("img { width: 200px }", img175).Get("height") == "267px",
        "175: an author width overrides the width hint; the height hint stands");
    Check(Style175("", imgPct175).Get("width") == "50%",
        "175: a percentage width attribute stays a percentage hint");
    Console.WriteLine("img dimension hint checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher175 = new K1ImageFetcher();
    using var view175 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher175), fetcher175, networkGrant);
    await view175.NavigateAsync(new Uri("https://k1-175.test/"));
    for (var i = 0; i < 200 && view175.ImageCount < 1; i++) { view175.PumpScriptTasks(); await Task.Delay(10); }
    double Rect175(string id, string dim) => double.Parse((string)view175.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect175("h1", "width") - 400) < 0.6 && Math.Abs(Rect175("h1", "height") - 267) < 0.6,
        $"175: an img with 400x267 attributes lays out at 400x267, not its 960x640 natural size (got {Rect175("h1", "width")}x{Rect175("h1", "height")})");
    Check(Math.Abs(Rect175("h2", "width") - 200) < 0.6 && Math.Abs(Rect175("h2", "height") - 267) < 0.6,
        $"175: CSS width 200px + height attribute 267 lays out at 200x267 (got {Rect175("h2", "width")}x{Rect175("h2", "height")})");
    Console.WriteLine("img dimension layout checks passed");
}
else Console.WriteLine("175: layout part skipped (no Lexbor/JSC)");
    }

    // ---- 176. Replaced-element ratio transfer (simple-first
    internal static async Task Section176()
    {
// ---- 176. Replaced-element ratio transfer (simple-first
// geometry stage, step 2, cluster K1 signature 2 + the
// aspect-ratio case): a definite height and an auto width size a
// replaced element by its aspect ratio (the style's
// aspect-ratio, else the intrinsic ratio), and a specified
// aspect-ratio replaces the intrinsic ratio in the height
// derivation. Before this, layout never derived a width from a
// height and never read aspect-ratio at all: a height:120px logo
// rendered at its natural 576 width, and an 86px-wide cover with
// aspect-ratio 2/3 took its image's natural height. All values
// fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher176 = new K1ImageFetcher();
    using var view176 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher176), fetcher176, networkGrant);
    await view176.NavigateAsync(new Uri("https://k1-176.test/"));
    for (var i = 0; i < 300 && view176.ImageCount < 6; i++) { view176.PumpScriptTasks(); await Task.Delay(10); }
    // getBoundingClientRect reads the published layout snapshot;
    // the first snapshot predates the image decodes, so publish a
    // fresh layout with the intrinsic sizes in hand first.
    view176.Relayout(1280, 800);
    double Rect176(string id, string dim) => double.Parse((string)view176.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect176("w1", "width") - 192) < 0.6 && Math.Abs(Rect176("w1", "height") - 120) < 0.6,
        $"176: a 576x360 image at height:120px lays out 192x120 (width derived through the intrinsic ratio; got {Rect176("w1", "width")}x{Rect176("w1", "height")})");
    Check(Math.Abs(Rect176("w2", "width") - 87.31) < 0.6 && Math.Abs(Rect176("w2", "height") - 39) < 0.6,
        $"176: a 300x134 image at height:39px lays out 87.31x39 (got {Rect176("w2", "width")}x{Rect176("w2", "height")})");
    Check(Math.Abs(Rect176("w3", "width") - 86) < 0.6 && Math.Abs(Rect176("w3", "height") - 129) < 0.6,
        $"176: width:86px + aspect-ratio 2/3 lays out 86x129, not the natural-ratio 86x43 (got {Rect176("w3", "width")}x{Rect176("w3", "height")})");
    Check(Math.Abs(Rect176("w4", "width") - 40) < 0.6 && Math.Abs(Rect176("w4", "height") - 60) < 0.6,
        $"176: height:60px + aspect-ratio 2/3 lays out 40x60 (width derived through the specified ratio; got {Rect176("w4", "width")}x{Rect176("w4", "height")})");
    Check(Math.Abs(Rect176("w5", "width") - 200) < 0.6 && Math.Abs(Rect176("w5", "height") - 300) < 0.6,
        $"176: aspect-ratio 2/3 alone keeps the natural width and derives the height (200x300; got {Rect176("w5", "width")}x{Rect176("w5", "height")})");
    Check(Math.Abs(Rect176("w6", "width") - 86.67) < 0.6 && Math.Abs(Rect176("w6", "height") - 39) < 0.6,
        $"176: a viewBox-only SVG image at height:39px lays out 86.67x39 (got {Rect176("w6", "width")}x{Rect176("w6", "height")})");
    Console.WriteLine("replaced ratio transfer checks passed");
}
else Console.WriteLine("176: skipped (no Lexbor/JSC)");
    }

    // ---- 177. aspect-ratio on non-replaced boxes (simple-first
    internal static async Task Section177()
    {
// ---- 177. aspect-ratio on non-replaced boxes (simple-first
// geometry stage, step 2, cluster K1: the Gutenberg covers).
// A block box with a preferred aspect ratio and an auto height
// takes its height from its used width through the ratio --
// taller content still grows it -- and the ratio height is
// definite for its children's percentage heights; a plain block
// with a definite height and an auto width sizes that width
// through the ratio instead of filling its container. Before
// this, aspect-ratio was read nowhere: the 86px-wide cover frame
// stood at its image's natural height (43) instead of 129, and
// the height:90px ratio box filled all 1280px. All values
// fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher177 = new K1ImageFetcher();
    using var view177 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher177), fetcher177, networkGrant);
    await view177.NavigateAsync(new Uri("https://k1-177.test/"));
    for (var i = 0; i < 300 && view177.ImageCount < 1; i++) { view177.PumpScriptTasks(); await Task.Delay(10); }
    view177.Relayout(1280, 800);
    double Rect177(string id, string dim) => double.Parse((string)view177.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect177("v1", "width") - 86) < 0.6 && Math.Abs(Rect177("v1", "height") - 129) < 0.6,
        $"177: an empty width:86px + aspect-ratio 2/3 block lays out 86x129 (got {Rect177("v1", "width")}x{Rect177("v1", "height")})");
    Check(Math.Abs(Rect177("v2img", "width") - 86) < 0.6 && Math.Abs(Rect177("v2img", "height") - 129) < 0.6,
        $"177: a height:100% img inside the ratio frame resolves against the ratio height (86x129; got {Rect177("v2img", "width")}x{Rect177("v2img", "height")})");
    Check(Rect177("v2", "height") >= 129 && Rect177("v2", "height") <= 136,
        $"177: the ratio frame wraps its 129-tall img (height {Rect177("v2", "height")}, want 129 plus at most the line strut)");
    Check(Math.Abs(Rect177("v3", "width") - 60) < 0.6 && Math.Abs(Rect177("v3", "height") - 90) < 0.6,
        $"177: a height:90px + aspect-ratio 2/3 block lays out 60x90, not container-wide (got {Rect177("v3", "width")}x{Rect177("v3", "height")})");
    Check(Math.Abs(Rect177("v4", "height") - 150) < 0.6,
        $"177: content taller than the ratio height grows the box (height {Rect177("v4", "height")}, want 150)");
    Check(Math.Abs(Rect177("v5", "height") - 67.5) < 0.6,
        $"177: content shorter than the ratio height leaves the ratio height (height {Rect177("v5", "height")}, want 67.5)");
    Console.WriteLine("block aspect-ratio checks passed");
}
else Console.WriteLine("177: skipped (no Lexbor/JSC)");
    }

    // ---- 179. <picture> source dimension attributes (simple-first
    internal static async Task Section179()
    {
// ---- 179. <picture> source dimension attributes (simple-first
// geometry stage, step 2, cluster K1: the two Wikipedia footer
// buttons). Section 175 made the img width/height attributes
// presentational hints, but in a picture the hints are the
// SELECTED source's dimension attributes: Wikipedia's footer
// sources carry width/height 88x31 and 84x29 under a
// (min-width: 500px) media, over an img whose own attributes say
// 25x25 for the compact fallback. NCT loaded the selected image
// (the host's selection already weighs media and srcset) and
// then sized it by the img's own pair. Fixture-pinned against
// Chrome 158: a selected source carrying either attribute
// displaces the img's pair wholesale (a dimension the source
// lacks stays auto -- q4's height comes from the natural ratio,
// not the img's height attribute); a selected source carrying
// neither leaves the img's pair standing (q5); a source whose
// media fails is not selected at all (q2).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher179 = new K1ImageFetcher();
    using var view179 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher179), fetcher179, networkGrant);
    await view179.NavigateAsync(new Uri("https://k1-179.test/"));
    for (var i = 0; i < 300 && view179.ImageCount < 2; i++) { view179.PumpScriptTasks(); await Task.Delay(10); }
    view179.Relayout(1280, 800);
    (double W, double H) Rect179(string id)
    {
        var r = view179.Evaluate($"JSON.stringify(document.getElementById('{id}').getBoundingClientRect())");
        var w = double.Parse(System.Text.RegularExpressions.Regex.Match((string)r, "\"width\":([0-9.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
        var h = double.Parse(System.Text.RegularExpressions.Regex.Match((string)r, "\"height\":([0-9.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
        return (w, h);
    }
    var q1 = Rect179("q1");
    Check(Math.Abs(q1.W - 88) < 0.6 && Math.Abs(q1.H - 31) < 0.6,
        $"179: the selected source's dimension attributes are the img's hints (got {q1.W}x{q1.H}, want 88x31)");
    var q2 = Rect179("q2");
    Check(Math.Abs(q2.W - 25) < 0.6 && Math.Abs(q2.H - 25) < 0.6,
        $"179: a source whose media fails is not selected; the img's own attributes stand (got {q2.W}x{q2.H}, want 25x25)");
    var q3 = Rect179("q3");
    Check(Math.Abs(q3.W - 88) < 0.6 && Math.Abs(q3.H - 31) < 0.6,
        $"179: source attributes govern an img that carries none (got {q3.W}x{q3.H}, want 88x31)");
    var q4 = Rect179("q4");
    Check(Math.Abs(q4.W - 88) < 0.6 && Math.Abs(q4.H - 31) < 0.6,
        $"179: a source width alone displaces the img's pair; the height derives from the natural ratio (got {q4.W}x{q4.H}, want 88x31)");
    var q5 = Rect179("q5");
    Check(Math.Abs(q5.W - 25) < 0.6 && Math.Abs(q5.H - 25) < 0.6,
        $"179: a selected source with no dimension attributes leaves the img's pair standing (got {q5.W}x{q5.H}, want 25x25)");
    Console.WriteLine("picture source dimension checks passed");
}
else Console.WriteLine("179: skipped (no Lexbor/JSC)");
    }

    // ---- 182. Out-of-flow children contribute nothing to
    internal static async Task Section182()
    {
// ---- 182. Out-of-flow children contribute nothing to
// intrinsic sizing (simple-first geometry stage, step 2,
// cluster K3: the Vector dropdown). A flex item that is a
// positioned ancestor of an absolutely positioned panel
// measured the panel's width as its own max-content width:
// the header item came out 186 wide where Chrome measures
// the in-flow content's 32. Intrinsic sizing (max-content,
// min-content, and the inline measure behind both) now skips
// position:absolute / fixed subtrees entirely; the positioned
// child itself still sizes by its own content against its
// containing block.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher182 = new K3PageFetcher();
    using var view182 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher182), fetcher182, networkGrant);
    await view182.NavigateAsync(new Uri("https://k3-182.test/"));
    view182.Relayout(1280, 800);
    double Rect182(string id, string dim) => double.Parse((string)view182.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect182("dd", "width") - 32) < 0.6,
        $"182: a positioned ancestor's width ignores its out-of-flow panel (got {Rect182("dd", "width")}, want 32)");
    Check(Math.Abs(Rect182("next", "left") - Rect182("bar", "left") - 32) < 0.6,
        $"182: the following flex item sits at the in-flow width (offset {Rect182("next", "left") - Rect182("bar", "left")}, want 32)");
    Check(Math.Abs(Rect182("content", "width") - 186) < 0.6,
        $"182: the positioned panel still sizes by its own content (got {Rect182("content", "width")}, want 186)");
    Console.WriteLine("out-of-flow intrinsic checks passed");
}
else Console.WriteLine("182: skipped (no Lexbor/JSC)");
    }

    // ---- 183. An inline-level flex or grid box shrink-wraps
    internal static async Task Section183()
    {
// ---- 183. An inline-level flex or grid box shrink-wraps
// (simple-first geometry stage, step 2, cluster K3: the
// Vector icon-only button). An inline-flex box with
// width:auto filled its containing block's whole width
// (1280) instead of taking its fit-content width, and its
// justify-content then centred the icon inside the inflated
// box. Inline-level flex/grid boxes now take the same
// shrink-to-fit branch as inline-blocks. Values fixture-
// pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher183 = new K3PageFetcher();
    using var view183 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher183), fetcher183, networkGrant);
    await view183.NavigateAsync(new Uri("https://k3-183.test/"));
    view183.Relayout(1280, 800);
    double Rect183(string id, string dim) => double.Parse((string)view183.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect183("b1", "width") - 34) < 0.6,
        $"183: an icon-only inline-flex button shrink-wraps to its min-width plus borders (got {Rect183("b1", "width")}, want 34)");
    Check(Math.Abs(Rect183("i1", "left") - Rect183("b1", "left") - 7) < 0.6,
        $"183: the icon centres inside the shrink-wrapped box (offset {Rect183("i1", "left") - Rect183("b1", "left")}, want 7)");
    Check(Math.Abs(Rect183("b2", "width") - 101.3) < 2.5,
        $"183: an inline-flex button with in-flow text shrink-wraps to icon, gap and text (got {Rect183("b2", "width")}, want about 101.3)");
    Console.WriteLine("inline-flex shrink-to-fit checks passed");
}
else Console.WriteLine("183: skipped (no Lexbor/JSC)");
    }

    // ---- 184. Floats: containing-block placement, formatting-
    internal static async Task Section184()
    {
// ---- 184. Floats: containing-block placement, formatting-
// context scoping and narrowing (simple-first geometry stage,
// step 2, cluster K3: the arXiv intro and the SQLite header).
// Three defects, one family. (1) A float was placed against
// the shared float context's bounds -- effectively the root's
// content box -- instead of its own containing block, so a
// right float in an 800-wide container aligned to the
// viewport's right edge. (2) Every block box shared one float
// context, so a float inside an overflow:hidden box narrowed
// and cleared boxes outside it. (3) A block box that
// establishes a formatting context slid UNDER a float at full
// width instead of narrowing to the float-free interval (its
// line boxes narrowed; the box did not). Placement now takes
// the containing block explicitly, formatting-context boxes
// scope and contain their floats, and such a box narrows
// beside floats (dropping below them when its definite width
// cannot fit). Values fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher184 = new K3PageFetcher();
    using var view184 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher184), fetcher184, networkGrant);
    await view184.NavigateAsync(new Uri("https://k3-184.test/"));
    view184.Relayout(1280, 800);
    double Rect184(string id, string dim) => double.Parse((string)view184.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect184("bfc", "left") - Rect184("c1", "left") - 200) < 0.6 && Math.Abs(Rect184("bfc", "width") - 600) < 0.6,
        $"184: an overflow:hidden block narrows beside a float (offset {Rect184("bfc", "left") - Rect184("c1", "left")}, width {Rect184("bfc", "width")}, want 200/600)");
    Check(Math.Abs(Rect184("fr", "left") - Rect184("c2", "left") - 500) < 0.6,
        $"184: a right float aligns to its containing block's right edge (offset {Rect184("fr", "left") - Rect184("c2", "left")}, want 500)");
    Check(Math.Abs(Rect184("fl3", "left") - 100) < 0.6 && Math.Abs(Rect184("fr3", "left") - 600) < 0.6,
        $"184: floats in an offset container align to the container (left {Rect184("fl3", "left")}, right {Rect184("fr3", "left")}, want 100/600)");
    Check(Math.Abs(Rect184("c4", "height") - 101) < 0.6,
        $"184: a formatting-context box contains its floats (height {Rect184("c4", "height")}, want 101)");
    Console.WriteLine("float placement and scoping checks passed");
}
else Console.WriteLine("184: skipped (no Lexbor/JSC)");
    }

    // ---- 186. A replaced element's intrinsic width transfers a
    internal static async Task Section186()
    {
// ---- 186. A replaced element's intrinsic width transfers a
// definite CSS height through the aspect ratio (simple-first
// geometry stage, step 2, cluster K3: the arXiv logo). The
// logo is a viewBox-only SVG (ratio 200/90) styled height:39px
// inside a flex link: its used width is 39 x ratio = 86.7, and
// the link -- a flex item sized by its max-content -- must
// measure the same 86.7. NCT's used width for the image was
// already right, but the intrinsic (max-content) measure took
// the image's raw intrinsic width, so the link measured 300
// (the default object width the host reports for a
// dimensionless SVG) and shoved the header's remaining items
// across the bar. The intrinsic measure now applies the same
// height-through-ratio transfer as used layout (section 176).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher186 = new K3PageFetcher();
    using var view186 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher186), fetcher186, networkGrant);
    await view186.NavigateAsync(new Uri("https://k3-186.test/"));
    for (var i = 0; i < 300 && view186.ImageCount < 1; i++) { view186.PumpScriptTasks(); await Task.Delay(10); }
    view186.Relayout(1280, 800);
    double Rect186(string id, string dim) => double.Parse((string)view186.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect186("logoimg", "width") - 86.7) < 0.6,
        $"186: the height-constrained SVG image sizes by its ratio (got {Rect186("logoimg", "width")}, want 86.7)");
    Check(Math.Abs(Rect186("logo", "width") - 86.7) < 0.6,
        $"186: the flex link's max-content width is the transferred width, not the raw intrinsic width (got {Rect186("logo", "width")}, want 86.7)");
    Check(Math.Abs(Rect186("next", "left") - 86.7) < 0.6,
        $"186: the following header item sits at the transferred width (got {Rect186("next", "left")}, want 86.7)");
    Console.WriteLine("replaced intrinsic ratio transfer checks passed");
}
else Console.WriteLine("186: skipped (no Lexbor/JSC)");
    }

    // ---- 193. The sqlite menubar shape (simple-first geometry
    internal static async Task Section193()
    {
// ---- 193. The sqlite menubar shape (simple-first geometry
// stage, step 2, cluster K7). The census read sqlite's menubar
// items ~24px narrower and ~12px shorter than Chrome's, the
// drift accumulating along the bar to -154; the branch question
// (padding not applied vs font metrics vs the menubar CSS not
// applied) resolves to the mechanism section 178 fixed for the
// sponsors on the same page: the links' padding is
// 0.7ex 1.4ex, and before section 178 an ex length resolved to
// nothing, so the padding was zero on both axes (2 x 1.4ex is
// ~24px and 2 x 0.7ex ~12px at the page's 16px Verdana, whose
// x-height the host now measures). These checks pin the shape
// end to end -- floated li, block link, two-value ex padding,
// items tiling with no cumulative drift -- so the unit cannot
// regress silently in the shape that exposed it. Expectations
// measured against Chrome 158 on this fixture through the
// controlled instrument (items 71.23/71.45/146.58/103.34 wide,
// 31.19 tall, the fourth item at x 289.27).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher193 = new Menu193Fetcher();
    using var view193 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher193), fetcher193, networkGrant);
    await view193.NavigateAsync(new Uri("https://menu193.test/"));
    view193.Relayout(1280, 800);
    double Rect193(string id, string dim) => double.Parse((string)view193.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect193("m1", "width") - 71.23) < 1.5,
        $"193: the first menubar item carries its ex padding (width {Rect193("m1", "width")}, want ~71.23; the census's broken read was 47)");
    Check(Math.Abs(Rect193("m1", "height") - 31.19) < 1.5,
        $"193: the first menubar item's height carries its ex padding (height {Rect193("m1", "height")}, want ~31.19; broken was 19)");
    Check(Math.Abs(Rect193("m2", "left") - Rect193("m1", "width")) < 0.6,
        $"193: floated items tile (second item at x {Rect193("m2", "left")}, first item {Rect193("m1", "width")} wide)");
    Check(Math.Abs(Rect193("m4", "left") - 289.27) < 2,
        $"193: no cumulative drift along the bar (fourth item at x {Rect193("m4", "left")}, want ~289.27; the broken padding would put it near 216)");
    Console.WriteLine("menubar ex padding checks passed");
}
else Console.WriteLine("193: skipped (no Lexbor/JSC)");
    }

    // ---- 196. Speculative layout leaves no positioned
    internal static async Task Section196()
    {
// ---- 196. Speculative layout leaves no positioned
// registrations behind (simple-first geometry stage, bounded
// correctness block, item 2; the generalisation gate's Q4).
// Layout probes a box more than once in several places -- the
// section 184 float-narrowing attempts in block layout, the
// flex content measure and column run measure, and the flex /
// grid stretch re-layouts -- and every probe used to register
// its positioned descendants into the SHARED PositionedScope,
// so ResolvePositioned laid each one out once per attempt.
// The gate measured the block case: beside a 200px float, a
// narrowed BFC's abspos descendant read as one box 250 wide
// (the union of the probe-position and final-position
// fragments) against Chrome's single 50x30 box, and 50x130 in
// the drop-below case against Chrome's 50x30. The fix gives
// every speculative layout an isolated registration trail:
// pure measures (whose result is a number) run against a
// throwaway scope, the section 184 attempts roll the scope
// back to its entry count before each attempt so only the
// kept attempt's registrations survive, and the stretch
// re-layouts replace the discarded layout's registration
// range in place. The section 188 flex abspos probe already
// used a throwaway scope and is unchanged. The checks pin
// the three gate shapes by geometry (Chrome's values) and
// every audited site by fragment count: a positioned element
// ends with exactly ONE fragment, as the control shape (no
// probes anywhere) does.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    async Task<(BrowserPageView View, LayoutResult Layout)> Load196(string page)
    {
        var fetcher = new Scope196Fetcher();
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, networkGrant);
        await view.NavigateAsync(new Uri("https://scope196.test/" + page));
        return (view, view.Relayout(1280, 800)!);
    }
    double Rect196(BrowserPageView view, string id, string dim) => double.Parse((string)view.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    int Fragments196(BrowserPageView view, LayoutResult layout, string id) => layout.Fragments.Count(f => f.SourceNodeId == view.Document!.GetElementById(id)!.Id);

    var (ctlView, ctlLayout) = await Load196("ctl");
    Check(Fragments196(ctlView, ctlLayout, "ab") == 1,
        $"196: control -- an abspos element with no speculative layout anywhere has exactly one fragment (read {Fragments196(ctlView, ctlLayout, "ab")})");

    var (aView, aLayout) = await Load196("q4a");
    Check(Fragments196(aView, aLayout, "ab") == 1 && Math.Abs(Rect196(aView, "ab", "width") - 50) < 0.6 && Math.Abs(Rect196(aView, "ab", "height") - 30) < 0.6
        && Math.Abs(Rect196(aView, "ab", "left") - Rect196(aView, "bfc", "left")) < 0.6 && Math.Abs(Rect196(aView, "ab", "top") - (Rect196(aView, "bfc", "top") + Rect196(aView, "bfc", "height"))) < 0.6,
        $"196: beside the float, the narrowed BFC's abspos descendant is ONE 50x30 box at the final position (Chrome 208/58; read {Rect196(aView, "ab", "left")}/{Rect196(aView, "ab", "top")} {Rect196(aView, "ab", "width")}x{Rect196(aView, "ab", "height")}, {Fragments196(aView, aLayout, "ab")} fragments; the probe attempts used to leave it 250 wide)");

    var (bView, bLayout) = await Load196("q4b");
    Check(Fragments196(bView, bLayout, "ab") == 1 && Math.Abs(Rect196(bView, "ab", "width") - 50) < 0.6 && Math.Abs(Rect196(bView, "ab", "height") - 30) < 0.6
        && Math.Abs(Rect196(bView, "ab", "left") - Rect196(bView, "bfc", "left")) < 0.6 && Math.Abs(Rect196(bView, "ab", "top") - (Rect196(bView, "bfc", "top") + Rect196(bView, "bfc", "height"))) < 0.6,
        $"196: the definite-width BFC that fits beside the float: same single box (Chrome 208/76; read {Rect196(bView, "ab", "left")}/{Rect196(bView, "ab", "top")} {Rect196(bView, "ab", "width")}x{Rect196(bView, "ab", "height")}, {Fragments196(bView, bLayout, "ab")} fragments)");

    var (eView, eLayout) = await Load196("q4e");
    Check(Fragments196(eView, eLayout, "ab") == 1 && Math.Abs(Rect196(eView, "ab", "width") - 50) < 0.6 && Math.Abs(Rect196(eView, "ab", "height") - 30) < 0.6
        && Math.Abs(Rect196(eView, "ab", "left") - Rect196(eView, "bfc", "left")) < 0.6 && Math.Abs(Rect196(eView, "ab", "top") - (Rect196(eView, "bfc", "top") + Rect196(eView, "bfc", "height"))) < 0.6,
        $"196: the drop-below case: one 50x30 box below the float (Chrome 8/158; read {Rect196(eView, "ab", "left")}/{Rect196(eView, "ab", "top")} {Rect196(eView, "ab", "width")}x{Rect196(eView, "ab", "height")}, {Fragments196(eView, eLayout, "ab")} fragments; the abandoned above-float attempts used to stretch it to 130 tall)");

    var (f1View, f1Layout) = await Load196("f1");
    Check(Fragments196(f1View, f1Layout, "ab") == 1,
        $"196: the flex column content measure leaves no registration (the item's abspos descendant has {Fragments196(f1View, f1Layout, "ab")} fragments, expected 1)");

    var (f2View, f2Layout) = await Load196("f2");
    Check(Fragments196(f2View, f2Layout, "ab") == 1,
        $"196: the flex column run measure leaves no registration (the inline-block's abspos descendant has {Fragments196(f2View, f2Layout, "ab")} fragments, expected 1)");

    var (f3View, f3Layout) = await Load196("f3");
    Check(Fragments196(f3View, f3Layout, "ab") == 1,
        $"196: the flex stretch re-layout replaces the natural layout's registrations (the item's abspos descendant has {Fragments196(f3View, f3Layout, "ab")} fragments, expected 1)");

    var (f4View, f4Layout) = await Load196("f4");
    Check(Fragments196(f4View, f4Layout, "ab") == 1,
        $"196: the grid stretch re-layout replaces the natural layout's registrations (the item's abspos descendant has {Fragments196(f4View, f4Layout, "ab")} fragments, expected 1)");

    Console.WriteLine("speculative-layout isolation checks passed");
}
else Console.WriteLine("196: skipped (no Lexbor/JSC)");
    }

    // 198: Anonymous-layer identity (simple-first geometry stage,
    internal static async Task Section198()
    {
// 198: Anonymous-layer identity (simple-first geometry stage,
// bounded correctness block item 4; the generalisation gate's
// Q3). Anonymous-layer names are minted per sheet, from a
// per-sheet counter -- so two sheets in one cascade used to
// mint the SAME name for DIFFERENT layers, and their rules
// merged into one layer (the gate fixture: three <style>
// elements minting two anonymous layers around a named one
// read 150 where Chrome reads 200, the named layer wrongly
// ordered after the merged anonymous one). The parser now
// stamps each sheet with a host-supplied occurrence key
// (CssStylesheet.AnonymousLayerKey, from Parse / ParseImported's
// sheetKey): the browser keys sheets by their element (stable
// across the probe / expansion parses and every re-parse of
// the same element) and extends the key with the import's
// position for imported sheets, so names are unique per
// cascade + stylesheet occurrence and consistent across
// parses. Unkeyed parses keep the historical names.
{
    var anonText = "@layer { #a { width: 1px; } }";
    var keyedA = CssStylesheetParser.Parse(anonText, null, null, "sheet-a");
    var keyedB = CssStylesheetParser.Parse(anonText, null, null, "sheet-b");
    Check(keyedA.Rules[0].Layer is { } layerA && keyedB.Rules[0].Layer is { } layerB && layerA != layerB,
        "198: two sheet occurrences mint different anonymous-layer names for identical text");
    var keyedA2 = CssStylesheetParser.Parse(anonText, null, null, "sheet-a");
    Check(keyedA2.Rules[0].Layer == keyedA.Rules[0].Layer,
        "198: the same key mints the same name across parses (probe / expansion consistency)");
    var unkeyed = CssStylesheetParser.Parse(anonText);
    Check(unkeyed.Rules[0].Layer == "\u0001anon-0",
        "198: an unkeyed parse keeps the historical per-sheet name");
    var bareImport = new CssImportRule("x.css", "bare", null, null);
    var importedKeyed = CssStylesheetParser.ParseImported(anonText, null, bareImport, null, "sheet-a/0");
    Check(importedKeyed.Rules[0].Layer is { } importedLayer && importedLayer != keyedA.Rules[0].Layer
        && importedLayer.StartsWith("bare.", StringComparison.Ordinal),
        "198: an imported sheet's key composes with its layer path (a distinct occurrence, under the import's layer)");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var layerFetcher = new Layer198Fetcher();
    async Task<double> LayerWidth(string path, string id)
    {
        using var layerView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), layerFetcher), layerFetcher, networkGrant);
        await layerView.NavigateAsync(new Uri("http://layer198.test" + path));
        return double.Parse((string)layerView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    }
    var q3Width = await LayerWidth("/q3.html", "t");
    Check(q3Width == 200, $"198: the gate fixture reads 200 (three distinct anonymous/named layers; read {q3Width}, the collision read 150)");
    var q3LinkWidth = await LayerWidth("/q3link.html", "t");
    Check(q3LinkWidth == 200, $"198: the same shape with the second sheet LINKED reads 200 (fetched sheets are keyed occurrences too; read {q3LinkWidth})");
    var impWidth = await LayerWidth("/imp.html", "u");
    Check(impWidth == 60, $"198: two imported sheets' anonymous layers are distinct occurrences (the last import's layer wins; read {impWidth}, a collision reads 45)");
}
else Console.WriteLine("198: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 203: the legacy -webkit-line-clamp combination as line construction
    internal static async Task Section203()
    {
// 203: the legacy -webkit-line-clamp combination as line construction
// (simple-first geometry stage, block step 5; family D). The clamp
// exists only as the whole combination -- display:-webkit-box (or
// -webkit-inline-box) + -webkit-box-orient:vertical + a positive
// -webkit-line-clamp -- and overflow plays no part in it (Chrome
// clamps with overflow visible). Construction, not height
// arithmetic: the run lays out its lines, the lines past the count
// are removed, the last kept line is truncated character by character
// from its end until an ellipsis (measured in the line's last word's
// font) fits the line's remaining width -- the ellipsis takes the
// place of the first dropped character, after any space that precedes
// it -- and the clamped item list is what every downstream consumer
// (block height, flex stretch, baselines) sees. Chrome references
// fixture-pinned (fx203, Arial 20px/25px in a 200px box, five natural
// lines): clamp 1/2/3 read 25/50/75; the flex sibling stretches to
// the clamped 50; padding+border read 74; no-orient, horizontal
// orient, no-box and clamp:none all read the natural 125; clamp 1's
// line reads "aaaa bbbb cccc ddd" + ellipsis (one character cut --
// the full line plus the 20px ellipsis exceeds 200 by 10.16, one
// 11.13 character covers it); clamp 2's second line drops "iiii"
// whole (each single-character step still exceeds); the exact-fit
// page appends the ellipsis without cutting.
{
    Check(CssSupports.IsImplementedDisplayValue("-webkit-box") && CssSupports.IsImplementedDisplayValue("-webkit-inline-box"),
        "203: -webkit-box and -webkit-inline-box are implemented display values (the cascade no longer drops the combination's display)");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var clamp203Fetcher = new Clamp203Fetcher();
    using var clamp203View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), clamp203Fetcher), clamp203Fetcher, networkGrant);
    await clamp203View.NavigateAsync(new Uri("http://clamp203.test/"));
    double CH203(string id) => double.Parse((string)clamp203View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    BrowserDocument.Node N203(string id) => clamp203View.Document!.Descendants(clamp203View.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
    List<LayoutLine> Lines203(string id) => clamp203View.Layout!.Lines.Where(l => l.BlockSourceNodeId == N203(id).Id).ToList();
    string Text203(string id, int line) => string.Concat(Lines203(id)[line].Fragments.Select(f => f.Text));
    bool HasEllipsis203(string id) => Lines203(id).Any(l => l.Fragments.Any(f => f.Text == "\u2026"));
    Check(Math.Abs(CH203("a") - 25) < 0.01 && Lines203("a").Count == 1 && Text203("a", 0) == "aaaabbbbccccddd\u2026",
        $"203: page: line-clamp 1 reads 25 with one line, its text cut by one character and closed by the ellipsis (got h {CH203("a")}, lines {Lines203("a").Count}, text '{(Lines203("a").Count > 0 ? Text203("a", 0) : "")}')");
    Check(Math.Abs(CH203("b") - 50) < 0.01 && Lines203("b").Count == 2 && Text203("b", 1) == "eeeeffffgggghhhh\u2026",
        $"203: page: line-clamp 2 reads 50 with two lines, the second dropping its last word whole before the ellipsis (got h {CH203("b")}, lines {Lines203("b").Count})");
    Check(Math.Abs(CH203("c") - 25) < 0.01 && Lines203("c").Count == 1 && !HasEllipsis203("c"),
        $"203: page: content shorter than the clamp keeps its natural one line and gains no ellipsis (got h {CH203("c")})");
    Check(Math.Abs(CH203("d") - 75) < 0.01 && Lines203("d").Count == 3 && !HasEllipsis203("d"),
        $"203: page: content exactly at the clamp count keeps all three lines and gains no ellipsis (got h {CH203("d")})");
    Check(Math.Abs(CH203("e") - 75) < 0.01 && Lines203("e").Count == 3 && Text203("e", 2) == "jjjjkkkkllllmmmm\u2026",
        $"203: page: one word past the clamp appends the ellipsis to the third line without cutting it (got h {CH203("e")})");
    Check(Math.Abs(CH203("fa") - 50) < 0.01 && Math.Abs(CH203("fs") - 50) < 0.01,
        $"203: page: in a flex row the clamped item reads 50 and the stretching sibling follows it to 50 (got {CH203("fa")}/{CH203("fs")}; both read 100 unclamped)");
    Check(Math.Abs(CH203("g") - 74) < 0.01,
        $"203: page: the clamp composes with padding and border (two lines plus 20 padding plus 4 border read 74, got {CH203("g")})");
    Check(Math.Abs(CH203("h") - 125) < 0.01 && Math.Abs(CH203("i") - 125) < 0.01,
        $"203: page: -webkit-box with no box-orient, and with horizontal orient, does not clamp (both read the natural 125, got {CH203("h")}/{CH203("i")})");
    Check(Math.Abs(CH203("j") - 125) < 0.01 && Math.Abs(CH203("m") - 125) < 0.01,
        $"203: page: line-clamp on a plain block, and line-clamp:none on the full combination, are inert (both read 125, got {CH203("j")}/{CH203("m")})");
    Check(Math.Abs(CH203("k") - 50) < 0.01,
        $"203: page: the clamp applies without overflow:hidden (reads 50, got {CH203("k")}; overflow is not part of the combination)");
    Check(Math.Abs(CH203("l") - 25) < 0.01 && Lines203("l").Count == 1 && Text203("l", 0) == "aaaaaaaaaaaaaaaa\u2026",
        $"203: page: a single word wider than the box is cut mid-word to sixteen characters plus the ellipsis (got h {CH203("l")}, text '{(Lines203("l").Count > 0 ? Text203("l", 0) : "")}')");
}
else Console.WriteLine("203: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 213: clearance absorbs the top margin (simple-first geometry
    internal static async Task Section213()
    {
// 213: clearance absorbs the top margin (simple-first geometry
// stage, block step 6 item 3(ii); gate family A). Fixture-first
// verdict: LayoutBlockChildren applied clearance to the bare
// cursor and then added the child's collapsed top margin on top,
// so a cleared box landed at the float's bottom PLUS its margin:
// the kernel footer's boundary step read +32.1 (a 2em margin over
// a floated table). Per CSS 2.1 9.5.2 the margin-collapsed
// position is computed first and clearance pushes the border top
// to the float's bottom margin edge only when the margin did not
// already take it there. The margin position is now computed
// first and clearance floors it. Controls: clear with no float
// (margin applies whole), a float with no clear (the box slides
// under at its margin), and a margin larger than the float's
// height (the margin wins, no clearance is added). Recorded
// remainder: through a non-BFC ancestor chain the cleared box's
// margin still escapes upward by the collapse-through chain --
// inhibiting that needs the float context inside the chain
// computation, which the chain helpers do not see; the direct
// shapes (the kernel's) are exact.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var clear213Fetcher = new Clear213Fetcher();
    using var clear213View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), clear213Fetcher), clear213Fetcher, networkGrant);
    await clear213View.NavigateAsync(new Uri("http://clear213.test/"));
    double Y213(string id) => double.Parse((string)clear213View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H213(string id) => double.Parse((string)clear213View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Y213("c1") - Y213("w1") - 100) < 0.01 && Math.Abs(H213("w1") - 110) < 0.01,
        $"213: page: a cleared box lands at the float's bottom, its margin absorbed (c1 at {Y213("c1") - Y213("w1")}, wrapper {H213("w1")})");
    Check(Math.Abs(Y213("c2") - Y213("w2") - 32) < 0.01,
        $"213: page: clear with no float keeps the whole margin (c2 at {Y213("c2") - Y213("w2")})");
    Check(Math.Abs(Y213("c3") - Y213("w3") - 32) < 0.01,
        $"213: page: a float with no clear leaves the box at its margin (c3 at {Y213("c3") - Y213("w3")})");
    Check(Math.Abs(Y213("c4") - Y213("w4") - 64) < 0.01 && Math.Abs(H213("w4") - 74) < 0.01,
        $"213: page: a margin past the float's bottom wins outright (c4 at {Y213("c4") - Y213("w4")}, wrapper {H213("w4")})");
}
else Console.WriteLine("213: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 215: positioned registrations travel with translated items
    internal static async Task Section215()
    {
// 215: positioned registrations travel with translated items
// (simple-first geometry stage, block step 6 item 7; the section
// 196 adjacent finding). Fixture-first verdict: a flex, grid or
// table item is laid out at the origin and its fragments are
// translated into place, but a positioned descendant registered
// during that origin layout kept its origin-space static
// position in the shared scope -- ResolvePositioned then placed
// a no-inset abspos descendant at the item's measure-origin
// instead of its placed position ((0,50)/(0,0)/(0,20) against
// Chrome's (8,58)/(8,8)/(8,28) in the section 196 shapes; the
// table-cell descendant leaked the same way). The placement
// loops now translate each item's registration range by the
// same delta as its fragments (a small helper beside the
// section 196 scope machinery), in flex, grid (template and
// stacked paths, run entries included) and table layout. A
// block-flow control was and stays exact.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pos215Fetcher = new Pos215Fetcher();
    using var pos215View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pos215Fetcher), pos215Fetcher, networkGrant);
    await pos215View.NavigateAsync(new Uri("http://pos215.test/"));
    double X215(string id) => double.Parse((string)pos215View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y215(string id) => double.Parse((string)pos215View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(X215("p1") - X215("i1")) < 0.01 && Math.Abs(Y215("p1") - Y215("i1") - 50) < 0.01,
        $"215: page: an abspos descendant of a flex item registers at the item's placed position (p1 at {X215("p1") - X215("i1")}, {Y215("p1") - Y215("i1")})");
    Check(Math.Abs(X215("p2") - X215("i2")) < 0.01 && Math.Abs(Y215("p2") - Y215("i2")) < 0.01,
        $"215: page: a direct abspos child of a flex item takes the item's content origin (p2 at {X215("p2") - X215("i2")}, {Y215("p2") - Y215("i2")})");
    Check(Math.Abs(X215("p3") - X215("wrap")) < 0.01 && Math.Abs(Y215("p3") - Y215("wrap") - 20) < 0.01,
        $"215: page: the block-flow control is unchanged (p3 at {X215("p3") - X215("wrap")}, {Y215("p3") - Y215("wrap")})");
    Check(Math.Abs(X215("p4") - X215("g1")) < 0.01 && Math.Abs(Y215("p4") - Y215("g1") - 20) < 0.01,
        $"215: page: an abspos descendant of a grid item registers at its cell (p4 at {X215("p4") - X215("g1")}, {Y215("p4") - Y215("g1")})");
    Check(Math.Abs(X215("p5") - X215("tab") - 34) < 0.75 && Math.Abs(Y215("p5") - Y215("tab") - 22) < 0.75,
        $"215: page: an abspos descendant of a table cell registers at the cell (p5 at {X215("p5") - X215("tab")}, {Y215("p5") - Y215("tab")})");
}
else Console.WriteLine("215: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 216: a replaced element as a flex/grid child stands at its own
    internal static async Task Section216()
    {
// 216: a replaced element as a flex/grid child stands at its own
// height (simple-first geometry stage, block step 7 item 1; the K3
// remainder, CLOSED BY SECTION 209 -- a checks-only section, the
// section 193 precedent). The K3 remainder named the mechanism: a
// replaced element as a flex child took the inline-run path and
// picked up the line box's strut descent, so a flex container
// whose only child was an img stood 43 tall against Chrome's 39
// (the arXiv header link's height). Section 209's re-blockification
// of replaced leaves under flex/grid parents closed it -- the img
// is a flex item, not a run member, and no strut participates --
// and the live arXiv link re-measures 39 against Chrome's 39 on
// this tree. This section pins the closure on the arXiv shape
// itself (a flex link whose only child is a viewBox-only SVG img
// at a CSS height), a raster control, a grid child, and the
// block-container contrast. NOTE (section 270): this fixture's
// document is quirks-mode, where Chrome sizes a line by its
// content alone, so the block container stands at the img's
// height exactly like the flex shapes; the taller-by-the-strut-
// descent contrast originally pinned here is the standards-mode
// value for the construction, corrected at section 270 on Chrome
// 158's measure of it in both modes.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex216Fetcher = new Flex216Fetcher();
    using var flex216View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex216Fetcher), flex216Fetcher, networkGrant);
    await flex216View.NavigateAsync(new Uri("http://flex216.test/"));
    for (var i = 0; i < 300 && flex216View.ImageCount < 4; i++) { flex216View.PumpScriptTasks(); await Task.Delay(10); }
    flex216View.Relayout(1280, 800);
    double H216(string id) => double.Parse((string)flex216View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double W216(string id) => double.Parse((string)flex216View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H216("fa") - 39) < 0.6 && Math.Abs(W216("ia") - 86.67) < 0.6,
        $"216: page: a flex link whose only child is a viewBox-only SVG img stands at the img's height (link {H216("fa")}, img {W216("ia")} wide)");
    Check(Math.Abs(H216("fb") - 39) < 0.6,
        $"216: page: a flex container whose only child is a height-set raster img stands at 39 (container {H216("fb")})");
    Check(Math.Abs(H216("fc") - 35) < 0.6,
        $"216: page: a grid container's replaced child stands at its own height (container {H216("fc")})");
    Check(Math.Abs(H216("fd") - H216("fa")) < 0.6,
        $"216: page: the same img in a block container stands at the img's height too in this quirks-mode document (block {H216("fd")} against flex {H216("fa")}; corrected at section 270 -- the pin previously expected the line box's strut descent, which is the standards-mode value for this construction; Chrome 158 in quirks mode sizes the line by its content alone)");
}
else Console.WriteLine("216: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 217: picture selection has one authority (simple-first geometry
    internal static async Task Section217()
    {
// 217: picture selection has one authority (simple-first geometry
// stage, block step 7 item 4; the section 179 recorded divergence).
// Section 179's dimension hints followed the cascade's mirror of
// selection (the media condition and srcset presence); the host's
// file selection additionally weighed the source's type and its
// srcset's candidate validity -- two selectors of one fact. For a
// source the host passes over, the box was sized by that source's
// dimension attributes for an image that never loads: an
// unsupported-type source's 88x31 over the img's own 25x25, a
// no-valid-candidate source's 88x31 over the next source's 60x20.
// Selection now lives in the engine (ImageSelection) with both
// consumers on it: the cascade takes the hints from the source
// SelectSource returns, and the host fetches the URL
// SelectImageUrl returns. Fixture-pinned against Chrome 158
// through the controlled instrument: q1, q2, q4 and q5 below
// diverged before this section (88x31 where Chrome reads the
// fallback's or the next source's pair); q3 is the section 179
// control and read 88x31 throughout. The fetch assertions pin
// the other consumer: the passed-over sources are never
// requested, the selected ones are.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pic217Fetcher = new Pic217Fetcher();
    using var pic217View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pic217Fetcher), pic217Fetcher, networkGrant);
    await pic217View.NavigateAsync(new Uri("http://pic217.test/"));
    for (var i = 0; i < 300 && pic217View.ImageCount < 5; i++) { pic217View.PumpScriptTasks(); await Task.Delay(10); }
    pic217View.Relayout(1280, 800);
    double W217(string id) => double.Parse((string)pic217View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H217(string id) => double.Parse((string)pic217View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W217("q1") - 25) < 0.6 && Math.Abs(H217("q1") - 25) < 0.6,
        $"217: page: an unsupported-type source is passed over for hints too (q1 {W217("q1")}x{H217("q1")}, want the img's 25x25)");
    Check(Math.Abs(W217("q2") - 60) < 0.6 && Math.Abs(H217("q2") - 20) < 0.6,
        $"217: page: a source with no valid candidate yields to the next source (q2 {W217("q2")}x{H217("q2")}, want 60x20)");
    Check(Math.Abs(W217("q3") - 88) < 0.6 && Math.Abs(H217("q3") - 31) < 0.6,
        $"217: page: the section 179 control still takes the selected source's pair (q3 {W217("q3")}x{H217("q3")}, want 88x31)");
    Check(Math.Abs(W217("q4") - 60) < 0.6 && Math.Abs(H217("q4") - 20) < 0.6,
        $"217: page: an unsupported-type source ahead of a valid one does not lend its attributes (q4 {W217("q4")}x{H217("q4")}, want 60x20)");
    Check(Math.Abs(W217("q5") - 25) < 0.6 && Math.Abs(H217("q5") - 25) < 0.6,
        $"217: page: with every source passed over, the img's own pair stands (q5 {W217("q5")}x{H217("q5")}, want 25x25)");
    var requested217 = pic217Fetcher.ImageRequests;
    Check(requested217.Any(u => u.EndsWith("/second.png")) && requested217.Any(u => u.EndsWith("/own.png")) && requested217.Any(u => u.EndsWith("/third.png"))
        && !requested217.Any(u => u.EndsWith("/future.png")) && !requested217.Any(u => u.EndsWith("/bad.png")),
        $"217: the fetch follows the same selection (requested: {string.Join(", ", requested217)})");
}
else Console.WriteLine("217: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 218: ratio-only default sizing (simple-first geometry stage,
    internal static async Task Section218()
    {
// 218: ratio-only default sizing (simple-first geometry stage,
// block step 7 item 3; the K1 remainder). A viewBox-only SVG img
// has an intrinsic ratio and no intrinsic size: the host's
// rasterizer fits it within the default object size (300x150) to
// paint it, and layout took that fitted size as a natural size --
// a bare such img measured 300x135 where Chrome fills the
// containing block's width and derives the height through the
// ratio (1280x575.89 at this viewport; the K1 svg fixture's d2,
// the battery's one divergent case since section 179). The
// intrinsic contract now expresses ratio-only end to end: the
// rasterizer reports it (an SVG root with a viewBox and no
// absolute dimension), the view records it per node, box
// generation carries it on the box, and layout fills the
// containing block's width when neither a CSS size nor a definite
// height governs -- the height then derives through the ratio by
// the existing transfer. The definite-height transfer (r5, the
// section 176 shape), a CSS width (r4), the dimension attributes
// (r3) and a one-absolute-dimension SVG (r7: a real natural size)
// are the controls. The intrinsic (max-content) measure still
// contributes the fitted size for a ratio-only img -- a
// shrink-to-fit context has no containing width to fill at
// measure time; recorded as this item's remainder.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ratio218Fetcher = new Ratio218Fetcher();
    using var ratio218View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ratio218Fetcher), ratio218Fetcher, networkGrant);
    await ratio218View.NavigateAsync(new Uri("http://ratio218.test/"));
    for (var i = 0; i < 300 && ratio218View.ImageCount < 7; i++) { ratio218View.PumpScriptTasks(); await Task.Delay(10); }
    ratio218View.Relayout(1280, 800);
    double W218(string id) => double.Parse((string)ratio218View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H218(string id) => double.Parse((string)ratio218View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W218("r1") - 1280) < 0.6 && Math.Abs(H218("r1") - 576) < 0.6,
        $"218: page: a bare viewBox-only SVG img fills its container's width (r1 {W218("r1")}x{H218("r1")}, want 1280x576)");
    Check(Math.Abs(W218("r2") - 400) < 0.6 && Math.Abs(H218("r2") - 180) < 0.6,
        $"218: page: the fill tracks the container, not the viewport (r2 {W218("r2")}x{H218("r2")}, want 400x180)");
    Check(Math.Abs(W218("r3") - 100) < 0.6 && Math.Abs(H218("r3") - 45) < 0.6,
        $"218: page: dimension attributes still govern a ratio-only image (r3 {W218("r3")}x{H218("r3")}, want 100x45)");
    Check(Math.Abs(W218("r4") - 200) < 0.6 && Math.Abs(H218("r4") - 90) < 0.6,
        $"218: page: a CSS width derives the height through the ratio (r4 {W218("r4")}x{H218("r4")}, want 200x90)");
    Check(Math.Abs(W218("r5") - 86.67) < 0.6 && Math.Abs(H218("r5") - 39) < 0.6,
        $"218: page: a definite height still transfers through the ratio (r5 {W218("r5")}x{H218("r5")}, want 86.67x39)");
    Check(Math.Abs(W218("r6") - 1280) < 0.6 && Math.Abs(H218("r6") - 576) < 0.6,
        $"218: page: a ratio-only img inside an inline wrapper fills the same width (r6 {W218("r6")}x{H218("r6")}, want 1280x576)");
    Check(Math.Abs(W218("r7") - 100) < 0.6 && Math.Abs(H218("r7") - 50) < 0.6,
        $"218: page: an SVG with one absolute dimension has a natural size and does not fill (r7 {W218("r7")}x{H218("r7")}, want 100x50)");
}
else Console.WriteLine("218: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 222: the border-box padding floor (simple-first geometry stage,
    internal static async Task Section222()
    {
// 222: the border-box padding floor (simple-first geometry stage,
// step 9 follow-up A9-1 -- the archives.gov logo). Under
// border-box sizing the specified size names the border box, but
// the content box floors at zero: when padding and border alone
// exceed the specified size, the border box grows to hold them.
// NCT took the specified size as the final border-box size, so
// the logo anchor (display:block; height:0; padding-top:13.1124%
// -- the aspect-ratio image-replacement shape) collapsed to zero
// height and generated no box at all: #logo stood 50 tall against
// Chrome's 112 and the header's dy cascade followed. The floor
// now applies in the specified width and height selections of
// LayoutBoxCore, and the min/max-height clamp re-derives the
// border height from the floored content height, so clamping
// cannot pull the box below the padding sum either. Fixture-
// pinned against Chrome 158 through the controlled instrument:
// the logo replica (a 640 wrapper, #logo at padding
// 25px 20% 25px 15px, the anchor at width:100% of the 473
// content width with padding-top 13.1124% of it = 62.02), the
// px and percentage variants on both axes, the border-sum case,
// the min/max cases, and the content-box / auto-height controls.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var floor222Fetcher = new Floor222Fetcher();
    using var floor222View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), floor222Fetcher), floor222Fetcher, networkGrant);
    await floor222View.NavigateAsync(new Uri("http://floor222.test/"));
    floor222View.Relayout(1280, 800);
    double W222(string id) => double.Parse((string)floor222View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H222(string id) => double.Parse((string)floor222View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W222("a1") - 473) < 0.6 && Math.Abs(H222("a1") - 62.02) < 0.6,
        $"222: page: the logo anchor stands at its padding-top height (a1 {W222("a1")}x{H222("a1")}, want 473x62.02)");
    Check(Math.Abs(H222("logo") - 112.02) < 0.6,
        $"222: page: the logo block wraps the anchor plus its own padding (logo h {H222("logo")}, want 112.02)");
    Check(Math.Abs(H222("a2") - 100) < 0.6,
        $"222: page: a percentage padding-top floors a zero height (a2 h {H222("a2")}, want 100)");
    Check(Math.Abs(H222("a3") - 100) < 0.6,
        $"222: page: the content-box control is unchanged (a3 h {H222("a3")}, want 100)");
    Check(Math.Abs(H222("a4") - 118) < 0.6,
        $"222: page: an auto height keeps its padding and its line (a4 h {H222("a4")}, want 118)");
    Check(Math.Abs(H222("a5") - 50) < 0.6,
        $"222: page: a px padding-top floors a zero height (a5 h {H222("a5")}, want 50)");
    Check(Math.Abs(W222("w1") - 60) < 0.6,
        $"222: page: the floor applies to width too (w1 w {W222("w1")}, want 60)");
    Check(Math.Abs(W222("w2") - 80) < 0.6,
        $"222: page: a specified width under its padding grows to the padding (w2 w {W222("w2")}, want 80)");
    Check(Math.Abs(H222("h1") - 70) < 0.6,
        $"222: page: border joins padding in the floor sum (h1 h {H222("h1")}, want 70)");
    Check(Math.Abs(H222("h2") - 40) < 0.6,
        $"222: page: a height above zero but under its padding stands at the padding (h2 h {H222("h2")}, want 40)");
    Check(Math.Abs(H222("h3") - 40) < 0.6,
        $"222: page: a min-height under the padding sum does not shrink the floored box (h3 h {H222("h3")}, want 40)");
    Check(Math.Abs(H222("h4") - 40) < 0.6,
        $"222: page: a max-height under the padding sum does not shrink the floored box (h4 h {H222("h4")}, want 40)");
}
else Console.WriteLine("222: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 225: a block does not collapse through itself when its in-flow
    internal static async Task Section225()
    {
// 225: a block does not collapse through itself when its in-flow
// content separates its margins (simple-first geometry stage,
// step 9 follow-up S9-1 -- the slashdot article tails). NCT's
// self-collapse test looked only at the box itself (zero height,
// no border or padding on either side), so a footer whose only
// in-flow child is a clearfix ::after collapsed through itself:
// its top margin, bottom margin and the preceding sibling's
// 20px bottom margin merged into one 20px chain, and the
// floated article holding it stood 10px short (Chrome 130 for
// the fixture's floated wrapper, NCT 120), stepping every
// following article up by the same 10. The ::after is a real
// in-flow child -- it carries a line box and a specified
// height -- so the margins are NOT adjoining; an identical
// footer holding only an empty in-flow div still collapses
// through (the div collapses through too), and an ::after with
// empty content does as well. ContentCollapsesThrough now
// walks the in-flow content: a block child must itself
// collapse through on both sides with collapsing content, and
// no text, replaced box, control, forced break or atomic
// inline may appear. Fixture-pinned against Chrome 158 through
// the controlled instrument (the s91o/s91p shapes): w1 130,
// w2 120, w3 130, w4 120, w5 130.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var sc225Fetcher = new SelfCollapse225Fetcher();
    using var sc225View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sc225Fetcher), sc225Fetcher, networkGrant);
    await sc225View.NavigateAsync(new Uri("http://sc225.test/"));
    sc225View.Relayout(1280, 800);
    double H225(string id) => double.Parse((string)sc225View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H225("w1") - 130) < 0.6,
        $"225: page: a clearfix ::after keeps its parent's margins apart (w1 {H225("w1")}, want 130)");
    Check(Math.Abs(H225("w2") - 120) < 0.6,
        $"225: page: an empty in-flow div still lets the parent collapse through (w2 {H225("w2")}, want 120)");
    Check(Math.Abs(H225("w3") - 130) < 0.6,
        $"225: page: floated children plus the ::after -- the slashdot footer shape (w3 {H225("w3")}, want 130)");
    Check(Math.Abs(H225("w4") - 120) < 0.6,
        $"225: page: an ::after with empty content generates no line box and does not separate the margins (w4 {H225("w4")}, want 120)");
    Check(Math.Abs(H225("w5") - 130) < 0.6,
        $"225: page: a zero-height child carrying a line box separates the margins (w5 {H225("w5")}, want 130)");
}
else Console.WriteLine("225: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 227: a run of floated children contributes its sum to the
    internal static async Task Section227()
    {
// 227: a run of floated children contributes its sum to the
// max-content width (simple-first geometry stage, step 9
// follow-up W9-3 -- the Vector footer icons). The intrinsic
// walk took the widest child for every block-level child,
// floated ones included, so a floated list of floated items
// measured 114 (the widest icon plus its margin) against
// Chrome's 224 (both icons and margins on one row), and the
// items then wrapped inside the narrow list, stacking the
// footer icons vertically and displacing the second by a
// full row. Consecutive floats now accumulate into a run
// sum; in-flow non-float content ends the run. Fixture-
// pinned against Chrome 158 through the controlled
// instrument: the two-icon list stands 224 x 56 with both
// items on one row; a three-icon list stands 174 x 20.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var float227Fetcher = new FloatRun227Fetcher();
    using var float227View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), float227Fetcher), float227Fetcher, networkGrant);
    await float227View.NavigateAsync(new Uri("http://float227.test/"));
    float227View.Relayout(1280, 800);
    string R227(string id) => (string)float227View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width) + '/' + String(document.getElementById('{id}').getBoundingClientRect().height)");
    double Y227(string id) => double.Parse((string)float227View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    Check(R227("icons") == "224/56" && Math.Abs(Y227("ia") - Y227("ib")) < 0.6,
        $"227: page: a floated list of floated items measures the row sum (icons {R227("icons")}, want 224/56, items on one row)");
    Check(R227("icons2") == "174/20",
        $"227: page: three floated items sum the same way (icons2 {R227("icons2")}, want 174/20)");
}
else Console.WriteLine("227: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 229: an inline-level absolutely positioned box after an
    internal static async Task Section229()
    {
// 229: an inline-level absolutely positioned box after an
// inline run takes its static position at the run's last
// line end (simple-first geometry stage, step 9 follow-up
// S9-2 -- the Slashdot byline). The block loop registered
// every positioned child at the block cursor -- the next
// line's start -- so a byline span that Chrome continues on
// the current line (at the preceding text's end, one line
// up and 169px right in the fixture) sat a full line lower
// at the content edge. The loop now remembers the last
// run's end point and line top; an inline-level positioned
// child that fits on that line registers there. Fixture-
// pinned against Chrome 158 through the controlled
// instrument: b1 continues the line; the after-a-block and
// first-child cases keep the block-cursor position.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var abs229Fetcher = new AbsStatic229Fetcher();
    using var abs229View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), abs229Fetcher), abs229Fetcher, networkGrant);
    await abs229View.NavigateAsync(new Uri("http://abs229.test/"));
    abs229View.Relayout(1280, 800);
    double X229(string id) => double.Parse((string)abs229View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y229(string id) => double.Parse((string)abs229View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(X229("b1") - 189.38) < 0.6 && Math.Abs(Y229("b1") - 5) < 0.6,
        $"229: page: a positioned inline box continues the line it follows (b1 {X229("b1")} / {Y229("b1")}, want 189.38 / 5)");
    Check(Math.Abs(X229("b2") - 20) < 0.6 && Math.Abs(Y229("b2") - 67.41) < 0.6,
        $"229: page: after a block sibling the block-cursor position stands (b2 {X229("b2")} / {Y229("b2")}, want 20 / 67.41)");
    Check(Math.Abs(X229("b3") - 20) < 0.6 && Math.Abs(Y229("b3") - 77.41) < 0.6,
        $"229: page: a positioned first child keeps the content origin (b3 {X229("b3")} / {Y229("b3")}, want 20 / 77.41)");
}
else Console.WriteLine("229: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 231: an out-of-flow child never promotes its inline
    internal static async Task Section231()
    {
// 231: an out-of-flow child never promotes its inline
// parent, and a positioned element nested inside inline
// content registers with its in-flow static position
// (simple-first geometry stage, step 9 residue S9-3 --
// the Slashdot comment-count badge). Box generation
// promoted any inline element holding a block-level child
// to a block container; an absolutely positioned
// display:block child blockifies, so Slashdot's .cmntcnt
// span became a full-line block and the story link dropped
// a line, where Chrome keeps the span at its text width.
// The promotion now fires only for in-flow block-level
// children. The companion gap: Collect had no positioned
// handling at all, so once the parent stayed inline the
// badge vanished -- Collect now leaves a zero-size marker
// for an abspos/fixed element inside a run and registers
// it, once lines are final, at the marker's line position;
// a position:relative inline element collects its
// positioned descendants into its own scope, resolved
// against its union box (the .cmntcnt containing-block
// case). Fixture-pinned against Chrome 158 through the
// controlled instrument: the span reads 25.51 wide, the
// link stays on line 1, the ICB badge sits at (11, 797),
// and the relative span's badge at (+11, +14) inside it.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var bi231Fetcher = new BlockInInline231Fetcher();
    using var bi231View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), bi231Fetcher), bi231Fetcher, networkGrant);
    await bi231View.NavigateAsync(new Uri("http://bi231.test/"));
    bi231View.Relayout(1280, 800);
    double X231(string id) => double.Parse((string)bi231View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y231(string id) => double.Parse((string)bi231View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double W231(string id) => double.Parse((string)bi231View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W231("sp1") - 25.51) < 0.6,
        $"231: page: the span wrapping an abspos block child keeps its text width (sp1 {W231("sp1")}, want 25.51)");
    Check(Math.Abs(Y231("a1") - Y231("sp1")) < 0.6,
        $"231: page: the following link stays on the first line (a1 dy vs span {Y231("a1") - Y231("sp1")}, want 0)");
    Check(Math.Abs(X231("sl1") - 11) < 0.6 && Math.Abs(Y231("sl1") - 797) < 0.6,
        $"231: page: the badge resolves against the initial containing block (sl1 {X231("sl1")} / {Y231("sl1")}, want 11 / 797)");
    Check(Math.Abs(W231("sp2") - 25.51) < 0.6,
        $"231: page: the relative span stays at its text width (sp2 {W231("sp2")}, want 25.51)");
    Check(Math.Abs(X231("sl2") - X231("sp2") - 11) < 0.6 && Math.Abs(Y231("sl2") - Y231("sp2") - 14) < 0.6,
        $"231: page: the badge resolves against its relative inline ancestor (sl2 rel {X231("sl2") - X231("sp2")} / {Y231("sl2") - Y231("sp2")}, want 11 / 14)");
}
else Console.WriteLine("231: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // Section 234: positioned descendants of an inline-block (or a float
    internal static async Task Section234()
    {
// Section 234: positioned descendants of an inline-block (or a float
// inside a run) are registered from the item's local layout; the
// registration rides the item's placement translation into the shared
// scope. Without it, a positioned box inside an inline-block resolved
// at its local coordinates near the page corner (the Slashdot sr-only
// labels inside icon anchors inside inline-block list items).
// Chrome-pinned (simple-first geometry stage, step 9 residue S9-4
// completion). One remainder: a static position after a trailing
// collapsible space keeps the space's advance (4.79 here, inside the
// foundation band); Chrome trims it.
// ---------------------------------------------------------------------
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ib234Fetcher = new InlineBlockPos234Fetcher();
    using var ib234View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ib234Fetcher), ib234Fetcher, networkGrant);
    await ib234View.NavigateAsync(new Uri("http://ib234.test/"));
    ib234View.Relayout(1280, 800);
    double X234(string id) => double.Parse((string)ib234View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y234(string id) => double.Parse((string)ib234View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(X234("s1") - 20) < 0.6 && Math.Abs(Y234("s1")) < 0.6,
        $"234: page: a positioned span after an icon inside an inline-block item sits at its in-flow point (s1 {X234("s1")},{Y234("s1")}, want 20,0)");
    Check(Math.Abs(X234("s2") - 20) < 0.6 && Math.Abs(Y234("s2") - 20) < 0.6,
        $"234: page: a positioned span alone inside an inline-block item sits at its in-flow point (s2 {X234("s2")},{Y234("s2")}, want 20,20)");
    Check(Math.Abs(Y234("s3") - 5) < 0.6 && Math.Abs(X234("s3") - 49.34) < 5,
        $"234: page: a positioned span after text inside an inline-block item sits on its line (s3 {X234("s3")},{Y234("s3")}, want ~49.34,5)");
}
else Console.WriteLine("234: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 253: the gov.uk skip link (Group B correction block, census item
    internal static async Task Section253()
    {
// 253: the gov.uk skip link (Group B correction block, census item
// R10). GOV.UK Frontend hides its skip link until focus with
// .govuk-skip-link:not(:active):not(:focus):not(.\:focus) -- the
// third :not() argument is a class selector whose name contains an
// escaped colon. Before section 252 the stylesheet parse failed on
// that selector, the whole visually-hidden rule dropped, and the
// link boxed at 1280x40 in flow where Chrome reads 1x1 (the census
// R10 box). The construction is pinned here in its exact live form
// (all declarations !important, clip + clip-path) beside the plain
// visually-hidden forms: the link reads 1x1 at the origin and the
// following block starts at y 0.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var skip253Fetcher = new Skip253Fetcher();
    using var skip253View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), skip253Fetcher), skip253Fetcher, networkGrant);
    await skip253View.NavigateAsync(new Uri("http://skip253.test/"));
    skip253View.Relayout(1280, 800);
    double SX253(string id) => double.Parse((string)skip253View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double SY253(string id) => double.Parse((string)skip253View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double SW253(string id) => double.Parse((string)skip253View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double SH253(string id) => double.Parse((string)skip253View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(SW253("skip") - 1) < 0.6 && Math.Abs(SH253("skip") - 1) < 0.6,
        $"253: the gov.uk skip-link shape -- :not(.\\:focus) keeps the hidden rule alive (skip {SW253("skip")}x{SH253("skip")}, want 1x1)");
    Check(Math.Abs(SY253("after")) < 0.6 && Math.Abs(SX253("after")) < 0.6,
        $"253: the hidden link takes no flow room (after y {SY253("after")}, want 0)");
    Console.WriteLine("skip link checks passed");
}
else Console.WriteLine("253: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 254: scrollbar-gutter (Group B correction block, census item R5).
    internal static async Task Section254()
    {
// 254: scrollbar-gutter (Group B correction block, census item R5).
// The census found Chrome laying MDN and NASA out at 1265 inside a
// 1280 viewport both dumps reported as 1280. Fixtures settled the
// model: plain overflow reserves nothing in the reference Chrome
// and overflow-y:scroll reserves nothing, but
// html { scrollbar-gutter: stable } reserves the classic
// scrollbar's 15px inside the initial containing block -- a
// width:100% block reads 1265, while 100vw still reads 1280 and
// media queries still evaluate at 1280 (a (min-width:1270px) rule
// applies). DocumentLayout now narrows only the root's layout
// call when the root's computed scrollbar-gutter is stable
// (both-edges reserves both sides); the engine's viewport for
// unit resolution and the cascade's media context are untouched.
// A page without the property is the control: full width.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var gut254Fetcher = new Gut254Fetcher();
    using var gut254View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gut254Fetcher), gut254Fetcher, networkGrant);
    await gut254View.NavigateAsync(new Uri("http://gut254.test/"));
    gut254View.Relayout(1280, 800);
    double GW254(string id) => double.Parse((string)gut254View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(GW254("full") - 1265) < 0.6,
        $"254: scrollbar-gutter: stable narrows the layout basis (full {GW254("full")}, want 1265)");
    Check(Math.Abs(GW254("vw") - 1280) < 0.6,
        $"254: vw units keep the full viewport (vw {GW254("vw")}, want 1280)");
    Check(Math.Abs(GW254("mq") - 111) < 0.6,
        $"254: media queries keep the full viewport (mq {GW254("mq")}, want 111)");
    await gut254View.NavigateAsync(new Uri("http://gut254.test/plain"));
    gut254View.Relayout(1280, 800);
    Check(Math.Abs(GW254("full") - 1280) < 0.6,
        $"254: without the property nothing is reserved (control full {GW254("full")}, want 1280)");
    Console.WriteLine("scrollbar gutter checks passed");
}
else Console.WriteLine("254: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 256: in-flow block-in-inline splitting (CSS 2.1 section 9.2.1.1;
    internal static async Task Section256()
    {
// 256: in-flow block-in-inline splitting (CSS 2.1 section 9.2.1.1;
// Group A closure item 1.3, the section 231 remainder). Section 231
// stopped an inline element from being promoted to a block container
// by OUT-OF-FLOW children; an IN-FLOW block-level child still took
// the promotion path, stacking the span as its own block (the s93k
// fixture read five lines against Chrome's three). Box generation
// now splits the inline around its in-flow block-level descendants:
// one inline piece box per segment, the block children hoisted as
// siblings in the parent container, each hoisted block carrying its
// split ancestors so its fragment folds into the ancestors' reported
// unions (a browser's rect for the broken inline spans its pieces
// AND the block between them). Horizontal edges apply only at the
// true start and end pieces (box-decoration-break: slice); a
// relative split inline shifts its pieces and its hoisted block
// alike, and the inline union's vertical extent rides the same
// offset (a gap that also affected unsplit relative inlines).
// Fixture-pinned against Chrome 158 through the controlled
// instrument: the s93k case, multiple blocks, nested split inlines,
// the border/padding case, empty before/after parts, the relative
// case and the shrink-to-fit (inline-block) case all read exact.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var si256Fetcher = new SplitInline256Fetcher();
    using var si256View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), si256Fetcher), si256Fetcher, networkGrant);
    await si256View.NavigateAsync(new Uri("http://split256.test/"));
    si256View.Relayout(1280, 800);
    double X256(string id) => double.Parse((string)si256View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y256(string id) => double.Parse((string)si256View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double W256(string id) => double.Parse((string)si256View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H256(string id) => double.Parse((string)si256View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H256("kw") - 60) < 0.6 && Math.Abs(W256("ksp") - 300) < 0.6 && Math.Abs(H256("ksp") - 57) < 0.6 && Math.Abs(Y256("ksp") - Y256("kw") - 1) < 0.6,
        $"256: the s93k inline splits around its block: three lines, the span's union spans the block (kw h {H256("kw")}, ksp {W256("ksp")}x{H256("ksp")} dy {Y256("ksp") - Y256("kw")}, want 60 / 300x57 / 1)");
    Check(Math.Abs(Y256("kbl") - Y256("kw") - 20) < 0.6 && Math.Abs(X256("klk") - 20.45) < 0.6 && Math.Abs(Y256("klk") - Y256("kw") - 41) < 0.6,
        $"256: the block sits on its own line and the trailing text joins the last piece's line (kbl dy {Y256("kbl") - Y256("kw")}, klk {X256("klk")} / dy {Y256("klk") - Y256("kw")}, want 20 / 20.45 / 41)");
    Check(Math.Abs(H256("msp") - 97) < 0.6 && Math.Abs(Y256("mb1") - Y256("mw") - 20) < 0.6 && Math.Abs(Y256("mb2") - Y256("mw") - 60) < 0.6,
        $"256: multiple blocks split the inline into three pieces (msp h {H256("msp")}, mb1 dy {Y256("mb1") - Y256("mw")}, mb2 dy {Y256("mb2") - Y256("mw")}, want 97 / 20 / 60)");
    Check(Math.Abs(H256("nout") - 57) < 0.6 && Math.Abs(H256("nin") - 57) < 0.6 && Math.Abs(Y256("nbl") - Y256("nw") - 20) < 0.6,
        $"256: nested split inlines both report the union over the shared block (nout h {H256("nout")}, nin h {H256("nin")}, nbl dy {Y256("nbl") - Y256("nw")}, want 57 / 57 / 20)");
    Check(Math.Abs(Y256("psp") - Y256("pw") + 2) < 0.6 && Math.Abs(H256("psp") - 63) < 0.6 && Math.Abs(W256("psp") - 300) < 0.6 && Math.Abs(Y256("pbl") - Y256("pw") - 20) < 0.6,
        $"256: a bordered, padded inline splits with its edges at the true start and end only (psp dy {Y256("psp") - Y256("pw")} h {H256("psp")} w {W256("psp")}, pbl dy {Y256("pbl") - Y256("pw")}, want -2 / 63 / 300 / 20)");
    Check(Math.Abs(H256("es1") - 38) < 0.6 && Math.Abs(Y256("eb1") - Y256("ew1")) < 0.6,
        $"256: an inline starting with its block has no first piece; the union starts at the block (es1 h {H256("es1")}, eb1 dy {Y256("eb1") - Y256("ew1")}, want 38 / 0)");
    Check(Math.Abs(Y256("es2") - Y256("ew2") - 1) < 0.6 && Math.Abs(H256("es2") - 39) < 0.6,
        $"256: an inline ending with its block has no last piece (es2 dy {Y256("es2") - Y256("ew2")} h {H256("es2")}, want 1 / 39)");
    Check(Math.Abs(H256("es3") - 20) < 0.6 && Math.Abs(Y256("es3") - Y256("eb3")) < 0.6 && Math.Abs(H256("eb3") - 20) < 0.6,
        $"256: an inline holding only a block reports the block's box (es3 h {H256("es3")}, eb3 h {H256("eb3")}, want 20 / 20)");
    Check(Math.Abs(X256("rsp") - X256("rw") - 7) < 0.6 && Math.Abs(Y256("rsp") - Y256("rw") - 5) < 0.6 && Math.Abs(H256("rsp") - 57) < 0.6
        && Math.Abs(X256("rbl") - X256("rw") - 7) < 0.6 && Math.Abs(Y256("rbl") - Y256("rw") - 24) < 0.6,
        $"256: a relative split inline shifts its pieces and its hoisted block alike (rsp d {X256("rsp") - X256("rw")},{Y256("rsp") - Y256("rw")} h {H256("rsp")}, rbl d {X256("rbl") - X256("rw")},{Y256("rbl") - Y256("rw")}, want 7,5 / 57 / 7,24)");
    Check(Math.Abs(W256("sib") - 120) < 0.6 && Math.Abs(H256("sib") - 60) < 0.6 && Math.Abs(H256("ssp") - 57) < 0.6 && Math.Abs(W256("sbl") - 120) < 0.6,
        $"256: inside a shrink-to-fit parent the block sizes the parent, not the pieces (sib {W256("sib")}x{H256("sib")}, ssp h {H256("ssp")}, sbl w {W256("sbl")}, want 120x60 / 57 / 120)");
}
else Console.WriteLine("256: skipped (no Lexbor/JSC)");
    }

    // 259: the S9-4 remainders (Group A closure item 1.5), measured
    internal static async Task Section259()
    {
// 259: the S9-4 remainders (Group A closure item 1.5), measured
// against Chrome 158. Three mechanisms. (a) text-indent: the
// hanging and each-line keywords parse, and the indent is a
// per-line rule at the inline-start edge -- the first-line set
// (first line, plus after-break lines under each-line), inverted
// under hanging -- applied by the breakers and the align pass
// alike, from the right in an RTL paragraph; a percentage
// resolves against the block's own content width (Chrome's
// reading too: 25% of a 200px block inside a 400px container
// indents 50). Lines after a forced break in an earlier run of
// the same block keep the rule through the block loop's line
// base. (b) A clearing <br> re-breaks the following line at the
// cleared width inside the breaker (its space is queried below
// the floats), instead of breaking at the float-narrowed width
// and shifting; and a positioned registration reads its line's
// finally-placed top (strut growth and clearance included) on
// both registration paths -- in LayoutRun through the per-line
// shift table, in the block loop through the raw line record,
// and, when the preceding run ends at the break itself, through
// the following-line continuation (the next line's start point
// at its own top). (c) A positioned box whose line ends at its
// marker loses the trailing collapsible space's advance (the
// space hangs at the line end; when in-flow content follows on
// the line the space is interior and stays), and a run of pure
// collapsible content between two positioned siblings no longer
// resets the block loop's continuation point.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s259Fetcher = new S94Remainders259Fetcher();
    Dictionary<string, double[]> m259;
    {
        using var view259 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s259Fetcher), s259Fetcher, networkGrant);
        await view259.NavigateAsync(new Uri("http://s259.test/"));
        view259.Relayout(1280, 800);
        var json = (string)view259.Evaluate("(()=>{const ids=[\"zh\",\"zh1\",\"zh8\",\"ze\",\"ze1\",\"zb1\",\"zb6\",\"zx\",\"zx1\",\"zy1\",\"zy8\",\"zi\",\"zw1\",\"zr\",\"zq12\",\"zc\",\"zt9\",\"zp\",\"zc2\",\"zmk\",\"zc3\",\"zp2m\",\"znext\",\"zul\",\"zs3\",\"zd2\",\"zs5\",\"zs6\",\"zul2\",\"znt\"];const o={};for(const id of ids){const e=document.getElementById(id);if(!e){o[id]=null;continue;}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}return JSON.stringify(o)})()");
        m259 = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            m259[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
    }
    double RX(string id, string block) => m259[id][0] - m259[block][0];
    double RY(string id, string block) => m259[id][1] - m259[block][1];
    Check(Math.Abs(RX("zh1", "zh")) < 0.6 && Math.Abs(RX("zh8", "zh") - 50) < 0.6,
        $"259: text-indent hanging leaves the first line and indents the rest (line1 dx {RX("zh1", "zh")}, line2 dx {RX("zh8", "zh")}, want 0 / 50)");
    Check(Math.Abs(RX("ze1", "ze") - 50) < 0.6 && Math.Abs(RX("zb1", "ze") - 50) < 0.6 && Math.Abs(RX("zb6", "ze")) < 0.6,
        $"259: each-line indents the first line and the after-break line but not a wrapped line (dx {RX("ze1", "ze")} / {RX("zb1", "ze")} / {RX("zb6", "ze")}, want 50 / 50 / 0)");
    Check(Math.Abs(RX("zx1", "zx")) < 0.6 && Math.Abs(RX("zy1", "zx")) < 0.6 && Math.Abs(RX("zy8", "zx") - 50) < 0.6,
        $"259: hanging each-line inverts the set: first and after-break lines flush, wrapped lines indented (dx {RX("zx1", "zx")} / {RX("zy1", "zx")} / {RX("zy8", "zx")}, want 0 / 0 / 50)");
    Check(Math.Abs(RX("zw1", "zi") - 50) < 0.6,
        $"259: a percentage text-indent resolves against the block's own content width (dx {RX("zw1", "zi")}, want 50)");
    Check(Math.Abs(m259["zr"][0] + m259["zr"][2] - m259["zq12"][0] - m259["zq12"][2] - 50) < 0.6,
        $"259: an RTL hanging indent insets the non-first line from the right (inset {m259["zr"][0] + m259["zr"][2] - m259["zq12"][0] - m259["zq12"][2]}, want 50)");
    Check(Math.Abs(RX("zt9", "zc") - 333.61) < 0.6 && Math.Abs(RY("zt9", "zc") - 321) < 0.6 && Math.Abs(m259["zp"][3] - 380) < 0.6,
        $"259: lines after a clearing break re-break at the cleared width (word dx {RX("zt9", "zc")}, dy {RY("zt9", "zc")}, paragraph h {m259["zp"][3]}, want 333.61 / 321 / 380)");
    Check(Math.Abs(RX("zmk", "zc2")) < 0.6 && Math.Abs(RY("zmk", "zc2") - 120) < 0.6,
        $"259: a positioned box right after a clearing break registers at the cleared line's start (dx {RX("zmk", "zc2")}, dy {RY("zmk", "zc2")}, want 0 / 120)");
    Check(Math.Abs(RX("zp2m", "zc3") - 32.91) < 0.6 && Math.Abs(m259["zp2m"][1] - m259["znext"][1] + 1) < 0.6,
        $"259: a registration after a strut-grown line tops at the line box, one half-leading above its word (dx {RX("zp2m", "zc3")}, word-relative dy {m259["zp2m"][1] - m259["znext"][1]}, want 32.91 / -1)");
    Check(Math.Abs(RX("zs3", "zul") - 29.34) < 0.6,
        $"259: a trailing collapsible space before a positioned box is trimmed from its static x (dx {RX("zs3", "zul")}, want 29.34)");
    Check(Math.Abs(RX("zs5", "zd2") - 29.34) < 0.6 && Math.Abs(RX("zs6", "zd2") - 29.34) < 0.6 && Math.Abs(m259["zs6"][1] - m259["zs5"][1]) < 0.6,
        $"259: a space-only run between positioned siblings keeps the continuation (dx {RX("zs5", "zd2")} / {RX("zs6", "zd2")}, dy apart {m259["zs6"][1] - m259["zs5"][1]}, want 29.34 / 29.34 / 0)");
    Check(Math.Abs(RX("znt", "zul2") - 33.8) < 0.6,
        $"259: a space before a positioned box with content after it on the line is interior and stays (dx {RX("znt", "zul2")}, want 33.8)");
}
else Console.WriteLine("259: skipped (no Lexbor/JSC)");
    }

    // 260: the block-level run-split family (isolated by the section
    internal static async Task Section260()
    {
// 260: the block-level run-split family (isolated by the section
// 259 tranche as its observation (1); Group A closure item 1.1's
// companion). A positioned child of a block container joins the
// run it sits in, whatever its own display kind: the block loop
// breaks the run for it only when nothing has been gathered yet
// (the section 229 path seats those). Inside the run the marker
// item carries the static position, and the line's trailing-space
// rule treats a following break item as no content (the space
// before a marker whose line ends at a <br> still trims), while
// white-space collapsing looks past the marker (a space on each
// side of it collapses to one). Before: the text after the marker
// started a new line (block 40 tall where Chrome measures 20),
// the mirror marker sat at 29.34 where Chrome measures 33.80,
// and the two-space case kept both advances (49.81 for 45.38).
// All values measured against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s260Fetcher = new RunSplit260Fetcher();
    Dictionary<string, double[]> m260;
    {
        using var view260 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s260Fetcher), s260Fetcher, networkGrant);
        await view260.NavigateAsync(new Uri("http://s260.test/"));
        view260.Relayout(1280, 800);
        var json = (string)view260.Evaluate("(()=>{const ids=[\"ra\",\"ram\",\"ra2\",\"rb\",\"rbm\",\"rb2\",\"rc\",\"rcm\",\"rd\",\"rdm\",\"re\",\"rem\",\"rf\",\"rfm\",\"rg\",\"rgm\",\"rh\",\"rh2\",\"rj\",\"rj3\",\"rk\",\"rk2\"];const o={};for(const id of ids){const e=document.getElementById(id);if(!e){o[id]=null;continue;}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}return JSON.stringify(o)})()");
        m260 = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            m260[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
    }
    double RX260(string id, string block) => m260[id][0] - m260[block][0];
    double RY260(string id, string block) => m260[id][1] - m260[block][1];
    Check(Math.Abs(m260["ra"][3] - 20) < 0.6 && Math.Abs(RX260("ram", "ra") - 45.38) < 0.6 && Math.Abs(RX260("ra2", "ra") - 45.38) < 0.6,
        $"260: text after a positioned child continues on its line (block h {m260["ra"][3]}, marker dx {RX260("ram", "ra")}, text dx {RX260("ra2", "ra")}, want 20 / 45.38 / 45.38)");
    Check(Math.Abs(m260["rb"][3] - 40) < 0.6 && Math.Abs(RX260("rbm", "rb") - 40.92) < 0.6 && Math.Abs(RY260("rb2", "rb") - 21) < 0.6,
        $"260: a break after the marker adds no phantom line and the space before the marker still trims (block h {m260["rb"][3]}, marker dx {RX260("rbm", "rb")}, line-2 dy {RY260("rb2", "rb")}, want 40 / 40.92 / 21)");
    Check(Math.Abs(m260["rc"][3] - 20) < 0.6 && Math.Abs(RX260("rcm", "rc") - 33.8) < 0.6,
        $"260: a space before a marker whose following text is in the same run is interior and stays (block h {m260["rc"][3]}, marker dx {RX260("rcm", "rc")}, want 20 / 33.8)");
    Check(Math.Abs(m260["rd"][3] - 20) < 0.6 && Math.Abs(RX260("rdm", "rd") - 45.38) < 0.6,
        $"260: a display:block positioned child routes through the run too (block h {m260["rd"][3]}, marker dx {RX260("rdm", "rd")}, want 20 / 45.38)");
    Check(Math.Abs(RX260("rh2", "rh") - 45.38) < 0.6 && Math.Abs(RX260("rj3", "rj") - 45.38) < 0.6,
        $"260: a space on each side of a marker (or two) collapses to one advance (dx {RX260("rh2", "rh")} / {RX260("rj3", "rj")}, want 45.38 / 45.38)");
    Check(Math.Abs(RX260("rk2", "rk")) < 0.6 && Math.Abs(RX260("rem", "re")) < 0.6 && Math.Abs(RX260("rfm", "rf") - 85.39) < 0.6 && Math.Abs(RX260("rgm", "rg") - 40.92) < 0.6,
        $"260: leading and trailing markers keep their static places (dx {RX260("rk2", "rk")} / {RX260("rem", "re")} / {RX260("rfm", "rf")} / {RX260("rgm", "rg")}, want 0 / 0 / 85.39 / 40.92)");
}
else Console.WriteLine("260: skipped (no Lexbor/JSC)");
    }

    // 264: the Slashdot residue (Group A item 1.7, register LC-19 /
    internal static async Task Section264()
    {
// 264: the Slashdot residue (Group A item 1.7, register LC-19 /
// LC-21 / LED-67), measured against Chrome 158. Four mechanisms.
// (a) Float avoidance uses the line box's real height floor: a line
// whose items are all shorter than the block strut (the extreme
// case is a zero-height inline edge item -- the footer nav whose
// inline ul of floated items leaves only its end edge in the line)
// still occupies a strut-tall line box, so the band and interval
// queries now take the strut height as their minimum; before, the
// edge-only line queried with height 0, no float intruded, and the
// nav sat at the container's left edge (x 0 for 200, the live
// #fhft nav at dx -623). (b) A line whose items are all hidden
// controls makes no line box at all: the align pass already
// withheld the strut from such a void line but still applied the
// specified line-height floor, so two display:none inputs before a
// form's first label left a phantom line one line-height tall
// under an inherited line-height factor (the live poll form,
// +19.5); the floor is void-exempt now. (c) Hidden controls are
// transparent to white-space collapsing, like positioned markers:
// a space whose only predecessors are hidden items is line-leading
// and trims instead of riding a hidden item as hang and pushing
// the first real item off the line edge (+3.2 on the arm below),
// and a space after a hidden item collapses against the last real
// fragment's hang. (d) iframe.width / height are DOMString
// reflections of the content attributes: an IDL-sized iframe (the
// live body iframe, set to 1x1 by script) stayed at the 300x150
// default when the assignment only wrote an own property on the
// JS wrapper; and the UA sheet now carries Chrome's default 2px
// inset iframe border (an unstyled 10x10 iframe measures 14x14,
// border:0 removes it exactly).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s264Fetcher = new SlashdotResidue264Fetcher();
    async Task<Dictionary<string, double[]>> M264(string[] ids)
    {
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s264Fetcher), s264Fetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://s264.test/"));
        view.Relayout(1280, 800);
        var idList = string.Join(",", ids.Select(id => $"\"{id}\""));
        var json = (string)view.Evaluate($"(()=>{{const ids=[{idList}];const o={{}};for(const id of ids){{const e=document.getElementById(id);if(!e){{o[id]=null;continue;}}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}}const f=document.getElementById('idl');o['idlprop']=[f&&f.width==='1'&&f.getAttribute('width')==='1'&&f.height==='1'?1:0,0,0,0];return JSON.stringify(o)}})()");
        var result = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            result[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
        return result;
    }
    var m264 = await M264(["fnav", "pf", "pl1", "pl2", "w50", "ib50", "iat", "ib0", "idl", "idlprop"]);
    Check(Math.Abs(m264["fnav"][0] - 200) < 0.6 && Math.Abs(m264["fnav"][2] - 16) < 0.6,
        $"264: the edge-only inline nav avoids the float by its strut-tall line box (nav x {m264["fnav"][0]}, w {m264["fnav"][2]}, want 200 / 16)");
    Check(Math.Abs(m264["pf"][3] - 74.9) < 0.6 && Math.Abs(m264["pl1"][1] - m264["pf"][1] - 10.5) < 0.6 && Math.Abs(m264["pl2"][1] - m264["pf"][1] - 42.7) < 0.6,
        $"264: no phantom line from the hidden inputs under an inherited line-height factor (form h {m264["pf"][3]}, label offsets {m264["pl1"][1] - m264["pf"][1]} / {m264["pl2"][1] - m264["pf"][1]}, want 74.9 / 10.5 / 42.7)");
    Check(Math.Abs(m264["ib50"][0] - m264["w50"][0]) < 0.6,
        $"264: a space after a hidden input is line-leading and trims (span dx {m264["ib50"][0] - m264["w50"][0]}, want 0)");
    Check(Math.Abs(m264["iat"][2] - 14) < 0.6 && Math.Abs(m264["iat"][3] - 14) < 0.6 && Math.Abs(m264["ib0"][2] - 1) < 0.6 && Math.Abs(m264["ib0"][3] - 1) < 0.6,
        $"264: an unstyled iframe carries the default 2px inset border and border:0 removes it (iat {m264["iat"][2]} x {m264["iat"][3]}, ib0 {m264["ib0"][2]} x {m264["ib0"][3]}, want 14 x 14 / 1 x 1)");
    Check(Math.Abs(m264["idl"][2] - 5) < 0.6 && Math.Abs(m264["idl"][3] - 5) < 0.6 && m264["idlprop"][0] == 1,
        $"264: iframe.width / height IDL assignment reflects into the content attribute and sizes the box (idl {m264["idl"][2]} x {m264["idl"][3]}, reflection read-back {m264["idlprop"][0]}, want 5 x 5 / 1)");
}
else Console.WriteLine("264: skipped (no Lexbor/JSC)");
// ---------------------------------------------------------------------
    }

    // 267: the Gutenberg long-tail mechanisms (Group A item 1.6, register
    internal static async Task Section267()
    {
// 267: the Gutenberg long-tail mechanisms (Group A item 1.6, register
// LED-66). Five engine mechanisms, each reduced from the live page to a
// fixture and measured against Chrome for Testing 158 through the
// layout-compare instrument before the fix (the tranche record names
// the fixture files): (1) a text run laid out as a flex or grid item
// was sized at the font's natural line height -- the flex/grid child
// layout never received the container's effective line-height, so the
// used line-height never reached the run (Chrome: the line box is the
// used line-height, in flex and block flow alike); (2) flex-basis was
// taken as a border-box size under both box-sizing values (Chrome: a
// content-box basis names the content box); (3) a hidden control
// (input type=hidden, kept as a zero box for form enumeration) acted
// as a content boundary in intrinsic measurement, un-trimming the
// collapsible spaces around it (Chrome: it is display:none content
// and contributes nothing); (4) an absolutely positioned box's
// shrink-to-fit available width ignored its own offsets (Chrome:
// CSS 2.1 10.3.7's available width is the containing block minus the
// offsets, so a large negative left gives the box its full preferred
// width); (5) a flex container reported no baseline, so an
// inline-block wrapping one aligned on its bottom margin edge and
// the line box grew by the strut's below-baseline extent (Chrome:
// the baseline is the last flex item's last line box baseline).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s267Fetcher = new G267Fetcher();
    async Task<Dictionary<string, double[]>> M267(string[] ids)
    {
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s267Fetcher), s267Fetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://g267.test/"));
        view.Relayout(1280, 1600);
        var idList = string.Join(",", ids.Select(id => $"\"{id}\""));
        var json = (string)view.Evaluate($"(()=>{{const ids=[{idList}];const o={{}};for(const id of ids){{const e=document.getElementById(id);if(!e){{o[id]=null;continue;}}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}}return JSON.stringify(o)}})()");
        var result = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            result[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
        return result;
    }
    var m267 = await M267(["f1a", "f1b", "f1c", "f1d", "f1e", "f1f", "f1g", "f1h", "f3a", "f3b", "f3c", "f3d", "f4a", "f4b", "f4c", "f5a", "f5a2", "f5b", "f5b2", "f5c", "f6a", "f6b", "f6c", "f7a", "f7a2", "f7b", "f7b2", "f7c", "f7c2"]);
    bool Near267(double v, double want) => Math.Abs(v - want) < 0.6;
    Check(Near267(m267["f1a"][3], 74),
        $"267: a flex container's text run sizes its line by the used line-height (f1a h {m267["f1a"][3]}, want 74 = 20px at line-height 1.6 plus 42 of padding and border; before the fix the run stood at the font's natural height)");
    Check(Near267(m267["f1b"][3], 62) && Near267(m267["f1c"][3], 82),
        $"267: the flex run's height tracks line-height 1.0 and 2.0 exactly (f1b h {m267["f1b"][3]} want 62, f1c h {m267["f1c"][3]} want 82)");
    Check(Near267(m267["f1d"][3], 74),
        $"267: the block-flow control reads the same 74 -- the fix threads the value flex and grid were missing, block flow is untouched (f1d h {m267["f1d"][3]})");
    Check(Near267(m267["f1e"][3], 74),
        $"267: a line-height inherited from an ancestor reaches a flex container's run (f1e h {m267["f1e"][3]}, want 74)");
    Check(Near267(m267["f1f"][3], 32),
        $"267: a grid container's run item sizes by the used line-height too (f1f h {m267["f1f"][3]}, want 32)");
    Check(Near267(m267["f1g"][3], 64),
        $"267: a column flex container measures its run item by the used line-height (f1g h {m267["f1g"][3]}, want 64 = two 32px lines)");
    Check(Near267(m267["f1h"][3], 74),
        $"267: a flex line takes the taller of the replaced item and the text line at its used line-height (f1h h {m267["f1h"][3]}, want 74)");
    Check(Near267(m267["f3a"][2], 322) && Near267(m267["f3b"][2], 280),
        $"267: flex-basis names the content box under content-box sizing and the border box under border-box (f3a w {m267["f3a"][2]} want 322, f3b w {m267["f3b"][2]} want 280)");
    Check(Near267(m267["f3c"][3], 122) && Near267(m267["f3d"][3], 100),
        $"267: the same basis rule on the column axis (f3c h {m267["f3c"][3]} want 122, f3d h {m267["f3d"][3]} want 100)");
    Check(Near267(m267["f4a"][2], 74),
        $"267: hidden controls contribute nothing to intrinsic sizing and do not un-trim the whitespace around them (f4a w {m267["f4a"][2]}, want 74; before the fix the form measured two phantom spaces wide at 82.9)");
    Check(Near267(m267["f4b"][2], 74) && Near267(m267["f4c"][2], 40),
        $"267: the no-whitespace control and the shrink-to-fit control agree (f4b w {m267["f4b"][2]} want 74, f4c w {m267["f4c"][2]} want 40)");
    Check(Near267(m267["f5a"][2], 204.67) && Near267(m267["f5a2"][3], 36),
        $"267: a positioned box parked at left:-9999px shrink-wraps to its preferred width -- the offsets enter the available width (f5a w {m267["f5a"][2]} want 204.67, its long link on one line at h {m267["f5a2"][3]} want 36; before the fix the panel clamped to its 200px min-width and the link wrapped)");
    Check(Near267(m267["f5b"][2], 200) && Near267(m267["f5b2"][3], 52),
        $"267: the left:0 control keeps the clamped width and the wrap -- the available width there really is the narrow containing block (f5b w {m267["f5b"][2]} want 200, link h {m267["f5b2"][3]} want 52)");
    Check(Near267(m267["f5c"][2], 204.67),
        $"267: the wide-containing-block control reads the preferred width in both engines (f5c w {m267["f5c"][2]} want 204.67)");
    Check(Near267(m267["f6a"][3], 100),
        $"267: an inline-block wrapping a flex container aligns on the flex items' last line box baseline, so its line box is the box's own height (f6a h {m267["f6a"][3]}, want 100; before the fix it read 107.8, one strut descent taller)");
    Check(Near267(m267["f6b"][3], 100),
        $"267: the same through a flex item holding only text (f6b h {m267["f6b"][3]}, want 100)");
    Check(Near267(m267["f6c"][3], 105.6),
        $"267: the plain-block control is unmoved -- an inline-block over block content keeps its measured line box (f6c h {m267["f6c"][3]}, want 105.6)");
    Check(Near267(m267["f7a"][2], 100) && Near267(m267["f7a"][3], 100) && Near267(m267["f7a2"][1] - m267["f7a"][1], 0),
        $"267: in the collapsing border model the table's own padding is not part of the table box -- the grid starts at the border edge and the box is the grid (f7a {m267["f7a"][2]}x{m267["f7a"][3]} want 100x100, tbody offset {m267["f7a2"][1] - m267["f7a"][1]} want 0; before the fix the box measured 144 with the grid inset 22)");
    Check(Near267(m267["f7b"][2], 144) && Near267(m267["f7b"][3], 144) && Near267(m267["f7b2"][1] - m267["f7b"][1], 22),
        $"267: the separated-model control keeps the padding and the edge spacing (f7b {m267["f7b"][2]}x{m267["f7b"][3]} want 144x144, tbody inset {m267["f7b2"][1] - m267["f7b"][1]} want 22)");
    Check(Near267(m267["f7c"][3], 100) && Near267(m267["f7c2"][1] - m267["f7c"][1], 50),
        $"267: the collapsing model has no border-spacing between rows either (f7c h {m267["f7c"][3]} want 100, second row at {m267["f7c2"][1] - m267["f7c"][1]} want 50; before the fix the rows stood 2px apart inside a 146px box)");
}
else Console.WriteLine("267: skipped (no Lexbor/JSC)");


// ---------------------------------------------------------------------
    }

    // 270: the Group 3 mechanisms (register LED-94's tranche). Four
    internal static async Task Section270()
    {
// 270: the Group 3 mechanisms (register LED-94's tranche). Four
// engine mechanisms, each isolated fixture-first against Chrome 158
// and verified live before landing:
// (a) SD3 -- the intrinsic (min/max-content) walks took a border-box
// specified width at face value; used layout floors it at the
// padding+border sum, so a shrink-to-fit container measured up to
// the padding short and wrapped its own contents (Slashdot's
// UL.nav-site and its .sd-mini icon: width 12, padding 0 8px). The
// min/max-width clamps in the intrinsic walks take the same floor.
// (b) #bottomadtable -- auto side margins on a shrink-to-fit table
// were resolved before the table knew its width and stayed zero;
// the table branch now resolves them after the shrink-wrap
// assignment and translates the laid-out children with the box
// (live: the table moved from x=33 to Chrome's x=475, dx -442 -> 0).
// (c) the quirks-mode line height calculation quirk: a line with
// content of its own is sized by that content alone -- the block
// strut does not participate, and the line's extent is taken from
// its non-break fragments (the break items carry the strut's size
// into the breaker's bounds union); a contentless line (a forced
// break's empty line, a clearing break's line) keeps the strut.
// (d) the quirks-mode UA form margin: form { margin-bottom: 1em },
// the em on the form's own font-size, suppressed by any author
// supply of margin-bottom (HN's footer cell was short exactly the
// missing 1em once (c) had closed the line side).
// Chrome 158 measures for the two fixture pages (Arial): standards
// -- a1 66 wide with the icon used at 16, a2 78, a3 70, a4 66;
// b1 x 195, b2 x 390, b3 x 145; the standards form control shows
// no gap. Quirks -- r1 11 tall, r5 10, r2 36, r7 22; the form
// gaps are 16 (1em at the form's 16px), 0 (author margin:0) and
// 20 (1em at the form's own 20px inside a 10px wrapper).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s270Fetcher = new G270Fetcher();
    using var s270View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s270Fetcher), s270Fetcher, networkGrant);
    await s270View.NavigateAsync(new Uri("http://g270s.test/"));
    double X270(string id) => double.Parse((string)s270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y270(string id) => double.Parse((string)s270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double W270(string id) => double.Parse((string)s270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H270(string id) => double.Parse((string)s270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    bool Near270(double v, double want) => Math.Abs(v - want) < 0.6;
    Check(Near270(W270("a1"), 66) && Near270(W270("a1i"), 16),
        $"270: a border-box box whose specified width (12) sits under its padding floor (16) contributes the floored 16 to a shrink-to-fit parent's intrinsic width (container {W270("a1")} want 66, icon {W270("a1i")} want 16; before the fix the container measured 62 and wrapped)");
    Check(Near270(W270("a2"), 78),
        $"270: the content-box control is untouched (container {W270("a2")} want 78 = 12 + 16 of padding + 50)");
    Check(Near270(W270("a3"), 70),
        $"270: a border-box width above the floor is untouched (container {W270("a3")} want 70 = 20 + 50)");
    Check(Near270(W270("a4"), 66) && Near270(W270("a4i"), 16),
        $"270: a border-box max-width clamp (10) under the padding floor floors the same way in the intrinsic walks (container {W270("a4")} want 66, icon {W270("a4i")} want 16)");
    Check(Near270(X270("b1"), 195),
        $"270: auto side margins centre a shrink-to-fit table once its width is known (b1 x {X270("b1")} want 195 = (400 - 10) / 2; before the fix the margins stayed zero and the table sat at the container's left edge)");
    Check(Near270(X270("b2"), 390),
        $"270: a lone margin-left:auto on a shrink-to-fit table takes the whole leftover (b2 x {X270("b2")} want 390)");
    Check(Near270(X270("b3"), 145),
        $"270: the specified-width table control centres as before (b3 x {X270("b3")} want 145)");
    Check(Near270(Y270("f1s") - Y270("f1"), 10),
        $"270: standards mode has no UA form margin -- the sibling follows the form directly (gap {Y270("f1s") - Y270("f1") - H270("f1")} want 0)");
    using var q270View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s270Fetcher), s270Fetcher, networkGrant);
    await q270View.NavigateAsync(new Uri("http://g270q.test/"));
    double Y270q(string id) => double.Parse((string)q270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H270q(string id) => double.Parse((string)q270View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Near270(H270q("r1"), 11),
        $"270: in quirks mode a line with small text of its own is sized by that content alone, without the block strut (r1 h {H270q("r1")} want 11; the strut would give 18)");
    Check(Near270(H270q("r5"), 10),
        $"270: in quirks mode a replaced-only line takes the replaced height (r5 h {H270q("r5")} want 10)");
    Check(Near270(H270q("r2"), 36),
        $"270: a contentless line in quirks mode keeps the strut (r2 h {H270q("r2")} want 36 = two strut lines)");
    Check(Near270(H270q("r7"), 22),
        $"270: two small-text lines in quirks mode size by their content throughout (r7 h {H270q("r7")} want 22 = 2 x 11)");
    Check(Near270(Y270q("e1s") - Y270q("e1") - H270q("e1"), 16),
        $"270: in quirks mode a form carries a 1em UA margin-bottom (gap {Y270q("e1s") - Y270q("e1") - H270q("e1")} want 16 at the form's 16px)");
    Check(Near270(Y270q("e3s") - Y270q("e3") - H270q("e3"), 0),
        $"270: an author margin on the form suppresses the quirks UA margin (gap {Y270q("e3s") - Y270q("e3") - H270q("e3")} want 0)");
    Check(Near270(Y270q("e5s") - Y270q("e5") - H270q("e5"), 20),
        $"270: the quirks form margin's em resolves on the form's own font-size, not its parent's (gap {Y270q("e5s") - Y270q("e5") - H270q("e5")} want 20 at 20px inside a 10px wrapper)");
}
else Console.WriteLine("270: skipped (native engines unavailable)");
    }

    // Section 277: box-generation remainders (LED-125, LED-127,
    internal static async Task Section277()
    {
// Section 277: box-generation remainders (LED-125, LED-127,
// LED-124). Three mechanisms, each fixture-pinned against Chrome
// 158 before the fix (the fx pages below are the rig fixtures the
// Chrome measures were taken on, script tags dropped):
// (1) display:contents promotion (LED-125): the element generates
// no box; its children and ::before/::after splice into the
// parent's child list and are consumed by the parent's own fixups.
// Before: contents mapped to an inline box (apple.com's nav items
// stacked, d1 height 48 against Chrome's 24). Chrome: d1 items at
// x 0/80/160 in one 24px row, the contents elements boxless, the
// display:inherit chain (d3) promoting three items to x 0/80/160
// beside the direct one at 240, d4w 32.016 wide from the promoted
// ::before/::after text, the contents tbody's cells in the table.
// (2) The unified table fixup (LED-127, CSS 2.1 17.2.1): proper
// cells and misplaced content share one anonymous row, and
// table-internal boxes inside a block container wrap in an
// anonymous table in place. Before: the gov.uk search shape
// stacked its submit cell under the input's block (form 630x143
// against Chrome's 630x90 family; here form 630x94 with the cells
// side by side 177 + 50), and bare cells in a block stacked
// full-width. Chrome: form2's cells 580 + 50 in one row, the bare
// cells at 120 + 180 in one 22px row, the row at 90 + 110, the
// solo cell 140 wide between the text lines.
// (3) Collapsing-border conflict resolution and shared-border
// geometry (LED-124, CSS 2.1 17.6.2): a grid line resolves to 0
// when any adjoining border is hidden, else to the widest
// adjoining non-none border; each cell's border box carries half
// of each adjoining line and the table's border box ends at the
// outer lines' halves. Before: cells took their full borders on
// both sides (c1 cells 82x42, table 164x48 family). Chrome: c1
// table 158x42, cells [3,3,76,36] and [79,3,76,36]; the 10px side
// of c2 wins its line (cells 78, second at x 81); c3's hidden side
// zeroes its line (cells 73); c4's none side yields to the 8px
// side (cells 77); c5's table border 12 wins the outer line
// (cells [6,-,79,42], table 170x54); the specified-width s1 table
// is exactly 300 wide with 144 cells; s3's cell border 10 beats
// the table's 2 at the outer line (cells [5,-,80,40]).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    bool Near277(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    async Task<BrowserPageView> Load277(string page)
    {
        var fetch = new StorageFetcher();
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, networkGrant);
        await view.LoadBytesAsync(Encoding.UTF8.GetBytes(page));
        view.Relayout(1280, 800);
        return view;
    }
    (double X, double Y, double W, double H) Box277(BrowserPageView view, string id)
    {
        var node = view.Document!.Descendants(view.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = view.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.X, box.Y, box.Width, box.Height);
    }
    bool Boxless277(BrowserPageView view, string id)
    {
        var node = view.Document!.Descendants(view.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        return !view.Layout!.Fragments.Any(f => f.SourceNodeId == node.Id && f.Text is null);
    }

    var contentsPage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        body { margin: 0; font-family: Arial; font-size: 16px; }
        .it { width: 80px; height: 24px; }
        </style></head><body>
        <ul id="d1" style="display:flex;margin:0;padding:0;list-style:none">
          <div id="d1c" style="display:contents">
            <li class="it" id="d1a"></li>
            <li class="it" id="d1b"></li>
          </div>
          <li class="it" id="d1z"></li>
        </ul>
        <div id="d2" style="width:300px;margin-top:20px"><span id="d2c" style="display:contents">aa<div id="d2blk" style="height:30px"></div>bb</span></div>
        <ul id="d3" style="display:flex;margin:20px 0 0 0;padding:0;list-style:none">
          <li id="d3m" style="display:contents"><div id="d3f" style="display:inherit"><ul id="d3l" style="display:inherit;margin:0;padding:0;list-style:none">
            <li class="it" id="d3a"></li>
            <li class="it" id="d3b"></li>
            <li class="it" id="d3c2"></li>
          </ul></div></li>
          <li class="it" id="d3z"></li>
        </ul>
        <div id="d4" style="margin-top:20px"><span id="d4w" style="display:inline-block"><span id="d4c" style="display:contents">X</span></span></div>
        <style>#d4c::before { content: "B"; } #d4c::after { content: "A"; }</style>
        <table id="d5" style="margin-top:20px;border-collapse:collapse"><tbody id="d5b" style="display:contents">
        <tr><td id="d5a" style="border:2px solid black"><div style="width:70px;height:15px"></div></td>
        <td id="d5c" style="border:2px solid black"><div style="width:90px;height:15px"></div></td></tr>
        </tbody></table>
        <div id="d6" style="display:grid;grid-template-columns:100px 100px 100px;margin-top:20px">
          <div id="d6c" style="display:contents">
            <div id="d6a" style="height:25px"></div>
            <div id="d6b" style="height:25px"></div>
          </div>
          <div id="d6z" style="height:25px"></div>
        </div>
        </body></html>
        """;
    using var contentsView = await Load277(contentsPage);
    Check(Boxless277(contentsView, "d1c"), "277: a display:contents element generates no box (flex container)");
    Check(Boxless277(contentsView, "d3m"), "277: a display:contents element generates no box (the inherit chain)");
    Check(Boxless277(contentsView, "d4c"), "277: a display:contents element generates no box (inline context)");
    Check(Near277(Box277(contentsView, "d1a").X - Box277(contentsView, "d1").X, 0) && Near277(Box277(contentsView, "d1b").X - Box277(contentsView, "d1").X, 80) && Near277(Box277(contentsView, "d1z").X - Box277(contentsView, "d1").X, 160), "277: promoted flex items join the row at Chrome's x 0/80/160");
    Check(Near277(Box277(contentsView, "d1").H, 24), "277: the flex row is one item tall (24) with promotion, not two stacked rows");
    Check(Near277(Box277(contentsView, "d2").H, 66) && Near277(Box277(contentsView, "d2blk").Y - Box277(contentsView, "d2").Y, 18), "277: promoted inline content splits around the promoted block (container 66, block at +18)");
    Check(Near277(Box277(contentsView, "d3a").X - Box277(contentsView, "d3").X, 0) && Near277(Box277(contentsView, "d3b").X - Box277(contentsView, "d3").X, 80) && Near277(Box277(contentsView, "d3c2").X - Box277(contentsView, "d3").X, 160) && Near277(Box277(contentsView, "d3z").X - Box277(contentsView, "d3").X, 240), "277: the display:inherit chain promotes the nested list's items into the outer flex row");
    Check(Near277(Box277(contentsView, "d4w").W, 32.016), "277: a contents element's ::before/::after text promotes with it (wrapper 32.016)");
    Check(Near277(Box277(contentsView, "d5").W, 170) && Near277(Box277(contentsView, "d5").H, 21) && Near277(Box277(contentsView, "d5a").X - Box277(contentsView, "d5").X, 1) && Near277(Box277(contentsView, "d5a").W, 74) && Near277(Box277(contentsView, "d5c").X - Box277(contentsView, "d5").X, 75) && Near277(Box277(contentsView, "d5c").W, 94), "277: a contents tbody's row joins the table (170x21, cells at +1/+75, 74/94 wide)");
    Check(Near277(Box277(contentsView, "d6a").X - Box277(contentsView, "d6").X, 0) && Near277(Box277(contentsView, "d6b").X - Box277(contentsView, "d6").X, 100) && Near277(Box277(contentsView, "d6z").X - Box277(contentsView, "d6").X, 200) && Near277(Box277(contentsView, "d6").H, 25), "277: promoted grid items take consecutive tracks");

    var tablefixPage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        body { margin: 0; font-family: Arial; font-size: 16px; }
        </style></head><body>
        <div id="form" style="width:630px">
          <div id="wrap" style="display:table">
            <div id="ga"><div id="gb"><input id="inp" style="display:table-cell;height:88px"></div></div>
            <div id="sub" style="display:table-cell"><div style="width:50px;height:30px"></div></div>
          </div>
        </div>
        <div id="form2" style="width:630px;margin-top:20px">
          <div id="wrap2" style="display:table;width:100%">
            <div id="g2a"><div id="g2b"><input id="inp2" style="display:table-cell;height:88px;width:100%;box-sizing:border-box"></div></div>
            <div id="sub2" style="display:table-cell;width:50px"><div style="width:50px;height:30px"></div></div>
          </div>
        </div>
        <div id="plain" style="width:400px;margin-top:20px">
          <div id="p1" style="display:table-cell;width:120px;height:22px"></div>
          <div id="p2" style="display:table-cell;width:180px;height:22px"></div>
        </div>
        <div id="plain2" style="width:400px;margin-top:20px">
          <div id="prow" style="display:table-row">
            <div id="q1" style="display:table-cell;width:90px;height:18px"></div>
            <div id="q2" style="display:table-cell;width:110px;height:18px"></div>
          </div>
        </div>
        <div id="plain3" style="width:400px;margin-top:20px">
          text before
          <div id="solo" style="display:table-cell;width:140px;height:26px"></div>
          text after
        </div>
        </body></html>
        """;
    using var tablefixView = await Load277(tablefixPage);
    Check(Near277(Box277(tablefixView, "form").W, 630) && Near277(Box277(tablefixView, "form").H, 94), "277: the misparented-cell form is one row tall (630x94), not stacked rows");
    Check(Near277(Box277(tablefixView, "wrap").W, 227) && Near277(Box277(tablefixView, "inp").W, 177) && Near277(Box277(tablefixView, "sub").X - Box277(tablefixView, "form").X, 177) && Near277(Box277(tablefixView, "sub").W, 50) && Near277(Box277(tablefixView, "sub").H, 94), "277: the nested cell and the proper cell share one anonymous row (177 + 50)");
    Check(Near277(Box277(tablefixView, "form2").H, 88) && Near277(Box277(tablefixView, "inp2").W, 580) && Near277(Box277(tablefixView, "sub2").X - Box277(tablefixView, "form2").X, 580) && Near277(Box277(tablefixView, "sub2").W, 50), "277: the full-width wrapper's cells share one row at 580 + 50 (the gov.uk shape)");
    Check(Near277(Box277(tablefixView, "plain").H, 22) && Near277(Box277(tablefixView, "p1").W, 120) && Near277(Box277(tablefixView, "p2").X - Box277(tablefixView, "plain").X, 120) && Near277(Box277(tablefixView, "p2").W, 180), "277: bare cells in a block wrap in an anonymous table and sit side by side (120 + 180)");
    Check(Near277(Box277(tablefixView, "prow").W, 200) && Near277(Box277(tablefixView, "q2").X - Box277(tablefixView, "plain2").X, 90) && Near277(Box277(tablefixView, "q2").W, 110), "277: a bare row in a block wraps the same way (90 + 110)");
    Check(Near277(Box277(tablefixView, "plain3").H, 62) && Near277(Box277(tablefixView, "solo").W, 140) && Near277(Box277(tablefixView, "solo").Y - Box277(tablefixView, "plain3").Y, 18), "277: a solo cell between text lines takes its own anonymous table at its specified width");

    var collapsePage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        body { margin: 0; font-family: Arial; font-size: 16px; }
        table { border-collapse: collapse; }
        td { border: 6px solid black; padding: 5px; }
        .fill { width: 60px; height: 20px; }
        </style></head><body>
        <table id="c1"><tbody><tr>
        <td id="c1a"><div class="fill"></div></td>
        <td id="c1b"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="c2" style="margin-top:20px"><tbody><tr>
        <td id="c2a" style="border-right-width:10px"><div class="fill"></div></td>
        <td id="c2b" style="border-left-width:4px"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="c3" style="margin-top:20px"><tbody><tr>
        <td id="c3a" style="border-right-style:hidden"><div class="fill"></div></td>
        <td id="c3b" style="border-left-width:8px"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="c4" style="margin-top:20px"><tbody><tr>
        <td id="c4a" style="border-right-style:none;border-right-width:9px"><div class="fill"></div></td>
        <td id="c4b" style="border-left-width:8px"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="c5" style="margin-top:20px;border:12px solid black"><tbody>
        <tr id="c5r" style="border-top:10px solid black;border-bottom:10px solid black">
        <td id="c5a"><div class="fill"></div></td>
        <td id="c5b"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="c6" style="margin-top:20px"><tbody>
        <tr><td id="c6a" colspan="2"><div class="fill" style="width:150px"></div></td></tr>
        <tr><td id="c6b"><div class="fill"></div></td><td id="c6c"><div class="fill"></div></td></tr>
        </tbody></table>
        </body></html>
        """;
    using var collapseView = await Load277(collapsePage);
    Check(Near277(Box277(collapseView, "c1").W, 158) && Near277(Box277(collapseView, "c1").H, 42), "277: a collapsed table is its grid size (158x42), not the full-border sum");
    Check(Near277(Box277(collapseView, "c1a").X - Box277(collapseView, "c1").X, 3) && Near277(Box277(collapseView, "c1a").Y - Box277(collapseView, "c1").Y, 3) && Near277(Box277(collapseView, "c1a").W, 76) && Near277(Box277(collapseView, "c1a").H, 36) && Near277(Box277(collapseView, "c1b").X - Box277(collapseView, "c1").X, 79), "277: cells carry half of each adjoining line (76x36 at +3, second at +79)");
    Check(Near277(Box277(collapseView, "c2").W, 162) && Near277(Box277(collapseView, "c2a").W, 78) && Near277(Box277(collapseView, "c2b").X - Box277(collapseView, "c2").X, 81), "277: the wider adjoining border wins the shared line (10 over 4: cells 78, second at +81)");
    Check(Near277(Box277(collapseView, "c3").W, 152) && Near277(Box277(collapseView, "c3a").W, 73) && Near277(Box277(collapseView, "c3b").X - Box277(collapseView, "c3").X, 76), "277: a hidden border suppresses the whole line (cells 73)");
    Check(Near277(Box277(collapseView, "c4").W, 160) && Near277(Box277(collapseView, "c4a").W, 77) && Near277(Box277(collapseView, "c4b").X - Box277(collapseView, "c4").X, 80), "277: a none border does not compete (the 8px side takes the line: cells 77)");
    Check(Near277(Box277(collapseView, "c5").W, 170) && Near277(Box277(collapseView, "c5").H, 54) && Near277(Box277(collapseView, "c5a").X - Box277(collapseView, "c5").X, 6) && Near277(Box277(collapseView, "c5a").W, 79) && Near277(Box277(collapseView, "c5a").H, 42) && Near277(Box277(collapseView, "c5b").X - Box277(collapseView, "c5").X, 85), "277: the table's own border competes at the outer line (12 wins: cells at +6, 79 wide, table 170x54)");
    Check(Near277(Box277(collapseView, "c6").W, 172) && Near277(Box277(collapseView, "c6").H, 78) && Near277(Box277(collapseView, "c6a").W, 166) && Near277(Box277(collapseView, "c6b").W, 83) && Near277(Box277(collapseView, "c6c").X - Box277(collapseView, "c6").X, 86), "277: a spanning cell takes the spanned tracks plus the interior line (166; cells below 83)");

    var collapse6Page = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        body { margin: 0; font-family: Arial; font-size: 16px; }
        table { border-collapse: collapse; }
        td { border: 6px solid black; padding: 5px; }
        .fill { width: 60px; height: 20px; }
        </style></head><body>
        <table id="s1" style="width:300px;border:12px solid black"><tbody><tr>
        <td id="s1a"><div class="fill"></div></td>
        <td id="s1b"><div class="fill"></div></td>
        </tr></tbody></table>
        <table id="s2" style="margin-top:20px"><tbody>
        <tr id="s2r1"><td id="s2a"><div class="fill"></div></td><td id="s2b"><div class="fill"></div></td></tr>
        <tr id="s2r2"><td id="s2c"><div class="fill"></div></td><td id="s2d"><div class="fill"></div></td></tr>
        </tbody></table>
        <table id="s3" style="margin-top:20px;border:2px solid black"><tbody><tr>
        <td id="s3a" style="border-width:10px"><div class="fill"></div></td>
        <td id="s3b" style="border-width:10px"><div class="fill"></div></td>
        </tr></tbody></table>
        </body></html>
        """;
    using var collapse6View = await Load277(collapse6Page);
    Check(Near277(Box277(collapse6View, "s1").W, 300) && Near277(Box277(collapse6View, "s1").H, 54) && Near277(Box277(collapse6View, "s1a").X - Box277(collapse6View, "s1").X, 6) && Near277(Box277(collapse6View, "s1a").W, 144) && Near277(Box277(collapse6View, "s1b").X - Box277(collapse6View, "s1").X, 150), "277: a specified width states the grid width directly (table exactly 300, cells 144)");
    Check(Near277(Box277(collapse6View, "s2").W, 158) && Near277(Box277(collapse6View, "s2").H, 78) && Near277(Box277(collapse6View, "s2r1").X - Box277(collapse6View, "s2").X, 3) && Near277(Box277(collapse6View, "s2r1").Y - Box277(collapse6View, "s2").Y, 3) && Near277(Box277(collapse6View, "s2r1").W, 152) && Near277(Box277(collapse6View, "s2r1").H, 36) && Near277(Box277(collapse6View, "s2r2").Y - Box277(collapse6View, "s2").Y, 39), "277: row boxes sit inside the edge allowances (at +3, 152 wide, second row at +39)");
    Check(Near277(Box277(collapse6View, "s3").W, 170) && Near277(Box277(collapse6View, "s3").H, 50) && Near277(Box277(collapse6View, "s3a").X - Box277(collapse6View, "s3").X, 5) && Near277(Box277(collapse6View, "s3a").W, 80) && Near277(Box277(collapse6View, "s3a").H, 40) && Near277(Box277(collapse6View, "s3b").X - Box277(collapse6View, "s3").X, 85), "277: a cell border beats the table's smaller border at the outer line (10 over 2: cells at +5, 80 wide)");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - box-generation checks not run");
    }

    // 281: an out-of-flow block creates an anonymous block around the
    internal static async Task Section281()
    {
// 281: an out-of-flow block creates an anonymous block around the
// remaining inline content. Intrinsic measurement must inherit the
// same font face through that box that line layout uses.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var html281 = """
<!doctype html><style>
.group { display:flex; flex-wrap:wrap; align-items:baseline; }
.item { font-family:Arial; font-size:19px; line-height:19px; box-sizing:border-box;
        display:inline-block; position:relative; padding:8px 10px 7px; border:2px solid transparent; }
.positioned::before { content:""; display:block; position:absolute; top:-2px; right:-2px; bottom:-4px; left:-2px; }
.minimum { width:min-content; white-space:nowrap; }
</style>
<div class="group"><button id="flex" class="item positioned">Accept additional cookies</button>
<button id="plain" class="item">Accept additional cookies</button></div>
<button id="outside" class="item positioned">Accept additional cookies</button>
<span id="generic" class="item positioned">Accept additional cookies</span>
<span id="minimum" class="item positioned minimum">Accept additional cookies</span>
""";
    var fetch281 = new StorageFetcher();
    using var view281 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch281), fetch281, networkGrant);
    await view281.LoadBytesAsync(Encoding.UTF8.GetBytes(html281));
    view281.Relayout(1280, 800);
    double Measure281(string id, string dimension) => double.Parse((string)view281.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dimension})"), CultureInfo.InvariantCulture);
    foreach (var id in new[] { "flex", "plain", "outside", "generic", "minimum" })
    {
        double w = Measure281(id, "width"), h = Measure281(id, "height");
        Check(Math.Abs(w - 238.42) < 0.6 && Math.Abs(h - 38) < 0.6,
            $"281: {id} uses the inherited face through intrinsic sizing (got {w}x{h}, Chrome 238.42x38)");
    }
    Console.WriteLine("intrinsic inherited face checks passed");
}
else Console.WriteLine("281: skipped (no Lexbor/JSC)");
    }
}
