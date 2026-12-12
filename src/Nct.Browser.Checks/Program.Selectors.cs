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

/// <summary>Serves the section-51 fixture: two paragraphs whose
/// data-kind values exercise every attribute operator, styled by
/// ~= rules.</summary>
sealed class AttrSelectorFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "p { color: #111111; }"
        + "p[data-kind~=beta] { color: #222222; }"
        + "p[data-kind~=delta] { color: #333333; }"
        + "</style></head><body>"
        + "<p data-kind=\"alpha beta\">one</p>"
        + "<p data-kind=\"alphabet\">two</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Esc252Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
.gridrow { display: flex; flex-wrap: wrap; }
.gcol { height: 30px; }
@media all and (min-width: 64em) {
  .desktop\:grid-col-3 { flex: 0 0 25%; max-width: 25%; }
}
.a\:b { width: 123px; height: 20px; }
.x\3A y { width: 135px; height: 20px; }
#i\:d { width: 111px; height: 20px; }
</style></head><body>
<div class="gridrow" id="gr"><div class="gcol desktop:grid-col-3" id="g1">1</div><div class="gcol desktop:grid-col-3" id="g2">2</div><div class="gcol desktop:grid-col-3" id="g3">3</div><div class="gcol desktop:grid-col-3" id="g4">4</div></div>
<div class="a:b" id="ab">x</div>
<div class="x:y" id="xy">x</div>
<div id="i:d">x</div>
<div class="desktop:grid-col-4" id="ctl">x</div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Sel247Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"></head><body>
<i id="i1" data-x="a,b">zero</i>
<span id="s1" x-data="1">one</span>
<div id="d1">two</div>
<span id="s2" x-init="1">three</span>
<div id="d2" class="hawk-placeholder">four</div>
<a id="a1" class="kiosq-allow-user" href="#">five</a>
<div id="outer"><p id="p1"><b id="b1">six</b></p></div>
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

    // ---- 51. Attribute selector operators (Slashdot task): ~= |= ^=
    internal static async Task Section051()
    {
// ---- 51. Attribute selector operators (Slashdot task): ~= |= ^=
// $= *= and the i flag work in the cascade AND in querySelectorAll
// (one shared engine parser), escapes are honoured, and matching
// reacts to attribute mutation in both surfaces. Slashdot's own
// sheets carry ~20 such rules that were previously skipped whole,
// and a page script died on the same parser error (script 27).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var attrFetch = new AttrSelectorFetcher();
    using var a51View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), attrFetch), attrFetch, networkGrant);
    await a51View.NavigateAsync(new Uri("https://attrsel.test/"));
    a51View.Relayout(400, 300);
    var one51 = a51View.Layout!.Fragments.First(f => f.Text == "one");
    Check(one51.Color == "#222222", $"attr-selectors: the ~= rule wins the cascade for a token match (color {one51.Color})");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind~=beta]').length") == 1, "attr-selectors: querySelectorAll ~= counts token members only");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind^=alp]').length") == 2, "attr-selectors: querySelectorAll ^= matches prefixes");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind$=beta]').length") == 1, "attr-selectors: querySelectorAll $= matches suffixes");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind*=pha]').length") == 2, "attr-selectors: querySelectorAll *= matches substrings");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind|=alpha]').length") == 0, "attr-selectors: querySelectorAll |= needs exact or hyphenated");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind=\"ALPHA BETA\" i]').length") == 1, "attr-selectors: the i flag compares case-insensitively");
    a51View.Evaluate("document.querySelectorAll('p')[1].setAttribute('data-kind', 'alpha-x')");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind|=alpha]').length") == 1, "attr-selectors: |= sees the mutated attribute");
    a51View.Evaluate("document.querySelectorAll('p')[0].setAttribute('data-kind', 'gamma delta')");
    a51View.Relayout(400, 300);
    var one51b = a51View.Layout!.Fragments.First(f => f.Text == "one");
    Check(one51b.Color == "#333333", $"attr-selectors: the cascade restyles after mutation (color {one51b.Color})");
    Console.WriteLine("Browser attribute-selector checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - attribute-selector checks not run");
    }

    // 247: top-level selector lists in the script-facing selector
    internal static async Task Section247()
    {
// 247: top-level selector lists in the script-facing selector
// parse (the Tom's Hardware diagnosis remainders; investigation
// (k) item 5). BrowserSelector.Parse reads ONE complex selector,
// so a comma at the top level -- valid input to querySelector,
// querySelectorAll, matches and closest -- was rejected with
// "Unsupported selector syntax at N", and the page's scripts saw
// the exception: on Tom's, '[x-data],[x-init]' (Alpine's
// bootstrap query, module 25) and 'a.kiosq-allow-user,
// a.kiosq-allow-granted' (script 87) reached the page diagnostics,
// with four more lists thrown-and-caught in dynamic scripts.
// Chrome 158's semantics, measured on these shapes: a list
// matches when ANY member matches; querySelectorAll returns the
// union in DOCUMENT order whatever order the members are written
// in, duplicates removed; querySelector returns the first in
// document order across the whole list; ANY invalid member
// invalidates the whole list (the call throws), as do a trailing
// comma and an empty selector; whitespace around members is
// immaterial; a comma inside a quoted attribute value is not a
// list separator. The cascade's own selector path is separate
// (CssStylesheetParser splits rule preludes itself) and is not
// touched: the list lives in BrowserSelector.ParseList and the
// four DomBindings call sites.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var sel247Fetcher = new Sel247Fetcher();
    using var sel247View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sel247Fetcher), sel247Fetcher, networkGrant);
    await sel247View.NavigateAsync(new Uri("http://sel247.test/"));
    sel247View.Relayout(1280, 800);
    string Q247(string expr) => (string)sel247View.Evaluate($"(()=>{{try{{return String({expr})}}catch(e){{return 'THREW'}}}})()");
    string Ids247(string expr) => Q247($"[].map.call({expr},function(n){{return n.id}}).join(',')");
    var unionA = Ids247("document.querySelectorAll('div, span')");
    var unionB = Ids247("document.querySelectorAll('span, div')");
    Check(unionA == "s1,d1,s2,d2,outer" && unionB == "s1,d1,s2,d2,outer",
        $"247: querySelectorAll returns the union in document order, member order immaterial (got {unionA} / {unionB}, want s1,d1,s2,d2,outer)");
    var firstA = Q247("document.querySelector('div, span').id");
    var firstB = Q247("document.querySelector('span, div').id");
    Check(firstA == "s1" && firstB == "s1",
        $"247: querySelector returns the first in document order across the list (got {firstA}/{firstB}, want s1/s1)");
    var dedup = Q247("document.querySelectorAll('div, div').length");
    Check(dedup == "3",
        $"247: duplicate matches are removed (got {dedup}, want 3)");
    var alpine = Ids247("document.querySelectorAll('[x-data],[x-init]')");
    Check(alpine == "s1,s2",
        $"247: the Alpine bootstrap list matches (got {alpine}, want s1,s2)");
    var kiosq = Ids247("document.querySelectorAll('a.kiosq-allow-user, a.kiosq-allow-granted')");
    Check(kiosq == "a1",
        $"247: the kiosq list matches its present member (got {kiosq}, want a1)");
    var hawk = Ids247("document.querySelectorAll('.hawk-placeholder,.hawk-nest,.hawk-base')");
    Check(hawk == "d2",
        $"247: a three-member class list matches the present member (got {hawk}, want d2)");
    var attrComma = Ids247("document.querySelectorAll('[data-x=\"a,b\"], #s1')");
    Check(attrComma == "i1,s1",
        $"247: a comma inside a quoted attribute value is not a separator (got {attrComma}, want i1,s1)");
    var matchT = Q247("document.getElementById('d1').matches('span, div')");
    var matchF = Q247("document.getElementById('d1').matches('span, a')");
    Check(matchT == "true" && matchF == "false",
        $"247: matches accepts a list (got {matchT}/{matchF}, want true/false)");
    var closestA = Q247("document.getElementById('b1').closest('div, span').id");
    var closestB = Q247("document.getElementById('s2').closest('div, span').id");
    Check(closestA == "outer" && closestB == "s2",
        $"247: closest accepts a list, self first (got {closestA}/{closestB}, want outer/s2)");
    var scoped = Ids247("document.getElementById('outer').querySelectorAll('b, p')");
    Check(scoped == "p1,b1",
        $"247: element-scoped querySelectorAll keeps document order (got {scoped}, want p1,b1)");
    var wsCount = Q247("document.querySelectorAll(' div , span ').length");
    Check(wsCount == "5",
        $"247: whitespace around members is immaterial (got {wsCount}, want 5)");
    var invalidMember = Q247("document.querySelectorAll('div, :bogus')");
    Check(invalidMember == "THREW",
        $"247: an invalid member invalidates the whole list (got {invalidMember}, want THREW)");
    var trailing = Q247("document.querySelectorAll('div,')");
    var empty = Q247("document.querySelectorAll('')");
    Check(trailing == "THREW" && empty == "THREW",
        $"247: a trailing comma and an empty selector throw (got {trailing}/{empty}, want THREW/THREW)");
    var matchInvalid = Q247("document.getElementById('d1').matches('div, :bogus')");
    Check(matchInvalid == "THREW",
        $"247: matches throws on an invalid member too (got {matchInvalid}, want THREW)");
    Console.WriteLine("selector list checks passed");
}
else Console.WriteLine("247: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 252: CSS escapes in selector identifiers (Group B correction
    internal static async Task Section252()
    {
// 252: CSS escapes in selector identifiers (Group B correction
// block, census item R1 -- the USWDS grid system). USWDS names its
// responsive grid classes with colons -- desktop:grid-col-3,
// mobile-lg:grid-col-6, tablet:grid-col-12 -- which a stylesheet
// can only write escaped: .desktop\:grid-col-3. Chrome 158,
// measured on a probe page: the escaped class matches (a flex row
// of four desktop:grid-col-3 items reads 316 wide each at 1280
// under @media all and (min-width: 64em)); a plain escaped class
// (.a\:b) sets its width; the hex form (.x\3A y for class "x:y")
// matches too; an escaped id (#i\:d) matches; a different class
// (desktop:grid-col-4) does not match the -3 rule. NCT's selector
// parser read identifiers as a plain run of identifier characters
// -- attribute values honoured escapes, identifiers did not -- so
// the identifier stopped at the backslash, the compound fell out
// of the parse, and every USWDS breakpoint grid rule failed to
// describe its elements: usa.gov's footer columns and grid rows
// stacked (the R1 USWDS share beside section 251's flex-flow).
// Ident() now honours escapes anywhere in the identifier, which
// covers the stylesheet parse and the script-facing parse alike
// (one parser, section 247).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var esc252Fetcher = new Esc252Fetcher();
    using var esc252View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), esc252Fetcher), esc252Fetcher, networkGrant);
    await esc252View.NavigateAsync(new Uri("http://esc252.test/"));
    esc252View.Relayout(1280, 800);
    double EX252(string id) => double.Parse((string)esc252View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double EW252(string id) => double.Parse((string)esc252View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(EW252("g1") - 316) < 0.6 && Math.Abs(EX252("g2") - EX252("g1") - 316) < 0.6 && Math.Abs(EX252("g4") - EX252("g1") - 948) < 0.6,
        $"252: the USWDS shape -- .desktop\\:grid-col-3 matches under its media gate (g1 w {EW252("g1")}, g2 step {EX252("g2") - EX252("g1")}, g4 step {EX252("g4") - EX252("g1")}, want 316/316/948)");
    Check(Math.Abs(EW252("ab") - 123) < 0.6,
        $"252: a plain escaped class matches (.a\\:b width {EW252("ab")}, want 123)");
    Check(Math.Abs(EW252("xy") - 135) < 0.6,
        $"252: the hex escape form matches (.x\\3A y width {EW252("xy")}, want 135)");
    Check(Math.Abs(EW252("i:d") - 111) < 0.6,
        $"252: an escaped id matches (#i\\:d width {EW252("i:d")}, want 111)");
    Check(Math.Abs(EW252("ctl") - 1264) < 0.6,
        $"252: a different colon class does not match (desktop:grid-col-4 width {EW252("ctl")}, want the full 1264)");
    Check((string)esc252View.Evaluate("document.querySelector('.desktop\\\\:grid-col-3').id") == "g1",
        $"252: the script-facing parse honours the same escape (querySelector read {(string)esc252View.Evaluate("document.querySelector('.desktop\\\\:grid-col-3').id")}, want g1)");
    Console.WriteLine("selector escape checks passed");
}
else Console.WriteLine("252: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }
}
