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

sealed class FlexColumnFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + ".col { display: flex; flex-direction: column; }"
        + ".grow { flex-grow: 1; height: 30px; }"
        + ".fixed { height: 50px; }"
        + "</style></head><body>"
        + "<div class=\"col\"><div class=\"grow\">first</div><div class=\"fixed\">second</div></div>"
        + "<div>after</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 75's fetcher: one flex item whose min-width
/// exceeds its percentage max-width at the check's viewport.</summary>
sealed class FlexClampFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body><div style=\"display:flex\"><div id=\"it\" style=\"min-width:595px;max-width:50%;height:10px\"></div></div></body></html>")));
}

/// <summary>Serves the section 207 page: flex-wrap line breaking
/// against a min-width clamp (the Wikipedia sister-projects shape),
/// a max-width clamp, and an unclamped control.</summary>
sealed class Flex207Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        "#ca { display: flex; flex-wrap: wrap; width: 950px; }" +
        "#ca > div { flex: 1 0 25%; min-width: 320px; height: 20px; }" +
        "#cb { display: flex; flex-wrap: wrap; width: 500px; }" +
        "#cb > div { flex: 0 0 60%; max-width: 200px; height: 20px; }" +
        "#cc { display: flex; flex-wrap: wrap; width: 500px; }" +
        "#cc > div { flex: 0 0 100px; height: 20px; }" +
        "</style></head><body>" +
        "<div id=\"ca\"><div id=\"a1\"></div><div id=\"a2\"></div><div id=\"a3\"></div><div id=\"a4\"></div><div id=\"a5\"></div><div id=\"a6\"></div></div>" +
        "<div id=\"cb\"><div id=\"b1\"></div><div id=\"b2\"></div><div id=\"b3\"></div><div id=\"b4\"></div></div>" +
        "<div id=\"cc\"><div id=\"c1\"></div><div id=\"c2\"></div><div id=\"c3\"></div><div id=\"c4\"></div></div>" +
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

/// <summary>Serves the section 208 page: flex auto margins in
/// every absorbing shape -- main-axis end/start push, both-sides
/// centring, a cross-axis push, the column direction, auto against
/// justify-content, and a no-auto control.</summary>
sealed class Flex208Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        "#fa { display: flex; width: 600px; height: 20px; }" +
        "#a1 { width: 100px; height: 20px; margin-right: auto; }" +
        "#a2 { width: 100px; height: 20px; }" +
        "#fb { display: flex; width: 600px; height: 20px; }" +
        "#b1 { width: 100px; height: 20px; margin-left: auto; }" +
        "#b2 { width: 100px; height: 20px; }" +
        "#fc { display: flex; width: 600px; height: 20px; }" +
        "#c1 { width: 100px; height: 20px; margin-left: auto; margin-right: auto; }" +
        "#fd { display: flex; width: 600px; height: 100px; }" +
        "#d1 { width: 100px; height: 20px; margin-top: auto; }" +
        "#fe { display: flex; width: 600px; height: 20px; justify-content: flex-end; }" +
        "#e1 { width: 100px; height: 20px; margin-right: auto; }" +
        "#e2 { width: 100px; height: 20px; }" +
        "#ff { display: flex; flex-direction: column; width: 100px; height: 300px; }" +
        "#f1 { height: 50px; margin-top: auto; }" +
        "#fg { display: flex; width: 600px; height: 20px; justify-content: flex-end; }" +
        "#g1 { width: 100px; height: 20px; }" +
        "#g2 { width: 100px; height: 20px; }" +
        "</style></head><body>" +
        "<div id=\"fa\"><div id=\"a1\"></div><div id=\"a2\"></div></div>" +
        "<div id=\"fb\"><div id=\"b1\"></div><div id=\"b2\"></div></div>" +
        "<div id=\"fc\"><div id=\"c1\"></div></div>" +
        "<div id=\"fd\"><div id=\"d1\"></div></div>" +
        "<div id=\"fe\"><div id=\"e1\"></div><div id=\"e2\"></div></div>" +
        "<div id=\"ff\"><div id=\"f1\"></div></div>" +
        "<div id=\"fg\"><div id=\"g1\"></div><div id=\"g2\"></div></div>" +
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

/// <summary>Serves the section 209 page: an inline-flex anchor
/// holding an image and text (the OpenStreetMap title shape), a
/// whitespace-only run between flex items, two images in a flex
/// row, a whitespace run inside a grid, and the pre / pre-wrap
/// whitespace shapes.</summary>
sealed class Flex209Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        "h1 { display: flex; align-items: center; margin: 0; font-size: 20px; }" +
        "a.icon-link { display: inline-flex; gap: 4px; align-items: center; }" +
        "#b { display: inline-flex; gap: 4px; align-items: center; }" +
        "#c { display: flex; width: 400px; }" +
        "#d { display: grid; grid-template-columns: auto auto; gap: 4px; }" +
        "#e { display: flex; white-space: pre; gap: 4px; }" +
        "#f { display: flex; white-space: pre-wrap; gap: 4px; }" +
        "</style></head><body>" +
        "<h1 id=\"t\"><a class=\"icon-link\" id=\"a\" href=\"#\"><img id=\"im\" width=\"30\" height=\"35\" src=\"x.png\" alt=\"\"> OpenStreetMap</a></h1>" +
        "<div><a id=\"b\" href=\"#\"><span id=\"bs1\">First</span> <span id=\"bs2\">Second</span></a></div>" +
        "<div id=\"c\"><img id=\"cim\" width=\"30\" height=\"35\" src=\"x.png\" alt=\"\"><img id=\"cim2\" width=\"30\" height=\"35\" src=\"x.png\" alt=\"\"></div>" +
        "<div id=\"d\"><span id=\"g1\">First</span> <span id=\"g2\">Second</span></div>" +
        "<div id=\"e\"><span id=\"p1\">A</span> <span id=\"p2\">B</span></div>" +
        "<div id=\"f\"><span id=\"q1\">A</span> <span id=\"q2\">B</span></div>" +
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

