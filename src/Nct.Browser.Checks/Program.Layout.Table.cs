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

/// <summary>Serves the section-57 table-fixup page: one table in
/// the exact Slashdot shape (whitespace text directly under the
/// table, only a row group beside it) and one with a caption whose
/// script inserts a misplaced div and a form into the table.</summary>
sealed class TableFixupFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<table id=\"t1\">\n  <tbody><tr><td>FirstText</td></tr></tbody>\n</table>"
        + "<table id=\"t2\"><caption>CapText</caption><tbody><tr><td>CellText</td></tr></tbody></table>"
        + "<script>"
        + "var d = document.createElement('div'); d.textContent = 'MisText';"
        + "document.getElementById('t2').appendChild(d);"
        + "var f = document.createElement('form'); f.id = 'frm';"
        + "f.appendChild(document.createElement('input'));"
        + "document.getElementById('t2').appendChild(f);"
        + "</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section 212 page: a floated table with a
/// colspan label (the kernel #latest shape), a plain floated
/// table, a floated table whose only cell is padded and
/// unbreakable, and the same cell under width: min-content.</summary>
sealed class Table212Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { font-family: Arial; font-size: 16px; margin: 0; }" +
        "#ta { float: right; margin: 0; }" +
        "#ta td { padding: 0; }" +
        "#lab { font-size: 20px; padding-right: 25px; }" +
        "#lnk { font-size: 44px; padding-left: 22px; padding-right: 11px; }" +
        "#tb { float: left; }" +
        "#tb td { padding: 0; }" +
        "#tc { float: left; }" +
        "#tc td { padding: 10px; }" +
        "#td2 { width: min-content; }" +
        "#td2 td { padding: 10px; }" +
        "</style></head><body>" +
        "<table id=\"ta\"><tr><td colspan=\"2\" id=\"lab\"><strong>Latest Release</strong></td></tr><tr><td id=\"lnk\"><a href=\"#\">7.3.8</a></td><td id=\"btn\"><img width=\"48\" height=\"48\" src=\"x.png\" alt=\"\"></td></tr></table>" +
        "<table id=\"tb\"><tr><td id=\"b1\">Alpha</td><td id=\"b2\">Beta</td></tr></table>" +
        "<table id=\"tc\"><tr><td id=\"cc1\">Unbreakable</td></tr></table>" +
        "<table id=\"td2\"><tr><td id=\"cc2\">Unbreakable</td></tr></table>" +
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

/// <summary>Serves the section 224 page: percentage-column
/// tables -- the archives.gov shares in specified and auto
/// tables, percentages summing past the table, a mixed hold,
/// and the min-content floor.</summary>
sealed class Pct224Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; }"
        + "table { border-collapse: separate; border-spacing: 0; } td { padding: 0; }"
        + "#q1 { display: table; width: 1000px; } #q1 .cell { display: table-cell; }"
        + "#q1a { width: 37%; } #q1b { width: 37%; } #q1c { width: 26%; }"
        + "#p3 { width: 1000px; } #p3a { width: 25%; }"
        + "#p4 { width: 1000px; } #p4a { width: 60%; } #p4b { width: 60%; }"
        + "#p5 { width: 1000px; } #p5a { width: 10%; }"
        + ".rigid { display: block; width: 200px; height: 10px; }"
        + ".tbl { display: table; } .tbl .cell { display: table-cell; height: 380px; }"
        + "#q5 { width: 1280px; }"
        + ".w37 { width: 37%; } .w26 { width: 26%; }"
        + ".feature { position: relative; width: 100%; height: 380px; }"
        + ".fill { position: absolute; top: 0; left: 0; width: 100%; height: 100%; }"
        + "</style></head><body>"
        + "<div id=\"q1\"><section id=\"c1\" class=\"cell\" style=\"width:37%\">Short</section><section id=\"c2\" class=\"cell\" style=\"width:37%\">Brief</section><section id=\"c3\" class=\"cell\" style=\"width:26%\">A much longer headline text that keeps going with several words in it</section></div>"
        + "<table id=\"p4\"><tr><td id=\"p4a\">Sixty percent column one</td><td id=\"p4b\">Sixty percent column two</td></tr></table>"
        + "<table id=\"p3\"><tr><td id=\"p3a\">Held quarter</td><td id=\"p3b\">Flexible text with several words to wrap and size</td><td id=\"p3c\">More flexible text here with words</td></tr></table>"
        + "<table id=\"p5\"><tr><td id=\"p5a\"><span class=\"rigid\"></span></td><td id=\"p5b\">The rest of the table takes what the floored column leaves behind it</td></tr></table>"
        + "<div id=\"q5\" class=\"tbl\"><section id=\"f1\" class=\"cell w37\"><div class=\"feature\"><div class=\"fill\"></div></div></section><section id=\"f2\" class=\"cell w37\"><div class=\"feature\"><div class=\"fill\"></div></div></section><section id=\"f3\" class=\"cell w26\"><h2>Archives News</h2><ul><li><a href=\"/x\">Free and Independent: Special Major Exhibition Opens as a Celebration of the Declaration</a></li><li><a href=\"/y\">Freedom Plane National Tour takes flight</a></li></ul></section></div>"
        + "<div id=\"q6\" class=\"tbl\"><section id=\"g1\" class=\"cell w37\"><div class=\"feature\"><div class=\"fill\"></div></div></section><section id=\"g2\" class=\"cell w37\"><div class=\"feature\"><div class=\"fill\"></div></div></section><section id=\"g3\" class=\"cell w26\"><h2>Archives News</h2><ul><li><a href=\"/x\">Free and Independent: Special Major Exhibition Opens as a Celebration of the Declaration</a></li><li><a href=\"/y\">Freedom Plane National Tour takes flight</a></li></ul></section></div>"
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

