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

sealed class ColorFormsFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "div { width: 90px; height: 40px; }"
        + "#hslbox { background-color: hsl(120, 100%, 50%); }"
        + "#modernbox { background-color: hsl(240 100% 50%); }"
        + "#alphabox { background-color: hsla(0, 100%, 50%, 0.5); }"
        + "#mixbox { background-color: color-mix(in srgb, red, blue); }"
        + "#okbox { background-color: oklch(100% 0 0); }"
        + "#shortbox { background: hsl(60, 100%, 50%); }"
        + "</style></head><body>"
        + "<div id=\"hslbox\"></div><div id=\"modernbox\"></div><div id=\"alphabox\"></div>"
        + "<div id=\"mixbox\"></div><div id=\"okbox\"></div><div id=\"shortbox\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-56 calc() page.</summary>
sealed class CalcFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "#a { width: calc(50% - 10px); height: calc(20px * 2 + 5px); margin-left: calc(1em + 4px); }"
        + "#b { width: calc(10px + 5); height: 30px; }"
        + "#c { font-size: calc(10px + 6px); width: calc((100% - 40px) / 2); }"
        + "</style></head><body>"
        + "<div id=\"a\"></div><div id=\"b\"></div><div id=\"c\">Q</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 285's fetcher: two divs with named cascade
/// colours, a canvas filled with the lime and cyan keywords, and a
/// body bgcolor that only the legacy rules resolve.</summary>
sealed class NamedColour285Fetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body bgcolor=\"chucknorris\">"
            + "<div id=\"namedlime\" style=\"background-color: lime; width: 100px; height: 20px\"></div>"
            + "<div id=\"namedcyan\" style=\"background-color: cyan; width: 100px; height: 20px\"></div>"
            + "<canvas id=\"cv285\" width=\"40\" height=\"20\"></canvas>"
            + "<script>"
            + "var ctx285 = document.getElementById('cv285').getContext('2d');"
            + "ctx285.fillStyle = 'lime'; ctx285.fillRect(0, 0, 20, 20);"
            + "window.__limeStyle = ctx285.fillStyle;"
            + "ctx285.fillStyle = 'cyan'; ctx285.fillRect(20, 0, 20, 20);"
            + "window.__cyanStyle = ctx285.fillStyle;"
            + "</script></body></html>")));
}

/// <summary>Serves the section 202 page: math-function probes in a
/// 1000px container -- two width functions, a calc() over a min(),
/// an invalid mixed-type min(), the Gutenberg slogan clamp on a
/// text block, a number-typed line-height function, a percentage
/// height function against an indefinite base, and a clamped
/// padding.</summary>
sealed class Calc202Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        ".ct { width: 1000px; }" +
        "#a { width: min(200px, 50%); height: 10px; }" +
        "#b { width: clamp(200px, 50%, 300px); height: 10px; }" +
        "#c { width: calc(min(400px, 60%) + 10px); height: 10px; }" +
        "#d { width: min(100px, 5); height: 10px; }" +
        "#e { font-size: clamp(2rem, 3.8vw, 2.2rem); line-height: 1.1; }" +
        "#f { font-size: 10px; line-height: min(2, 3); }" +
        "#g { height: min(200px, 50%); }" +
        "#g > div { height: 30px; }" +
        "#h { width: 100px; height: 10px; padding-left: clamp(10px, 5%, 30px); }" +
        "</style></head><body><div class=\"ct\">" +
        "<div id=\"a\"></div><div id=\"b\"></div><div id=\"c\"></div><div id=\"d\"></div>" +
        "<div id=\"e\">Slogan</div><div id=\"f\">Line</div>" +
        "<div><div id=\"g\"><div></div></div></div>" +
        "<div id=\"h\"></div>" +
        "</div></body></html>";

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

sealed class G271Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
.wrap { width: 1176px; }
.wrap:after { content: ""; display: table; clear: both; }
ul.sitemap { margin: 0; padding: 0 0 0.5em; list-style: none; font-size: 0.875em; }
ul.sitemap li { float: left; width: 16.6667%; margin-bottom: 1.3125em; }
</style></head><body>
<div class="wrap" id="wrap"><ul class="sitemap" id="sm">
<li id="f1"><div style="height:197px">A</div></li>
<li id="f2"><div style="height:374px">B</div></li>
<li id="f3"><div style="height:338px">C</div></li>
<li id="f4"><div style="height:515px">D</div></li>
<li id="f5"><div style="height:303px">E</div></li>
<li id="f6"><div style="height:268px">F</div></li>
<li id="f7"><div style="height:232px">G</div></li>
<li id="f8"><div style="height:232px">H</div></li>
</ul></div>
</body></html>
""";
    private const string HtmlB = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
pre { font-family: monospace; font-size: 13px; line-height: 20px; margin: 0; padding: 0; }
#pa { white-space: pre-wrap; white-space: -moz-pre-wrap !important; white-space: -pre-wrap; white-space: -o-pre-wrap; }
#pc { white-space: -moz-pre-wrap; }
</style></head><body>
<pre id="pa"><code><span>line one</span>
<span>line two</span>
<span>line three</span>
<span>line four</span>
<span>line five</span>
<span>line six</span></code></pre>
<pre id="pb" style="white-space: pre-wrap"><code><span>line one</span>
<span>line two</span>
<span>line three</span>
<span>line four</span>
<span>line five</span>
<span>line six</span></code></pre>
<pre id="pc"><code><span>line one</span>
<span>line two</span>
<span>line three</span>
<span>line four</span>
<span>line five</span>
<span>line six</span></code></pre>
<div style="width:400px"><div id="fb" style="float:bogus; float:right; width:100px; height:10px"></div></div>
</body></html>
""";
    private const string HtmlC = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; font-size: 16px; }
table { width: 600px; border-collapse: collapse; }
td { vertical-align: top; }
.a { padding: 0 10px; }
.b { padding: 1px; white-space: nowrap; }
ul { margin: 0; padding: 0; }
li { display: inline-block; padding: 0 10px; }
</style></head><body>
<table id="tc"><tr><td class="a" id="ca"><div>Alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu</div></td><td class="b" id="cb"><ul id="cu"><li id="l1">Upload</li> <li id="l2">Explore</li> <li id="l3">Participate</li></ul></td></tr></table>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(uri.Host.StartsWith("g271c", StringComparison.Ordinal) ? HtmlC : uri.Host.StartsWith("g271b", StringComparison.Ordinal) ? HtmlB : Html)));
}

internal partial class Program
{

