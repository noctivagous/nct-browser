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

sealed class Grid200Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        ".g { display: grid; width: 300px; }" +
        "#g1 { grid-template-columns: minmax(100px, 1fr) 1fr; }" +
        "#g2 { grid-template-columns: minmax(200px, 1fr) 1fr; }" +
        "#g3 { grid-template-columns: minmax(1fr, 100px) 100px; width: 400px; }" +
        "#g4 { grid-template-columns: 10em 10em; width: 400px; font-size: 10px; }" +
        ".i { height: 10px; }" +
        "</style></head><body>" +
        "<div class=\"g\" id=\"g1\"><div class=\"i\" id=\"a1\"></div><div class=\"i\" id=\"a2\"></div></div>" +
        "<div class=\"g\" id=\"g2\"><div class=\"i\" id=\"b1\"></div><div class=\"i\" id=\"b2\"></div></div>" +
        "<div class=\"g\" id=\"g3\"><div class=\"i\" id=\"c1\"></div><div class=\"i\" id=\"c2\"></div></div>" +
        "<div class=\"g\" id=\"g4\"><div class=\"i\" id=\"d1\"></div><div class=\"i\" id=\"d2\"></div></div>" +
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

sealed class Repeat195Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>"
        + "body{margin:0}"
        + "#hostile{display:grid;grid-template-columns:repeat(2147483647, 10px)}"
        + "#normal{display:grid;grid-template-columns:repeat(3, 10px)}"
        + ".i{height:10px}"
        + "</style></head><body>"
        + "<div id=\"hostile\"><div class=\"i\" id=\"ha\"></div><div class=\"i\" id=\"hb\"></div></div>"
        + "<div id=\"normal\"><div class=\"i\" id=\"na\"></div><div class=\"i\" id=\"nb\"></div></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Grid249Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