/// <summary>Serves the section 223 page: four unsized tables in
/// Courier New whose min/max-content sums place two beyond the
/// max-content sum and two between the sums.</summary>
sealed class Dist223Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>body { margin: 0; font-family: 'Courier New', monospace; font-size: 16px; } table { border-collapse: separate; border-spacing: 0; table-layout: auto; } td { padding: 0; }</style></head><body><table id=\"t1\" style=\"width:900px\"><tr><td id=\"t1a\">xxxxxxxxxx</td><td id=\"t1b\">xxxxx xxxxx xxxxx xxxxx</td></tr></table><table id=\"t2\" style=\"width:500px\"><tr><td id=\"t2a\">xxxxxxxxxxxxxxxxxxxx x x x</td><td id=\"t2b\">xxxxxxxxxx xxxxxxxxxx xxxxxxxxxx</td></tr></table><table id=\"t3\" style=\"width:700px\"><tr><td id=\"t3a\">xxxxxxxxxxxxxxxxxxxx x x x</td><td id=\"t3b\">xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx</td></tr></table><table id=\"t4\" style=\"width:600px\"><tr><td id=\"t4a\">xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx</td><td id=\"t4b\">xxxxx xxxxx xxxxx xxxxx</td><td id=\"t4c\">xxxxxxxxxxxx xxx</td></tr></table></body></html>";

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

/// <summary>Serves the section 219 page: the Hacker News logo-cell
/// shape (a specified-width cell, an inline anchor wrapping a
/// block img), the width-over-content and content-over-width
/// variants, and a no-specified-width control table.</summary>
sealed class Cell219Fetcher : PageFetcher
{
    private static byte[] Png(int w, int h)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string LongText = "A much longer text cell whose max-content width is large enough that the table is under-full and the excess has somewhere to go when the columns are distributed across the table width.";

