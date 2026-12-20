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

/// <summary>Serves the section-117 fixture: one box per CSS Color
/// 4/5 form, each a distinct saturated colour.</summary>
/// <summary>Serves the section-118 fixture: a parser-created custom
/// element (upgraded at define), a closed host, and light controls
/// proving document rules still apply to light content.</summary>
/// <summary>Serves the section-137 fixture: a page whose head and
/// body carry four light-tree scripts (two external, two inline --
/// the inline pair also records the readyState sequence), a
/// template holding a fifth script in its content, and a host div
/// for the shadow-leakage check. Non-page fetches return an empty
/// script body.</summary>
sealed class Scripts137Fetcher : PageFetcher
{
    private const string Html = "<html><head>"
        + "<script id=\"s1\" src=\"https://scripts137.test/a.js\"></script>"
        + "<script id=\"s2\">window.__order = [];</script>"
        + "</head><body>"
        + "<div id=\"host\"></div>"
        + "<template id=\"tpl\"><script id=\"tscript\"></script></template>"
        + "<script id=\"s3\" name=\"named3\" src=\"https://scripts137.test/b.js\"></script>"
        + "<script id=\"s4\">window.__rsDuring = document.readyState; document.addEventListener('DOMContentLoaded', function(){ window.__rsDcl = document.readyState; }); window.addEventListener('load', function(){ window.__rsLoad = document.readyState; });</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath == "/"
            ? new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html))
            : new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("")));
}

