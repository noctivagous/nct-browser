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

/// <summary>Serves the section 206 page: nested lists in the SQLite
/// sidebar's shapes (ul in ul, ul in ol, a list nested through a div),
/// a top-level control, and an author-margin override.</summary>
sealed class List206Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "body { margin: 0; font-family: Arial; font-size: 16px; }" +
        ".w { width: 230px; line-height: 20px; }" +
        "</style></head><body>" +
        "<div class=\"w\" id=\"sb\"><ul id=\"outer\">" +
        "<li id=\"i1\"><a href=\"#\">Features</a></li>" +
        "<li id=\"i2\"><a href=\"#\">Syntax</a><ul id=\"n1\"><li><a href=\"#\">Pragmas</a></li><li><a href=\"#\">Functions</a></li><li><a href=\"#\">Datatypes</a></li></ul></li>" +
        "<li id=\"i3\"><a href=\"#\">The CLI</a></li>" +
        "</ul></div>" +
        "<div class=\"w\" id=\"sb2\"><ol id=\"outer2\">" +
        "<li id=\"j1\"><a href=\"#\">One</a></li>" +
        "<li id=\"j2\"><a href=\"#\">Two</a><ul id=\"n2\"><li><a href=\"#\">Sub</a></li></ul></li>" +
        "<li id=\"j3\"><a href=\"#\">Three</a></li>" +
        "</ol></div>" +
        "<div class=\"w\" id=\"sb3\"><ul id=\"outer3\">" +
        "<li id=\"k1\"><a href=\"#\">Top</a></li>" +
        "<li id=\"k2\"><a href=\"#\">Mid</a><div><ul id=\"n3\"><li><a href=\"#\">Deep</a></li></ul></div></li>" +
        "<li id=\"k3\"><a href=\"#\">End</a></li>" +
        "</ul></div>" +
        "<div id=\"ctl\"><div id=\"before\" style=\"height:10px\"></div><ul id=\"topul\"><li><a href=\"#\">Top level</a></li></ul></div>" +
        "<div class=\"w\" id=\"sb4\"><ul id=\"outer4\">" +
        "<li id=\"m1\"><a href=\"#\">A</a></li>" +
        "<li id=\"m2\"><a href=\"#\">B</a><ul id=\"n4\" style=\"margin-top: 6px\"><li><a href=\"#\">Sub</a></li></ul></li>" +
        "<li id=\"m3\"><a href=\"#\">C</a></li>" +
        "</ul></div>" +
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

sealed class Link240Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff;font-family:Arial}
div{font-size:20px;line-height:30px}
#author a{color:rgb(200, 0, 0)}
#reset a{text-decoration:none}
#anylink a:-webkit-any-link{color:rgb(1, 2, 3)}
</style></head><body>
<div><a id="a1" href="/x">bare link</a></div>
<div id="author"><a id="a2" href="/x">author link</a></div>
<div id="reset"><a id="a3" href="/x">reset link</a></div>
<div id="anylink"><a id="a4" href="/x">anylink rule</a></div>
<div><u id="u1">underlined</u> <s id="s1">struck</s></div>
<div>plain text</div>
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

sealed class Quirks258Fetcher : PageFetcher
{
    private const string Base = "body{font-family:Arial;font-size:16px;line-height:20px}";
    private static string Page(string style, string frag, bool doctype = false, string bodyAttr = "") =>
        (doctype ? "<!DOCTYPE html>" : "")
        + $"<html><head><style>{Base}{style}</style></head><body{bodyAttr}>{frag}</body></html>";
    private static readonly Dictionary<string, string> Pages = new(StringComparer.Ordinal)
    {
        ["/ua-p"] = Page("", "<p id=\"t\">x</p>"),
        ["/ua-h1"] = Page("h1{line-height:40px}", "<h1 id=\"t\">x</h1>"),
        ["/ua-deep"] = Page("", "<div id=\"w\"><div><p id=\"t\">x</p></div></div>"),
        ["/ua-body0"] = Page("body{margin:0}", "<p id=\"t\">x</p>"),
        ["/ua-mixed"] = Page("", "<div id=\"w\" style=\"margin-top:10px\"><p id=\"t\">x</p></div>"),
        ["/ua-html30"] = Page("html{margin-top:30px}", "<p id=\"t\">x</p>"),
        ["/ua-pad"] = Page("body{padding-top:1px}", "<p id=\"t\">x</p>"),
        ["/ua-border"] = Page("body{border-top:1px solid #000}", "<p id=\"t\">x</p>"),
        ["/ua-padchain"] = Page("body{padding-top:1px}", "<div id=\"w\" style=\"margin-top:10px\"><p id=\"t\">x</p></div>"),
        ["/auth-inline"] = Page("", "<div id=\"t\" style=\"margin-top:50px\">x</div>"),
        ["/auth-sheet"] = Page("p{margin-top:40px}", "<p id=\"t\">x</p>"),
        ["/auth-link"] = Page("", "<a id=\"t\" href=\"#\" style=\"display:block;margin-top:300px;height:120px\">go</a>"),
        ["/auth-mixed"] = Page("", "<div id=\"w\" style=\"margin-top:40px\"><p id=\"t\">x</p></div>"),
        ["/std-p"] = Page("", "<p id=\"t\">x</p>", doctype: true),
        ["/mid-ua"] = Page("", "<div style=\"height:10px\"></div><div id=\"w\"><p id=\"t\">x</p></div>"),
        ["/mid-shield"] = Page("", "<div id=\"w\" style=\"padding-top:1px\"><p id=\"t\">x</p></div>"),
        ["/second"] = Page("", "<div style=\"height:10px\"></div><p id=\"t\">x</p>"),
        ["/siblings"] = Page("", "<p id=\"t\">x</p><p id=\"w\">y</p>"),
        ["/bottom"] = Page("", "<p id=\"t\">x</p>"),
        ["/bottom-mb0"] = Page("body{margin-bottom:0}", "<p id=\"t\">x</p>"),
        ["/bottom-blocked"] = Page("body{border-bottom:1px solid #000}", "<p id=\"t\">x</p>"),
        ["/bottom-shield"] = Page("", "<div id=\"w\" style=\"border-bottom:1px solid #000\"><p id=\"t\">x</p></div>"),
    };
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(Pages.TryGetValue(uri.AbsolutePath, out var html) ? html : "<html><body></body></html>")));
}

internal partial class Program
{