    private const string Html = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; } table { border-collapse: separate; border-spacing: 0; } td { padding: 0; }</style></head><body>"
        + "<table style=\"width:100%\"><tr><td id=\"c1cell\" style=\"width:18px;padding-right:4px\"><a id=\"c1a\" href=\"/x\"><img id=\"c1img\" src=\"/logo.png\" width=\"18\" height=\"18\" style=\"display:block;border:1px solid #000\"></a></td><td>" + LongText + "</td></tr></table>"
        + "<table style=\"width:100%\"><tr><td id=\"c2cell\" style=\"width:100px;padding-right:4px\">Hi</td><td>" + LongText + "</td></tr></table>"
        + "<table style=\"width:100%\"><tr><td id=\"c3cell\" style=\"width:18px;padding-right:4px\"><img src=\"/wide.png\" width=\"60\" height=\"20\"></td><td>" + LongText + "</td></tr></table>"
        + "<table style=\"width:100%\"><tr><td id=\"c4a\">Alpha</td><td id=\"c4b\">Beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi omicron pi rho sigma tau.</td></tr></table>"
        + "</body></html>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        "/logo.png" => new FetchedPage(uri, 200, "image/png", null, Png(18, 18)),
        "/wide.png" => new FetchedPage(uri, 200, "image/png", null, Png(60, 20)),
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

    // ---- 57. Table fixup (Slashdot task): the exact child isolated
    internal static async Task Section057()
    {
// ---- 57. Table fixup (Slashdot task): the exact child isolated
// from the live page was a whitespace-only text node directly
// under <table id="bottomadtable"> — box generation kept it (a row
// group is not a "block-level sibling"), and table layout dropped
// it with a diagnostic on every layout. CSS 2.1 §17.2.1: such text
// generates no box, a caption is a caption, and misplaced content
// (here script-inserted, the form-in-table shape) is wrapped in
// anonymous row/cell boxes and renders instead of vanishing.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tableFetch = new TableFixupFetcher();
    using var t57View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tableFetch), tableFetch, networkGrant);
    await t57View.NavigateAsync(new Uri("https://tablefix.test/"));
    var t57 = t57View.Relayout(600, 400)!;
    Check(!t57.Diagnostics.Any(d => d.Contains("non-row child")), "table fixup: no table child is skipped");
    Check(t57.Fragments.Any(f => f.Text == "MisText"), "table fixup: script-inserted misplaced content renders inside the table");
    var doc57 = t57View.Document!;
    var form57 = doc57.Descendants(doc57.DocumentNode).First(n => n.GetAttribute("id") == "frm");
    Check(t57.Fragments.Any(f => f.SourceNodeId == form57.Id), "table fixup: a form inserted into a table keeps its box (form semantics preserved)");
    var cap57 = t57.Fragments.First(f => f.Text == "CapText");
    var cell57 = t57.Fragments.First(f => f.Text == "CellText");
    Check(cap57.BorderBox.Y < cell57.BorderBox.Y, $"table fixup: the caption renders above the rows (caption y {cap57.BorderBox.Y}, cell y {cell57.BorderBox.Y})");
    Console.WriteLine("Browser table-fixup checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - table-fixup checks not run");
    }

    // ---- 189. Compatibility mode and the table text-align cut
    internal static async Task Section189()
    {
// ---- 189. Compatibility mode and the table text-align cut
// (simple-first geometry stage, step 2, cluster K4: Hacker
// News). HN has no doctype, so it is a quirks-mode document,
// and it wraps the page in <center>. Three rules meet there:
// the parser's compatibility mode is now recorded on the
// document (lexbor computes it; document.compatMode reports
// it); the <center> element's text-align is the internal
// -webkit-center value, which centres the element's own
// inline content and its block-level children but is not
// inherited into a table; and in quirks mode no text-align
// value is inherited into a table at all. A plain author
// text-align: center never moves a block box. Chrome 158
// measured every expectation below on these fixture shapes
// through the controlled comparison instrument.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher189 = new K3PageFetcher();
    using var view189 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher189), fetcher189, networkGrant);
    double Rect189(string id, string dim) => double.Parse((string)view189.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    string Eval189(string expr) => (string)view189.Evaluate(expr);
    await view189.NavigateAsync(new Uri("https://k4-189a.test/"));
    view189.Relayout(1280, 800);
    Check(Eval189("document.compatMode") == "BackCompat",
        "189: a doctype-less document reports compatMode BackCompat");
    Check(Math.Abs(Rect189("ta", "left") - 490) < 0.6,
        $"189: <center> centres its table child (ta left {Rect189("ta", "left")}, want 490)");
    Check(Math.Abs(Rect189("tb", "left")) < 0.6,
        $"189: author text-align:center does not move a table (tb left {Rect189("tb", "left")}, want 0)");
    Check(Math.Abs(Rect189("tc", "left") - 140) < 0.6 && Math.Abs(Rect189("tccell", "left") - 140) < 0.6,
        $"189: the nested table sits at its cell's left edge (tc left {Rect189("tc", "left")}, want 140)");
    Check(Math.Abs(Rect189("tds", "left") - Rect189("tdc", "left")) < 0.6,
        $"189: cell content is not centred through a table (tds inset {Rect189("tds", "left") - Rect189("tdc", "left")}, want 0)");
    Check(Math.Abs(Rect189("tdd", "left") - Rect189("tdc2", "left") - 280) < 0.6,
        $"189: a <center> inside a cell centres its block child (tdd inset {Rect189("tdd", "left") - Rect189("tdc2", "left")}, want 280)");
    Check(Math.Abs(Rect189("tg", "left")) < 0.6 && Math.Abs(Rect189("tgs", "left") - Rect189("tgc", "left")) < 0.6,
        $"189: quirks mode cuts text-align inheritance at the table (tg left {Rect189("tg", "left")}, tgs inset {Rect189("tgs", "left") - Rect189("tgc", "left")}, want 0/0)");
    Check(Math.Abs(Rect189("tes", "left") - Rect189("tec", "left") - (Rect189("tec", "width") - Rect189("tes", "width")) / 2) < 0.75,
        "189: text-align set on the cell itself still centres its content");
    Check(Eval189("getComputedStyle(document.getElementById('ce1')).textAlign") == "-webkit-center",
        "189: <center> computes text-align -webkit-center");
    await view189.NavigateAsync(new Uri("https://k4-189b.test/"));
    view189.Relayout(1280, 800);
    Check(Eval189("document.compatMode") == "CSS1Compat",
        "189: a doctype document reports compatMode CSS1Compat");
    Check(Math.Abs(Rect189("ta", "left") - 490) < 0.6 && Math.Abs(Rect189("tb", "left")) < 0.6 && Math.Abs(Rect189("tc", "left") - 140) < 0.6,
        "189: standards mode keeps the <center> placements (ta 490, tb 0, tc 140)");
    Check(Math.Abs(Rect189("tds", "left") - Rect189("tdc", "left")) < 0.6,
        "189: -webkit-center does not cross into a table in standards mode either");
    Check(Math.Abs(Rect189("tgs", "left") - Rect189("tgc", "left") - (Rect189("tgc", "width") - Rect189("tgs", "width")) / 2) < 0.75,
        "189: standards mode inherits author center into the table's cells");
    Check(Eval189("getComputedStyle(document.getElementById('tg')).textAlign") == "center",
        "189: the standards-mode table computes the inherited center");
    Console.WriteLine("compat mode and table text-align checks passed");
}
else Console.WriteLine("189: skipped (no Lexbor/JSC)");
    }

    // ---- 190. Row heights: a row's own height is its minimum
    internal static async Task Section190()
    {
// ---- 190. Row heights: a row's own height is its minimum
// (simple-first geometry stage, step 2, cluster K4: Hacker
// News's spacer rows). A row element's specified height
// sizes the row even when the row has no cells at all
// (HN's thirty 5px story spacers and its two 10px rows are
// cell-less) or when its only cell is empty; taller cell
// content still wins. Mode-independent: Chrome measures
// the same boxes in quirks and standards documents, so
// both pages assert the same numbers. Expectations
// measured on these shapes through the comparison
// instrument.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher190 = new K3PageFetcher();
    using var view190 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher190), fetcher190, networkGrant);
    double Rect190(string id, string dim) => double.Parse((string)view190.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    foreach (var host190 in new[] { "k4-190a.test", "k4-190b.test" })
    {
        await view190.NavigateAsync(new Uri($"https://{host190}/"));
        view190.Relayout(1280, 800);
        Check(Math.Abs(Rect190("r1", "height") - 5) < 0.6,
            $"190: a cell-less row takes its specified height ({host190} r1 {Rect190("r1", "height")}, want 5)");
        Check(Math.Abs(Rect190("r2", "height") - 7) < 0.6 && Math.Abs(Rect190("c2", "height") - 7) < 0.6,
            $"190: an empty cell's row keeps the row's height ({host190} r2 {Rect190("r2", "height")}, c2 {Rect190("c2", "height")}, want 7/7)");
        Check(Math.Abs(Rect190("r3", "height") - 9) < 0.6,
            $"190: a cell's own height still sizes its row ({host190} r3 {Rect190("r3", "height")}, want 9)");
        Check(Math.Abs(Rect190("r4", "top") - 39) < 0.6 && Math.Abs(Rect190("t", "height") - 57) < 0.6,
            $"190: later rows sit below the spacers ({host190} r4 top {Rect190("r4", "top")}, table {Rect190("t", "height")}, want 39/57)");
        Check(Math.Abs(Rect190("m1", "height") - 18) < 0.6,
            $"190: the row height is a minimum -- taller content wins ({host190} m1 {Rect190("m1", "height")}, want 18)");
    }
    Console.WriteLine("row minimum height checks passed");
}
else Console.WriteLine("190: skipped (no Lexbor/JSC)");
    }

    // 212: a table's intrinsic widths come from the table algorithm
    internal static async Task Section212()
    {
// 212: a table's intrinsic widths come from the table algorithm
// (simple-first geometry stage, block step 6 item 3(iv); gate
// family A). Fixture-first verdict: the kernel #latest table
// (floated, a colspan=2 label over a link and a button cell)
// measured 305.9 wide against Chrome's 205 while every cell's own
// width was exact. The cells were laid out by the table
// algorithm, but the floated box's shrink-to-fit width came from
// MaxContentOuter's GENERIC child walk, which reads rows and
// cells as inline content -- summing rows that should stack,
// dropping cell padding, and never adding border-spacing. The
// same walk under-measured a plain floated table by its spacing
// (74 against 80) and a padded single-cell table by its padding
// plus spacing (91 against 115), its cell overflowing the box.
// Max/MinContentOuter now take a table's intrinsic widths from
// TableFormatting itself -- the cell intrinsics distributed
// across spans, plus the edge spacing LayoutTableChildren adds
// to its used width -- through a shared helper; a table with no
// grid keeps the generic walk.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var table212Fetcher = new Table212Fetcher();
    using var table212View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), table212Fetcher), table212Fetcher, networkGrant);
    await table212View.NavigateAsync(new Uri("http://table212.test/"));
    double W212(string id) => double.Parse((string)table212View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W212("ta") - W212("lnk") - W212("btn") - 6) < 0.75 && Math.Abs(W212("ta") - W212("lab") - 4) < 0.75,
        $"212: page: the floated spanning table shrink-wraps to its columns (table {W212("ta")}, label {W212("lab")})");
    Check(Math.Abs(W212("tb") - W212("b1") - W212("b2") - 6) < 0.75,
        $"212: page: a plain floated table includes its border-spacing (table {W212("tb")})");
    Check(Math.Abs(W212("tc") - W212("cc1") - 4) < 0.75,
        $"212: page: a padded cell's table includes the padding and spacing (table {W212("tc")}, cell {W212("cc1")})");
    Check(Math.Abs(W212("td2") - W212("cc2") - 4) < 0.75 && Math.Abs(W212("td2") - W212("tc")) < 0.75,
        $"212: page: width: min-content reads the same table measure for an unbreakable cell (table {W212("td2")})");
}
else Console.WriteLine("212: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 219: a table cell measures by its content; its width property
    internal static async Task Section219()
    {
// 219: a table cell measures by its content; its width property
// belongs to the table algorithm (simple-first geometry stage,
// block step 7 item 2 -- the Hacker News logo-link cell, bisected
// at the generalisation gate). Three defects compounded. The
// intrinsic cores read a cell's width property as the cell's own
// intrinsic width (LayoutBoxCore has always nulled it at layout),
// so a specified-width cell measured itself at the property plus
// padding whatever it held. The specified width then reached the
// distribution in content space while every other width there is
// track (border-box) space. And the under-full distribution grew
// every column pro-rata to desired, specified columns included,
// so the phantom measure absorbed a share of the table's excess:
// the HN shape (an 18px cell, 4px padding, an anchor wrapping a
// block 18x18 img) measured 47.63 against Chrome's 24, the anchor
// filling the inflated cell at 43.63 against 20. Now the cores
// exclude the property for cells, the specified width reaches
// TableFormatting in track space and raises the cell's
// max-content contribution to at least itself, and a specified
// (or percentage) column holds at its desired width in the
// distribution -- the excess belongs to the columns the author
// did not size, and so does the deficit: in an over-full table
// a px-specified column still stands at its desired width
// (Chrome: 104 and 504 beside an over-long text column, which
// absorbs the whole shortfall toward its min-content).
// Fixture-pinned against Chrome 158
// through the controlled instrument: c1 is the HN shape, c2 the
// width-over-content case (104), c3 content-over-width (64);
// c4 is the no-specified-width control.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var cell219Fetcher = new Cell219Fetcher();
    using var cell219View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), cell219Fetcher), cell219Fetcher, networkGrant);
    await cell219View.NavigateAsync(new Uri("http://cell219.test/"));
    for (var i = 0; i < 300 && cell219View.ImageCount < 2; i++) { cell219View.PumpScriptTasks(); await Task.Delay(10); }
    cell219View.Relayout(1280, 800);
    double W219(string id) => double.Parse((string)cell219View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W219("c1cell") - 24) < 0.6,
        $"219: page: the HN logo cell is its content plus padding (c1cell {W219("c1cell")}, want 24)");
    Check(Math.Abs(W219("c1a") - 20) < 0.6,
        $"219: page: the anchor inside it wraps the replaced content, not the distributed width (c1a {W219("c1a")}, want 20)");
    Check(Math.Abs(W219("c1img") - 20) < 0.6,
        $"219: page: the block img stands at its own size (c1img {W219("c1img")}, want 20)");
    Check(Math.Abs(W219("c2cell") - 104) < 0.6,
        $"219: page: a specified width over the content holds at the specified track width (c2cell {W219("c2cell")}, want 104)");
    Check(Math.Abs(W219("c3cell") - 64) < 0.6,
        $"219: page: content over the specified width holds at the content width (c3cell {W219("c3cell")}, want 64)");
    Check(W219("c4a") > 0 && W219("c4b") > 0 && Math.Abs(W219("c4a") + W219("c4b") - 1280) < 0.6,
        $"219: page: with no specified width the plain distribution still fills the table (c4 {W219("c4a")} + {W219("c4b")})");
}
else Console.WriteLine("219: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 223: the plain table distribution beyond the max-content sum
    internal static async Task Section223()
    {
// 223: the plain table distribution beyond the max-content sum
// (simple-first geometry stage, step 9 follow-up -- kernel.org
// family A remainder (a): the #releases table was the site's
// whole out-of-band set, 103 of 103 boxes). With no specified or
// percentage column anywhere, NCT distributed the target width
// from min-content in proportion to (max - min) in every regime.
// Chrome (and the CSS 2.1 auto-layout rule) interpolates that
// way only BETWEEN the min and max sums; beyond the max-content
// sum the columns scale in proportion to max-content (each takes
// max * target / maxSum). On the kernel shape (a width:100%
// table whose max sum is far under the table width) the
// interpolation starved the rigid columns and fed the flexible
// one. Fixture-pinned against Chrome 158 through the controlled
// instrument: t1 and t3 are beyond-max tables (Chrome 272.72 /
// 627.28 and 275.75 / 424.25; NCT read 96.02 / 803.98 and
// 315.94 / 384.06), t2 and t4 are intermediate controls both
// engines already agreed on. The section 219 fixtures (the
// specified-column branch) re-run in this gate unchanged.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var dist223Fetcher = new Dist223Fetcher();
    using var dist223View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), dist223Fetcher), dist223Fetcher, networkGrant);
    await dist223View.NavigateAsync(new Uri("http://dist223.test/"));
    dist223View.Relayout(1280, 800);
    double W223(string id) => double.Parse((string)dist223View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W223("t1a") - 272.72) < 0.6 && Math.Abs(W223("t1b") - 627.28) < 0.6,
        $"223: page: beyond the max sum the columns scale with max-content (t1 {W223("t1a")} / {W223("t1b")}, want 272.72 / 627.28)");
    Check(Math.Abs(W223("t3a") - 275.75) < 0.6 && Math.Abs(W223("t3b") - 424.25) < 0.6,
        $"223: page: a rigid column grows past its max-content in the same regime (t3 {W223("t3a")} / {W223("t3b")}, want 275.75 / 424.25)");
    Check(Math.Abs(W223("t2a") - 237.44) < 0.6 && Math.Abs(W223("t2b") - 262.56) < 0.6,
        $"223: page: between the sums the (max - min) interpolation stands (t2 {W223("t2a")} / {W223("t2b")}, want 237.44 / 262.56)");
    Check(Math.Abs(W223("t4a") - 288.05) < 0.6 && Math.Abs(W223("t4b") - 169.69) < 0.6 && Math.Abs(W223("t4c") - 142.27) < 0.6,
        $"223: page: the three-column intermediate control stands (t4 {W223("t4a")} / {W223("t4b")} / {W223("t4c")}, want 288.05 / 169.69 / 142.27)");
}
else Console.WriteLine("223: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 224: percentage table columns (simple-first geometry stage,
    internal static async Task Section224()
    {
// 224: percentage table columns (simple-first geometry stage,
// step 9 follow-up A9-2 -- the archives.gov homepage row). A
// percentage column's desired width is its percentage of the
// table's width, floored at min-content: NCT let max-content
// raise it (max(max-content, percent)), so the 26 percent news
// column's long links inflated its desired width past the
// budget and all three columns fell into the over-full shrink --
// the row read 352.9 / 352.9 / 574.3 against Chrome's
// 473.6 / 473.6 / 332.8, the news column displaced -241.3.
// Percentage columns now hold at their desired width while the
// un-sized columns can absorb a deficit, and when they cannot
// the percentage columns are satisfied in document order from
// what remains (Chrome: two 60 percent columns stand 600 and
// 400, not 500 and 500). Fixture-pinned against Chrome 158
// through the controlled instrument: q1 is the archives shape
// at 1000px (370 / 370 / 260), q5/q6 the same shares at the
// live 1280 in a specified-width and an auto-width table
// (473.6 / 473.6 / 332.8), q2 the over-100-percent case,
// q3 the mixed hold, q4 the min-content floor.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pct224Fetcher = new Pct224Fetcher();
    using var pct224View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pct224Fetcher), pct224Fetcher, networkGrant);
    await pct224View.NavigateAsync(new Uri("http://pct224.test/"));
    pct224View.Relayout(1280, 800);
    double W224(string id) => double.Parse((string)pct224View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W224("c1") - 370) < 0.6 && Math.Abs(W224("c2") - 370) < 0.6 && Math.Abs(W224("c3") - 260) < 0.6,
        $"224: page: percentage columns stand at their shares however long their text runs (q1 {W224("c1")} / {W224("c2")} / {W224("c3")}, want 370 / 370 / 260)");
    Check(Math.Abs(W224("p4a") - 600) < 0.6 && Math.Abs(W224("p4b") - 400) < 0.6,
        $"224: page: percentages summing past the table are satisfied in document order (q2 {W224("p4a")} / {W224("p4b")}, want 600 / 400)");
    Check(Math.Abs(W224("p3a") - 250) < 0.6 && Math.Abs(W224("p3b") - 442.86) < 0.6 && Math.Abs(W224("p3c") - 307.14) < 0.6,
        $"224: page: a held percentage column leaves the rest to the flexible columns (q3 {W224("p3a")} / {W224("p3b")} / {W224("p3c")}, want 250 / 442.86 / 307.14)");
    Check(Math.Abs(W224("p5a") - 200) < 0.6 && Math.Abs(W224("p5b") - 800) < 0.6,
        $"224: page: a percentage column floors at its min-content (q4 {W224("p5a")} / {W224("p5b")}, want 200 / 800)");
    Check(Math.Abs(W224("f1") - 473.6) < 0.6 && Math.Abs(W224("f2") - 473.6) < 0.6 && Math.Abs(W224("f3") - 332.8) < 0.6,
        $"224: page: the archives row at a specified table width (q5 {W224("f1")} / {W224("f2")} / {W224("f3")}, want 473.6 / 473.6 / 332.8)");
    Check(Math.Abs(W224("g1") - 473.6) < 0.6 && Math.Abs(W224("g2") - 473.6) < 0.6 && Math.Abs(W224("g3") - 332.8) < 0.6,
        $"224: page: the archives row at an auto table width (q6 {W224("g1")} / {W224("g2")} / {W224("g3")}, want 473.6 / 473.6 / 332.8)");
}
else Console.WriteLine("224: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }
}