/// <summary>Serves the section-52 fixture: a host div with two
/// paragraphs and a span sharing classes.</summary>
sealed class LiveCollectionFetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" data-source=\"wire\" data-long-name=\"x\"><p class=\"a\">1</p><p class=\"a b\">2</p><span class=\"a\">3</span></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Simulates a redirect: /start answers with a different
/// final URI, the way a redirect-following fetcher reports it.</summary>
sealed class RedirectStubFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri.AbsolutePath == "/start")
            return Task.FromResult(new FetchedPage(new Uri("https://docurl.test/landing?from=start"), 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:other")));
    }

    // Script-initiated navigation rides the checked transport
    // (section 66): the stub serves it from the same canned web.
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

internal partial class Program
{

    // ---- 52. Live collections (Slashdot task): getElementsByTagName /
    internal static async Task Section052()
    {
// ---- 52. Live collections (Slashdot task): getElementsByTagName /
// getElementsByClassName on document and elements return LIVE
// collections — the same wrapper reflects insertions, removals and
// class changes, with stable identity per (scope, kind, query).
// This is the API whose absence killed Slashdot's all-minified.js
// bundle (script 10) before jQuery was ever assigned.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var collFetch = new LiveCollectionFetcher();
    using var c52View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), collFetch), collFetch, networkGrant);
    await c52View.NavigateAsync(new Uri("https://livecoll.test/"));
    Check((double?)c52View.Evaluate("document.getElementsByTagName('*').length") == 7, "live-collections: tag '*' counts every element");
    Check((double?)c52View.Evaluate("document.getElementsByTagName('p').length") == 2, "live-collections: tag name filters");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('a').length") == 3, "live-collections: class name filters");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('a b').length") == 1, "live-collections: multiple classes must all be present");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('').length") == 0, "live-collections: an empty class query matches nothing");
    Check((double?)c52View.Evaluate("document.getElementById('host').getElementsByTagName('span').length") == 1, "live-collections: element scope searches descendants");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p') === document.getElementsByTagName('p')") == true, "live-collections: wrapper identity is stable");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('div').namedItem('host') === document.getElementById('host')") == true, "live-collections: namedItem resolves by id");
    c52View.Evaluate("window.__c = document.getElementsByClassName('a')");
    c52View.Evaluate("window.__n = document.createElement('p'); __n.setAttribute('class', 'a'); document.getElementById('host').appendChild(__n)");
    Check((double?)c52View.Evaluate("__c.length") == 4, "live-collections: an insertion is visible through the same wrapper");
    Check((bool?)c52View.Evaluate("__c[3] === __n") == true, "live-collections: indexed access returns the inserted node");
    Check((bool?)c52View.Evaluate("__c.item(99) === null") == true, "live-collections: item() out of range is null");
    c52View.Evaluate("__n.setAttribute('class', 'x')");
    Check((double?)c52View.Evaluate("__c.length") == 3, "live-collections: a class change is visible through the same wrapper");
    // The core Node surface the bundle chain hit next: nodeType,
    // child/sibling navigation, parentNode, dataset.
    Check((double?)c52View.Evaluate("document.nodeType") == 9, "node-surface: document nodeType is 9");
    Check((double?)c52View.Evaluate("document.getElementById('host').nodeType") == 1, "node-surface: element nodeType is 1");
    Check((double?)c52View.Evaluate("document.getElementById('host').firstChild.firstChild.nodeType") == 3, "node-surface: text nodeType is 3");
    Check((bool?)c52View.Evaluate("document.getElementById('host').firstChild === document.getElementsByTagName('p')[0]") == true, "node-surface: firstChild is the first element child here");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[0].nextSibling === document.getElementsByTagName('p')[1]") == true, "node-surface: nextSibling walks children");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[1].previousSibling === document.getElementsByTagName('p')[0]") == true, "node-surface: previousSibling walks back");
    Check((bool?)c52View.Evaluate("document.getElementById('host').lastChild === __n") == true, "node-surface: lastChild is the appended node");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[0].parentNode === document.getElementById('host')") == true, "node-surface: parentNode reaches the host");
    Check((bool?)c52View.Evaluate("document.documentElement.parentNode === document") == true, "node-surface: the root element's parentNode is the document");
    Check((double?)c52View.Evaluate("document.getElementById('host').childNodes.length") == 4, "node-surface: childNodes counts all child kinds (incl. the appended node)");
    Check((string?)c52View.Evaluate("document.getElementById('host').dataset.source") == "wire", "node-surface: dataset reads data-* attributes");
    Check((string?)c52View.Evaluate("document.getElementById('host').dataset.longName") == "x", "node-surface: dataset maps kebab-case to camelCase");
    c52View.Evaluate("document.getElementById('host').dataset.newKey = 'v'");
    Check((string?)c52View.Evaluate("document.getElementById('host').getAttribute('data-new-key')") == "v", "node-surface: dataset writes become attributes");
    c52View.Evaluate("delete document.getElementById('host').dataset.source");
    Check((bool?)c52View.Evaluate("document.getElementById('host').getAttribute('data-source') === null") == true, "node-surface: dataset delete removes the attribute");
    Check((double?)c52View.Evaluate("document.getElementById('host').cloneNode(false).childNodes.length") == 0, "node-surface: a shallow clone has no children");
    Check((bool?)c52View.Evaluate("document.getElementById('host').cloneNode(false).getAttribute('id') === 'host'") == true, "node-surface: a shallow clone copies attributes");
    Check((double?)c52View.Evaluate("document.getElementById('host').cloneNode(true).childNodes.length") == 4, "node-surface: a deep clone copies the subtree");
    Check((bool?)c52View.Evaluate("document.getElementById('host').cloneNode(true).parentNode === null") == true, "node-surface: a clone is detached");
    c52View.Evaluate("window.__clone = document.getElementById('host').cloneNode(true); __clone.setAttribute('id', 'clone')");
    Check((bool?)c52View.Evaluate("document.getElementById('host') !== null && __clone.getAttribute('id') === 'clone'") == true, "node-surface: mutating a clone leaves the original alone");
    c52View.Evaluate("window.__frag = document.createDocumentFragment(); window.__fp = document.createElement('em'); __frag.appendChild(__fp); __frag.appendChild(document.createElement('em'))");
    Check((double?)c52View.Evaluate("__frag.nodeType") == 11, "node-surface: a fragment's nodeType is 11");
    Check((double?)c52View.Evaluate("__frag.childNodes.length") == 2, "node-surface: a fragment holds children before insertion");
    c52View.Evaluate("window.__hostCount = document.getElementById('host').childNodes.length; document.getElementById('host').appendChild(__frag)");
    Check((bool?)c52View.Evaluate("__frag.childNodes.length === 0 && document.getElementById('host').childNodes.length === __hostCount + 2") == true, "node-surface: inserting a fragment splices its children and empties it");
    c52View.Evaluate("window.__marker = document.createElement('b'); document.getElementById('host').insertBefore(__marker, document.getElementById('host').firstChild)");
    Check((bool?)c52View.Evaluate("document.getElementById('host').firstChild === __marker") == true, "node-surface: insertBefore places the node at the reference");
    c52View.Evaluate("document.getElementById('host').removeChild(__marker)");
    Check((bool?)c52View.Evaluate("__marker.parentNode === null") == true, "node-surface: removeChild detaches the node");
    Console.WriteLine("Browser live-collection checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - live-collection checks not run");
    }

    // ---- 53. document.URL / document.location (Slashdot task): the
    internal static async Task Section053()
    {
// ---- 53. document.URL / document.location (Slashdot task): the
// document reads the same navigation bridge as window.location —
// the final URL after redirects, refreshed on page replacement,
// one shared Location object. Slashdot scripts 4/22/24/25 died on
// document.URL.indexOf; script 29 on document.location.href.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var u53View = new BrowserPageView(new BrowserSession(new FakeParser(), new RedirectStubFetcher()), pageCapabilities: networkGrant);
    await u53View.NavigateAsync(new Uri("https://docurl.test/start"));
    Check(u53View.CurrentUri?.ToString() == "https://docurl.test/landing?from=start", "document-url: the stub redirect lands on the final URL");
    Check(u53View.Evaluate("document.URL") as string == "https://docurl.test/landing?from=start", "document-url: document.URL reads the final (post-redirect) URL");
    Check((double?)u53View.Evaluate("document.URL.indexOf('landing')") == 20, "document-url: the Slashdot script-4 pattern (document.URL.indexOf) works");
    Check(u53View.Evaluate("document.location.href") as string == "https://docurl.test/landing?from=start", "document-url: document.location.href agrees");
    Check((bool?)u53View.Evaluate("document.location === location") == true, "document-url: document.location is the window's Location object");
    Check(u53View.Evaluate("document.location.pathname + document.location.search") as string == "/landing?from=start", "document-url: document.location parts come from the final URL");
    await u53View.NavigateAsync(new Uri("https://docurl.test/other"));
    Check(u53View.Evaluate("document.URL") as string == "https://docurl.test/other", "document-url: page replacement refreshes document.URL");
    u53View.Evaluate("document.location.assign('https://docurl.test/start')");
    for (int i = 0; i < 40 && u53View.CurrentUri?.ToString() != "https://docurl.test/landing?from=start"; i++) await Task.Delay(10);
    Check(u53View.CurrentUri?.ToString() == "https://docurl.test/landing?from=start", "document-url: document.location.assign navigates (through the redirect)");
    Console.WriteLine("Browser document-url checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - document-url checks not run");
    }

    // ---- 137. document.scripts + lifecycle surface (YouTube parity
    internal static async Task Section137()
    {
// ---- 137. document.scripts + lifecycle surface (YouTube parity
// programme, A3.1): document.scripts is a live HTMLCollection of
// the document's script elements in tree order -- the surface the
// base build's module loader scans (Array.from(document.scripts))
// to locate its late chunks, whose absence was the base build's
// proven first blocker. The checks pin: tree order, the exact
// Array.from locator pattern, stable identity, indexed / item /
// namedItem access, insertion and removal liveness, no shadow-tree
// or template-content leakage (and appearance once stamped into
// the light tree), and wrapper identity with the other DOM APIs.
// The lifecycle companions are recorded as unindicted
// completeness, not blocker fixes: readyState transitions
// loading -> interactive (at DOMContentLoaded) -> complete (at
// load), visibilityState, hasFocus.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var scripts137Fetch = new Scripts137Fetcher();
    using var view137 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), scripts137Fetch), scripts137Fetch, networkGrant);
    await view137.NavigateAsync(new Uri("https://scripts137.test/"));
    await view137.RunScriptsAsync();
    string S137(string s) => view137.Evaluate(s) as string ?? "";
    bool B137(string s) => S137(s) == "yes";
    Check(B137("typeof document.scripts === 'object' && document.scripts !== null ? 'yes' : 'no'"),
        "137: document.scripts exists and is an object");
    Check(B137("document.scripts.length === 4 ? 'yes' : 'no'"),
        "137: the collection counts the document's four light-tree scripts (the template-content script is not counted)");
    Check(B137("Array.from(document.scripts).map(function (s) { return s.id; }).join(',') === 's1,s2,s3,s4' ? 'yes' : 'no'"),
        "137: Array.from(document.scripts) yields the script elements in tree order (the base build's locator pattern, no throw)");
    Check(B137("(function(){ var hits = Array.from(document.scripts).filter(function (s) { return (s.getAttribute('src') || '').indexOf('/b.js') >= 0; }); window.__gate137 = hits.length === 1 && hits[0] === document.getElementById('s3'); return window.__gate137 ? 'yes' : 'no'; })()"),
        "137: the locator selects the intended script by its src and the gate proceeds");
    Check(B137("document.scripts === document.scripts && (document.scripts instanceof HTMLCollection) ? 'yes' : 'no'"),
        "137: the collection object is stable across reads and is an HTMLCollection");
    Check(B137("document.scripts[0] === document.getElementById('s1') && document.scripts[2] === document.querySelector('#s3') ? 'yes' : 'no'"),
        "137: collection entries are the same wrappers the other DOM APIs hand out");
    Check(B137("document.scripts.item(0).id === 's1' && document.scripts.item(99) === null && document.scripts.namedItem('named3').id === 's3' && document.scripts.namedItem('s2').id === 's2' && document.scripts.namedItem('nope') === null ? 'yes' : 'no'"),
        "137: item() and namedItem() (by name and by id) resolve; misses read null");
    Check(B137("(function(){ var s = document.createElement('script'); s.id = 's5'; document.body.appendChild(s); var grew = document.scripts.length === 5 && document.scripts[4] === s; var h = document.createElement('script'); h.id = 's0'; document.head.insertBefore(h, document.getElementById('s1')); var ordered = document.scripts.length === 6 && document.scripts[0] === h; document.body.removeChild(s); document.head.removeChild(h); var shrank = document.scripts.length === 4 && document.scripts[0].id === 's1'; return (grew && ordered && shrank) ? 'yes' : 'no'; })()"),
        "137: insertion and removal are live, and order follows the tree (head insertion lands first)");
    Check(B137("(function(){ var host = document.getElementById('host'); var root = host.attachShadow({ mode: 'open' }); var ss = document.createElement('script'); root.appendChild(ss); var noShadow = document.scripts.length === 4; document.body.appendChild(document.getElementById('tpl').content); var stamped = document.scripts.length === 5 && Array.from(document.scripts).some(function (s) { return s.id === 'tscript'; }); return (noShadow && stamped) ? 'yes' : 'no'; })()"),
        "137: shadow-tree scripts never leak in; template-content scripts appear only once stamped into the light tree");
    Check(B137("window.__rsDuring === 'loading' && window.__rsDcl === 'interactive' && window.__rsLoad === 'complete' && document.readyState === 'complete' ? 'yes' : 'no'"),
        "137: readyState reads loading during script execution, interactive inside DOMContentLoaded, complete inside load and after");
    Check(B137("document.visibilityState === 'visible' && typeof document.hasFocus === 'function' && document.hasFocus() === true ? 'yes' : 'no'"),
        "137: visibilityState reads 'visible' and hasFocus() reports true (unindicted completeness)");
    Check(B137("(function(){ var before = document.scripts.length; var d = document.implementation.createHTMLDocument('t'); var empty = d.scripts.length === 0 && d.readyState === 'complete'; var sc = d.createElement('script'); d.body.appendChild(sc); var live = d.scripts.length === 1 && d.scripts[0] === sc; return (empty && live && document.scripts.length === before) ? 'yes' : 'no'; })()"),
        "137: a detached document has its own live scripts collection and a complete readyState; the page's collection is unaffected");
    Console.WriteLine("Browser document-scripts checks passed");
}
else Console.WriteLine("137: skipped (no Lexbor/JSC)");
    }

    // ---- 159. document.all (construction-state residuals tranche).
    internal static async Task Section159()
    {
// ---- 159. document.all (construction-state residuals tranche).
// document.all read undefined -- the HTMLAllCollection did not
// exist. The absence is load-bearing through the undetectable
// idiom `value === document.all`: with document.all itself
// undefined, `undefined === document.all` is true, and kevlar's
// resin DOM-value sanitizer -- whose guard is `if (!value &&
// value !== document.all) return value` -- took its sanitize
// branch for genuinely-undefined binding values and substituted
// its innocuous string ("zClosurez", a raw string in NCT because
// Trusted Types is absent) into them. Polymer's
// _setUnmanagedPropertyToNode assigned that string to the
// mini-guide entry icons' boolean hidden property
// (hidden <- data.thumbnail, undefined for icon entries):
// truthy -> attribute -> display:none, the -30 mini-guide
// geometry residual. Chrome passes the value through untouched
// because its document.all is an object. The checks pin the
// collection surface and the guard semantics; the spec's
// [[IsHTMLDDA]] falsiness of the real object (typeof
// "undefined", loosely null) is NOT pinned -- it needs a native
// undetectable factory and is recorded as the residual.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server159 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok159"));
    server159.SetRoot("""
        <html><head><title>159</title></head><body>
        <div id="a159"><span id="b159" name="named159">x</span></div>
        <form name="form159"><input id="c159" name="field159"></form>
        </body></html>
        """);
    var fetcher159 = new PageFetcher();
    using var view159 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher159), fetcher159, networkGrant);
    await view159.NavigateAsync(new Uri($"http://127.0.0.1:{server159.Port}/"));
    await view159.RunScriptsAsync();
    string S159(string s) => view159.Evaluate(s) as string ?? "";
    bool B159(string s) => S159(s) == "yes";
    Check(B159("typeof document.all === 'object' && document.all !== null ? 'yes' : 'no'"),
        "159: document.all exists and is an object (pre-fix: undefined)");
    Check(B159("document.all === document.all ? 'yes' : 'no'"),
        "159: the collection object is stable across reads");
    Check(B159("document.all instanceof HTMLAllCollection && document.all instanceof HTMLCollection ? 'yes' : 'no'"),
        "159: document.all is an HTMLAllCollection (and, by inheritance, an HTMLCollection)");
    Check(B159("Object.prototype.toString.call(document.all) === '[object HTMLAllCollection]' ? 'yes' : 'no'"),
        "159: the collection's @@toStringTag is HTMLAllCollection");
    Check(B159("document.all.length === 8 && document.all[0] === document.documentElement && document.all[3] === document.body ? 'yes' : 'no'"),
        "159: the collection holds every element in tree order (html, head, title, body, div, span, form, input)");
    Check(B159("document.all.item(0) === document.documentElement && document.all.item(99) === null && document.all.namedItem('b159') === document.getElementById('b159') && document.all.namedItem('field159') === document.getElementById('c159') && document.all.namedItem('nope') === null ? 'yes' : 'no'"),
        "159: item() and namedItem() (by id and by name) resolve; misses read null");
    Check(B159("document.all.b159 === document.getElementById('b159') && document.all.form159 === document.querySelector('form') && document.all.named159 === document.getElementById('b159') ? 'yes' : 'no'"),
        "159: the named getter resolves members by id and by name as properties of the collection");
    Check(B159("(function(){ var d = document.createElement('div'); d.id = 'late159'; document.body.appendChild(d); var grew = document.all.length === 9 && document.all.namedItem('late159') === d && document.all[8] === d; document.body.removeChild(d); var shrank = document.all.length === 8 && document.all.namedItem('late159') === null; return (grew && shrank) ? 'yes' : 'no'; })()"),
        "159: insertion and removal are live");
    Check(B159("Array.from(document.all).length === 8 && Array.from(document.all)[0] === document.documentElement ? 'yes' : 'no'"),
        "159: the collection is iterable in tree order");
    Check(B159("(function(){ function guard(d) { return (!d && d !== document.all) ? d : 'SANITIZED'; } return (guard(undefined) === undefined && guard(null) === null && guard('') === '' && guard(0) === 0 && guard('x') === 'SANITIZED') ? 'yes' : 'no'; })()"),
        "159: the resin guard idiom passes falsy values through untouched (pre-fix, undefined took the sanitize branch because undefined === document.all)");
    Check(B159("(function(){ var el = document.getElementById('b159'); var v = undefined; if (!v && v !== document.all) { el.hidden = v; } return (el.hidden === false && !el.hasAttribute('hidden')) ? 'yes' : 'no'; })()"),
        "159: an undefined value flowing through the guard never lands on a boolean reflected property (the mini-guide icon flow)");
    Check(B159("(function(){ var d = document.implementation.createHTMLDocument('t'); var base = d.all.length === 4 && d.all[0] === d.documentElement; var el = d.createElement('div'); el.id = 'dd159'; d.body.appendChild(el); var live = d.all.length === 5 && d.all.namedItem('dd159') === el; return (base && live) ? 'yes' : 'no'; })()"),
        "159: a detached document has its own live all collection, html element included (html, head, title, body)");

    Console.WriteLine("document.all checks passed");
}
else Console.WriteLine("159: skipped (no Lexbor/JSC)");
    }

    // ---- 376. document named-getter surface (G5 tranche) ----
    // document.getElementsByName was absent (a TypeError on every
    // lane subtest) and document.images / document.forms did not
    // exist; HTMLCollections additionally had no named surface at
    // all (getOwnPropertyNames was empty, for-in yielded only the
    // prototype constructor). One mechanism now serves them all:
    // live tree-order matching by id/name over HTML-namespace
    // elements only, empties excluded; supported names are mirrored
    // into storage as non-enumerable readonly configurables (so
    // getOwnPropertyNames lists them while for-in skips them),
    // while reads always resolve live. Parked, with reasons in the
    // G5 report: Object.defineProperty over an existing supported
    // name silently keeps the live value instead of throwing (the
    // C API exposes no define hook); strict delete of a supported
    // name silently keeps instead of throwing (this engine never
    // throws on deleteProperty-false and the callback gets no
    // strictness signal); and a defineProperty-created expando
    // shadowed by a later-appearing same-named element converges
    // to the element instead of keeping the user value (defines
    // are invisible to native code, so the reconciler cannot tell
    // user-owned from unseen).
    internal static async Task Section376()
    {
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server376 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok376"));
    server376.SetRoot("""
        <html><head><title>376</title></head><body>
        <form id="form1" name="form1"></form>
        <form id="form2" name="form2"></form>
        <form></form>
        <img><img id="x"><img name="y"><img id="z1" name="z2"><img id="a"><img id="a"><img name="b"><img name="b"><img id=""><img name="">
        <section name="s376">one</section>
        <p name="shared376">t</p><math name="shared376"><mi>t</mi></math>
        <span id="sp1" name="nm1">a</span><span id="sp2">b</span>
        </body></html>
        """);
    var fetcher376 = new PageFetcher();
    using var view376 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher376), fetcher376, networkGrant);
    await view376.NavigateAsync(new Uri($"http://127.0.0.1:{server376.Port}/"));
    await view376.RunScriptsAsync();
    string S376(string s) => view376.Evaluate(s) as string ?? "";
    bool B376(string s) => S376(s) == "yes";
    Check(B376("typeof document.getElementsByName === 'function' && document.getElementsByName('s376') instanceof NodeList && !(document.getElementsByName('s376') instanceof HTMLCollection) && Object.prototype.toString.call(document.getElementsByName('s376')) === '[object NodeList]' ? 'yes' : 'no'"),
        "376: getElementsByName exists and returns a live NodeList (origin: interface lane)");
    Check(B376("(function(){ var a = document.getElementsByName('s376'); var same = document.getElementsByName('s376') === a; var n0 = a.length; var d = document.createElement('section'); d.setAttribute('name', 's376'); document.body.appendChild(d); var grew = a.length === n0 + 1 && a[n0] === d; document.body.removeChild(d); return (same && grew && a.length === n0) ? 'yes' : 'no'; })()"),
        "376: the NodeList is stable and live across insertion and removal (origin: liveness lane)");
    Check(B376("document.getElementsByName('S376').length === 0 && document.getElementsByName('s376')[0].textContent === 'one' && document.getElementsByName('null').length === 0 && document.getElementsByName(null).length === 0 && document.getElementsByName(undefined).length === 0 ? 'yes' : 'no'"),
        "376: matching is case-sensitive on the name attribute only, null/undefined stringify (origin: case/id/null-undef lanes)");
    Check(B376("document.getElementsByName('shared376').length === 1 && document.getElementsByTagName('math').length === 1 ? 'yes' : 'no'"),
        "376: foreign-namespace elements never match by name but stay indexed by tag (origin: namespace lane)");
    Check(B376("(function(){ var c = document.images; return (c.length === 10 && c.x.id === 'x' && c.namedItem('y') === c[2] && c.z2 === c[3] && c.a === c[4] && c.b === c[6] && c.c === undefined && c.namedItem('') === null && !('' in c) && !('f' in c)) ? 'yes' : 'no'; })()"),
        "376: images is an HTMLCollection with id/name named access, first-in-tree duplicates, empty/unknown excluded (origin: images lane)");
    Check(B376("(function(){ var c = document.images; var ok = c instanceof HTMLCollection; var n0 = c.length; var i = document.createElement('img'); document.body.appendChild(i); var grew = c.length === n0 + 1; document.body.removeChild(i); return (ok && grew && c.length === n0) ? 'yes' : 'no'; })()"),
        "376: images is a live HTMLCollection (origin: images lane)");
    Check(B376("(function(){ var f = document.forms; return (f.length === 3 && f[0].id === 'form1' && f.form1 === f[0] && f.item(0) === f[0] && f.item('form1') === f[0] && f.namedItem('form2') === f[1] && f.namedItem('') === null && !('' in f) && ('form1' in f) && !('zz' in f)) ? 'yes' : 'no'; })()"),
        "376: forms basics incl. string item() and empty-name exclusion (origin: forms lane)");
    Check(S376("(function(){ var r = []; for (var p in document.forms) r.push(p); return r.join(','); })()") == "0,1,2,item,namedItem,length",
        "376: for-in yields indices plus the interface members, never the named properties (origin: forms lane)");
    Check(S376("Object.getOwnPropertyNames(document.forms).join(',')") == "0,1,2,form1,form2",
        "376: getOwnPropertyNames yields indices plus the supported names (origin: forms lane)");
    Check(B376("(function(){ var els = document.getElementsByTagName('span'); var names = Object.getOwnPropertyNames(els).join(','); var d = Object.getOwnPropertyDescriptor(els, 'nm1'); var descOk = d.value === document.getElementById('sp1') && d.enumerable === false && d.configurable === true && d.writable === false; return (names === '0,1,sp1,nm1,sp2' && descOk) ? 'yes' : 'no'; })()"),
        "376: tag collections list indices plus id/name members with legacy named-property descriptors (origin: supported-property-names lane)");
    Check(B376("(function(){ var els = document.getElementsByTagName('span'); els.extra376 = 'v'; var listed = Object.getOwnPropertyNames(els).join(','); var kept = els.extra376; els.nm1 = 5; var still = els.nm1 === document.getElementById('sp1'); var strictThrow = (function(){ 'use strict'; try { els.nm1 = 5; return 'no'; } catch (e) { return e.name; } })(); delete els.nm1; var keptAfterDelete = els.nm1 === document.getElementById('sp1'); return (listed === '0,1,sp1,nm1,sp2,extra376' && kept === 'v' && still && strictThrow === 'TypeError' && keptAfterDelete) ? 'yes' : 'no'; })()"),
        "376: expandos stick, named assignment keeps (sloppy silent, strict TypeError), named delete keeps the value (origin: supported-property-names lane; strict-delete throw parked: this engine never throws on deleteProperty-false)");
    Check(B376("(function(){ var els = document.getElementsByTagName('span'); els['late376'] = 5; var d = document.createElement('span'); d.id = 'late376'; document.body.appendChild(d); var shadow = els['late376']; var item = els.namedItem('late376'); delete els['late376']; var revealed = els['late376']; document.body.removeChild(d); return (shadow === 5 && item === d && revealed === d) ? 'yes' : 'no'; })()"),
        "376: an expando shadows a later-appearing named property until delete reveals it (origin: supported-property-names lane)");
    view376.Dispose();
    Console.WriteLine("document named surface checks passed");
}
else Console.WriteLine("376: skipped (no Lexbor/JSC)");
    }

    // 378: G6 residual surface (aria-element-reflection,
    // form-owner fragment origins). Content-attribute sets
    // clear the explicit element reference; control.form
    // reads the attribute-aware owner or null, including
    // through fragment parses.
    internal static async Task Section378()
    {
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server378 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok378"));
    server378.SetRoot("""
        <html><head><title>378</title></head><body>
        <div id="errHost"><span id="errTarget">x</span></div>
        <div id="descHost" aria-describedby="descTarget"><div id="descTarget">y</div></div>
        <form id="ownForm"><input id="ownInput" name="n" value="v"></form>
        <input id="loneInput">
        </body></html>
        """);
    var fetcher378 = new PageFetcher();
    using var view378 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher378), fetcher378, networkGrant);
    await view378.NavigateAsync(new Uri($"http://127.0.0.1:{server378.Port}/"));
    await view378.RunScriptsAsync();
    string S378(string s) => view378.Evaluate(s) as string ?? "";
    bool B378(string s) => S378(s) == "yes";
    Check(B378("(function(){ var h = document.getElementById('errHost'); var t = document.getElementById('errTarget'); h.ariaErrorMessageElements = [t]; var a = h.ariaErrorMessageElements.length; h.setAttribute('aria-errormessage', 'errTarget'); var b = h.ariaErrorMessageElements; return a === 1 && b.length === 1 && b[0] === t ? 'yes' : 'no'; })()"),
        "378: setting the content attribute clears the explicit array reference and resolves from content (aria-element-reflection origin)");
    Check(B378("(function(){ var h = document.getElementById('errHost'); var t = document.getElementById('errTarget'); h.ariaErrorMessageElements = []; h.setAttribute('aria-errormessage', 'errTarget'); var b = h.ariaErrorMessageElements; h.removeAttribute('aria-errormessage'); return b.length === 1 && b[0] === t && h.ariaErrorMessageElements === null ? 'yes' : 'no'; })()"),
        "378: an emptied explicit slot still yields to a later content set, and removal reads null");
    Check(B378("(function(){ var h = document.getElementById('descHost'); var t = document.getElementById('descTarget'); h.ariaDescribedByElements = []; h.setAttribute('aria-describedby', 'descTarget'); var b = h.ariaDescribedByElements; return b.length === 1 && b[0] === t ? 'yes' : 'no'; })()"),
        "378: the content-wins rule holds for the describedby array (aria-element-reflection origin)");
    Check(B378("(function(){ var lone = document.getElementById('loneInput'); var own = document.getElementById('ownInput'); var form = document.getElementById('ownForm'); var fresh = document.createElement('input'); return lone.form === null && fresh.form === null && own.form === form ? 'yes' : 'no'; })()"),
        "378: control.form reads null unassociated and the ancestor form when nested (form-owner fragment origin)");
    Check(B378("(function(){ var form = document.getElementById('ownForm'); var i = document.createElement('input'); i.setAttribute('form', 'ownForm'); document.body.appendChild(i); var hit = i.form === form; i.setAttribute('form', 'missing378'); var miss = i.form === null; i.remove(); return hit && miss ? 'yes' : 'no'; })()"),
        "378: control.form honors a resolving form= attribute and nulls on an unresolvable one");
    Check(B378("(function(){ var div = document.createElement('div'); div.innerHTML = '<div><form></div><input type=text></form>'; var inp = div.querySelector('input'); return inp !== null && inp.closest('form') === null && inp.form === null ? 'yes' : 'no'; })()"),
        "378: a fragment parse leaves the misnested control ownerless and form reads null (fragment-parse-form-owner origin)");
    Check(B378("(function(){ var host = document.createElement('div'); host.id = 'host378'; document.body.appendChild(host); host.innerHTML = '<div><form></form></div><input type=text>'; var inp = host.querySelector('input'); var ok = inp !== null && inp.closest('form') === null && inp.form === null; host.remove(); return ok ? 'yes' : 'no'; })()"),
        "378: the connected-context fragment parse likewise associates nothing (fragment-parse-form-owner origin)");
    view378.Dispose();
    Console.WriteLine("g6 residual surface checks passed");
}
else Console.WriteLine("378: skipped (no Lexbor/JSC)");
    }
}