    // ---- 56. calc() (Slashdot task): typed arithmetic resolves at the
    internal static async Task Section056()
    {
// ---- 56. calc() (Slashdot task): typed arithmetic resolves at the
// used-value boundary — a percentage/length mix for width, a
// product-plus-length for height, an em sum for a margin, a
// parenthesised division for a second width, a length sum for
// font-size — and a type-mixing calc (length + number) is invalid,
// leaving the property at its automatic value.
if (LexborHtmlParser.IsAvailable)
{
    var calcFetch = new CalcFetcher();
    using var c56View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), calcFetch), calcFetch, networkGrant);
    await c56View.NavigateAsync(new Uri("https://calc.test/"));
    var c56 = c56View.Relayout(600, 400)!;
    var doc56 = c56View.Document!;
    Fragment BoxOf56(string id)
    {
        var node = doc56.Descendants(doc56.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == id);
        return c56.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null);
    }
    var a56 = BoxOf56("a");
    Check(Math.Abs(a56.BorderBox.Width - 282) < 0.01 && Math.Abs(a56.BorderBox.Height - 45) < 0.01 && Math.Abs(a56.BorderBox.X - 28) < 0.01, $"calc: width calc(50% - 10px), height calc(20px * 2 + 5px), margin-left calc(1em + 4px) (got {a56.BorderBox})");
    var b56 = BoxOf56("b");
    Check(Math.Abs(b56.BorderBox.Width - 584) < 0.01 && Math.Abs(b56.BorderBox.Height - 30) < 0.01, $"calc: width calc(10px + 5) is invalid and stays automatic (got {b56.BorderBox})");
    var c56Box = BoxOf56("c");
    Check(Math.Abs(c56Box.BorderBox.Width - 272) < 0.01, $"calc: width calc((100% - 40px) / 2) (got {c56Box.BorderBox})");
    Console.WriteLine("Browser calc checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - calc checks not run");
    }

    // ---- 117. CSS Color 4/5 forms (Tier-3 slice A): hsl()/hsla() in
    internal static async Task Section117()
    {
// ---- 117. CSS Color 4/5 forms (Tier-3 slice A): hsl()/hsla() in
// both syntaxes, modern rgb(), lab()/lch(), oklab()/oklch(),
// color-mix() and #rgba. Report 4's rendered-content endpoint found
// hsl() colours painting NOTHING (CssColor knew no hsl at all, so
// the value fell out of the cascade as invalid); the end-to-end
// checks below pin the painted pixels, not just the parser.
{
    bool Near(Nct.Layout.Browser.CssColor c, double r, double g, double b, double a = 1, double tol = 0.01) =>
        Math.Abs(c.R - r) < tol && Math.Abs(c.G - g) < tol && Math.Abs(c.B - b) < tol && Math.Abs(c.A - a) < tol;
    Check(Near(Nct.Layout.Browser.CssColor.Parse("hsl(120, 100%, 50%)"), 0, 1, 0), "117: hsl legacy comma syntax");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("hsl(240 100% 50% / 0.5)"), 0, 0, 1, 0.5), "117: hsl modern space/slash syntax");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("lab(100% 0 0)"), 1, 1, 1), "117: lab white");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("oklch(0% 0 0)"), 0, 0, 0), "117: oklch black");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("color-mix(in srgb, red, blue)"), 0.5, 0, 0.5), "117: color-mix srgb midpoint");
    Check(Nct.Layout.Browser.CssColor.TryParse("hsl(120, 100%, 50%)", out _), "117: hsl is a valid colour for shorthand classification");
}
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var colorFetch = new ColorFormsFetcher();
    using var colorView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), colorFetch), colorFetch, networkGrant);
    await colorView.NavigateAsync(new Uri("https://color.test/"));
    (int R, int G, int B) SampleColor(string id)
    {
        colorView.Relayout(800, 600);
        var node = colorView.Document!.Descendants(colorView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = colorView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
        colorView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        var px = bitmap.GetPixel((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2));
        return (px.Red, px.Green, px.Blue);
    }
    var hslPx = SampleColor("hslbox");
    Check(hslPx.G > 200 && hslPx.R < 60 && hslPx.B < 60, $"117: hsl() background paints (pixel {hslPx})");
    var modernPx = SampleColor("modernbox");
    Check(modernPx.B > 200 && modernPx.R < 60 && modernPx.G < 60, $"117: modern hsl space syntax paints (pixel {modernPx})");
    var alphaPx = SampleColor("alphabox");
    Check(alphaPx.R > 240 && alphaPx.G > 100 && alphaPx.G < 160 && alphaPx.B > 100 && alphaPx.B < 160, $"117: hsla() blends over the page (pixel {alphaPx})");
    var mixPx = SampleColor("mixbox");
    Check(Math.Abs(mixPx.R - 128) <= 4 && mixPx.G < 10 && Math.Abs(mixPx.B - 128) <= 4, $"117: color-mix() background paints (pixel {mixPx})");
    var okPx = SampleColor("okbox");
    Check(okPx.R > 240 && okPx.G > 240 && okPx.B > 240, $"117: oklch() background paints (pixel {okPx})");
    var shortPx = SampleColor("shortbox");
    Check(shortPx.R > 200 && shortPx.G > 200 && shortPx.B < 60, $"117: background shorthand with hsl() paints (pixel {shortPx})");
    Console.WriteLine("Browser CSS color checks passed");
}
else Console.WriteLine("117: skipped (no Lexbor/JSC - color paint checks not run)");
    }

    // ---- 127. Non-finite CSS lengths never reach layout (YouTube
    internal static async Task Section127()
    {
// ---- 127. Non-finite CSS lengths never reach layout (YouTube
// parity programme, phase 8, item 6; blocker 7). The watch page
// crashed layout with ArgumentException "Available width must be
// finite and nonnegative" from IntrinsicWidths.FitContent: the
// player script writes inline styles from measurements it takes
// (div#player-api carries style="width: NaNpx; height: NaNpx" and
// the <video> carries top: NaNpx) and NCT's length parser accepted
// them, because CssLength.Parse used double.TryParse, which parses
// the .NET spellings "NaN"/"Infinity" (and overflow literals like
// 1e999) that the CSS number grammar does not have. The NaN width
// poisoned the subtree (a width:100% child, a position:relative
// wrapper) until a positioned descendant's shrink-to-fit called
// FitContent(NaN). The fix is at the value boundary in CssValues:
// non-finite numbers are invalid lengths (the declaration is
// dropped, per CSS error handling) and a resolution that overflows
// to a non-finite result is unresolvable (null = property unset).
// The fixture below is the reduction of the watch-page chain.
if (LexborHtmlParser.IsAvailable)
{
    using var nanView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await nanView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width: 800px\">"
        + "<div id=\"bad\" style=\"width: NaNpx; height: NaNpx; margin-left: NaNpx\">"
        + "<div style=\"width: 100%\">"
        + "<div style=\"position: relative\">"
        + "<div id=\"abs\" style=\"position: absolute\">hello</div>"
        + "</div></div></div>"
        + "<div id=\"huge\" style=\"width: 1e999px\"></div>"
        + "</div>"));
    Nct.Layout.Browser.LayoutResult? nanLayout = null;
    Exception? nanError = null;
    try { nanLayout = nanView.Relayout(1280, 800); } catch (Exception ex) { nanError = ex; }
    Check(nanError is null && nanLayout is not null,
        "127: the NaN-width reduction fixture lays out without throwing (was: ArgumentException from FitContent)");
    var nanDoc = nanView.Document!;
    double NanWidth(string id)
    {
        var node = nanDoc.Descendants(nanDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
        return nanLayout!.Fragments.First(f => f.SourceNodeId == node.Id).BorderBox.Width;
    }
    Check(Math.Abs(NanWidth("bad") - 800) < 0.01,
        "127: width: NaNpx is dropped as an invalid declaration - the box takes its auto width (fills the 800px containing block, NaN margin dropped to 0)");
    var absWidth = NanWidth("abs");
    Check(double.IsFinite(absWidth) && absWidth > 0,
        "127: the positioned descendant of the NaN subtree shrink-wraps to a finite fit-content width instead of throwing");
    Check(Math.Abs(NanWidth("huge") - 800) < 0.01,
        "127: width: 1e999px (a literal that overflows double) is likewise invalid - the box takes its auto width");
    Check(!CssLength.TryParse("NaNpx", out _) && !CssLength.TryParse("Infinitypx", out _) && !CssLength.TryParse("-Infinitypx", out _),
        "127: CssLength rejects the NaN/Infinity spellings outright");
    Check(!CssCalc.TryParse("calc(1e999px * 2)", out _) && !CssCalc.TryParse("NaNpx", out _),
        "127: CssCalc rejects overflow literals inside calc and NaN lengths");
    Check(CssLength.TryParse("50%", out var pct127) && pct127.Resolve(new CssLengthContext(16, 16, double.PositiveInfinity, 1280, 800)) is null
        && CssLength.TryParse("10px", out var ten127) && ten127.Resolve(new CssLengthContext(16, 16, 800, 1280, 800)) == 10,
        "127: a percentage resolved against a non-finite base is unresolvable rather than non-finite; ordinary lengths still resolve");
}
else Console.WriteLine("127: skipped (no Lexbor)");
    }

    // ---- 109. hsl() correctness (Report 5, WS4) and the horizontal
    internal static async Task Section109()
    {
// ---- 109. hsl() correctness (Report 5, WS4) and the horizontal
// scrolling slice (WS3): the shared CSS colour parser gains hsl in
// both grammars; layout exposes a scrollable-overflow rect that ink
// overflow cannot enlarge; a wide page paints and hit-tests
// correctly at a horizontal offset.
{
    static bool Near109(CssColor c, double r, double g, double b, double a = 1) =>
        Math.Abs(c.R - r) < 0.01 && Math.Abs(c.G - g) < 0.01 && Math.Abs(c.B - b) < 0.01 && Math.Abs(c.A - a) < 0.01;
    Check(Near109(CssColor.Parse("hsl(120, 100%, 25%)"), 0, 0.5, 0), "109: hsl legacy comma syntax");
    Check(Near109(CssColor.Parse("hsl(120 100% 25%)"), 0, 0.5, 0), "109: hsl modern space syntax");
    Check(Near109(CssColor.Parse("hsla(240, 100%, 50%, 0.5)"), 0, 0, 1, 0.5), "109: hsla legacy alpha");
    Check(Near109(CssColor.Parse("hsl(240 100% 50% / 50%)"), 0, 0, 1, 0.5), "109: hsl modern alpha (slash, percentage)");
    Check(Near109(CssColor.Parse("hsl(480, 100%, 50%)"), 0, 1, 0) && Near109(CssColor.Parse("hsl(-120, 100%, 50%)"), 0, 0, 1),
        "109: hue normalisation wraps past 360 and below 0");
    Check(Near109(CssColor.Parse("hsl(0.5turn 100% 50%)"), 0, 1, 1), "109: hue angle units (turn)");
    Check(Throws<FormatException>(() => CssColor.Parse("hsl(120, 100, 50)")) && Throws<FormatException>(() => CssColor.Parse("hsl(abc, 100%, 50%)")) && !CssColor.TryParse("hsl(1, 2, 3)", out _),
        "109: invalid hsl values are rejected (missing %, non-numeric hue)");
}
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var hslView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await hslView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style>" +
        "<div style=\"background:hsl(120, 100%, 25%);width:200px;height:100px\"></div>" +
        "<div style=\"background:hsl(240 100% 50%);width:200px;height:100px\"></div>" +
        "<p style=\"color:hsl(0, 100%, 50%)\">red text</p>"));
    await hslView.RunScriptsAsync();
    SkiaSharp.SKColor HslPixel(int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        hslView.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var hslBg = HslPixel(100, 50);
    Check(Math.Abs(hslBg.Green - 128) <= 12 && hslBg.Red <= 30 && hslBg.Blue <= 30,
        "109: hsl() background paints (legacy syntax, pixel-verified)");
    var hslBg2 = HslPixel(100, 150);
    Check(hslBg2.Blue >= 240 && hslBg2.Red <= 30 && hslBg2.Green <= 30,
        "109: hsl() background paints (modern syntax, pixel-verified)");
    // Foreground: the hsl-coloured text must actually render red
    // glyphs in its row (scan the text band for a red-dominant
    // pixel — antialiasing keeps some channel headroom).
    var hslTextFound = false;
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        hslView.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        for (int y = 195; y < 240 && !hslTextFound; y++)
            for (int x = 0; x < 300; x++)
            {
                var px = bmp.GetPixel(x, y);
                if (px.Red >= 170 && px.Green <= 110 && px.Blue <= 110) { hslTextFound = true; break; }
            }
    }
    Check(hslTextFound, "109: hsl() foreground (text colour) paints (pixel-verified)");

    // WS3: the wide fixture.
    using var wideView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await wideView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style>" +
        "<div style=\"width:2400px;height:60px;background:#336699\"></div>" +
        "<a href=\"https://example.com/wide\" style=\"display:block;width:200px;height:50px;background:#cc0000;margin-left:1800px\">wide link</a>"));
    await wideView.RunScriptsAsync();
    var wideLayout = wideView.Relayout(800, 600)!;
    Check(wideLayout.ScrollableOverflow.Width >= 2400,
        $"109: layout exposes the scrollable-overflow width ({wideLayout.ScrollableOverflow.Width:0} >= 2400) independently of the 800px layout width");
    Check(wideView.HitTestLink(1900, 80) == "https://example.com/wide",
        "109: hit testing finds the wide link at its document position");
    SkiaSharp.SKColor WidePixel(double scrollX, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, 0);
        wideView.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, 0, (float)scrollX + 800, 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var wideAt0 = WidePixel(0, 300, 80);
    Check(!(wideAt0.Red >= 180 && wideAt0.Green <= 60),
        "109: the wide link is not painted in the unscrolled band");
    var wideAt1600 = WidePixel(1600, 300, 80);
    Check(wideAt1600.Red >= 180 && wideAt1600.Green <= 60,
        "109: after a 1600px horizontal scroll the wide link paints at the shifted position (pixel-verified)");
    // Ink overflow must NOT enlarge the scroll range: a 700px box
    // with a 300px-offset shadow on an 800px viewport.
    using var inkView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await inkView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:700px;height:40px;background:#eeeeee;box-shadow:300px 0 0 #000000\"></div>"));
    await inkView.RunScriptsAsync();
    var inkLayout = inkView.Relayout(800, 600)!;
    Check(inkLayout.ScrollableOverflow.Width <= 801,
        $"109: box-shadow ink overflow does not enlarge the scrollable overflow ({inkLayout.ScrollableOverflow.Width:0} <= viewport)");
    Console.WriteLine("hsl + horizontal checks passed");
}
else Console.WriteLine("109: skipped (no Lexbor/JSC)");
    }

    // ---- 157. rem resolves against the root element's computed
    internal static async Task Section157()
    {
// ---- 157. rem resolves against the root element's computed
// font size (geometry backlog, heights cluster; YouTube parity
// programme). The first equivalent-state kevlar comparison was
// dominated by height deltas with width/x in agreement (median
// |dh| 23.6px, dh positive - NCT taller - in the majority):
// decomposition found the atomic sources in rem-sized text
// (a mini-guide label measured 25.6px in NCT against 16.0 in
// Chrome, exactly a 16px-base line against a 10px-base one).
// Minimal pages isolated it completely: every px-based page
// passed both engines (lines, sizes, line-height forms,
// nesting, flex, grid, strut - font metrics, line-height:normal
// resolution and margin/padding sums are NOT implicated),
// while rem pages mismatched. The mechanism: the rem base was
// the constant 16 everywhere lengths resolve - CssFontSize.
// Resolve (so font-size:1.4rem computed to 22.4px in the
// cascade itself, whatever the root declared), the cascade's
// line-height baking, and DocumentLayout's length contexts
// (Ctx and the ad-hoc transform/clip/line-height sites), which
// variously hardcoded 16 or the element's own size (rem read
// as em). The fix tracks the root element's computed font
// size: the cascade learns it on its preorder walk (the root's
// OWN font-size still resolves rem against the initial value,
// per CSS Values 4) and DocumentLayout takes it from the
// root's computed style as the Engine's rem base. The values
// asserted below are Chrome's, measured on the identical
// pages through the headless compare (Chrome for Testing 158,
// 2026-12-05): root 10px page - 1rem 16.0, 1.4rem 22.4,
// 2rem 32.0, width 20rem 200, height 1rem 10, padding-top
// 2rem 20, line-height 2rem 20, two 1.4rem lines 44.8;
// root font-size:2rem page - root computes to 32px, 1rem
// 51.2 (the 32px control), 0.5rem 25.6; no-root-rule page -
// 1.4rem 35.8 (the default base stays 16).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server157a = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok157"));
    server157a.SetRoot("""
        <html><head><title>157a</title><style>
        html { font-size: 10px; }
        body { margin: 0; }
        div { width: 600px; font-family: Arial; line-height: 1.6; }
        </style></head><body>
        <div id="a-r10" style="font-size:1rem">Typography</div>
        <div id="a-r14" style="font-size:1.4rem">Typography</div>
        <div id="a-r20" style="font-size:2rem">Typography</div>
        <div id="a-px10" style="font-size:10px">Typography</div>
        <div id="a-w" style="font-size:10px;width:20rem;height:1rem"></div>
        <div id="a-pad" style="font-size:10px;padding-top:2rem"></div>
        <div id="a-lhrem" style="font-size:10px;line-height:2rem">Typography</div>
        <div id="a-r14two" style="font-size:1.4rem">Typography<br>Typography</div>
        </body></html>
        """);
    var fetcher157a = new PageFetcher();
    using var view157a = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher157a), fetcher157a, networkGrant);
    await view157a.NavigateAsync(new Uri($"http://127.0.0.1:{server157a.Port}/"));
    await view157a.RunScriptsAsync();
    view157a.Relayout(1024);
    double G157(string expr) => view157a.Evaluate(expr) is double v ? v : -999;
    string S157(string expr) => view157a.Evaluate(expr)?.ToString() ?? "";
    double H157(string id) => G157($"document.getElementById('{id}').offsetHeight");
    Check(S157("getComputedStyle(document.documentElement).fontSize") == "10px",
        "157: the root's computed font size is its declared 10px");
    Check(S157("getComputedStyle(document.getElementById('a-r14')).fontSize") == "14px",
        "157: font-size:1.4rem computes against the root (14px, not the constant-base 22.4px)");
    Check(Math.Abs(H157("a-r10") - 16) < 0.6,
        "157: a 1rem line is the root's 10px at line-height 1.6 (16, Chrome-measured; pre-fix 25.6)");
    Check(Math.Abs(H157("a-r14") - 22.4) < 0.6,
        "157: a 1.4rem line measures 22.4 (Chrome-measured; pre-fix 35.8)");
    Check(Math.Abs(H157("a-r20") - 32) < 0.6,
        "157: a 2rem line measures 32 (Chrome-measured; pre-fix 51.2)");
    Check(Math.Abs(H157("a-r10") - H157("a-px10")) < 0.6,
        "157: the 1rem element and its 10px control measure identically");
    Check(G157("document.getElementById('a-w').offsetWidth") == 200 && H157("a-w") == 10,
        "157: rem in width/height resolves against the root too (20rem = 200, 1rem = 10; pre-fix 320/16)");
    Check(H157("a-pad") == 20,
        "157: rem in padding resolves against the root (padding-top:2rem = 20; pre-fix 32)");
    Check(H157("a-lhrem") == 20,
        "157: rem in line-height resolves against the root (line-height:2rem = 20; pre-fix 32)");
    Check(Math.Abs(H157("a-r14two") - 44.8) < 0.6,
        "157: two 1.4rem lines accumulate at the corrected size (44.8, Chrome-measured; pre-fix 71.7)");

    using var server157b = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok157"));
    server157b.SetRoot("""
        <html><head><title>157b</title><style>
        html { font-size: 2rem; }
        body { margin: 0; }
        div { width: 600px; font-family: Arial; line-height: 1.6; }
        </style></head><body>
        <div id="b-r10" style="font-size:1rem">Typography</div>
        <div id="b-r05" style="font-size:0.5rem">Typography</div>
        <div id="b-px32" style="font-size:32px">Typography</div>
        </body></html>
        """);
    var fetcher157b = new PageFetcher();
    using var view157b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher157b), fetcher157b, networkGrant);
    await view157b.NavigateAsync(new Uri($"http://127.0.0.1:{server157b.Port}/"));
    await view157b.RunScriptsAsync();
    view157b.Relayout(1024);
    double HB157(string id) => view157b.Evaluate($"document.getElementById('{id}').offsetHeight") is double v ? v : -999;
    Check(view157b.Evaluate("getComputedStyle(document.documentElement).fontSize")?.ToString() == "32px",
        "157: the root's own font-size:2rem resolves against the initial value (32px, not 64px)");
    Check(Math.Abs(HB157("b-r10") - 51.2) < 0.6 && Math.Abs(HB157("b-r10") - HB157("b-px32")) < 0.6,
        "157: below the root, 1rem is the root's computed 32px (51.2, the 32px control; Chrome-measured)");
    Check(Math.Abs(HB157("b-r05") - 25.6) < 0.6,
        "157: 0.5rem below a 2rem root is 16px (25.6, Chrome-measured)");

    using var server157c = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok157"));
    server157c.SetRoot("""
        <html><head><title>157c</title><style>
        body { margin: 0; }
        div { width: 600px; font-family: Arial; line-height: 1.6; }
        </style></head><body>
        <div id="d-r14" style="font-size:1.4rem">Typography</div>
        </body></html>
        """);
    var fetcher157c = new PageFetcher();
    using var view157c = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher157c), fetcher157c, networkGrant);
    await view157c.NavigateAsync(new Uri($"http://127.0.0.1:{server157c.Port}/"));
    await view157c.RunScriptsAsync();
    view157c.Relayout(1024);
    Check(Math.Abs((view157c.Evaluate("document.getElementById('d-r14').offsetHeight") is double dv ? dv : -999) - 35.8) < 0.6,
        "157: with no root font size declared, the rem base stays the initial 16 (1.4rem = 22.4px, 35.8; Chrome-measured)");

    Console.WriteLine("rem root font size checks passed");
}
else Console.WriteLine("157: skipped (no Lexbor/JSC)");
    }

    // ---- 178. The ex length unit (simple-first geometry stage,
    internal static async Task Section178()
    {
// ---- 178. The ex length unit (simple-first geometry stage,
// step 2, cluster K1 signature 3's real mechanism). CssLengthUnit
// had no Ex: 1ex failed to parse and any ex length silently
// resolved to nothing -- on sqlite.org the sponsor images'
// padding:1ex vanished, leaving their boxes one padding short on
// every side (the census read the residue as an SVG sizing
// error; the sponsors are raster images, and their order is
// randomized per load). Ex now resolves against the font's
// x-height, measured through the text measurer like ch, with the
// host supplying real metrics (and the CSS half-em fallback when
// a font carries no x-height).
{
    var ctx178 = new CssLengthContext(16, 16, null, 1280, 800, 0, ExSize: 7);
    Check(CssCalc.Parse("2ex").ResolveLength(ctx178) == 14,
        "178: calc 2ex resolves against the context x-height");
    Check(CssLength.Parse("1.5ex").Resolve(ctx178) == 10.5,
        "178: 1.5ex resolves against the context x-height");
    Check(CssLength.Parse("1ex").Resolve(new CssLengthContext(16, 16, null, 1280, 800)) is null,
        "178: ex without a measured x-height is unset, like ch");
    Console.WriteLine("ex unit checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher178 = new K1ImageFetcher();
    using var view178 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher178), fetcher178, networkGrant);
    await view178.NavigateAsync(new Uri("https://k1-178.test/"));
    for (var i = 0; i < 300 && view178.ImageCount < 1; i++) { view178.PumpScriptTasks(); await Task.Delay(10); }
    view178.Relayout(1280, 800);
    double Rect178(string id, string dim) => double.Parse((string)view178.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    double padW178 = Rect178("x1", "width") - 200, padH178 = Rect178("x1", "height") - 100;
    Check(padW178 > 8 && padW178 < 22,
        $"178: padding:1ex on a 200x100 image adds a real padding (total width delta {padW178}, want twice a 16px font's x-height)");
    Check(Math.Abs(padW178 - padH178) < 0.6,
        $"178: the ex padding is the same on both axes (width delta {padW178}, height delta {padH178})");
    Check(Math.Abs(Rect178("x2", "width") - 5 * padW178) < 1.2,
        $"178: width:10ex uses the same x-height (got {Rect178("x2", "width")}, want {5 * padW178})");
    Console.WriteLine("ex layout checks passed");
}
else Console.WriteLine("178: layout part skipped (no Lexbor/JSC)");
    }

    // 202: min()/max()/clamp() in the shared value layer (simple-first
    internal static async Task Section202()
    {
// 202: min()/max()/clamp() in the shared value layer (simple-first
// geometry stage, block step 4; family C). A CssCalc linear sum
// cannot order mixed units before a resolution context exists, so
// a value carrying a math function keeps a node tree whose leaves
// are plain sums and numbers, and the ordering happens in
// ResolveLength against the caller's context: percentages inside
// a function resolve against the same base as a sum's own
// percentage terms, deferred to resolution time. An argument that
// cannot resolve makes the whole value unresolvable -- the answer
// Chrome gives for a percentage height against an indefinite base
// (the declaration behaves as automatic; the percentage does not
// resolve to 0). All-number functions fold to a plain number at
// parse time. Chrome references for every value below were
// fixture-pinned at a 1280x800 viewport in a 1000px container
// (fx202): min(200px, 50%) 200, max 500, the clamp pair 300/200,
// clamp(300px, 100px, 200px) 300, the indefinite-percentage height
// at its 30px content height.
{
    var ctx202 = new CssLengthContext(16, 16, 1000, 1280, 800);
    var ctx202NoBase = new CssLengthContext(16, 16, null, 1280, 800);
    bool Near202(double? value, double want) => value is { } v && Math.Abs(v - want) < 0.01;
    Check(Near202(CssCalc.Parse("min(200px, 50%)").ResolveLength(ctx202), 200)
        && Near202(CssCalc.Parse("max(200px, 50%)").ResolveLength(ctx202), 500),
        "202: min(200px, 50%) resolves to 200 and max(200px, 50%) to 500 against a 1000px base");
    Check(Near202(CssCalc.Parse("clamp(200px, 50%, 300px)").ResolveLength(ctx202), 300)
        && Near202(CssCalc.Parse("clamp(200px, 10%, 300px)").ResolveLength(ctx202), 200),
        "202: clamp() takes the maximum at 50% and the minimum at 10% of a 1000px base");
    Check(Near202(CssCalc.Parse("clamp(300px, 100px, 200px)").ResolveLength(ctx202), 300),
        "202: clamp() with a minimum above the maximum yields the minimum");
    Check(Near202(CssCalc.Parse("min(123px)").ResolveLength(ctx202), 123)
        && Near202(CssCalc.Parse("max(10px, 25%, 90px, 5em)").ResolveLength(ctx202), 250),
        "202: a single-argument min() and a four-argument mixed-unit max() (25% of 1000) resolve");
    Check(Near202(CssCalc.Parse("min(30em, 250px)").ResolveLength(new CssLengthContext(10, 16, 1000, 1280, 800)), 250),
        "202: min(30em, 250px) at a 10px font resolves the em against the context font (300) and takes 250");
    Check(Near202(CssCalc.Parse("calc(min(400px, 60%) + 10px)").ResolveLength(ctx202), 410)
        && Near202(CssCalc.Parse("min(calc(100px + 50px), 200px)").ResolveLength(ctx202), 150),
        "202: functions nest in both directions (a min() inside calc(), a calc() inside min())");
    Check(Near202(CssCalc.Parse("clamp(100px, min(50%, 450px), 400px)").ResolveLength(ctx202), 400)
        && Near202(CssCalc.Parse("max(min(clamp(50px, 200px, 150px), 120px), 90px)").ResolveLength(ctx202), 120),
        "202: functions nest inside functions (clamp of a min, max of a min of a clamp)");
    Check(Near202(CssCalc.Parse("calc(max(100px, 20%) * 2)").ResolveLength(ctx202), 400)
        && Near202(CssCalc.Parse("calc(min(500px, 90%) / 2)").ResolveLength(ctx202), 250),
        "202: arithmetic over a function node (a product and a quotient of a min()/max())");
    Check(Near202(CssCalc.Parse("calc(100px + max(50%, 10px))").ResolveLength(ctx202), 600)
        && Near202(CssCalc.Parse("calc(min(600px, 80%) / max(2, 4))").ResolveLength(ctx202), 150)
        && Near202(CssCalc.Parse("calc(600px / min(2, 4))").ResolveLength(ctx202), 300),
        "202: a function as an addend, and folded number functions as a divisor and a factor's peer");
    Check(CssCalc.Parse("min(2, 3)").IsNumber && CssCalc.Parse("min(2, 3)").Number == 2
        && CssCalc.Parse("clamp(1, 2.5, 2)").IsNumber && CssCalc.Parse("clamp(1, 2.5, 2)").Number == 2
        && Near202(CssCalc.Parse("calc(min(2, 3) * 100px)").ResolveLength(ctx202), 200),
        "202: all-number min()/clamp() fold to plain numbers at parse time and scale lengths in calc()");
    Check(Near202(CssFontSize.Resolve("clamp(2rem, 3.8vw, 2.2rem)", 16, 16, 1280, 800), 35.2),
        "202: the Gutenberg slogan clamp(2rem, 3.8vw, 2.2rem) resolves to 35.2px at a 1280px viewport");
    Check(CssCalc.Parse("min(200px, 50%)").ResolveLength(ctx202NoBase) is null
        && CssCalc.Parse("max(200px, 50%)").ResolveLength(ctx202NoBase) is null
        && Near202(CssCalc.Parse("min(200px, 300px)").ResolveLength(ctx202NoBase), 200),
        "202: a percentage argument with no base leaves the whole function unresolvable (deferred resolution); a percentage-free function still resolves");
    Check(Near202(CssCalc.Parse("calc(min(200px, 50%) * 0)").ResolveLength(ctx202NoBase), 0),
        "202: a zero factor settles a product over an unresolvable function, as scaling a plain sum to zero terms does");
    Check(Near202(CssCalc.Parse("min(-10px, 5px)").ResolveLength(ctx202), -10)
        && Near202(CssCalc.Parse("max(-10px, -25px)").ResolveLength(ctx202), -10),
        "202: negative arguments order as numbers (min(-10px, 5px) is -10; the fx202 margin probe in Chrome)");
    Check(!CssCalc.TryParse("min(100px, 5)", out _) && !CssCalc.TryParse("min(5, 100px)", out _)
        && !CssCalc.TryParse("clamp(1px, 2px)", out _) && !CssCalc.TryParse("clamp(1px, 2px, 3px, 4px)", out _)
        && !CssCalc.TryParse("min()", out _) && !CssCalc.TryParse("max()", out _) && !CssCalc.TryParse("min(100px,)", out _),
        "202: mixed-type arguments, wrong argument counts and empty argument lists are invalid values");
    Check(!CssCalc.TryParse("calc(min(100px, 5) + 10px)", out _) && !CssCalc.TryParse("min(100px, 10deg)", out _)
        && !CssCalc.TryParse("calc(100px / min(0, 0))", out _),
        "202: an invalid function poisons its calc(), an unknown unit is invalid, and a folded zero divisor is division by zero");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var calc202Fetcher = new Calc202Fetcher();
    using var calc202View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), calc202Fetcher), calc202Fetcher, networkGrant);
    await calc202View.NavigateAsync(new Uri("http://calc202.test/"));
    double CW202(string id) => double.Parse((string)calc202View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double CH202(string id) => double.Parse((string)calc202View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(CW202("a") - 200) < 0.01, $"202: page: width min(200px, 50%) in a 1000px container reads 200 (got {CW202("a")})");
    Check(Math.Abs(CW202("b") - 300) < 0.01, $"202: page: width clamp(200px, 50%, 300px) reads 300 (got {CW202("b")})");
    Check(Math.Abs(CW202("c") - 410) < 0.01, $"202: page: width calc(min(400px, 60%) + 10px) reads 410 (got {CW202("c")})");
    Check(Math.Abs(CW202("d") - 1000) < 0.01, $"202: page: width min(100px, 5) is invalid and the box stays automatic at 1000 (got {CW202("d")})");
    Check(Math.Abs(CH202("e") - 38.72) < 0.01, $"202: page: the slogan clamp resolves the font size to 35.2px (a 1.1 line-height reads 38.72, got {CH202("e")}; the unimplemented clamp read 17.6)");
    Check(Math.Abs(CH202("f") - 20) < 0.01, $"202: page: line-height min(2, 3) at a 10px font reads 20 (got {CH202("f")})");
    Check(Math.Abs(CH202("g") - 30) < 0.01, $"202: page: height min(200px, 50%) against an indefinite base behaves as automatic and reads its 30px content height (got {CH202("g")})");
    Check(Math.Abs(CW202("h") - 130) < 0.01, $"202: page: padding-left clamp(10px, 5%, 30px) on a 100px box reads 130 (got {CW202("h")})");
}
else Console.WriteLine("202: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 271: the layout grid (register LED-126 item 1) and the invalid
    internal static async Task Section271()
    {
// 271: the layout grid (register LED-126 item 1) and the invalid
// keyword rule (LED-126 item 4, the python.org pre) and the
// min-content of a nowrap inline run (item 2, the Commons table).
// Chrome's layout
// geometry lives on a 1/64 px fixed-point grid (LayoutUnit): a CSS
// length, once resolved against its context, is rounded to the
// nearest 1/64 before it takes part in layout. NCT resolved at full
// double precision, so six floats of width:16.6667% inside a 1176 px
// container measured 196.000392 px each and the sixth no longer fit
// its row (python.org's footer sitemap in its no-script CSS form:
// Chrome places all six in the first row). Resolved lengths now
// quantize at CssLength.Resolve / CssCalc.ResolveLength
// (LayoutGrid.Quantize); font-size resolution is exempt -- Chrome
// keeps the computed font size itself at full float precision and
// grids only the geometry derived from it (the UA button's
// 13.3333 px: quantizing the size shrank the content-sized button
// in ParityChecks by 0.0104). The fixture below is the sitemap
// construction itself; Chrome 158 measures (Arial): every float
// 196 wide, f6 at (980, 0), f7 tucked under f6 at (980, 286.375),
// f8 dropped below f7 to (0, 536.75), the UL 7 tall (its floats are
// NOT contained -- the live page's 545 px UL height is set inline
// by the site's Masonry script, not by CSS), the clearfix wrapper
// 787.125 tall. Before the fix NCT placed f6 at (784, 321.375),
// f7 at (0, 607.75), f8 at (196, 607.75) and the wrapper at 858.125.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    Check(CssCalc.Parse("16.6667%").ResolveLength(new CssLengthContext(16, 16, 1176, 1280, 800)) == 196,
        "271: a percentage length resolves onto the 1/64 layout grid (16.6667% of 1176 is exactly 196, not 196.000392)");
    Check(CssLength.Parse("10.008px").Resolve(new CssLengthContext(16, 16, null, 1280, 800)) == 10.015625,
        "271: a fractional px length rounds to the nearest 1/64 (10.008px becomes 10.015625)");
    Check(CssFontSize.Resolve("13.3333px", 16, 16, 1280, 800) is { } fs271 && Math.Abs(fs271 - 13.3333) < 0.0001 && Math.Abs(fs271 - 13.328125) > 0.001,
        "271: font-size resolution stays off the grid (13.3333px resolves to itself, not to 13.328125)");
    Check(CssLength.Parse("1.3125em").Resolve(new CssLengthContext(14, 16, null, 1280, 800)) == 18.375,
        "271: an em length whose product already sits on the grid is unchanged (1.3125em at 14px = 18.375)");
    // Item 3 of the same register row (the gov.uk half): a media
    // query keyword may abut a closing parenthesis with no
    // whitespace -- gov.uk's homepage stylesheet carries
    // "@media(min-width: 20em)and (min-width: 40.0625em)" for its
    // floated two-thirds search column. The parser split queries
    // on a whitespace-bounded "and", glued the two conditions
    // into one garbage feature, and the rule never matched (live:
    // the search column at 990 wide against Chrome's 660). The
    // split now tokenizes: "and" joins at parenthesis depth zero
    // when it is an identifier token, and "and(" is a function
    // token, not the keyword -- Chrome rejects those queries too
    // (measured: both glued forms stay unapplied at 1280).
    var mq271 = new CssMediaContext(1280, 800);
    Check(CssStylesheetParser.TryParseMediaCondition("(min-width: 20em)and (min-width: 40.0625em)") is { } mqA && mq271.Matches(mqA),
        "271: a media query whose and abuts the closing parenthesis still joins ((min-width: 20em)and (min-width: 40.0625em) matches at 1280)");
    Check(CssStylesheetParser.TryParseMediaCondition("(min-width: 20em) and (min-width: 40.0625em)") is { } mqB && mq271.Matches(mqB),
        "271: the whitespace form of the same query matches as the control");
    Check(CssStylesheetParser.TryParseMediaCondition("(min-width: 20em)and(min-width: 40.0625em)") is { } mqC && !mq271.Matches(mqC),
        "271: and( is a function token, not the keyword -- the glued query does not match (Chrome agrees)");
    Check(CssStylesheetParser.TryParseMediaCondition("(orientation: landscape)") is { } mqD && mqD.Alternatives.Count == 1 && mqD.Alternatives[0].Features.Count == 1 && mqD.Alternatives[0].Features[0].Feature == "orientation",
        "271: the and inside a parenthesized value (landscape) is never read as a join");
    var s271Fetcher = new G271Fetcher();
    using var s271View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s271Fetcher), s271Fetcher, networkGrant);
    await s271View.NavigateAsync(new Uri("http://g271.test/"));
    double X271(string id) => double.Parse((string)s271View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y271(string id) => double.Parse((string)s271View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double W271(string id) => double.Parse((string)s271View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H271(string id) => double.Parse((string)s271View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    bool Near271(double v, double want) => Math.Abs(v - want) < 0.6;
    Check(Near271(X271("f6"), 980) && Near271(Y271("f6"), 0) && Near271(W271("f6"), 196),
        $"271: the sixth 16.6667% float stays in the first row at exactly 196 wide (f6 at ({X271("f6")}, {Y271("f6")}) w {W271("f6")}; before the fix it dropped below f5)");
    Check(Near271(X271("f7"), 980) && Near271(Y271("f7"), 286.375),
        $"271: the seventh float tucks under the sixth (f7 at ({X271("f7")}, {Y271("f7")}) want (980, 286.375))");
    Check(Near271(X271("f8"), 0) && Near271(Y271("f8"), 536.75),
        $"271: the eighth float drops below the seventh to the left edge (f8 at ({X271("f8")}, {Y271("f8")}) want (0, 536.75))");
    Check(Near271(H271("sm"), 7),
        $"271: the float container itself stays 7 tall -- floats are not contained by a plain block (sm h {H271("sm")}; the live 545 is script-set, not CSS)");
    Check(Near271(H271("wrap"), 787.125),
        $"271: the clearfix wrapper contains the floats including their bottom margins (wrap h {H271("wrap")} want 787.125)");
    // The invalid keyword rule: python.org's pre carries
    // "white-space: pre-wrap; white-space: -moz-pre-wrap !important;
    // white-space: -pre-wrap; white-space: -o-pre-wrap". The three
    // vendor values are invalid for white-space, so a browser drops
    // those declarations and pre-wrap stands; NCT offered the
    // !important one, the text walker read the unknown keyword as
    // normal flow, and the pre's ten lines merged into wrapped
    // prose (live: 442x120 against Chrome's 442x240, exactly half).
    // Keyword-grammar declarations are now validated at the
    // cascade's offer (CssSupports.IsValidKeywordValue), the same
    // rule the display filter already applied. Chrome 158 measures
    // all three pres below at 120 (six 20px lines, no padding).
    using var s271bView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s271Fetcher), s271Fetcher, networkGrant);
    await s271bView.NavigateAsync(new Uri("http://g271b.test/"));
    double H271b(string id) => double.Parse((string)s271bView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double X271b(string id) => double.Parse((string)s271bView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    Check(Near271(H271b("pa"), 120),
        $"271: a pre whose white-space chain ends in invalid vendor keywords keeps its valid pre-wrap (pa h {H271b("pa")} want 120; before the fix the !important vendor value won and the lines merged into wrapped prose)");
    Check(Near271(H271b("pb"), 120),
        $"271: the plain pre-wrap control stands at the same height (pb h {H271b("pb")} want 120)");
    Check(Near271(H271b("pc"), 120),
        $"271: a pre whose only white-space declaration is invalid falls back to the UA sheet's pre (pc h {H271b("pc")} want 120)");
    Check(Near271(X271b("fb"), 300),
        $"271: an invalid keyword in another property drops the same way (fb x {X271b("fb")} want 300: float:bogus dropped, float:right stands; before the fix the bogus value won and the box stayed in flow at x 0)");
    // Item 2 of the same register row: the min-content of a nowrap
    // inline run. A table cell with white-space: nowrap holding a
    // row of inline-blocks has min-content == max-content -- no
    // break opportunity exists inside the run. The min-content
    // walk took the widest single item instead, and the auto
    // table distribution starved the column below its min-content
    // (live Commons: the actions cell at 383.8 against Chrome's
    // 426, its row overflowing leftward out of the cell). The
    // distribution rule itself already matched Chrome's measured
    // rule; only the intrinsic input was wrong.
    using var s271cView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s271Fetcher), s271Fetcher, networkGrant);
    await s271cView.NavigateAsync(new Uri("http://g271c.test/"));
    double W271c(string id) => double.Parse((string)s271cView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double Y271c(string id) => double.Parse((string)s271cView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    Check(Near271(W271c("tc"), 600),
        $"271: the table takes its specified 600px width (tc w {W271c("tc")})");
    Check(Math.Abs(W271c("cb") - (W271c("cu") + 2)) < 0.6,
        $"271: the nowrap cell is sized to its unwrapped row plus its padding (cb {W271c("cb")} vs row {W271c("cu")} + 2; before the fix the cell measured at its widest item and the row overflowed the cell)");
    Check(W271c("cb") > W271c("l3") + 100,
        $"271: the nowrap cell's min-content sums its inline-block items rather than taking the widest one (cb {W271c("cb")} vs widest item {W271c("l3")})");
    Check(Math.Abs(W271c("ca") + W271c("cb") - 600) < 0.6,
        $"271: the wrappable cell takes the remainder of the table width (ca {W271c("ca")} + cb {W271c("cb")})");
    Check(Math.Abs(Y271c("l1") - Y271c("l3")) < 0.6,
        $"271: the nowrap row stays on one line inside its cell (l1 y {Y271c("l1")}, l3 y {Y271c("l3")})");
}
else Console.WriteLine("271: skipped (native engines unavailable)");
    }

    // Section 285: named colours + legacy colour parsing (surface 2).
    internal static async Task Section285()
    {
// Section 285: named colours + legacy colour parsing (surface 2).
// The shared parser (engine CssColor) carries the full CSS Color 4
// section 6.1 table (148 keywords) and the HTML legacy colour rules; the
// exhaustive pins live in the engine ParityChecks. This section pins
// the browser-visible representatives: a named colour through
// cascade to paint, canvas agreement for the motivating defect's
// keywords (lime and cyan failed in the shared parser until this
// surface; canvas has delegated to the shared parser since
// section 273, so these pins lock canvas agreement through that
// shared path), and the
// bgcolor presentational hint through the legacy rules (chucknorris
// paints #c00000; transparent still maps to no hint, as before).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    static bool Near285(CssColor c, double r, double g, double b, double a = 1, double tol = 0.01) =>
        Math.Abs(c.R - r) <= tol && Math.Abs(c.G - g) <= tol && Math.Abs(c.B - b) <= tol && Math.Abs(c.A - a) <= tol;
    Check(Near285(CssColor.Parse("lime"), 0, 1, 0), "285: the shared parser resolves lime to #00ff00");
    Check(Near285(CssColor.Parse("cyan"), 0, 1, 1) && CssColor.Parse("cyan") == CssColor.Parse("aqua"), "285: the shared parser resolves cyan to #00ffff, the aqua alias");
    Check(CssColor.Parse("rebeccapurple") == CssColor.Parse("#663399") && CssColor.Parse("grey") == CssColor.Parse("#808080"), "285: the shared parser resolves rebeccapurple and the grey spelling");
    using var namedView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new NamedColour285Fetcher()), pageCapabilities: networkGrant);
    await namedView.NavigateAsync(new Uri("https://named285.test/"));
    Check((string?)namedView.Evaluate("window.__limeStyle") == "lime", "285: canvas fillStyle round-trips the lime keyword");
    Check((string?)namedView.Evaluate("window.__cyanStyle") == "cyan", "285: canvas fillStyle round-trips the cyan keyword");
    namedView.Relayout(800, 600);
    static (double X, double Y, double W, double H) Box285(BrowserPageView view, string id)
    {
        var node = view.Document!.Descendants(view.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = view.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.X, box.Y, box.Width, box.Height);
    }
    var limeBox = Box285(namedView, "namedlime");
    var cyanBox = Box285(namedView, "namedcyan");
    var canvasBox = Box285(namedView, "cv285");
    using var namedSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    namedView.Paint(namedSurface.Canvas, 800);
    namedSurface.Canvas.Flush();
    using var namedSnapshot = namedSurface.Snapshot();
    using var namedBitmap = SkiaSharp.SKBitmap.FromImage(namedSnapshot);
    var limePx = namedBitmap.GetPixel((int)(limeBox.X + 50), (int)(limeBox.Y + 10));
    Check(limePx.Green > 200 && limePx.Red < 60 && limePx.Blue < 60, $"285: a named cascade colour paints (lime div pixel {limePx})");
    var cyanPx = namedBitmap.GetPixel((int)(cyanBox.X + 50), (int)(cyanBox.Y + 10));
    Check(cyanPx.Green > 200 && cyanPx.Blue > 200 && cyanPx.Red < 60, $"285: a named cascade colour paints (cyan div pixel {cyanPx})");
    var canvasLimePx = namedBitmap.GetPixel((int)(canvasBox.X + 10), (int)(canvasBox.Y + 10));
    Check(canvasLimePx.Green > 200 && canvasLimePx.Red < 60 && canvasLimePx.Blue < 60, $"285: canvas agrees with the shared parser on lime (pixel {canvasLimePx})");
    var canvasCyanPx = namedBitmap.GetPixel((int)(canvasBox.X + 30), (int)(canvasBox.Y + 10));
    Check(canvasCyanPx.Green > 200 && canvasCyanPx.Blue > 200 && canvasCyanPx.Red < 60, $"285: canvas agrees with the shared parser on cyan (pixel {canvasCyanPx})");
    var pageBg = namedView.PageBackground();
    Check(pageBg.Red == 192 && pageBg.Green == 0 && pageBg.Blue == 0, $"285: bgcolor chucknorris paints through the legacy rules (page background {pageBg})");
    Console.WriteLine("Browser named-colour checks passed");
}
else Console.WriteLine("285: skipped (native engines unavailable)");
    }
}