/// <summary>Serves the section 226 page: column flex rows
/// (the Codex radio shape) holding an inline-flex label, a
/// plain block, an inline-block, and a flex-start label.</summary>
sealed class FlexColumn226Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + "#panel { width: 164px; }"
        + ".radio { display: flex; flex-direction: column; margin-bottom: 6px; position: relative; min-height: 20px; }"
        + ".icon { position: absolute; left: 0; width: 18px; height: 18px; }"
        + ".lab { display: inline-flex; padding-left: 26px; }"
        + ".ib { display: inline-block; }"
        + "</style></head><body>"
        + "<div id=\"panel\">"
        + "<div class=\"radio\" id=\"r1\"><span class=\"icon\"></span><label class=\"lab\" id=\"l1\">Automatic</label></div>"
        + "<div class=\"radio\" id=\"r2\"><span class=\"icon\"></span><div id=\"l2\">Plain block child</div></div>"
        + "<div class=\"radio\" id=\"r3\"><span class=\"icon\"></span><span class=\"ib\" id=\"l3\">Inline-block child</span></div>"
        + "<div class=\"radio\" id=\"r4\"><span class=\"icon\"></span><label class=\"lab\" id=\"l4\" style=\"align-self: flex-start\">No-stretch label</label></div>"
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

/// <summary>Serves the section 228 page: two flex:1 box
/// pairs with unequal contents (shorthand and basis-0
/// longhand) and the flex search form whose lone input and
/// button are inline-level elements.</summary>
sealed class FlexMin228Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + ".row { display: flex; gap: 30px; width: 1152px; }"
        + ".a { flex: 1; padding: 20px; }"
        + ".b { flex-grow: 1; flex-shrink: 1; flex-basis: 0%; padding: 20px; }"
        + ".search-form { display: flex; width: 500px; }"
        + ".search-input { padding: 9px 16px; border: 2px solid #333; width: 100%; font-size: 14px; }"
        + ".search-button { border: none; padding: 0px 24px; font-size: 16px; }"
        + "</style></head><body>"
        + "<div class=\"row\"><div class=\"a\" id=\"b1\">A considerably longer text content for the first box with many words in it to measure</div><div class=\"a\" id=\"b2\">Short text</div></div>"
        + "<div class=\"row\"><div class=\"b\" id=\"c1\">A considerably longer text content for the first box with many words in it to measure</div><div class=\"b\" id=\"c2\">Short text</div></div>"
        + "<form class=\"search-form\"><input class=\"search-input\" id=\"si\" type=\"text\" name=\"query\"><button class=\"search-button\" id=\"sb\" type=\"submit\">Search</button></form>"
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