    // 158c: the hidden reflection and the [hidden] rules,
    internal static async Task Section158c()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158c: the hidden reflection and the [hidden] rules,
    // including the two kevlar shapes (the mini-guide entry's
    // +14 ally span; the rich grid title container's +24 margin).
    using var server158c = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158c.SetRoot("""
        <html><head><title>158c</title><style>
        body { margin: 0; }
        [hidden] { display: none !important; }
        #gone1 { display: flex; height: 30px; }
        #gone2 { display: flex; height: 25px; }
        #back { height: 20px; }
        #entry { position: relative; width: 64px; }
        #anch { display: block; height: 76px; }
        #ally button { height: 13px; }
        #t { margin-top: 24px; height: 10px; }
        #c { height: 50px; }
        </style></head><body>
        <div id="gone1"></div>
        <div id="gone2" hidden></div>
        <div id="back"></div>
        <div id="entry"><a id="anch"></a><span id="ally"><button>x</button></span></div>
        <div id="host"><div id="t"></div><div id="c"></div></div>
        <script>
        document.getElementById('gone1').hidden = true;
        var back = document.getElementById('back');
        back.hidden = true; back.hidden = false;
        document.getElementById('ally').hidden = true;
        document.getElementById('t').hidden = true;
        window.__gone1Attr = document.getElementById('gone1').hasAttribute('hidden');
        window.__backAttr = back.hasAttribute('hidden');
        </script>
        </body></html>
        """);
    var fetcher158c = new PageFetcher();
    using var view158c = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158c), fetcher158c, networkGrant);
    await view158c.NavigateAsync(new Uri($"http://127.0.0.1:{server158c.Port}/"));
    await view158c.RunScriptsAsync();
    view158c.Relayout(1024, 800);
    double H158c(string id) => view158c.Evaluate($"document.getElementById('{id}').offsetHeight") is double v ? v : -999;
    Check(view158c.Evaluate("window.__gone1Attr") is true,
        "158c: setting the hidden property creates the content attribute (pre-fix it landed as an expando)");
    Check(H158c("gone1") == 0,
        "158c: a property-hidden element with author display:flex is hidden by the author [hidden] !important rule (0; pre-fix 30)");
    Check(H158c("gone2") == 0,
        "158c: an attribute-hidden element with author display:flex is hidden by the same rule (0)");
    Check(H158c("back") == 20 && view158c.Evaluate("window.__backAttr") is false,
        "158c: setting hidden back to false removes the attribute and restores the box (20)");
    Check(H158c("entry") == 76,
        "158c: the mini-guide entry shape - a property-hidden span below a 76px anchor adds nothing (76; pre-fix 90, the +14 atom)");
    Check((view158c.Evaluate("document.getElementById('c').offsetTop") is double ct ? ct : -999)
        == (view158c.Evaluate("document.getElementById('host').offsetTop") is double ht ? ht : -999),
        "158c: the rich-grid shape - a property-hidden title container's margin-top:24px leaves no gap above the contents (pre-fix +24)");
    }
    }

    // 158d: the UA [hidden] rule on its own (no author rule):
    internal static async Task Section158d()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158d: the UA [hidden] rule on its own (no author rule):
    // hidden hides, an author display value overrides it.
    using var server158d = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158d.SetRoot("""
        <html><head><title>158d</title><style>
        body { margin: 0; }
        #u2 { display: flex; height: 30px; }
        </style></head><body>
        <div id="u1" hidden></div>
        <div id="u2" hidden></div>
        </body></html>
        """);
    var fetcher158d = new PageFetcher();
    using var view158d = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158d), fetcher158d, networkGrant);
    await view158d.NavigateAsync(new Uri($"http://127.0.0.1:{server158d.Port}/"));
    await view158d.RunScriptsAsync();
    view158d.Relayout(1024, 800);
    Check((view158d.Evaluate("document.getElementById('u1').offsetHeight") is double u1 ? u1 : -999) == 0,
        "158d: the UA stylesheet hides a hidden element with no author display (0; pre-fix it rendered)");
    Check((view158d.Evaluate("document.getElementById('u2').offsetHeight") is double u2 ? u2 : -999) == 30,
        "158d: an author display value overrides the UA [hidden] rule (30, Chrome-measured)");
    }
    }

    // 206: nested-list UA margins (simple-first geometry stage, block
    internal static async Task Section206()
    {
// 206: nested-list UA margins (simple-first geometry stage, block
// step 6 item 1; gate Q5's open sub-mechanism). Fixture-first verdict:
// the SQLite sidebar's +64 was NOT the site sheet's reset failing to
// reach nested ULs (author resets reach them in NCT exactly as in
// Chrome) and NOT a margin-collapsing difference (plain collapsing
// shapes agree) -- Chrome's UA sheet zeroes the block margins of a
// list nested inside another list ("nested lists have no top/bottom
// margins"), and NCT's UA sheet lacked the rule, so each nested UL
// cost its 1em above (inside its li) and 1em below (displacing the
// next item): 2 items x 2 x 16px = the gate's +64. The UA sheet now
// carries the rule with Chrome's descendant combinator, so it also
// reaches a list nested through an intermediate box. Assertions are
// relational at a pinned 20px line-height.
// The computed-style check pins the surface's specified-token echo
// ("0", and "1em" for a top-level list); Chrome resolves both to
// px ("0px", "16px") -- a standing surface difference of the
// class the generalisation gate recorded for textAlign, not a
// layout difference: every geometric assertion here is relational
// and unaffected.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var list206Fetcher = new List206Fetcher();
    using var list206View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), list206Fetcher), list206Fetcher, networkGrant);
    await list206View.NavigateAsync(new Uri("http://list206.test/"));
    double Y206(string id) => double.Parse((string)list206View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    double H206(string id) => double.Parse((string)list206View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Y206("n1") - Y206("i2") - 20) < 0.01,
        $"206: page: a nested ul starts immediately after its item's line, no UA margin above it (got {Y206("n1") - Y206("i2")})");
    Check(Math.Abs(H206("i2") - 80) < 0.01,
        $"206: page: the item holding a nested ul is line + nested list only (got {H206("i2")})");
    Check(Math.Abs(Y206("i3") - Y206("i2") - 80) < 0.01,
        $"206: page: no UA margin below the nested ul displaces the next item (got {Y206("i3") - Y206("i2")})");
    Check(Math.Abs(H206("outer") - 120) < 0.01,
        $"206: page: the outer list's height carries no nested margins (got {H206("outer")})");
    Check(Math.Abs(Y206("n2") - Y206("j2") - 20) < 0.01 && Math.Abs(H206("j2") - 40) < 0.01,
        $"206: page: a ul nested in an ol is zeroed the same way (offset {Y206("n2") - Y206("j2")}, item {H206("j2")})");
    Check(Math.Abs(Y206("n3") - Y206("k2") - 20) < 0.01,
        $"206: page: the rule reaches a list nested through an intermediate div (got {Y206("n3") - Y206("k2")})");
    Check(Math.Abs(Y206("topul") - Y206("before") - H206("before") - 16) < 0.01,
        $"206: page: a top-level ul keeps its 1em UA margin (got {Y206("topul") - Y206("before") - H206("before")})");
    Check(Math.Abs(Y206("n4") - Y206("m2") - 26) < 0.01 && Math.Abs(Y206("m3") - Y206("m2") - 46) < 0.01,
        $"206: page: an author margin on a nested ul wins over the UA rule (offset {Y206("n4") - Y206("m2")}, next {Y206("m3") - Y206("m2")})");
    Check((string)list206View.Evaluate("getComputedStyle(document.getElementById('n1')).marginTop") == "0",
        "206: page: the nested ul's computed margin-top is the UA rule's 0 (the surface echoes the specified token; Chrome resolves it to 0px -- a recorded surface difference)");
}
else Console.WriteLine("206: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 240: UA link defaults (leads backlog block B item 1 -- the
    internal static async Task Section240()
    {
// 240: UA link defaults (leads backlog block B item 1 -- the
// leads found the UA sheet carried no `a` rule at all: a bare
// link painted in the inherited text colour, (0,0,0) on arXiv,
// against Chrome's (0,0,238), and underlined nowhere because
// text-decoration was not painted at all). The UA sheet now
// carries Chrome's link rules in Chrome's spelling
// (a:-webkit-any-link: the selector engine reads the prefixed
// pseudo as :any-link, which is also how author sheets spell
// it), the text-decoration shorthand expands in the cascade,
// and the painter draws the decoration lines an element
// establishes across its inline descendants' text. The u/ins
// and s/strike/del UA decorations ride the same machinery.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var link240Fetcher = new Link240Fetcher();
    using var link240View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), link240Fetcher), link240Fetcher, networkGrant);
    await link240View.NavigateAsync(new Uri("http://link240.test/"));
    link240View.Relayout(1280, 800);
    string CS240(string id, string property) => (string)link240View.Evaluate($"getComputedStyle(document.getElementById('{id}')).getPropertyValue('{property}')");
    Check(CS240("a1", "color") == "rgb(0, 0, 238)",
        $"240: a bare link computes to Chrome's link colour (a1 color {CS240("a1", "color")})");
    Check(CS240("a1", "text-decoration-line") == "underline",
        $"240: a bare link computes text-decoration-line underline (a1 {CS240("a1", "text-decoration-line")})");
    Check(CS240("a2", "color") == "rgb(200, 0, 0)",
        $"240: an author colour beats the UA link colour (a2 {CS240("a2", "color")})");
    Check(CS240("a3", "text-decoration-line") == "none",
        $"240: an author text-decoration:none resets the UA underline (a3 {CS240("a3", "text-decoration-line")})");
    Check(CS240("a4", "color") == "rgb(1, 2, 3)",
        $"240: an author a:-webkit-any-link rule matches (a4 {CS240("a4", "color")})");
    using var link240Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    link240View.Paint(link240Surface.Canvas, 1280);
    link240Surface.Canvas.Flush();
    using var link240Snapshot = link240Surface.Snapshot();
    using var link240Bitmap = SkiaSharp.SKBitmap.FromImage(link240Snapshot);
    // The longest horizontal run of near-(r,g,b) pixels inside a
    // text fragment's band: a decoration line is a solid run
    // under (or through) the glyphs, where glyph rows break.
    int LongestRun240(string text, int r, int g, int b, double fromFrac, double toFrac)
    {
        var frag = link240View.Layout!.Fragments.First(f => f.Text is not null && f.Text.Contains(text));
        int best = 0;
        int y0 = (int)(frag.BorderBox.Y + frag.BorderBox.Height * fromFrac);
        int y1 = (int)(frag.BorderBox.Y + frag.BorderBox.Height * toFrac);
        for (int y = Math.Max(0, y0); y <= Math.Min(799, y1); y++)
        {
            int run = 0;
            for (int x = (int)frag.BorderBox.X; x < frag.BorderBox.X + frag.BorderBox.Width; x++)
            {
                var p = link240Bitmap.GetPixel(x, y);
                bool hit = Math.Abs(p.Red - r) <= 40 && Math.Abs(p.Green - g) <= 40 && Math.Abs(p.Blue - b) <= 40;
                run = hit ? run + 1 : 0;
                if (run > best) best = run;
            }
        }
        return best;
    }
    Check(LongestRun240("bare", 0, 0, 238, 0.55, 1.15) >= 25,
        $"240: the bare link's underline paints in the link colour (run {LongestRun240("bare", 0, 0, 238, 0.55, 1.15)})");
    Check(LongestRun240("author", 200, 0, 0, 0.55, 1.15) >= 25,
        $"240: the author-coloured link's underline takes the author colour (run {LongestRun240("author", 200, 0, 0, 0.55, 1.15)})");
    Check(LongestRun240("reset", 0, 0, 238, 0.55, 1.15) < 25,
        $"240: the reset link paints no underline (run {LongestRun240("reset", 0, 0, 238, 0.55, 1.15)})");
    Check(LongestRun240("underlined", 0, 0, 0, 0.55, 1.15) >= 25,
        $"240: a <u> element's underline paints (run {LongestRun240("underlined", 0, 0, 0, 0.55, 1.15)})");
    Check(LongestRun240("struck", 0, 0, 0, 0.35, 0.75) >= 20,
        $"240: an <s> element's line-through paints through the glyphs (run {LongestRun240("struck", 0, 0, 0, 0.35, 0.75)})");
    Check(LongestRun240("plain", 0, 0, 0, 0.55, 1.15) < 25,
        $"240: plain text paints no decoration (run {LongestRun240("plain", 0, 0, 0, 0.55, 1.15)})");
}
else Console.WriteLine("240: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 258: the quirks-mode UA-margin root chain (Group A closure
    internal static async Task Section258()
    {
// 258: the quirks-mode UA-margin root chain (Group A closure
// item 1.4). Chrome 158's measured rule (a 38-case CDP matrix):
// in a quirks document, a user-agent-origin margin in the body
// element's first-child top collapse chain contributes ZERO --
// the chain is discarded, the body sits at the collapsed
// author part of the chain alone, and the UA margins do not
// reappear as inside gaps when the body's own border or
// padding stops the collapse short of the body. Author-origin
// chains (author sheet, inline style) position the body
// normally -- the section 106a shape -- and UA margins
// collapse normally everywhere else: mid-document chains,
// sibling gaps, non-first children, and chains an intermediate
// box's border or padding shields from the body. The bottom
// chain is asymmetric (also measured): a UA margin there
// counts when it collapses through the body, and is zeroed
// only when the body's own bottom border or padding keeps it
// inside. The cascade tracks each used margin's origin
// (ComputedStyle MarginTop/BottomFromUserAgent, replayed from
// the winning declarations) and the layout chain arithmetic
// consumes it only along the body's chains. The root-keyed
// absorption built in the step-9 residue work was withdrawn
// because it could not tell the two origins apart and broke
// the author chain pinned at section 106a.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var q258Fetcher = new Quirks258Fetcher();
    async Task<Dictionary<string, double>> M258(string path)
    {
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), q258Fetcher), q258Fetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://quirks258.test" + path));
        view.Relayout(1280, 800);
        var json = (string)view.Evaluate("(()=>{const R=s=>{const e=document.querySelector(s);if(!e)return [-1,-1];const r=e.getBoundingClientRect();return [+r.y.toFixed(2),+r.height.toFixed(2)]};const b=R('body'),t=R('#t'),w=R('#w');const he=document.documentElement.getBoundingClientRect();return JSON.stringify({bodyY:b[0],bodyH:b[1],tY:t[0],tH:t[1],wY:w[0],wH:w[1],htmlH:+he.height.toFixed(2)})})()");
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            values[property.Name] = property.Value.GetDouble();
        return values;
    }
    var m258 = await M258("/ua-p");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 8) < 0.6 && Math.Abs(m258["htmlH"] - 44) < 0.6,
        $"258: a quirks body's first-child UA chain is discarded (body y {m258["bodyY"]}, p y {m258["tY"]}, html h {m258["htmlH"]}, want 8 / 8 / 44)");
    m258 = await M258("/ua-h1");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 8) < 0.6,
        $"258: the h1 UA margin is discarded the same way (body y {m258["bodyY"]}, h1 y {m258["tY"]}, want 8 / 8)");
    m258 = await M258("/ua-deep");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["wY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 8) < 0.6,
        $"258: a deep UA chain through plain divs is discarded whole (body y {m258["bodyY"]}, div y {m258["wY"]}, p y {m258["tY"]}, want 8 / 8 / 8)");
    m258 = await M258("/ua-body0");
    Check(Math.Abs(m258["bodyY"]) < 0.6 && Math.Abs(m258["tY"]) < 0.6,
        $"258: with the body's own margin zeroed the UA chain leaves no inside gap either (body y {m258["bodyY"]}, p y {m258["tY"]}, want 0 / 0)");
    m258 = await M258("/ua-mixed");
    Check(Math.Abs(m258["bodyY"] - 10) < 0.6 && Math.Abs(m258["wY"] - 10) < 0.6 && Math.Abs(m258["tY"] - 10) < 0.6,
        $"258: a mixed chain collapses on its author part alone (body y {m258["bodyY"]}, div y {m258["wY"]}, p y {m258["tY"]}, want 10 / 10 / 10)");
    m258 = await M258("/ua-html30");
    Check(Math.Abs(m258["bodyY"] - 38) < 0.6 && Math.Abs(m258["tY"] - 38) < 0.6,
        $"258: the discard holds under an author html margin (body y {m258["bodyY"]}, p y {m258["tY"]}, want 38 / 38)");
    m258 = await M258("/ua-pad");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 9) < 0.6,
        $"258: body padding does not revive the UA margin as an inside gap (body y {m258["bodyY"]}, p y {m258["tY"]}, want 8 / 9)");
    m258 = await M258("/ua-border");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 9) < 0.6,
        $"258: a body border does not revive it either (body y {m258["bodyY"]}, p y {m258["tY"]}, want 8 / 9)");
    m258 = await M258("/ua-padchain");
    Check(Math.Abs(m258["wY"] - 19) < 0.6 && Math.Abs(m258["tY"] - 19) < 0.6,
        $"258: under body padding the first child's chain still loses its UA member (div y {m258["wY"]}, p y {m258["tY"]}, want 19 / 19)");
    m258 = await M258("/auth-inline");
    Check(Math.Abs(m258["bodyY"] - 50) < 0.6 && Math.Abs(m258["tY"] - 50) < 0.6,
        $"258: an inline author chain positions the body normally (body y {m258["bodyY"]}, div y {m258["tY"]}, want 50 / 50)");
    m258 = await M258("/auth-sheet");
    Check(Math.Abs(m258["bodyY"] - 40) < 0.6 && Math.Abs(m258["tY"] - 40) < 0.6,
        $"258: an author-sheet chain positions the body normally (body y {m258["bodyY"]}, p y {m258["tY"]}, want 40 / 40)");
    m258 = await M258("/auth-link");
    Check(Math.Abs(m258["bodyY"] - 300) < 0.6 && Math.Abs(m258["tY"] - 300) < 0.6,
        $"258: the section 106a shape statically: a 300px inline margin on the first child moves the body (body y {m258["bodyY"]}, a y {m258["tY"]}, want 300 / 300)");
    m258 = await M258("/auth-mixed");
    Check(Math.Abs(m258["bodyY"] - 40) < 0.6 && Math.Abs(m258["wY"] - 40) < 0.6 && Math.Abs(m258["tY"] - 40) < 0.6,
        $"258: an author winner over a UA member collapses at the author value (body y {m258["bodyY"]}, div y {m258["wY"]}, p y {m258["tY"]}, want 40 / 40 / 40)");
    m258 = await M258("/std-p");
    Check(Math.Abs(m258["bodyY"] - 16) < 0.6 && Math.Abs(m258["tY"] - 16) < 0.6,
        $"258: standards mode keeps the ordinary chain (body y {m258["bodyY"]}, p y {m258["tY"]}, want 16 / 16)");
    m258 = await M258("/mid-ua");
    Check(Math.Abs(m258["wY"] - 34) < 0.6 && Math.Abs(m258["tY"] - 34) < 0.6,
        $"258: a mid-document UA chain collapses normally (div y {m258["wY"]}, p y {m258["tY"]}, want 34 / 34)");
    m258 = await M258("/mid-shield");
    Check(Math.Abs(m258["tY"] - 25) < 0.6,
        $"258: an intermediate box's padding shields the UA margin, which applies inside it (p y {m258["tY"]}, want 25)");
    m258 = await M258("/second");
    Check(Math.Abs(m258["tY"] - 34) < 0.6,
        $"258: a UA margin on a non-first child applies normally (p y {m258["tY"]}, want 34)");
    m258 = await M258("/siblings");
    Check(Math.Abs(m258["bodyY"] - 8) < 0.6 && Math.Abs(m258["tY"] - 8) < 0.6 && Math.Abs(m258["wY"] - 44) < 0.6,
        $"258: sibling UA margins still collapse between themselves (body y {m258["bodyY"]}, p1 y {m258["tY"]}, p2 y {m258["wY"]}, want 8 / 8 / 44)");
    m258 = await M258("/bottom");
    Check(Math.Abs(m258["htmlH"] - 44) < 0.6,
        $"258: the bottom UA chain counts when it collapses through the body (html h {m258["htmlH"]}, want 44)");
    m258 = await M258("/bottom-mb0");
    Check(Math.Abs(m258["htmlH"] - 44) < 0.6,
        $"258: it counts against a zeroed body bottom margin too (html h {m258["htmlH"]}, want 44)");
    m258 = await M258("/bottom-blocked");
    Check(Math.Abs(m258["bodyH"] - 21) < 0.6 && Math.Abs(m258["htmlH"] - 37) < 0.6,
        $"258: a body bottom border keeps the UA margin out entirely (body h {m258["bodyH"]}, html h {m258["htmlH"]}, want 21 / 37)");
    m258 = await M258("/bottom-shield");
    Check(Math.Abs(m258["bodyH"] - 37) < 0.6,
        $"258: an intermediate box's bottom border shields the UA margin, which applies inside it (body h {m258["bodyH"]}, want 37)");
}
else Console.WriteLine("258: skipped (no Lexbor/JSC)");
    }

    // Section 294: HTML rendering UA sheet + presentational hints (checklist-ua15.md).
    internal static async Task Section294()
    {
// Section 294: HTML rendering UA sheet + presentational hints (checklist-ua15.md).
// WHATWG rendering.html (fetched 2026-12-09) 15.3/15.4/15.5.5/15.5.13-16/15.6-15.9.
// Every pin below was spot-verified against Chrome for Testing 158.0.8127.88
// (headless --dump-dom with an in-page getComputedStyle/box serializer; quirks
// page without doctype): the message cites Chrome, and disagreements are named
// (SPEC wins per the section mandate; UNRESOLVABLE = engine has no system colors;
// G-01..G-22 = checklist named gaps). NCT values that differ from Chrome only by
// serialization (unresolved em, raw color keywords, "" for unbridged properties)
// pin the NCT actual. Box pins use the 278/279 Near/Box pattern.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    bool Near280(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    async Task<BrowserPageView> Load280(string page)
    {
        var fetch = new StorageFetcher();
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, networkGrant);
        await view.LoadBytesAsync(Encoding.UTF8.GetBytes(page));
        view.Relayout(1280, 800);
        return view;
    }
    string Cs280(BrowserPageView view, string id, string prop) => (string)view.Evaluate($"getComputedStyle(document.getElementById('{id}')).getPropertyValue('{prop}')");
    (double X, double Y, double W, double H) Box280(BrowserPageView view, string id)
    {
        var node = view.Document!.Descendants(view.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = view.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.X, box.Y, box.Width, box.Height);
    }
    var ua280Page = """
        <!DOCTYPE html><html><head><meta charset="utf-8"></head>
        <body id="bdtest" marginheight="0" marginwidth="5" text="red">
        <address id="a1">x</address><cite id="c1">x</cite><big id="b1">x</big><small id="s1">x</small><sub id="sub1">x</sub><mark id="m1">x</mark>
        <abbr id="ab1" title="t">x</abbr><nobr id="nb1">x</nobr>
        <hr id="hr1"><hr id="hr2" align="left"><hr id="hr3" color="red"><hr id="hr4" size="4"><hr id="hr5" size="4" color="red">
        <search id="se1">x</search><slot id="sl1">x</slot>
        <dialog id="dg1">x</dialog><div id="hid1" hidden>x</div><div id="hid2" hidden="until-found">x</div>
        <embed id="em1" hidden><input id="hi1" type="hidden">
        <details id="dt1"><summary id="sm1">s</summary><p>t</p></details>
        <marquee id="mq1">x</marquee><meter id="mt1" value="0.5">x</meter><progress id="pr1" value="0.5">x</progress>
        <select id="sel1"><option id="op1">o</option><optgroup id="og1" label="g"><option>o2</option></optgroup></select>
        <textarea id="ta1">x</textarea><input id="in1" type="text" value="x"><button id="bu1">x</button>
        <video id="vi1"></video><iframe id="fr1"></iframe>
        <bdo id="bdo1">x</bdo><bdi id="bdi1">x</bdi><div id="dir1" dir="rtl">x</div><input id="tel1" type="tel" dir="ltr" value="x">
        <table id="t1"><caption id="cap1">c</caption><thead id="th1"><tr id="tr1"><th id="thc1">h</th><td id="tdc1">d</td></tr></thead></table>
        <table id="t2" align="center"><tr><td id="tda1" align="right">x</td></tr></table>
        <table id="t3"><tr><td id="tdn1" nowrap>x</td></tr></table>
        <img id="im1" src="data:image/gif;base64,R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==" width="10" height="20" hspace="7" border="3">
        <img id="sz1" src="data:image/gif;base64,R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==" sizes="auto" srcset="data:image/gif;base64,R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw== 1x">
        <ol id="ol1" type="a"><li>x</li></ol><ul id="ul1" type="circle"><li>x</li></ul>
        <pre id="pre1" wrap>x</pre><center id="ce1">x</center><div id="dal1" align="right">x</div>
        </body></html>
        """;
    using var ua280View = await Load280(ua280Page);
    Check(Cs280(ua280View, "hid1", "display") == "none",
        $"294: [hidden] computes none (Chrome none; got {Cs280(ua280View, "hid1", "display")})");
    Check(Cs280(ua280View, "hid2", "display") == "block" && Cs280(ua280View, "hid2", "content-visibility") == "hidden",
        $"294: hidden=until-found stays rendered with content-visibility hidden (Chrome block/hidden; got {Cs280(ua280View, "hid2", "display")}/{Cs280(ua280View, "hid2", "content-visibility")})");
    Check(Cs280(ua280View, "em1", "display") == "inline" && Cs280(ua280View, "em1", "width") == "0",
        $"294: embed[hidden] is inline 0x0 (Chrome inline/0px -- px serialization differs; got {Cs280(ua280View, "em1", "display")}/{Cs280(ua280View, "em1", "width")})");
    Check(Cs280(ua280View, "hi1", "display") == "inline-block" && Near280(Box280(ua280View, "hi1").W, 0) && Near280(Box280(ua280View, "hi1").H, 0),
        $"294: G-24 -- input[type=hidden] keeps its (zero-size) engine box instead of display:none (Chrome none; got {Cs280(ua280View, "hi1", "display")}, box {Box280(ua280View, "hi1").W}x{Box280(ua280View, "hi1").H})");
    Check(Cs280(ua280View, "a1", "font-style") == "italic" && Cs280(ua280View, "c1", "font-style") == "italic",
        $"294: address/cite compute italic (Chrome italic; got {Cs280(ua280View, "a1", "font-style")}/{Cs280(ua280View, "c1", "font-style")})");
    Check(Cs280(ua280View, "b1", "font-size") == "19.2px",
        $"294: big computes larger=19.2px (Chrome 19.2px; got {Cs280(ua280View, "b1", "font-size")})");
    Check(Cs280(ua280View, "s1", "font-size") == "13.333333333333334px",
        $"294: small computes smaller (Chrome 13.3333px -- float serialization differs; got {Cs280(ua280View, "s1", "font-size")})");
    Check(Cs280(ua280View, "sub1", "vertical-align") == "sub",
        $"294: sub computes vertical-align sub (Chrome sub; got {Cs280(ua280View, "sub1", "vertical-align")})");
    Check(Cs280(ua280View, "m1", "background-color") == "yellow" && Cs280(ua280View, "m1", "color") == "black",
        $"294: mark keeps yellow/black keywords (Chrome rgb(255,255,0)/rgb(0,0,0) -- NCT returns unresolved keywords; got {Cs280(ua280View, "m1", "background-color")}/{Cs280(ua280View, "m1", "color")})");
    Check(Cs280(ua280View, "ab1", "text-decoration") == "dotted underline",
        $"294: abbr[title] computes dotted underline (Chrome 'underline dotted' -- token order differs; got {Cs280(ua280View, "ab1", "text-decoration")})");
    Check(Cs280(ua280View, "nb1", "white-space") == "nowrap",
        $"294: nobr computes nowrap (Chrome nowrap; got {Cs280(ua280View, "nb1", "white-space")})");
    Check(Cs280(ua280View, "hr1", "display") == "block" && Cs280(ua280View, "hr1", "border-top-style") == "inset" && Cs280(ua280View, "hr1", "border-top-width") == "1px",
        $"294: hr base is block/inset/1px (Chrome same; got {Cs280(ua280View, "hr1", "display")}/{Cs280(ua280View, "hr1", "border-top-style")}/{Cs280(ua280View, "hr1", "border-top-width")})");
    Check(Cs280(ua280View, "hr1", "margin-top") == "0.5em" && Cs280(ua280View, "hr1", "color") == "gray",
        $"294: hr margins/colors stay unresolved (Chrome 8px/rgb(128,128,128); got {Cs280(ua280View, "hr1", "margin-top")}/{Cs280(ua280View, "hr1", "color")})");
    Check(Cs280(ua280View, "hr2", "margin-left") == "0" && Cs280(ua280View, "hr2", "margin-right") == "auto",
        $"294: hr[align=left] hint zeroes the left margin (Chrome 0px/0px -- auto unresolvable; got {Cs280(ua280View, "hr2", "margin-left")}/{Cs280(ua280View, "hr2", "margin-right")})");
    Check(Cs280(ua280View, "hr3", "border-top-style") == "solid",
        $"294: hr[color] flips the border solid (Chrome solid; got {Cs280(ua280View, "hr3", "border-top-style")})");
    Check(Cs280(ua280View, "hr4", "height") == "2px" && Cs280(ua280View, "hr4", "border-top-style") == "inset",
        $"294: hr[size=4] keeps inset borders with height size-2 (Chrome 2px/inset; got {Cs280(ua280View, "hr4", "height")}/{Cs280(ua280View, "hr4", "border-top-style")})");
    Check(Cs280(ua280View, "hr5", "border-top-width") == "2px",
        $"294: hr[size=4][color] border is size/2=2px per spec (Chrome 1px -- SPEC WINS, recorded disagreement; got {Cs280(ua280View, "hr5", "border-top-width")})");
    Check(Cs280(ua280View, "se1", "display") == "block" && Cs280(ua280View, "sl1", "display") == "contents",
        $"294: search is block, slot is contents (Chrome same; got {Cs280(ua280View, "se1", "display")}/{Cs280(ua280View, "sl1", "display")})");
    Check(Cs280(ua280View, "dg1", "display") == "none" && Cs280(ua280View, "dg1", "position") == "absolute",
        $"294: closed dialog is display:none with absolute position (Chrome none/absolute; got {Cs280(ua280View, "dg1", "display")}/{Cs280(ua280View, "dg1", "position")})");
    Check(Cs280(ua280View, "dg1", "background-color") == "Canvas",
        $"294: dialog background transcribes Canvas verbatim (Chrome rgb(255,255,255) -- UNRESOLVABLE system color, recorded; got {Cs280(ua280View, "dg1", "background-color")})");
    Check(Cs280(ua280View, "sm1", "display") == "list-item" && Cs280(ua280View, "sm1", "list-style-type") == "disclosure-closed",
        $"294: summary is a closed disclosure marker (Chrome same; got {Cs280(ua280View, "sm1", "display")}/{Cs280(ua280View, "sm1", "list-style-type")})");
    Check(Cs280(ua280View, "mq1", "display") == "inline-block" && Cs280(ua280View, "mq1", "overflow") == "hidden",
        $"294: marquee keeps inline-block/hidden (Chrome same; got {Cs280(ua280View, "mq1", "display")}/{Cs280(ua280View, "mq1", "overflow")})");
    Check(Cs280(ua280View, "mt1", "appearance") == "auto" && Cs280(ua280View, "pr1", "appearance") == "auto",
        $"294: meter/progress transcribe appearance auto (Chrome auto; got {Cs280(ua280View, "mt1", "appearance")}/{Cs280(ua280View, "pr1", "appearance")})");
    Check(Cs280(ua280View, "op1", "display") == "block" && Cs280(ua280View, "og1", "display") == "block",
        $"294: option/optgroup are block (Chrome block; got {Cs280(ua280View, "op1", "display")}/{Cs280(ua280View, "og1", "display")})");
    Check(Cs280(ua280View, "og1", "font-weight") == "bolder",
        $"294: optgroup keeps bolder verbatim (Chrome 700 -- serialization differs; got {Cs280(ua280View, "og1", "font-weight")})");
    Check(Cs280(ua280View, "ta1", "white-space") == "pre-wrap",
        $"294: textarea is pre-wrap (Chrome pre-wrap; got {Cs280(ua280View, "ta1", "white-space")})");
    Check(Cs280(ua280View, "in1", "display") == "inline-block" && Cs280(ua280View, "in1", "overflow") == "clip",
        $"294: text input is inline-block with clipped overflow (Chrome same; got {Cs280(ua280View, "in1", "display")}/{Cs280(ua280View, "in1", "overflow")})");
    Check(Cs280(ua280View, "in1", "text-align") == "",
        $"294: input text-align:initial has no bridged computed value (Chrome start -- bridge gap, recorded; got empty)");
    Check(Cs280(ua280View, "bu1", "display") == "" && Cs280(ua280View, "bu1", "text-align") == "center",
        $"294: button keeps engine-default display (Chrome inline-block -- G-10 button-layout gap; inline-block collapsed child margins in section 162; got empty) but centers text like Chrome (got {Cs280(ua280View, "bu1", "text-align")})");
    Check(Cs280(ua280View, "vi1", "object-fit") == "contain",
        $"294: video is object-fit contain (Chrome contain; got {Cs280(ua280View, "vi1", "object-fit")})");
    Check(Cs280(ua280View, "fr1", "border-top-width") == "2px" && Cs280(ua280View, "fr1", "border-top-style") == "inset",
        $"294: iframe keeps its 2px inset border (Chrome same; got {Cs280(ua280View, "fr1", "border-top-width")}/{Cs280(ua280View, "fr1", "border-top-style")})");
    Check(Cs280(ua280View, "dir1", "direction") == "rtl" && Cs280(ua280View, "tel1", "direction") == "ltr",
        $"294: dir/bidi direction mapping (Chrome same; got {Cs280(ua280View, "dir1", "direction")}/{Cs280(ua280View, "tel1", "direction")})");
    Check(Cs280(ua280View, "bdo1", "unicode-bidi") == "isolate-override" && Cs280(ua280View, "bdi1", "unicode-bidi") == "isolate",
        $"294: bidi isolation mapping (Chrome same; got {Cs280(ua280View, "bdo1", "unicode-bidi")}/{Cs280(ua280View, "bdi1", "unicode-bidi")})");
    Check(Cs280(ua280View, "thc1", "text-align") == "center",
        $"294: th centers against an initial parent (Chrome center; got {Cs280(ua280View, "thc1", "text-align")})");
    Check(Cs280(ua280View, "thc1", "font-weight") == "bold",
        $"294: th stays bold (Chrome 700 -- serialization differs; got {Cs280(ua280View, "thc1", "font-weight")})");
    Check(Cs280(ua280View, "tdc1", "vertical-align") == "middle" && Cs280(ua280View, "tr1", "vertical-align") == "middle" && Cs280(ua280View, "th1", "vertical-align") == "middle",
        $"294: table rows/cells inherit middle (Chrome middle; got {Cs280(ua280View, "tdc1", "vertical-align")}/{Cs280(ua280View, "tr1", "vertical-align")}/{Cs280(ua280View, "th1", "vertical-align")})");
    Check(Cs280(ua280View, "t1", "border-collapse") == "separate" && Cs280(ua280View, "t1", "box-sizing") == "border-box",
        $"294: table box model (Chrome same; got {Cs280(ua280View, "t1", "border-collapse")}/{Cs280(ua280View, "t1", "box-sizing")})");
    Check(Cs280(ua280View, "tdn1", "white-space") == "nowrap",
        $"294: td[nowrap] hint survives the UA inherit rule (Chrome nowrap; got {Cs280(ua280View, "tdn1", "white-space")})");
    Check(Cs280(ua280View, "tda1", "text-align") == "right",
        $"294: td[align=right] hint reads right per spec (Chrome -webkit-right -- SPEC WINS, recorded; got {Cs280(ua280View, "tda1", "text-align")})");
    Check(Cs280(ua280View, "cap1", "text-align") == "center",
        $"294: caption centers per spec (Chrome -webkit-center -- SPEC WINS, recorded; got {Cs280(ua280View, "cap1", "text-align")})");
    Check(Cs280(ua280View, "t2", "margin-left") == "auto" && Cs280(ua280View, "t2", "margin-right") == "auto",
        $"294: table[align=center] hint centers via auto margins (Chrome 362.5px -- auto unresolvable; got {Cs280(ua280View, "t2", "margin-left")}/{Cs280(ua280View, "t2", "margin-right")})");
    Check(Near280(Box280(ua280View, "t2").X, 633) && Near280(Box280(ua280View, "t2").W, 14),
        $"294: the centered table actually centers (NCT box x/w {Box280(ua280View, "t2").X}/{Box280(ua280View, "t2").W}; Chrome centers its wider table too)");
    Check(Cs280(ua280View, "im1", "margin-left") == "7px" && Cs280(ua280View, "im1", "border-top-width") == "3px" && Cs280(ua280View, "im1", "width") == "10px",
        $"294: img hspace/border/width hints (Chrome same; got {Cs280(ua280View, "im1", "margin-left")}/{Cs280(ua280View, "im1", "border-top-width")}/{Cs280(ua280View, "im1", "width")})");
    Check(Cs280(ua280View, "im1", "aspect-ratio") == "auto 10 / 20",
        $"294: img aspect-ratio from dimensions (Chrome 'auto 10 / 20' -- exact; got {Cs280(ua280View, "im1", "aspect-ratio")})");
    Check(Near280(Box280(ua280View, "im1").W, 16) && Near280(Box280(ua280View, "im1").H, 26),
        $"294: the bordered image box is 16x26 (Chrome 16x26; got {Box280(ua280View, "im1").W}/{Box280(ua280View, "im1").H})");
    Check(Cs280(ua280View, "ol1", "list-style-type") == "lower-alpha" && Cs280(ua280View, "ul1", "list-style-type") == "circle",
        $"294: list type hints (Chrome same; got {Cs280(ua280View, "ol1", "list-style-type")}/{Cs280(ua280View, "ul1", "list-style-type")})");
    Check(Cs280(ua280View, "pre1", "white-space") == "pre-wrap",
        $"294: pre[wrap] hint beats the UA pre rule (Chrome pre-wrap; got {Cs280(ua280View, "pre1", "white-space")})");
    Check(Cs280(ua280View, "dal1", "text-align") == "right" && Cs280(ua280View, "ce1", "text-align") == "-webkit-center",
        $"294: div[align=right] reads right (Chrome -webkit-right -- SPEC WINS) and center keeps -webkit-center (Chrome same; got {Cs280(ua280View, "dal1", "text-align")}/{Cs280(ua280View, "ce1", "text-align")})");
    Check(Cs280(ua280View, "bdtest", "margin-top") == "0px" && Cs280(ua280View, "bdtest", "margin-left") == "5px" && Cs280(ua280View, "bdtest", "color") == "red",
        $"294: body margin/text hints (Chrome 0px/5px/rgb(255,0,0) -- color keyword raw; got {Cs280(ua280View, "bdtest", "margin-top")}/{Cs280(ua280View, "bdtest", "margin-left")}/{Cs280(ua280View, "bdtest", "color")})");
    Check(Cs280(ua280View, "sel1", "display") == "",
        $"294: select display has no computed value (Chrome inline-block -- G-17 display-mode gap, recorded; got empty)");
    Check(Near280(Box280(ua280View, "hr1").H, 2),
        $"294: the hr box stands 2px tall (Chrome 2; got {Box280(ua280View, "hr1").H})");
    Check(Cs280(ua280View, "sz1", "contain") == "size" && Cs280(ua280View, "sz1", "contain-intrinsic-size") == "300px 150px",
        $"294: img[sizes=auto] containment (Chrome same; got {Cs280(ua280View, "sz1", "contain")}/{Cs280(ua280View, "sz1", "contain-intrinsic-size")})");
    var pt280Page = """
        <!DOCTYPE html><html><head><meta charset="utf-8"></head>
        <body><pre id="out">x</pre><plaintext id="pt1">x</plaintext></body></html>
        """;
    using var pt280View = await Load280(pt280Page);
    Check(Cs280(pt280View, "pt1", "display") == "block" && Cs280(pt280View, "pt1", "white-space") == "pre" && Cs280(pt280View, "pt1", "font-family") == "monospace",
        $"294: plaintext is block/pre/monospace (Chrome same; got {Cs280(pt280View, "pt1", "display")}/{Cs280(pt280View, "pt1", "white-space")}/{Cs280(pt280View, "pt1", "font-family")})");
    var quirks280Page = """
        <html><head><meta charset="utf-8"></head>
        <body><p id="qp1">first</p><p>second</p><table><tr><td><p id="qp2">cell-first</p><p id="qp3">cell-last</p></td></tr></table></body></html>
        """;
    using var quirks280View = await Load280(quirks280Page);
    Check(Cs280(quirks280View, "qp1", "margin-top") == "1em" && Cs280(quirks280View, "qp1", "margin-bottom") == "1em",
        $"294: quirks computed margins stay 1em like Chrome's 16px (got {Cs280(quirks280View, "qp1", "margin-top")}/{Cs280(quirks280View, "qp1", "margin-bottom")})");
    Check(Cs280(quirks280View, "qp2", "margin-top") == "1em" && Cs280(quirks280View, "qp3", "margin-bottom") == "1em",
        $"294: cell-edge computed margins stay 1em like Chrome's 16px (got {Cs280(quirks280View, "qp2", "margin-top")}/{Cs280(quirks280View, "qp3", "margin-bottom")})");
    Check(Near280(Box280(quirks280View, "qp2").Y, 95),
        $"294: G-09 -- the td-first-child margin quirk is NOT implemented: the paragraph keeps its margin (NCT y 95; Chrome 79; got {Box280(quirks280View, "qp2").Y})");
    var hint280PageA = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        * { text-align: left; background-color: rgb(0,0,255); }
        </style></head>
        <body id="hb1" bgcolor="red"><table><tr><td id="ha1" align="right">x</td></tr></table></body></html>
        """;
    using var hint280ViewA = await Load280(hint280PageA);
    Check(Cs280(hint280ViewA, "ha1", "text-align") == "left",
        $"294: a zero-specificity author rule beats the td[align=right] hint (Chrome left; got {Cs280(hint280ViewA, "ha1", "text-align")})");
    Check(Cs280(hint280ViewA, "hb1", "background-color") == "rgb(0,0,255)",
        $"294: a zero-specificity author rule beats the body[bgcolor] hint (Chrome rgb(0, 0, 255) -- background-color serializes without spaces; got {Cs280(hint280ViewA, "hb1", "background-color")})");
    var hint280PageB = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        :where(td) { text-align: left; }
        </style></head>
        <body><table><tr><td id="hb2" align="right">x</td></tr></table></body></html>
        """;
    using var hint280ViewB = await Load280(hint280PageB);
    Check(Cs280(hint280ViewB, "hb2", "text-align") == "left",
        $"294: :where(td) beats the td[align=right] hint (Chrome left; got {Cs280(hint280ViewB, "hb2", "text-align")})");
    var hint280PageC = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
        td { text-align: left; }
        </style></head>
        <body><table><tr><td id="hc1" align="right">x</td></tr></table></body></html>
        """;
    using var hint280ViewC = await Load280(hint280PageC);
    Check(Cs280(hint280ViewC, "hc1", "text-align") == "left",
        $"294: a td author rule beats the td[align=right] hint (control -- Chrome left; got {Cs280(hint280ViewC, "hc1", "text-align")})");
}
else Console.WriteLine("294: skipped (native engines unavailable)");
    }
}