#c1{display:grid;grid-template-columns:100px auto auto;width:600px}
#c2{display:grid;grid-template-columns:100px auto auto;width:600px;justify-content:start}
#c3{display:grid;grid-template-columns:100px auto auto;width:600px;justify-content:space-between}
#c4{display:grid;grid-template-columns:minmax(50px,auto) auto;width:600px}
#c5{display:grid;grid-template-columns:max-content auto;width:600px}
#c6{display:grid;grid-template-columns:1fr auto;width:600px}
#c7{display:grid;grid-template-columns:100px;grid-template-rows:auto auto;height:400px}
#c8{display:grid;grid-template-columns:100px auto auto;width:600px;column-gap:20px}
.i{width:50px;height:20px}
</style></head><body>
<div id="c1"><div class="i" id="a1"></div><div class="i" id="a2"></div><div class="i" id="a3"></div></div>
<div id="c2"><div class="i" id="b1"></div><div class="i" id="b2"></div><div class="i" id="b3"></div></div>
<div id="c3"><div class="i" id="d1"></div><div class="i" id="d2"></div><div class="i" id="d3"></div></div>
<div id="c4"><div class="i" id="e1"></div><div class="i" id="e2"></div></div>
<div id="c5"><div class="i" id="f1"></div><div class="i" id="f2"></div></div>
<div id="c6"><div class="i" id="g1"></div><div class="i" id="g2"></div></div>
<div id="c7"><div class="i" id="r1"></div><div class="i" id="r2"></div></div>
<div id="c8"><div class="i" id="h1"></div><div class="i" id="h2"></div><div class="i" id="h3"></div></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Grid246Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0}
#g1{display:grid;width:400px;grid-template-areas:"a b c d e f";grid-template-columns:100px 100px}
#g2{display:grid;width:140px;grid-template-areas:"x y z";grid-template-columns:80px}
#g3{display:grid;width:400px;grid-template-areas:"p q";grid-template-columns:100px 100px}
#g4{display:grid;width:200px;grid-template-areas:"u" "v";grid-template-rows:30px}
.i{height:20px}
.kid{width:50px;height:20px}
.kid2{width:30px;height:20px}
.kid3{width:40px;height:20px}
.tall{height:12px}
</style></head><body>
<div id="g1">
<div class="i" id="a" style="grid-area:a"><div class="kid"></div></div>
<div class="i" id="b" style="grid-area:b"><div class="kid"></div></div>
<div class="i" id="c" style="grid-area:c"><div class="kid"></div></div>
<div class="i" id="d" style="grid-area:d"><div class="kid"></div></div>
<div class="i" id="e" style="grid-area:e"><div class="kid"></div></div>
<div class="i" id="f" style="grid-area:f"><div class="kid"></div></div>
</div>
<div id="g2">
<div class="i" id="x" style="grid-area:x"><div class="kid2"></div></div>
<div class="i" id="y" style="grid-area:y"><div class="kid2"></div></div>
<div class="i" id="z" style="grid-area:z"><div class="kid2"></div></div>
</div>
<div id="g3">
<div class="i" id="p" style="grid-area:p"><div class="kid3"></div></div>
<div class="i" id="q" style="grid-area:q"><div class="kid3"></div></div>
</div>
<div id="g4">
<div class="tall" id="u" style="grid-area:u"></div>
<div class="tall" id="v" style="grid-area:v"></div>
</div>
</body></html>
""";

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

    // ---- 187. Grid: template rows, named areas, placement and
    internal static async Task Section187()
    {
// ---- 187. Grid: template rows, named areas, placement and
// the full track grammar (simple-first geometry stage, step 2,
// cluster K3: the Vector body grid). LayoutGridChildren read
// only grid-template-columns and auto-placed items row-major
// in DOM order, rows always sized by content: every item of
// Wikipedia's .mw-body stacked in one column at full width.
// The track parser now covers minmax(), min-content,
// max-content and repeat() (it threw on all of them, collapsing
// the template to a single column); the cascade expands the
// grid-template, grid-area, grid-row and grid-column
// shorthands; placement resolves named areas and line values
// before row-major auto-flow; rows size from their template
// like columns do; and items stretch to their area. Track
// sizing fits minmax content between its ends, grows it toward
// the growth limit with the free space, then shares the rest
// with fr tracks. Values fixture-pinned against Chrome 158.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher187 = new K3PageFetcher();
    using var view187 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher187), fetcher187, networkGrant);
    await view187.NavigateAsync(new Uri("https://k3-187.test/"));
    view187.Relayout(1280, 800);
    double Rect187(string id, string dim) => double.Parse((string)view187.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect187("ce", "left") - 972) < 0.6 && Math.Abs(Rect187("ce", "top")) < 0.6 && Math.Abs(Rect187("ce", "width") - 196) < 0.6 && Math.Abs(Rect187("ce", "height") - 1053) < 0.6,
        $"187: the area-spanning item sits in its area, stretched over its rows (got {Rect187("ce", "left")},{Rect187("ce", "top")} {Rect187("ce", "width")}x{Rect187("ce", "height")}, want 972,0 196x1053)");
    Check(Math.Abs(Rect187("tb", "width") - 948) < 0.6 && Math.Abs(Rect187("tb", "top")) < 0.6,
        $"187: the minmax(0,59.25rem) column grows to its limit (tb width {Rect187("tb", "width")}, top {Rect187("tb", "top")}, want 948/0)");
    Check(Math.Abs(Rect187("content", "top") - 53) < 0.6 && Math.Abs(Rect187("grid", "height") - 1053) < 0.6,
        $"187: rows size from their template and content (content top {Rect187("content", "top")}, grid height {Rect187("grid", "height")}, want 53/1053)");
    Check(Math.Abs(Rect187("g2", "height") - 120) < 0.6 && Math.Abs(Rect187("g2c", "top") - Rect187("g2", "top") - 50) < 0.6 && Math.Abs(Rect187("g2c", "height") - 70) < 0.6,
        $"187: fixed row tracks size the rows and items stretch to them (g2 height {Rect187("g2", "height")}, third item offset {Rect187("g2c", "top") - Rect187("g2", "top")}, height {Rect187("g2c", "height")}, want 120/50/70)");
    Check(Math.Abs(Rect187("pc", "left") - Rect187("g3", "left") - 220) < 0.6 && Math.Abs(Rect187("pc", "width") - 580) < 0.6 && Math.Abs(Rect187("ft", "top") - Rect187("g3", "top") - 520) < 0.6 && Math.Abs(Rect187("g3", "height") - 550) < 0.6,
        $"187: the shorthand's area strings and a minmax(0,1fr) column resolve (pc offset {Rect187("pc", "left") - Rect187("g3", "left")}, width {Rect187("pc", "width")}, ft offset {Rect187("ft", "top") - Rect187("g3", "top")}, g3 height {Rect187("g3", "height")}, want 220/580/520/550)");
    Check(Math.Abs(Rect187("g4c", "left") - Rect187("g4", "left") - 200) < 0.6,
        $"187: repeat(3, 100px) expands to three tracks (third item offset {Rect187("g4c", "left") - Rect187("g4", "left")}, want 200)");
    Console.WriteLine("grid template and areas checks passed");
}
else Console.WriteLine("187: skipped (no Lexbor/JSC)");
    }

    // ---- 195. Grid repeat() expansion is bounded, and a nested
    internal static async Task Section195()
    {
// ---- 195. Grid repeat() expansion is bounded, and a nested
// repeat() is invalid (simple-first geometry stage, bounded
// correctness block, item 1: the advisor's IMMEDIATE grid
// robustness item). ParseTemplate expanded repeat() eagerly
// and without limit: repeat(2147483647, 10px) -- one hostile
// declaration -- set out to allocate on the order of a
// hundred gigabytes of track list at parse time; and a
// nested repeat() multiplied out (repeat(100,
// repeat(100, 10px)) made 10,000 tracks) where the grammar
// admits no repeat() inside a repeat() body and Chrome drops
// the declaration outright (fixture-measured: its items
// stack at full width). Expansion is now capped at
// 1,000,000 tracks per template -- the count is on TRACKS,
// so multi-track bodies and multiple repeats share it --
// and a nested repeat() raises FormatException; either way
// the caller treats the template like any other unreadable
// one (the single-column fallback, with a diagnostic).
// Chrome sizes repeated tracks lazily and stays exact far
// past the bound (fixture-measured exact at 10,000,000
// tracks and at the hostile count, its items 10px wide in
// both), so past the bound NCT diverges by design: the
// bound is a robustness limit, not a behaviour match. NCT
// is exact through the bound (the probes at 1,000 / 50,000
// / 100,000 / 200,000 / 1,000,000 tracks matched Chrome
// before the change and still do).
{
    Check(GridFormatting.ParseTemplate("repeat(3, 10px)").Count == 3,
        "195: an ordinary repeat expands to its count");
    Check(GridFormatting.ParseTemplate("repeat(2, 10px 20px)").Count == 4,
        "195: a multi-track repeat body expands per repetition");
    Check(GridFormatting.ParseTemplate("repeat(1000000, 1px)").Count == 1000000,
        "195: a template at the expansion bound still expands in full");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("repeat(1000001, 1px)")),
        "195: one track past the bound is rejected, not expanded");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("repeat(2147483647, 10px)")),
        "195: the hostile count is rejected at parse time (it set out to allocate ~100 GB of track list)");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("repeat(600000, 1px) repeat(600000, 1px)")),
        "195: the bound is on the template's total, shared across repeats");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("repeat(500001, 1px 2px)")),
        "195: the bound counts tracks, not repetitions (a two-track body at 500,001 repetitions is past it)");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("repeat(2, repeat(3, 10px))")),
        "195: a nested repeat() is invalid grammar and is rejected (Chrome drops the declaration)");
    Console.WriteLine("grid repeat bound checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher195 = new Repeat195Fetcher();
    using var view195 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher195), fetcher195, networkGrant);
    await view195.NavigateAsync(new Uri("https://repeat195.test/"));
    view195.Relayout(1280, 800);
    double Rect195(string id, string dim) => double.Parse((string)view195.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect195("ha", "width") - Rect195("hostile", "width")) < 0.6 && Math.Abs(Rect195("hb", "top") - Rect195("ha", "top") - 10) < 0.6,
        $"195: the hostile template falls back to the stacked single column (ha width {Rect195("ha", "width")} of {Rect195("hostile", "width")}, hb stacked below ha)");
    Check(Math.Abs(Rect195("na", "width") - 10) < 0.6 && Math.Abs(Rect195("nb", "left") - Rect195("na", "left") - 10) < 0.6,
        $"195: an ordinary repeat on the same page still lays out as tracks (na width {Rect195("na", "width")}, nb offset {Rect195("nb", "left") - Rect195("na", "left")})");
    Console.WriteLine("grid repeat page checks passed");
}
else Console.WriteLine("195: skipped (no Lexbor/JSC)");
    }

    // 200: Grid fraction allocation (simple-first geometry stage,
    internal static async Task Section200()
    {
// 200: Grid fraction allocation (simple-first geometry stage,
// bounded correctness block item 6; the generalisation gate's
// Q1). Three defects, each probed against Chrome first
// (fixture: four grids in 300/400px containers): (a) the
// fraction step subtracted the flexible tracks' own bases
// from the space they share -- minmax(100px,1fr) 1fr in 300px
// read 100/100 where Chrome reads 150/150; the step is now
// the spec's find-the-size-of-an-fr with freezing (a base
// above its share freezes and the fr size recomputes:
// minmax(200px,1fr) 1fr reads 200/100, was 200/50). (b) A
// fractional minmax MINIMUM was silently mapped to 0; the
// min end's grammar admits no <flex>, so the template now
// rejects (Chrome drops the declaration: the items stack in
// one column). (c) Track lengths resolved against a
// hard-coded 16px / zero-viewport context -- 10em tracks in
// a font-size:10px grid read 160 where Chrome reads 100;
// ParseTemplate takes the grid container's length context.
{
    var q1Tracks = GridFormatting.ParseTemplate("minmax(100px, 1fr) 1fr");
    var q1Sizes = GridFormatting.ResolveTracks(q1Tracks, 300, 0, i => (0.0, 0.0));
    Check(q1Sizes[0] == 150 && q1Sizes[1] == 150,
        $"200: minmax(100px,1fr) 1fr in 300px resolves 150/150 (got {q1Sizes[0]}/{q1Sizes[1]}; the base-subtracting step read 100/100)");
    var freezeTracks = GridFormatting.ParseTemplate("minmax(200px, 1fr) 1fr");
    var freezeSizes = GridFormatting.ResolveTracks(freezeTracks, 300, 0, i => (0.0, 0.0));
    Check(freezeSizes[0] == 200 && freezeSizes[1] == 100,
        $"200: an over-share base freezes and the fr size recomputes (got {freezeSizes[0]}/{freezeSizes[1]}, want 200/100)");
    Check(Throws<FormatException>(() => GridFormatting.ParseTemplate("minmax(1fr, 100px)")),
        "200: a fractional minmax minimum is invalid grammar (the template rejects, as Chrome drops the declaration)");
    var emTracks = GridFormatting.ParseTemplate("10em 10em", new CssLengthContext(10, 16, null, 0, 0));
    Check(emTracks.Count == 2 && emTracks[0].Kind == GridTrackKind.Fixed && emTracks[0].Value == 100 && emTracks[1].Value == 100,
        $"200: track lengths resolve against the given context (10em at a 10px font reads {(emTracks.Count > 0 ? emTracks[0].Value : -1)}, want 100; the hard-coded 16px read 160)");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var gridFetcher = new Grid200Fetcher();
    using var gridView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gridFetcher), gridFetcher, networkGrant);
    await gridView.NavigateAsync(new Uri("http://grid200.test/"));
    double GW(string id) => double.Parse((string)gridView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double GY(string id) => double.Parse((string)gridView.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    Check(GW("a1") == 150 && GW("a2") == 150, $"200: the gate shape on a page: 150/150 (got {GW("a1")}/{GW("a2")})");
    Check(GW("b1") == 200 && GW("b2") == 100, $"200: the freezing shape on a page: 200/100 (got {GW("b1")}/{GW("b2")})");
    Check(GW("c1") == 400 && GW("c2") == 400 && GY("c2") > GY("c1"), $"200: the fr-minimum template is dropped and its items stack in one column (got c1 {GW("c1")}, c2 {GW("c2")} at tops {GY("c1")}/{GY("c2")})");
    Check(GW("d1") == 100 && GW("d2") == 100, $"200: 10em tracks at font-size 10px read 100/100 on a page (got {GW("d1")}/{GW("d2")}; the hard-coded context read 160)");
}
else Console.WriteLine("200: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 246: grid-template-areas wider than grid-template-columns
    internal static async Task Section246()
    {
// 246: grid-template-areas wider than grid-template-columns
// (the Tom's Hardware loading failure; investigation (k)).
// The page's masthead grid names six area columns ("logo
// locale-selector social-icons subscribe sign-in search",
// delivered through a custom property) over a two-track
// grid-template-columns (minmax(25%,1fr) auto) -- a spec-valid
// construction in which the area columns past the template are
// implicit tracks. LayoutGridChildren computed the column count
// as max(template, areas) but resolved sizes from the template
// list alone, so the track-offset loop indexed past the end of
// the resolved widths and layout threw
// IndexOutOfRangeException. The throw surfaced in the pre-script
// layout checkpoint, so on the live page no script ever ran and
// the headless capture died at the harness's own relayout. The
// row axis already padded its template out to the row count;
// the column axis now pads the same way, the padding tracks
// being the grid-auto-columns initial value (auto). Values are
// Chrome 158's on these shapes; the containers are sized to the
// exact track sum so no free-space distribution is in play (the
// separate auto-track stretch question is recorded in
// investigation (k), not pinned here).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var grid246Fetcher = new Grid246Fetcher();
    using var grid246View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), grid246Fetcher), grid246Fetcher, networkGrant);
    await grid246View.NavigateAsync(new Uri("http://grid246.test/"));
    grid246View.Relayout(1280, 800);
    double Rect246(string id, string dim) => double.Parse((string)grid246View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect246("a", "left")) < 0.6 && Math.Abs(Rect246("a", "width") - 100) < 0.6 && Math.Abs(Rect246("b", "left") - 100) < 0.6 && Math.Abs(Rect246("b", "width") - 100) < 0.6,
        $"246: the explicit tracks place their items (a {Rect246("a", "left")}/{Rect246("a", "width")}, b {Rect246("b", "left")}/{Rect246("b", "width")}, want 0/100, 100/100)");
    Check(Math.Abs(Rect246("c", "left") - 200) < 0.6 && Math.Abs(Rect246("c", "width") - 50) < 0.6 && Math.Abs(Rect246("d", "left") - 250) < 0.6 && Math.Abs(Rect246("d", "width") - 50) < 0.6,
        $"246: the first implicit columns size to their content (c {Rect246("c", "left")}/{Rect246("c", "width")}, d {Rect246("d", "left")}/{Rect246("d", "width")}, want 200/50, 250/50)");
    Check(Math.Abs(Rect246("e", "left") - 300) < 0.6 && Math.Abs(Rect246("f", "left") - 350) < 0.6 && Math.Abs(Rect246("f", "width") - 50) < 0.6 && Math.Abs(Rect246("g1", "height") - 20) < 0.6,
        $"246: the last implicit columns place in area order (e {Rect246("e", "left")}, f {Rect246("f", "left")}/{Rect246("f", "width")}, g1 height {Rect246("g1", "height")}, want 300, 350/50, 20)");
    Check(Math.Abs(Rect246("y", "left") - Rect246("g2", "left") - 80) < 0.6 && Math.Abs(Rect246("y", "width") - 30) < 0.6 && Math.Abs(Rect246("z", "left") - Rect246("g2", "left") - 110) < 0.6 && Math.Abs(Rect246("z", "width") - 30) < 0.6,
        $"246: a one-track template under three area columns pads by two (y offset {Rect246("y", "left") - Rect246("g2", "left")}/{Rect246("y", "width")}, z offset {Rect246("z", "left") - Rect246("g2", "left")}/{Rect246("z", "width")}, want 80/30, 110/30)");
    Check(Math.Abs(Rect246("q", "left") - Rect246("g3", "left") - 100) < 0.6 && Math.Abs(Rect246("q", "width") - 100) < 0.6,
        $"246: areas equal to the template are the untouched path (q offset {Rect246("q", "left") - Rect246("g3", "left")}/{Rect246("q", "width")}, want 100/100)");
    Check(Math.Abs(Rect246("v", "top") - Rect246("g4", "top") - 30) < 0.6 && Math.Abs(Rect246("g4", "height") - 42) < 0.6,
        $"246: the row axis keeps its own padding (v offset {Rect246("v", "top") - Rect246("g4", "top")}, g4 height {Rect246("g4", "height")}, want 30/42)");
    Console.WriteLine("grid areas wider than template checks passed");
}
else Console.WriteLine("246: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 249: grid auto tracks stretch with the free space (the Tom's
    internal static async Task Section249()
    {
// 249: grid auto tracks stretch with the free space (the Tom's
// Hardware diagnosis remainders; investigation (k)'s closing
// item). Chrome 158, measured on a probe page: a 600px grid with
// grid-template-columns: 100px auto auto and 50px items sizes
// the auto tracks 250/250 -- the track sizing algorithm's
// stretch-auto-tracks step distributes the free space the
// maximize and fraction steps leave equally among the tracks
// whose growth limit is automatic (a plain auto track, or a
// minmax() whose max end is auto). NCT set an auto track's
// growth limit to its max-content measure, so the maximize step
// could never grow one and the stretch step did not exist: the
// same template read 100/50/50. The stretch is alignment-gated
// in Chrome: justify-content: start or space-between leaves the
// tracks at content size (the free space goes to alignment),
// normal stretches; a max-content track does not stretch; a
// fraction track consumes the free space first (1fr auto reads
// 550/50); gaps come out of the free space before the shares
// (gap 20 reads 100/230/230); the row axis behaves the same
// under a definite height (auto auto rows of 20px items in
// 400px read 200/200, the items keeping their definite height
// at the row start). NCT does not implement content-distribution
// alignment of tracks at all, so under a non-normal value the
// tracks pack at the start at content size -- the pins below
// assert track SIZES, which is this section's scope.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var grid249Fetcher = new Grid249Fetcher();
    using var grid249View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), grid249Fetcher), grid249Fetcher, networkGrant);
    await grid249View.NavigateAsync(new Uri("http://grid249.test/"));
    grid249View.Relayout(1280, 800);
    double GX249(string id) => double.Parse((string)grid249View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double GY249(string id) => double.Parse((string)grid249View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double GH249(string id) => double.Parse((string)grid249View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(GX249("a2") - GX249("c1") - 100) < 0.6 && Math.Abs(GX249("a3") - GX249("a2") - 250) < 0.6,
        $"249: auto tracks stretch equally into the free space (fixed {GX249("a2") - GX249("c1")}, auto {GX249("a3") - GX249("a2")}, want 100/250)");
    Check(Math.Abs(GX249("b3") - GX249("b2") - 50) < 0.6,
        $"249: justify-content:start leaves auto tracks at content size (auto {GX249("b3") - GX249("b2")}, want 50)");
    Check(Math.Abs(GX249("d3") - GX249("d2") - 50) < 0.6,
        $"249: justify-content:space-between leaves auto tracks at content size (auto {GX249("d3") - GX249("d2")}, want 50)");
    Check(Math.Abs(GX249("e2") - GX249("c4") - 300) < 0.6,
        $"249: a minmax with an auto max stretches too (first track {GX249("e2") - GX249("c4")}, want 300)");
    Check(Math.Abs(GX249("f2") - GX249("c5") - 50) < 0.6,
        $"249: a max-content track does not stretch (first track {GX249("f2") - GX249("c5")}, want 50)");
    Check(Math.Abs(GX249("g2") - GX249("c6") - 550) < 0.6,
        $"249: a fraction track consumes the free space first (fr track {GX249("g2") - GX249("c6")}, want 550)");
    Check(Math.Abs(GX249("h3") - GX249("h2") - 250) < 0.6,
        $"249: gaps come out of the free space before the shares (auto track plus gap {GX249("h3") - GX249("h2")}, want 250)");
    Check(Math.Abs(GY249("r2") - GY249("c7") - 200) < 0.6 && Math.Abs(GH249("r1") - 20) < 0.6,
        $"249: row-axis stretch under a definite height (row 2 starts {GY249("r2") - GY249("c7")}, item height {GH249("r1")}, want 200/20)");
    Console.WriteLine("grid auto-track stretch checks passed");
}
else Console.WriteLine("249: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }
}