sealed class Flow251Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
.howlist { display: flex; flex-direction: column; align-items: stretch; }
.how { height: 50px; }
@media (min-width: 480px) {
  .howlist { flex-flow: row wrap; }
  .how { flex: 1 1 50%; }
}
@media (min-width: 1024px) {
  .how { flex: 1 1 0%; }
  .howlist { flex-wrap: nowrap; }
}
.wraponly { display: flex; flex-flow: wrap; width: 500px; }
.wraponly .it { width: 200px; height: 30px; }
.dironly { display: flex; flex-flow: column; width: 500px; }
.dironly .it { width: 200px; height: 30px; }
.revorder { display: flex; flex-flow: wrap row; width: 500px; }
.revorder .it { width: 200px; height: 30px; }
.varflow { display: flex; flex-flow: var(--ff); width: 500px; --ff: row wrap; }
.varflow .it { width: 200px; height: 30px; }
</style></head><body>
<div class="howlist" id="hl"><div class="how" id="h1">1</div><div class="how" id="h2">2</div><div class="how" id="h3">3</div><div class="how" id="h4">4</div></div>
<div class="wraponly" id="wo"><div class="it" id="w1">1</div><div class="it" id="w2">2</div><div class="it" id="w3">3</div></div>
<div class="dironly" id="do"><div class="it" id="d1">1</div><div class="it" id="d2">2</div><div class="it" id="d3">3</div></div>
<div class="revorder" id="ro"><div class="it" id="r1">1</div><div class="it" id="r2">2</div><div class="it" id="r3">3</div></div>
<div class="varflow" id="vf"><div class="it" id="v1">1</div><div class="it" id="v2">2</div><div class="it" id="v3">3</div></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class RowStretch251bFetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
html,body{height:100%}body{margin:0;display:flex;flex-direction:column}header{height:58px}#content{flex-grow:1;display:flex;flex-direction:row}#map{flex-grow:1}
</style></head><body>
<header></header><div id="content"><div id="map"></div></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 50. Indefinite flex main size (Tom's Hardware T01): a column
    internal static async Task Section050()
    {
// ---- 50. Indefinite flex main size (Tom's Hardware T01): a column
// flex container with an auto height has an INDEFINITE main size, so
// flex-grow has no free space to distribute. Before the fix,
// ResolveMain handed the grow item an infinite main size; the
// container's height went infinite and downstream arithmetic turned
// it into NaN line bounds that wedged paint on tomshardware.com
// (a column flex promo block with a flex-grow child). The container
// must size to its items' base sizes (30 + 50 = 80), the following
// block must stack directly below it, and every fragment must land
// at finite coordinates.
if (LexborHtmlParser.IsAvailable)
{
    var flexFetch = new FlexColumnFetcher();
    using var f50View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flexFetch), flexFetch, networkGrant);
    await f50View.NavigateAsync(new Uri("https://flexcol.test/"));
    var f50 = f50View.Relayout(400, 300)!;
    Check(f50.Fragments.All(f => double.IsFinite(f.BorderBox.X) && double.IsFinite(f.BorderBox.Y) && double.IsFinite(f.BorderBox.Width) && double.IsFinite(f.BorderBox.Height)),
        "flex-column-indefinite: every fragment lands at finite coordinates");
    Check(double.IsFinite(f50.ContentHeight), $"flex-column-indefinite: content height is finite ({f50.ContentHeight})");
    var first50 = f50.Fragments.First(f => f.Text == "first");
    var second50 = f50.Fragments.First(f => f.Text == "second");
    var after50 = f50.Fragments.First(f => f.Text == "after");
    Check(Math.Abs(second50.BorderBox.Y - (first50.BorderBox.Y + 30)) < 0.01,
        $"flex-column-indefinite: the grow item keeps its 30px base size (second at {second50.BorderBox.Y}, first at {first50.BorderBox.Y})");
    Check(Math.Abs(after50.BorderBox.Y - (first50.BorderBox.Y + 80)) < 0.01,
        $"flex-column-indefinite: the container sizes to its items (after at {after50.BorderBox.Y}, first at {first50.BorderBox.Y})");
    Console.WriteLine("Browser flex-column indefinite-main checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - flex-column indefinite-main check not run");
    }

    // ---- 75. Flex min greater than max (P4 — the live Tom's
    internal static async Task Section075()
    {
// ---- 75. Flex min greater than max (P4 — the live Tom's
// failure once layered utility CSS applied): an item with
// min-width 595px and max-width 50% inside a 783px container has
// max 391.5 < min; Math.Clamp threw on every paint and the page
// never laid out. The min wins (CSS Sizing) and layout completes.
if (LexborHtmlParser.IsAvailable)
{
    using var flexView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new FlexClampFetcher()), pageCapabilities: networkGrant);
    await flexView.NavigateAsync(new Uri("https://flexclamp.test/"));
    var laidOut = flexView.Relayout(783, 600);
    Check(laidOut is not null, "flex-clamp: layout completes for a min>max flex item");
    var itemNode = flexView.Document!.Descendants(flexView.Document.DocumentNode).First(n => n.GetAttribute("id") == "it");
    var itemBox = flexView.Layout!.Fragments.First(f => f.SourceNodeId == itemNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(itemBox.Width - 595) < 0.6, $"flex-clamp: the item takes its min width (box {itemBox.Width:0.0}, max ignored)");
    Console.WriteLine("Browser flex-clamp checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - flex-clamp checks not run");
    }

    // 158g: a flex item in a container whose height is FORCED
    internal static async Task Section158g()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158g: a flex item in a container whose height is FORCED
    // (cross-axis stretch), not set by a height property: the
    // column container's main size must come from that forced
    // size, or flex-grow children stay at their hypothetical
    // size (kevlar's #guide-inner-content shape).
    using var server158g = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158g.SetRoot("""
        <html><head><title>158g</title><style>
        body { margin: 0; }
        #row { display: flex; height: 200px; width: 300px; }
        #col { display: flex; flex-direction: column; flex: 1; }
        #head { height: 40px; }
        #fill { flex: 1; }
        </style></head><body>
        <div id="row"><div id="col"><div id="head"></div><div id="fill"></div></div></div>
        </body></html>
        """);
    var fetcher158g = new PageFetcher();
    using var view158g = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158g), fetcher158g, networkGrant);
    await view158g.NavigateAsync(new Uri($"http://127.0.0.1:{server158g.Port}/"));
    await view158g.RunScriptsAsync();
    view158g.Relayout(1024, 800);
    Check((view158g.Evaluate("document.getElementById('col').offsetHeight") is double colH ? colH : -999) == 200,
        "158g: the stretched column-flex child takes the row's height (200)");
    Check((view158g.Evaluate("document.getElementById('fill').offsetHeight") is double fillH ? fillH : -999) == 160,
        "158g: a flex:1 item fills a stretched column container's remaining main size (160; pre-fix 0 - the container's main size was re-derived from its absent height property)");

    Console.WriteLine("geometry residuals checks passed");
    }
    else Console.WriteLine("158: skipped (no Lexbor/JSC)");
    }

    // ---- 180. The flex shorthand expands in the cascade
    internal static async Task Section180()
    {
// ---- 180. The flex shorthand expands in the cascade
// (simple-first geometry stage, step 2, cluster K3: the arXiv
// columns). The cascade's offer-time expansion covered margin,
// padding, border, background and font but not flex, so a flex
// shorthand never produced flex-grow/shrink/basis offers: the
// computed style carried the raw shorthand beside any longhands,
// and layout's reader let the longhands win unconditionally --
// a base rule's flex-basis:0 / flex-grow:1 defeated a later
// flex:none outright, whatever the cascade positions said
// (Bulma's .column.is-half-desktop: flex:none + width:50% inside
// a min-width media query, over a base flex-basis:0; flex-grow:1).
// The shorthand now expands at offer time like the others, at
// its own cascade position, with the var() pending pass and the
// wide-keyword pass covering it too.
{
    var doc180 = new BrowserDocument();
    var body180 = doc180.CreateElement("body");
    doc180.Insert(doc180.DocumentNode, body180);
    BrowserDocument.Node Div180(string cls)
    {
        var d = doc180.CreateElement("div");
        doc180.SetAttribute(d, "class", cls);
        doc180.Insert(body180, d);
        return d;
    }
    ComputedStyle Style180(string css, BrowserDocument.Node node)
    {
        var sheets = new[] { CssStylesheet.CreateUserAgent(), CssStylesheetParser.Parse(css) };
        return Cascade.Compute(doc180, sheets)[node.Id];
    }
    var s180a = Style180(".a { flex-grow: 1; flex-shrink: 1; flex-basis: 0px; } .b { flex: none; }", Div180("a b"));
    Check(s180a.Get("flex-grow") == "0" && s180a.Get("flex-shrink") == "0" && s180a.Get("flex-basis") == "auto",
        $"180: a later flex:none beats an earlier rule's flex longhands (got {s180a.Get("flex-grow")}/{s180a.Get("flex-shrink")}/{s180a.Get("flex-basis")}, want 0/0/auto)");
    var s180b = Style180(".a { flex-basis: 0px; flex-grow: 1; flex: none; }", Div180("a"));
    Check(s180b.Get("flex-grow") == "0" && s180b.Get("flex-shrink") == "0" && s180b.Get("flex-basis") == "auto",
        $"180: flex:none later in the same rule beats its own rule's longhands (got {s180b.Get("flex-grow")}/{s180b.Get("flex-shrink")}/{s180b.Get("flex-basis")}, want 0/0/auto)");
    var s180c = Style180(".a { flex: none; } .b { flex-grow: 2; }", Div180("a b"));
    Check(s180c.Get("flex-grow") == "2" && s180c.Get("flex-shrink") == "0" && s180c.Get("flex-basis") == "auto",
        $"180: a later flex-grow longhand wins its own property; the shorthand supplies the rest (got {s180c.Get("flex-grow")}/{s180c.Get("flex-shrink")}/{s180c.Get("flex-basis")}, want 2/0/auto)");
    var s180d = Style180(".a { flex: 1; }", Div180("a"));
    Check(s180d.Get("flex-grow") == "1" && s180d.Get("flex-shrink") == "1" && s180d.Get("flex-basis") == "0%",
        $"180: flex:1 expands to 1 1 0% (got {s180d.Get("flex-grow")}/{s180d.Get("flex-shrink")}/{s180d.Get("flex-basis")})");
    var s180e = Style180(".a { --f: none; flex: var(--f); flex-grow: 1; }", Div180("a"));
    Check(s180e.Get("flex-grow") == "1" && s180e.Get("flex-shrink") == "0" && s180e.Get("flex-basis") == "auto",
        $"180: a var() flex shorthand expands at its own position (later flex-grow stands; got {s180e.Get("flex-grow")}/{s180e.Get("flex-shrink")}/{s180e.Get("flex-basis")}, want 1/0/auto)");
    var s180f = Style180(".a { --f: none; flex-grow: 1; flex: var(--f); }", Div180("a"));
    Check(s180f.Get("flex-grow") == "0" && s180f.Get("flex-shrink") == "0" && s180f.Get("flex-basis") == "auto",
        $"180: a var() flex shorthand later than the longhand overrides it (got {s180f.Get("flex-grow")}/{s180f.Get("flex-shrink")}/{s180f.Get("flex-basis")}, want 0/0/auto)");
    Console.WriteLine("flex shorthand cascade checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher180 = new K3PageFetcher();
    using var view180 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher180), fetcher180, networkGrant);
    await view180.NavigateAsync(new Uri("https://k3-180.test/"));
    view180.Relayout(1280, 800);
    double Rect180(string id, string dim) => double.Parse((string)view180.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect180("m1", "width") - 664) < 0.6,
        $"180: the media-query flex:none + width:50% column lays out at 664, not the full 1280 (got {Rect180("m1", "width")})");
    Check(Math.Abs(Rect180("m2", "width") - 664) < 0.6,
        $"180: the same-rule flex:none + width:50% column lays out at 664 (got {Rect180("m2", "width")})");
    Console.WriteLine("flex shorthand layout checks passed");
}
else Console.WriteLine("180: layout part skipped (no Lexbor/JSC)");
    }

    // ---- 181. The flex automatic minimum size, and a column
    internal static async Task Section181()
    {
// ---- 181. The flex automatic minimum size, and a column
// container's min-height as its main-size floor (simple-first
// geometry stage, step 2, cluster K3: the Gutenberg footer).
// Gutenberg's body is a column flex container with
// min-height:100vh whose .container child is flex:1 and whose
// .footer follows it. NCT laid the footer at the document top
// and generated no box for .container at all: with flex-basis
// 0% the item's hypothetical size was 0, no automatic minimum
// size floored it at its content size, and the container's
// main size came out as the footer alone. Flexbox section 4.5:
// with min-height auto, a column item's minimum is its content
// height (zero only when its overflow is not visible); and the
// container's used main size is floored by its own min-height,
// so flex-grow distributes into the floor when the content is
// short. All values fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher181 = new K3PageFetcher();
    using var view181 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher181), fetcher181, networkGrant);
    await view181.NavigateAsync(new Uri("https://k3-181.test/"));
    view181.Relayout(1280, 800);
    double Rect181(string id, string dim) => double.Parse((string)view181.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect181("m1", "height") - 3000) < 0.6 && Math.Abs(Rect181("c1", "height") - 3083) < 0.6,
        $"181: a flex:1 column item keeps its 3000 content height (got item {Rect181("m1", "height")}, container {Rect181("c1", "height")}, want 3000/3083)");
    Check(Math.Abs(Rect181("f1", "top") - Rect181("c1", "top") - 3000) < 0.6,
        $"181: the footer follows the grown item, not the container top (offset {Rect181("f1", "top") - Rect181("c1", "top")}, want 3000)");
    Check(Math.Abs(Rect181("m2", "height") - 717) < 0.6 && Math.Abs(Rect181("c2", "height") - 800) < 0.6,
        $"181: flex-grow distributes the min-height floor (got item {Rect181("m2", "height")}, container {Rect181("c2", "height")}, want 717/800)");
    Check(Math.Abs(Rect181("m3", "height") - 717) < 0.6 && Math.Abs(Rect181("c3", "height") - 800) < 0.6,
        $"181: an overflow:hidden item's automatic minimum is zero, so it flexes to the floor (got item {Rect181("m3", "height")}, container {Rect181("c3", "height")}, want 717/800)");
    Check(Math.Abs(Rect181("m4", "height") - 3000) < 0.6,
        $"181: the longhand flex-basis:0% item also keeps its content height (got {Rect181("m4", "height")}, want 3000)");
    Console.WriteLine("flex automatic minimum checks passed");
}
else Console.WriteLine("181: skipped (no Lexbor/JSC)");
    }

    // ---- 188. The static position of an out-of-flow flex child
    internal static async Task Section188()
    {
// ---- 188. The static position of an out-of-flow flex child
// (simple-first geometry stage, step 2, cluster K3: the
// visually-hidden labels). An absolutely positioned child of
// a flex container with auto insets takes its static
// position, which for a flex container is its position as
// the sole flex item -- justify-content along the main axis,
// align-items / align-self across it. NCT recorded the
// container's content origin, so a centred 1x1 hidden label
// in a centred flex button sat at the button's top-left
// corner instead of its centre (and arXiv's skip link
// rendered at the header's corner instead of its end). The
// flex collection site now measures the child at its
// fit-content size and records the sole-item position.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher188 = new K3PageFetcher();
    using var view188 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher188), fetcher188, networkGrant);
    await view188.NavigateAsync(new Uri("https://k3-188.test/"));
    view188.Relayout(1280, 800);
    double Rect188(string id, string dim) => double.Parse((string)view188.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect188("hid", "left") - 199.5) < 0.6 && Math.Abs(Rect188("hid", "top") - 29.5) < 0.6,
        $"188: a centred abspos child takes the sole-item position (got {Rect188("hid", "left")},{Rect188("hid", "top")}, want 199.5,29.5)");
    Check(Math.Abs(Rect188("hid2", "left") - Rect188("bar2", "left") - 390) < 0.6 && Math.Abs(Rect188("hid2", "top") - Rect188("bar2", "top") - 50) < 0.6,
        $"188: a flex-end abspos child takes the end position (offsets {Rect188("hid2", "left") - Rect188("bar2", "left")},{Rect188("hid2", "top") - Rect188("bar2", "top")}, want 390,50)");
    Console.WriteLine("abspos static position checks passed");
}
else Console.WriteLine("188: skipped (no Lexbor/JSC)");
    }

    // 207: flex line breaking uses the clamped hypothetical size
    internal static async Task Section207()
    {
// 207: flex line breaking uses the clamped hypothetical size
// (simple-first geometry stage, block step 6 item 2; gate family A).
// Fixture-first verdict: the Wikipedia sister-projects list --
// display:flex with flex-wrap:wrap, items flex: 1 0 25% with
// min-width: 20em in a 954px container -- broke in NCT on the
// UNCLAMPED flex base size (238.5): four items were packed per
// row and then clamped to 320 in the size array, overflowing the
// container at 192 tall; Chrome breaks lines on the hypothetical
// main size (the flex base clamped by min/max, flexbox 9.3) and
// lays two grown 477px items per row, 384 tall. ResolveMain's
// line breaking summed the raw base while its own size array
// started from the clamped value; the breaking now clamps the
// same way. A max-width shape pins the other clamp direction and
// an unclamped control guards the plain path.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex207Fetcher = new Flex207Fetcher();
    using var flex207View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex207Fetcher), flex207Fetcher, networkGrant);
    await flex207View.NavigateAsync(new Uri("http://flex207.test/"));
    double X207(string id) => double.Parse((string)flex207View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y207(string id) => double.Parse((string)flex207View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double W207(string id) => double.Parse((string)flex207View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H207(string id) => double.Parse((string)flex207View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Y207("a2") - Y207("a1")) < 0.01 && Math.Abs(X207("a2") - X207("a1") - 475) < 0.01,
        $"207: page: the min-clamped items break two per row and grow to fill it (a2 at {X207("a2") - X207("a1")}, same row {Y207("a2") - Y207("a1")})");
    Check(Math.Abs(Y207("a3") - Y207("a1") - 20) < 0.01,
        $"207: page: the third min-clamped item wraps to the second row (got {Y207("a3") - Y207("a1")})");
    Check(Math.Abs(Y207("a5") - Y207("a1") - 40) < 0.01 && Math.Abs(H207("ca") - 60) < 0.01,
        $"207: page: six min-clamped items make three rows (a5 at {Y207("a5") - Y207("a1")}, container {H207("ca")})");
    Check(Math.Abs(W207("b1") - 200) < 0.01 && Math.Abs(Y207("b2") - Y207("b1")) < 0.01 && Math.Abs(X207("b2") - X207("b1") - 200) < 0.01,
        $"207: page: the max-clamped items break two per row at the max (b1 {W207("b1")}, b2 at {X207("b2") - X207("b1")})");
    Check(Math.Abs(Y207("b3") - Y207("b1") - 20) < 0.01,
        $"207: page: the third max-clamped item wraps (got {Y207("b3") - Y207("b1")})");
    Check(Math.Abs(Y207("c4") - Y207("c1")) < 0.01 && Math.Abs(X207("c4") - X207("c1") - 300) < 0.01,
        $"207: page: unclamped items still break on their base size (c4 at {X207("c4") - X207("c1")})");
}
else Console.WriteLine("207: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 208: flex auto margins (simple-first geometry stage, block step 6
    internal static async Task Section208()
    {
// 208: flex auto margins (simple-first geometry stage, block step 6
// item 6; the leads investigation's arXiv side finding). Fixture-
// first verdict: an auto margin on a flex item absorbed nothing --
// Edges() resolves auto to 0 and ResolveMain had no auto-margin
// concept -- so margin-right: auto packed the items at the start
// instead of pushing the next item to the end, margin-left: auto
// did not push its item, and justify-content: flex-end won over an
// auto margin that should have eaten the free space first. Per
// flexbox 9.7, free space is distributed to auto margins before
// justification (shared equally among a line's auto margins), on
// the cross axis auto margins pre-empt alignment and stretch, and
// with no positive free space they are zero. ResolveMain now
// resolves the main axis; the placement loop resolves the cross
// axis. Shapes pinned against Chrome: end-push, start-push, both-
// sides centring, cross-axis push in a definite-height row, the
// column direction's main axis, auto-over-justify, and a no-auto
// justify control.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex208Fetcher = new Flex208Fetcher();
    using var flex208View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex208Fetcher), flex208Fetcher, networkGrant);
    await flex208View.NavigateAsync(new Uri("http://flex208.test/"));
    double X208(string id) => double.Parse((string)flex208View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y208(string id) => double.Parse((string)flex208View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(X208("a2") - X208("fa") - 500) < 0.01 && Math.Abs(X208("a1") - X208("fa")) < 0.01,
        $"208: page: margin-right: auto pushes the next item to the end (a2 at {X208("a2") - X208("fa")})");
    Check(Math.Abs(X208("b1") - X208("fb") - 400) < 0.01 && Math.Abs(X208("b2") - X208("fb") - 500) < 0.01,
        $"208: page: margin-left: auto pushes its own item (b1 at {X208("b1") - X208("fb")})");
    Check(Math.Abs(X208("c1") - X208("fc") - 250) < 0.01,
        $"208: page: auto margins on both sides centre the item (c1 at {X208("c1") - X208("fc")})");
    Check(Math.Abs(Y208("d1") - Y208("fd") - 80) < 0.01,
        $"208: page: a cross-axis margin-top: auto drops the item to the line's end (d1 at {Y208("d1") - Y208("fd")})");
    Check(Math.Abs(X208("e1") - X208("fe")) < 0.01 && Math.Abs(X208("e2") - X208("fe") - 500) < 0.01,
        $"208: page: an auto margin beats justify-content: flex-end (e1 at {X208("e1") - X208("fe")}, e2 at {X208("e2") - X208("fe")})");
    Check(Math.Abs(Y208("f1") - Y208("ff") - 250) < 0.01,
        $"208: page: in a column container margin-top: auto absorbs on the main axis (f1 at {Y208("f1") - Y208("ff")})");
    Check(Math.Abs(X208("g1") - X208("fg") - 400) < 0.01 && Math.Abs(X208("g2") - X208("fg") - 500) < 0.01,
        $"208: page: without auto margins justify-content still packs the line (g1 at {X208("g1") - X208("fg")})");
}
else Console.WriteLine("208: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 209: replaced leaves are flex/grid items, and whitespace-only
    internal static async Task Section209()
    {
// 209: replaced leaves are flex/grid items, and whitespace-only
// runs are not items (simple-first geometry stage, block step 6
// item 5; the leads investigation's OpenStreetMap item).
// Fixture-first verdict, two mechanisms. (1) BoxGeneration
// blockifies inline-level children of flex/grid parents BEFORE
// the element branches, and the img/canvas/iframe/svg branches
// then re-assign InlineBlock for display:inline -- so a
// display:inline image inside a flex container kept an
// inline-level kind, joined the container's inline run as a run
// member instead of becoming an item, and stacked with the run's
// text: the OSM title anchor (display:inline-flex, img + text)
// measured 63 tall against Chrome's 35, and two images in a plain
// flex row picked up the run's strut descent (39 against 35).
// The replaced leaves are blockified again just before the box is
// added; form controls are NOT re-blockified (their run-entry
// path in flex layout is established, section 188). (2) A
// whitespace-only text run between two items became an item and
// attracted gaps on both sides (+4.4 on the anchor, +4.3 on the
// second item); per item construction an anonymous item
// containing only whitespace is not rendered -- Chrome drops it
// under white-space: pre and pre-wrap too (measured), so the
// entry loops drop such runs unconditionally, in grid as in flex
// (in grid the phantom run took a track and wrapped the next
// item to a second row). The containers' own intrinsic measures
// walk the same children, so they skip whitespace-only text
// children of flex/grid containers too, and such children no
// longer count for the gap term -- an inline-flex anchor's
// fit-content width carried the same +4 phantom after its items
// were already right.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex209Fetcher = new Flex209Fetcher();
    using var flex209View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex209Fetcher), flex209Fetcher, networkGrant);
    await flex209View.NavigateAsync(new Uri("http://flex209.test/"));
    double X209(string id) => double.Parse((string)flex209View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double Y209(string id) => double.Parse((string)flex209View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double W209(string id) => double.Parse((string)flex209View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H209(string id) => double.Parse((string)flex209View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(H209("a") - 35) < 0.01 && Math.Abs(H209("t") - 35) < 0.01 && Math.Abs(Y209("im") - Y209("a")) < 0.01,
        $"209: page: an img and text in an inline-flex anchor form one row (anchor {H209("a")}, heading {H209("t")})");
    Check(Math.Abs(X209("bs2") - X209("b") - W209("bs1") - 4) < 0.6 && Math.Abs(W209("b") - W209("bs1") - 4 - W209("bs2")) < 0.6,
        $"209: page: a whitespace-only run between flex items is not an item (second item at {X209("bs2") - X209("b")}, anchor {W209("b")})");
    Check(Math.Abs(H209("c") - 35) < 0.01 && Math.Abs(X209("cim2") - X209("cim") - 30) < 0.01,
        $"209: page: two images in a flex row sit side by side at their own height (container {H209("c")})");
    Check(Math.Abs(Y209("g2") - Y209("g1")) < 0.01 && X209("g2") > X209("g1") + W209("g1"),
        $"209: page: a whitespace-only run takes no grid track (second item at {X209("g2") - X209("g1")}, row offset {Y209("g2") - Y209("g1")})");
    Check(Math.Abs(X209("p2") - X209("e") - W209("p1") - 4) < 0.6 && Math.Abs(X209("q2") - X209("f") - W209("q1") - 4) < 0.6,
        $"209: page: the whitespace run is dropped under white-space: pre and pre-wrap too (pre {X209("p2") - X209("e")}, pre-wrap {X209("q2") - X209("f")})");
}
else Console.WriteLine("209: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 226: a single-line column flex container's line takes the
    internal static async Task Section226()
    {
// 226: a single-line column flex container's line takes the
// container's content width (simple-first geometry stage, step 9
// follow-up W9-1 -- the Vector client-preference radio rows).
// The line cross size came from the widest item's natural
// width, so a shrink-to-fit item had nothing to stretch to:
// a Codex radio's label (display:inline-flex) stood at its
// text width (54..86px across the three panels) where Chrome
// stretches it to the row's full 164. Block and inline-block
// items already filled the width, which is why only the
// labels diverged. The line now takes the container's
// resolved content width, the mirror of the row direction's
// definite-height rule. Fixture-pinned against Chrome 158
// through the controlled instrument: the inline-flex label,
// a plain block and an inline-block all stand 164 wide in a
// 164 panel; an align-self:flex-start label keeps its
// natural width in both engines.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex226Fetcher = new FlexColumn226Fetcher();
    using var flex226View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex226Fetcher), flex226Fetcher, networkGrant);
    await flex226View.NavigateAsync(new Uri("http://flex226.test/"));
    flex226View.Relayout(1280, 800);
    double W226(string id) => double.Parse((string)flex226View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W226("l1") - 164) < 0.6,
        $"226: page: an inline-flex item stretches to the column container's width (l1 {W226("l1")}, want 164)");
    Check(Math.Abs(W226("l2") - 164) < 0.6 && Math.Abs(W226("l3") - 164) < 0.6,
        $"226: page: block and inline-block items still fill the width (l2 {W226("l2")}, l3 {W226("l3")}, want 164 / 164)");
    Check(Math.Abs(W226("l4") - 138.05) < 0.6,
        $"226: page: align-self:flex-start keeps the natural width (l4 {W226("l4")}, want 138.05)");
}
else Console.WriteLine("226: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 228: the automatic minimum floors a flex item's resolved
    internal static async Task Section228()
    {
// 228: the automatic minimum floors a flex item's resolved
// size without inflating its base, and a lone inline-level
// element is a flex item in its own right (simple-first
// geometry stage, step 9 follow-ups G9-1 and G9-2 -- the
// Gutenberg info boxes and search form). Two defects: (1)
// ResolveMain started every item at its min-clamped size, so
// two flex:1 (basis 0) boxes with different min-contents
// split a 1152 container 586.79/535.21 instead of Chrome's
// 561/561 -- the larger minimum kept its head start through
// the equal grow distribution; the automatic minimum now
// travels separately (AutoMinMain) and only floors targets
// and final sizes. (2) An inline-level child of a flex
// container became an anonymous run item measured by its
// inline size alone: the search form's text input (width:
// 100%) kept its control-metrics width, never shrank against
// its button, and the button wrapped to a second line; a
// lone element run is now a node entry, so its width, basis,
// grow, shrink and margins all apply. Fixture-pinned against
// Chrome 158 through the controlled instrument: both box
// pairs stand 561/561; the input and button share one row
// filling the 500px form, both 38 tall.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flex228Fetcher = new FlexMin228Fetcher();
    using var flex228View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flex228Fetcher), flex228Fetcher, networkGrant);
    await flex228View.NavigateAsync(new Uri("http://flex228.test/"));
    flex228View.Relayout(1280, 800);
    double W228(string id) => double.Parse((string)flex228View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H228(string id) => double.Parse((string)flex228View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double Y228(string id) => double.Parse((string)flex228View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W228("b1") - 561) < 0.6 && Math.Abs(W228("b2") - 561) < 0.6,
        $"228: page: flex:1 boxes split the container equally whatever their min-contents (b1 {W228("b1")}, b2 {W228("b2")}, want 561 / 561)");
    Check(Math.Abs(W228("c1") - 561) < 0.6 && Math.Abs(W228("c2") - 561) < 0.6,
        $"228: page: the basis-0 longhand splits the same way (c1 {W228("c1")}, c2 {W228("c2")}, want 561 / 561)");
    Check(Math.Abs(W228("si") + W228("sb") - 500) < 0.6 && Math.Abs(Y228("si") - Y228("sb")) < 0.6,
        $"228: page: the search input shrinks against its button on one row (input {W228("si")} + button {W228("sb")}, want 500 together, same row)");
    Check(Math.Abs(H228("si") - 38) < 0.6 && Math.Abs(H228("sb") - 38) < 0.6,
        $"228: page: both form items stretch to the row height (input {H228("si")}, button {H228("sb")}, want 38 / 38)");
}
else Console.WriteLine("228: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 251: the flex-flow shorthand expands (Group B correction block,
    internal static async Task Section251()
    {
// 251: the flex-flow shorthand expands (Group B correction block,
// census item R1 -- the USWDS constructions). Chrome 158, measured
// on a probe page: a flex container whose base rule sets
// flex-direction: column and whose only row switch is
// "flex-flow: row wrap" inside @media (min-width: 480px) lays its
// items in a row at 1280 -- USWDS's how-button list is exactly this
// shape (with flex: 1 1 50% at 480px and flex: 1 1 0% plus
// flex-wrap: nowrap at 1024px, the four buttons read 316 wide in
// one row). flex-flow alone also wraps ("flex-flow: wrap" on a
// 500px row of 200px items puts the third item on a second line)
// and alone stacks ("flex-flow: column"); the two keywords commute
// ("wrap row" is row + wrap); a var() carrying the shorthand
// expands after substitution. NCT's cascade offered no flex-flow
// expansion on any path -- the declaration set the shorthand
// property itself, which no consumer reads -- so the direction
// switch never happened and every such row stacked full-width
// (usa.gov's how-button list and footer rows, the census's R1
// USWDS share). The fix expands flex-flow at offer time and in
// the var() resolution pass, each omitted group resetting to its
// initial value as a shorthand does.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var flow251Fetcher = new Flow251Fetcher();
    using var flow251View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flow251Fetcher), flow251Fetcher, networkGrant);
    await flow251View.NavigateAsync(new Uri("http://flow251.test/"));
    flow251View.Relayout(1280, 800);
    double FX251(string id) => double.Parse((string)flow251View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double FY251(string id) => double.Parse((string)flow251View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double FW251(string id) => double.Parse((string)flow251View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double FH251(string id) => double.Parse((string)flow251View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(FW251("h1") - 316) < 0.6 && Math.Abs(FX251("h2") - FX251("h1") - 316) < 0.6
        && Math.Abs(FX251("h4") - FX251("h1") - 948) < 0.6 && Math.Abs(FY251("h4") - FY251("h1")) < 0.6 && Math.Abs(FH251("hl") - 50) < 0.6,
        $"251: the how-button shape rows up through flex-flow alone (h1 w {FW251("h1")}, h2 step {FX251("h2") - FX251("h1")}, h4 step {FX251("h4") - FX251("h1")}, hl h {FH251("hl")}, want 316/316/948/50)");
    Check(Math.Abs(FX251("w3") - FX251("w1")) < 0.6 && Math.Abs(FY251("w3") - FY251("w1") - 30) < 0.6 && Math.Abs(FH251("wo") - 60) < 0.6,
        $"251: flex-flow: wrap alone wraps (w3 x-step {FX251("w3") - FX251("w1")}, y-step {FY251("w3") - FY251("w1")}, wo h {FH251("wo")}, want 0/30/60)");
    Check(Math.Abs(FX251("d2") - FX251("d1")) < 0.6 && Math.Abs(FY251("d2") - FY251("d1") - 30) < 0.6,
        $"251: flex-flow: column alone stacks (d2 x-step {FX251("d2") - FX251("d1")}, y-step {FY251("d2") - FY251("d1")}, want 0/30)");
    Check(Math.Abs(FX251("r3") - FX251("r1")) < 0.6 && Math.Abs(FY251("r3") - FY251("r1") - 30) < 0.6,
        $"251: the two keywords commute -- flex-flow: wrap row wraps like row wrap (r3 x-step {FX251("r3") - FX251("r1")}, y-step {FY251("r3") - FY251("r1")}, want 0/30)");
    Check(Math.Abs(FX251("v3") - FX251("v1")) < 0.6 && Math.Abs(FY251("v3") - FY251("v1") - 30) < 0.6,
        $"251: a var() carrying flex-flow expands after substitution (v3 x-step {FX251("v3") - FX251("v1")}, y-step {FY251("v3") - FY251("v1")}, want 0/30)");
    Console.WriteLine("flex-flow checks passed");
}
else Console.WriteLine("251: skipped (no Lexbor/JSC)");
    }

    // ---- 251b. Single-line row with a definite cross size from
    // outside the height property (Tranche O — the OSM map pane).
    // A row stretched by its own flex parent has a resolved content
    // height the height-property read cannot see; the line's cross
    // size floors at it (the row mirror of the column contentWidth
    // rule), so stretched items fill the row instead of measuring
    // 0 against an empty line.
    internal static async Task Section251b()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var row251bFetcher = new RowStretch251bFetcher();
    using var row251bView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), row251bFetcher), row251bFetcher, networkGrant);
    await row251bView.NavigateAsync(new Uri("http://rowstretch251b.test/"));
    row251bView.Relayout(1280, 800);
    double RS(string id, string dim) => double.Parse((string)row251bView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(RS("map", "height") - 742) < 0.6 && Math.Abs(RS("map", "width") - 1280) < 0.6,
        $"251b: the flex-grown row's item stretches into the row's resolved cross size (map {RS("map", "width")}x{RS("map", "height")}, want 1280x742)");
    Console.WriteLine("row-stretch checks passed");
}
else Console.WriteLine("251b: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }
}
