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

/// <summary>Serves fixed bytes as the section-288 reflection page, so
/// the section's URL-resolution pins run against a real document
/// base (https://refl.test/dir/page.html).</summary>
sealed class ReflStubFetcher(byte[] body) : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", body));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Section 91's fetcher: a headed page for the live-site
/// API surface checks.</summary>
sealed class LiveFixFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><title>live</title></head><body>
        <div id="x"><span id="y">text</span></div>
        <p id="z">para</p>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-138 constructor-visibility page:
/// a pre-existing element to upgrade, a pre-existing element
/// whose constructor will throw, a template holding an inert
/// custom element, and a host div.</summary>
/// <summary>Serves the section-139 fixture: a host div with mixed
/// content (element, text, element), a sibling, a text input and
/// a shadow host.</summary>
sealed class Mig139Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"><p id=\"p1\">one</p>mid<span id=\"s1\">two</span></div>"
        + "<div id=\"sib\"></div>"
        + "<input id=\"inp\" type=\"text\">"
        + "<div id=\"shadowhost\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-141 fixture: a parsed custom
/// element whose light DOM carries the Polymer template shape (a
/// template child holding a nested template is="dom-if"), and a
/// plain attributed div for the direct map surface.</summary>
sealed class Iter142Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" class=\"a b c\"><i>1</i><i>2</i><i>3</i></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Iter143Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"><i>1</i><i>2</i><i>3</i></div>"
        + "<div id=\"attrs\" class=\"k\" data-x=\"1\" title=\"t\"></div>"
        + "<script>var one = 1;</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-140 fixture: pre-existing elements
/// for the establishment-failure and return-identity upgrades, and
/// a host div.</summary>
sealed class CE140Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-freeze id=\"fz\"></x-freeze>"
        + "<x-ret id=\"xr\"></x-ret>"
        + "<x-legfrz id=\"lfz\"></x-legfrz>"
        + "<div id=\"host140\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class CE138Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-pre id=\"pre\"></x-pre>"
        + "<x-throw id=\"th\"></x-throw>"
        + "<template id=\"tpl\"><x-inert id=\"inert1\"></x-inert></template>"
        + "<div id=\"host\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }
}

sealed class GC144Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" class=\"a b\" title=\"t\">x</div>"
        + "<script>var one = 1;</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // 91: live-site API gaps closed against the December 2026 captures
    internal static async Task Section091()
    {
// 91: live-site API gaps closed against the December 2026 captures
// (Tom's Hardware and Slashdot at browser cd1803a): the NodeList
// global, CharacterData and its Text/Comment constructors,
// document.head, window.dispatchEvent and window.frames, and
// Function.prototype on host functions (crypto.randomUUID.bind).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var liveFetcher = new LiveFixFetcher();
    var liveView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), liveFetcher), liveFetcher, pageCapabilities: networkGrant);
    await liveView.NavigateAsync(new Uri("https://live.test/"));
    string LEv(string script) => liveView.Evaluate(script) as string ?? "";
    bool LB(string script) => LEv($"({script}) ? 'yes' : 'no'") == "yes";
    string LProbe(string script)
    {
        try { liveView.Evaluate(script); return "ok"; }
        catch (JavaScriptException ex) { return "ERR:" + (ex.Message.Contains("IndexSizeError") ? "IndexSizeError" : ex.Message); }
    }

    Check(LB("typeof NodeList === 'function'"), "91: the NodeList global exists");
    Check(LB("document.querySelectorAll('div') instanceof NodeList"), "91: querySelectorAll returns a NodeList");
    Check(LB("document.querySelectorAll('div').item(0) === document.querySelectorAll('div')[0]"), "91: NodeList item(0) is the first element");
    Check(LB("document.querySelectorAll('div').item(99) === null"), "91: NodeList item() out of range is null");
    Check(LB("typeof document.querySelectorAll('div').forEach === 'function'"), "91: NodeList forEach is available");
    Check(LB("document.body.childNodes instanceof NodeList && document.body.childNodes.item(0) === document.body.childNodes[0]"), "91: childNodes is a NodeList with item()");
    Check(LB("document.getElementsByTagName('div') instanceof HTMLCollection"), "91: getElementsByTagName returns an HTMLCollection");
    Check(LB("document.getElementsByTagName('div').item(0) === document.querySelector('div')"), "91: HTMLCollection item(0) matches");

    Check(LB("typeof CharacterData === 'function' && typeof Text === 'function' && typeof Comment === 'function'"), "91: CharacterData, Text and Comment globals exist");
    liveView.Evaluate("window.__t = document.createTextNode('hello');");
    Check(LB("window.__t instanceof CharacterData && window.__t instanceof Text"), "91: a text node is CharacterData and Text");
    Check(LEv("window.__t.data") == "hello" && LEv("window.__t.nodeValue") == "hello" && LEv("window.__t.nodeName") == "#text", "91: data, nodeValue and nodeName read the text");
    Check(LB("window.__t.length === 5"), "91: CharacterData length");
    Check(LEv("window.__t.substringData(1, 3)") == "ell", "91: substringData");
    liveView.Evaluate("window.__t.appendData('!'); window.__t.insertData(0, '>'); window.__t.deleteData(0, 1); window.__t.replaceData(5, 1, '?');");
    Check(LEv("window.__t.data") == "hello?", "91: appendData/insertData/deleteData/replaceData compose");
    liveView.Evaluate("window.__t2 = window.__t.splitText(2); document.body.appendChild(window.__t);");
    Check(LEv("window.__t.data + '|' + window.__t2.data") == "he|llo?", "91: splitText splits and returns the new node");
    Check(LB("new Text('made').data === 'made' && new Text('made') instanceof Text"), "91: the Text constructor builds a text node");
    Check(LB("new Comment('note') instanceof CharacterData && new Comment('note').data === 'note'"), "91: the Comment constructor builds a comment node");
    Check(LB("document.querySelector('div').nodeValue === null && document.querySelector('div').data === undefined"), "91: elements have null nodeValue and no data");
    Check(LProbe("window.__t.substringData(99, 1)") == "ERR:IndexSizeError", "91: substringData out of range is an IndexSizeError");

    Check(LB("document.head !== null && document.head.tagName === 'HEAD'"), "91: document.head is the head element");
    Check(LB("document.head === document.querySelector('head')"), "91: document.head is the same wrapper as querySelector('head')");
    liveView.Evaluate("document.head.appendChild(document.createElement('meta'));");
    Check(LB("document.head.querySelector('meta') !== null"), "91: document.head.appendChild works (the Tom's Hardware shape)");

    Check(LB("typeof window.dispatchEvent === 'function'"), "91: window.dispatchEvent exists");
    liveView.Evaluate("window.__hits = []; window.addEventListener('nct-test', e => window.__hits.push(e.type));");
    Check(LB("window.dispatchEvent(new Event('nct-test')) === true && window.__hits.join(',') === 'nct-test'"), "91: window.dispatchEvent delivers to window listeners and returns true");
    liveView.Evaluate("window.addEventListener('nct-cancel', e => e.preventDefault());");
    Check(LB("window.dispatchEvent(new Event('nct-cancel', { cancelable: true })) === false"), "91: window.dispatchEvent returns false when a cancelable event is prevented");
    Check(LB("window.frames === window && window.parent === window && window.top === window"), "91: frames, parent and top are the window in a top-level page");

    Check(LB("typeof DocumentType === 'function' && document.doctype === null"), "91: the DocumentType global exists and document.doctype is null (the import omits the doctype node)");
    liveView.Evaluate("document.head.append(document.createElement('link'));");
    Check(LB("document.head.querySelector('link') !== null"), "91: Element.append inserts (the document.head.append shape)");
    Check(LB("typeof crypto.randomUUID.bind === 'function'"), "91: crypto.randomUUID has Function.prototype (bind exists)");
    Check(LB("typeof crypto.randomUUID.bind(crypto)() === 'string' && crypto.randomUUID.bind(crypto)().length === 36"), "91: crypto.randomUUID.bind(crypto)() produces a UUID");
    Check(LB("atob.bind(null)('aGk=') === 'hi' && typeof setTimeout.bind === 'function'"), "91: host functions generally carry bind");
    liveView.Dispose();
}
else Console.WriteLine("91: skipped (no Lexbor/JSC)");
    }

    // ---- 138. Constructor-time prototype visibility (YouTube parity
    internal static async Task Section138()
    {
// ---- 138. Constructor-time prototype visibility (YouTube parity
// programme, A3.2): the advisor's construction boundary -- the
// host HTMLElement bridge validates the construction state and
// establishes the custom prototype on the wrapper BEFORE the
// constructor body executes. The fixtures are the acceptance
// list: ProbeElement correctness immediately after super(), a
// Polymer-shaped constructor calling inherited init methods,
// multilevel subclassing, native method invocation and
// getter/setter inheritance during construction, upgrade
// identity, nested construction without identity crossing,
// constructor failure semantics (failed state, no lifecycle),
// repeated-construction rejection, template inertness, direct
// autonomous construction, and the legacy function
// constructor path.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher138 = new CE138Fetcher();
    using var view138 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher138), fetcher138);
    await view138.NavigateAsync(new Uri("https://ce138.test/"));
    await view138.RunScriptsAsync();
    string S138(string s) => view138.Evaluate(s) as string ?? "";
    bool B138(string s) => S138(s) == "yes";
    Check(B138("(function(){ window.__r138 = {}; class Probe extends HTMLElement { constructor() { super(); var r = window.__r138; r.inst = (this instanceof Probe); r.proto = (Object.getPrototypeOf(this) === Probe.prototype); r.method = (typeof this.initThing === 'function') ? this.initThing() : 'missing'; this.appendChild(document.createTextNode('t')); r.native = (this.childNodes.length === 1); } initThing() { return 'init-ok'; } } customElements.define('x-probe138', Probe); var el = document.createElement('x-probe138'); var r = window.__r138; return (r.inst && r.proto && r.method === 'init-ok' && r.native && el instanceof Probe) ? 'yes' : 'no'; })()"),
        "138: immediately after super() the wrapper is instanceof the class, carries the class prototype, resolves class-prototype methods, and native methods (appendChild) work during construction");
    Check(B138("(function(){ window.__poly138 = {}; class Poly extends HTMLElement { constructor() { super(); this._initializeProperties(); } _initializeProperties() { this._props = { a: 1 }; this.attachShadow({ mode: 'open' }); } connectedCallback() { window.__poly138.connected = (this._props && this._props.a === 1); } } customElements.define('x-poly138', Poly); var el = document.createElement('x-poly138'); document.getElementById('host').appendChild(el); return (window.__poly138.connected === true && el.shadowRoot !== null) ? 'yes' : 'no'; })()"),
        "138: a Polymer-shaped constructor calls an inherited init method that touches native state (attachShadow) during construction; connectedCallback then runs with the initialized state");
    Check(B138("(function(){ window.__ml138 = {}; class Mid extends HTMLElement { midMethod() { return 'mid'; } get value() { return this._v; } set value(v) { this._v = v; } } class Leaf extends Mid { constructor() { super(); this.value = 42; window.__ml138 = { m: this.midMethod(), v: this.value, backed: this._v === 42 }; } } customElements.define('x-leaf138', Leaf); var el = document.createElement('x-leaf138'); var r = window.__ml138; return (r.m === 'mid' && r.v === 42 && r.backed && el instanceof Leaf && el instanceof Mid && el instanceof HTMLElement && Object.getPrototypeOf(el) === Leaf.prototype) ? 'yes' : 'no'; })()"),
        "138: a multilevel subclass resolves through the full chain during construction, including an inherited getter/setter pair");
    Check(B138("(function(){ var before = document.getElementById('pre'); class Pre extends HTMLElement { constructor() { super(); window.__pre138 = this; } } customElements.define('x-pre', Pre); return (document.getElementById('pre') === before && window.__pre138 === before && before instanceof Pre) ? 'yes' : 'no'; })()"),
        "138: upgrade preserves the original wrapper identity (the constructor's this IS the pre-existing wrapper)");
    Check(B138("(function(){ window.__nest138 = {}; class Inner extends HTMLElement { constructor() { super(); window.__nest138.innerThis = this; window.__nest138.innerOk = (this instanceof Inner); } } class Outer extends HTMLElement { constructor() { super(); this.inner = document.createElement('x-inner138'); window.__nest138.outerOk = (this instanceof Outer) && (Object.getPrototypeOf(this) === Outer.prototype); } } customElements.define('x-inner138', Inner); customElements.define('x-outer138', Outer); var o = document.createElement('x-outer138'); var r = window.__nest138; return (r.outerOk && r.innerOk && r.innerThis === o.inner && o.inner instanceof Inner && !(o.inner instanceof Outer)) ? 'yes' : 'no'; })()"),
        "138: nested custom-element creation inside a constructor constructs the inner element with its own identity; the outer construction is undisturbed (construction-stack identities do not cross)");
    Check(B138("(function(){ window.__th138 = { connected: false }; class Th extends HTMLElement { constructor() { super(); throw new Error('boom138'); } connectedCallback() { window.__th138.connected = true; } } customElements.define('x-throw', Th); var el = document.getElementById('th'); document.getElementById('host').appendChild(el); return (!window.__th138.connected && !(el instanceof Th) && Object.getPrototypeOf(el) !== Th.prototype) ? 'yes' : 'no'; })()"),
        "138: a throwing constructor leaves the element in the failed state -- prototype rolled back (not instanceof), no lifecycle callbacks, and re-insertion does not retry the construction");
    Check(B138("(function(){ window.__sn138 = ''; class Sneaky extends HTMLElement { constructor() { super(); try { Reflect.construct(HTMLElement, [], Sneaky); window.__sn138 = 'no-throw'; } catch (e) { window.__sn138 = 'threw'; } } } customElements.define('x-sneaky138', Sneaky); var el = document.createElement('x-sneaky138'); return (window.__sn138 === 'threw' && el instanceof Sneaky) ? 'yes' : 'no'; })()"),
        "138: a repeated construction attempt for the element already under construction is rejected (bridge double-serve), and the outer construction still completes");
    Check(B138("(function(){ window.__in138 = 0; class Inert extends HTMLElement { constructor() { super(); window.__in138++; } } customElements.define('x-inert', Inert); var beforeCount = window.__in138; var tpl = document.getElementById('tpl'); var stamped = document.importNode(tpl.content, true); document.getElementById('host').appendChild(stamped); return (beforeCount === 0 && window.__in138 === 1) ? 'yes' : 'no'; })()"),
        "138: template-inert guarantees intact under the new construction path -- the template-content element is not constructed at define time and constructs exactly once when stamped into the light tree");
    Check(B138("(function(){ class Auto extends HTMLElement { constructor() { super(); this.setAttribute('data-a', '1'); } } customElements.define('x-auto138', Auto); try { var a = new Auto(); return (a instanceof Auto && a instanceof HTMLElement && a.getAttribute('data-a') === '1' && a.localName === 'x-auto138') ? 'yes' : 'no'; } catch (e) { return 'threw'; } })()"),
        "138: autonomous construction outside an upgrade creates the element directly (new on a defined autonomous constructor succeeds, runs the constructor, and brands the instance)");
    Check(B138("(function(){ window.__leg138 = {}; function Legacy() { window.__leg138.thisOk = (this instanceof Legacy); window.__leg138.greetOk = (typeof this.greet === 'function') ? (this.greet() === 'hi') : false; } Legacy.prototype = Object.create(HTMLElement.prototype); Legacy.prototype.greet = function () { return 'hi'; }; Legacy.prototype.constructor = Legacy; customElements.define('x-legacy138', Legacy); var el = document.createElement('x-legacy138'); var r = window.__leg138; return (r.thisOk && r.greetOk && el instanceof Legacy && el.greet() === 'hi') ? 'yes' : 'no'; })()"),
        "138: a legacy function constructor is invoked with the wrapper as receiver AFTER the prototype relationship is established (instanceof and prototype methods resolve inside the call)");
    Console.WriteLine("Browser constructor-visibility checks passed");
}
else Console.WriteLine("138: skipped (no Lexbor/JSC)");
    }

    // ---- 139. A3.3 descriptor migration: the Node / Element /
    internal static async Task Section139()
    {
// ---- 139. A3.3 descriptor migration: the Node / Element /
// Document / DocumentFragment / HTMLElement / HTMLTemplateElement
// / ShadowRoot members of the ShadyDOM descriptor inventory are
// real own descriptors on their authoritative interface
// prototypes, dispatching through brand-validating adapters to
// the implementations that previously served them from the
// wrapper class tables (whose migrated names were removed in the
// same change -- a table name shadows the chain). The checks pin,
// per group: descriptor ownership and shape, actual inherited
// lookup (behaviour through the spliced wrapper chains),
// patch-and-restore in lookup-effect form, saved-native
// invocation, and invalid-receiver TypeErrors. The repair
// measurement (advisor finding C) pins that a customized element
// carries NO repaired own property for any migrated name while
// an unmigrated function still repairs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mig139Fetch = new Mig139Fetcher();
    using var view139 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mig139Fetch), mig139Fetch, networkGrant);
    await view139.NavigateAsync(new Uri("https://mig139.test/"));
    await view139.RunScriptsAsync();
    string S139(string s) => view139.Evaluate(s) as string ?? "";
    bool B139(string s) => S139(s) == "yes";
    Check(B139("(function(){ window.__m = { host: document.getElementById('host'), p1: document.getElementById('p1'), s1: document.getElementById('s1'), sib: document.getElementById('sib'), inp: document.getElementById('inp') }; return 'yes'; })()"),
        "139: fixture setup resolves");
    Check(B139("(function(){ var d = Object.getOwnPropertyDescriptor(Node.prototype, 'firstChild'); var d2 = Object.getOwnPropertyDescriptor(Node.prototype, 'textContent'); var d3 = Object.getOwnPropertyDescriptor(Node.prototype, 'isConnected'); return (d && typeof d.get === 'function' && d.set === undefined && d.configurable && d.enumerable && d2 && typeof d2.get === 'function' && typeof d2.set === 'function' && d3 && typeof d3.get === 'function') ? 'yes' : 'no'; })()"),
        "139: Node.prototype carries own accessor descriptors (firstChild get-only, textContent get+set, isConnected) with Web IDL attributes");
    Check(B139("(function(){ var a = Object.getOwnPropertyDescriptor(Node.prototype, 'appendChild'); var r = Object.getOwnPropertyDescriptor(Node.prototype, 'replaceChild'); var c = Object.getOwnPropertyDescriptor(Node.prototype, 'contains'); return (a && typeof a.value === 'function' && a.writable && a.enumerable && a.configurable && a.value.length === 1 && r && r.value.length === 2 && c && c.value.length === 1) ? 'yes' : 'no'; })()"),
        "139: Node.prototype carries own data descriptors for the mutation operations with Web IDL lengths");
    Check(B139("(function(){ var ch = Object.getOwnPropertyDescriptor(Element.prototype, 'children'); var ih = Object.getOwnPropertyDescriptor(Element.prototype, 'innerHTML'); var cn = Object.getOwnPropertyDescriptor(Element.prototype, 'className'); var fec = Object.getOwnPropertyDescriptor(Element.prototype, 'firstElementChild'); var sa = Object.getOwnPropertyDescriptor(Element.prototype, 'setAttribute'); var ta = Object.getOwnPropertyDescriptor(Element.prototype, 'toggleAttribute'); return (ch && typeof ch.get === 'function' && ih && typeof ih.get === 'function' && typeof ih.set === 'function' && cn && typeof cn.get === 'function' && typeof cn.set === 'function' && fec && typeof fec.get === 'function' && sa && sa.value.length === 2 && ta && typeof ta.value === 'function' && ta.value.length === 1) ? 'yes' : 'no'; })()"),
        "139: Element.prototype carries the traversal accessors, innerHTML, className and the attribute operations as own descriptors");
    Check(B139("(function(){ var f = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'focus'); var c = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'contains'); var ih = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'innerHTML'); var ch = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'children'); var t = Object.getOwnPropertyDescriptor(HTMLTemplateElement.prototype, 'innerHTML'); return (f && typeof f.value === 'function' && c && typeof c.value === 'function' && ih === undefined && ch === undefined && t === undefined) ? 'yes' : 'no'; })()"),
        "139: HTMLElement.prototype carries focus and contains; the A3.3 duplicate descriptors (innerHTML, children on HTMLElement.prototype, innerHTML on HTMLTemplateElement.prototype) are removed (S3 supersedes the duplicate landscape this check pinned: one authoritative operation per member, homed on Element.prototype / Node.prototype, Chrome's own-descriptor landscape)");
    Check(B139("(function(){ var ae = Object.getOwnPropertyDescriptor(Document.prototype, 'activeElement'); var im = Object.getOwnPropertyDescriptor(Document.prototype, 'importNode'); var ef = Object.getOwnPropertyDescriptor(Document.prototype, 'elementFromPoint'); var gi = Object.getOwnPropertyDescriptor(Document.prototype, 'getElementById'); var fc = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'children'); var qs = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'querySelector'); var rc = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'replaceChildren'); var sr = Object.getOwnPropertyDescriptor(ShadowRoot.prototype, 'innerHTML'); return (ae && typeof ae.get === 'function' && im && im.value.length === 1 && ef && ef.value.length === 2 && gi && typeof gi.value === 'function' && fc && typeof fc.get === 'function' && qs && typeof qs.value === 'function' && rc && typeof rc.value === 'function' && sr && typeof sr.get === 'function' && typeof sr.set === 'function') ? 'yes' : 'no'; })()"),
        "139: Document.prototype, DocumentFragment.prototype and ShadowRoot.prototype carry their own descriptors");
    Check(B139("(function(){ var m = window.__m; return (!m.host.hasOwnProperty('firstChild') && !m.host.hasOwnProperty('appendChild') && !m.host.hasOwnProperty('innerHTML') && !m.host.hasOwnProperty('getAttribute') && !m.host.hasOwnProperty('textContent') && !document.hasOwnProperty('getElementById') && !document.hasOwnProperty('activeElement')) ? 'yes' : 'no'; })()"),
        "139: migrated names are not own properties of wrappers (no legacy per-instance exposure masks the prototypes)");
    Check(B139("(function(){ var m = window.__m; return (m.host.firstChild === m.p1 && m.host.lastChild === m.s1 && m.p1.nextSibling.nodeType === 3 && m.s1.previousSibling.nodeType === 3 && m.host.childNodes.length === 3 && m.host.parentNode === document.body && m.p1.parentElement === m.host && m.host.textContent === 'onemidtwo') ? 'yes' : 'no'; })()"),
        "139: Node traversal resolves through the spliced chain on real wrappers");
    Check(B139("(function(){ var m = window.__m; return (m.host.children.length === 2 && m.host.firstElementChild === m.p1 && m.host.lastElementChild === m.s1 && m.host.childElementCount === 2 && m.s1.previousElementSibling === m.p1 && m.p1.nextElementSibling === m.s1 && m.p1.previousElementSibling === null && m.s1.nextElementSibling === null) ? 'yes' : 'no'; })()"),
        "139: Element traversal accessors resolve through the chain");
    Check(B139("(function(){ return (document.firstElementChild === document.documentElement && document.lastElementChild === document.documentElement && document.children.length === 1 && document.childElementCount === 1) ? 'yes' : 'no'; })()"),
        "139: Document traversal accessors resolve through the document wrapper's spliced chain");
    Check(B139("(function(){ var m = window.__m; var r1 = m.host.isConnected === true; var fresh = document.createElement('div'); var r2 = fresh.isConnected === false; document.body.appendChild(fresh); var r3 = fresh.isConnected === true; document.body.removeChild(fresh); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: isConnected tracks the composed-tree relation");
    Check(B139("(function(){ var e = document.createElement('div'); e.textContent = 'abc'; var r1 = e.textContent === 'abc' && e.childNodes.length === 1 && e.firstChild.nodeType === 3; e.innerHTML = '<b id=\"inb\">x</b>'; var r2 = e.querySelector('b') !== null && e.innerHTML.indexOf('inb') >= 0; e.className = 'a b'; var r3 = e.getAttribute('class') === 'a b' && e.className === 'a b'; return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: textContent, innerHTML and className read/write through the migrated accessors");
    Check(B139("(function(){ var a = document.createElement('div'), b = document.createElement('span'), c = document.createElement('p'), d = document.createElement('em'); a.appendChild(b); var r1 = a.firstChild === b; a.insertBefore(c, b); var r2 = a.firstChild === c && a.lastChild === b; var ret = a.replaceChild(d, c); var r3 = ret === c && a.firstChild === d && a.childNodes.length === 2; var r4 = a.contains(b) && a.contains(a) && !a.contains(c) && a.contains(null) === false; var cl = a.cloneNode(true); var r5 = cl !== a && cl.childNodes.length === 2 && cl.firstChild.tagName === 'EM'; var rm = a.removeChild(b); var r6 = rm === b && a.childNodes.length === 1; return (r1 && r2 && r3 && r4 && r5 && r6) ? 'yes' : 'no'; })()"),
        "139: Node mutation operations behave through the migrated descriptors (appendChild, insertBefore, replaceChild returns the replaced node, contains incl. null, deep cloneNode, removeChild)");
    Check(B139("(function(){ var e = document.createElement('div'); e.setAttribute('data-x', '1'); var r1 = e.getAttribute('data-x') === '1' && e.hasAttribute('data-x'); var t1 = e.toggleAttribute('data-x'); var r2 = t1 === false && !e.hasAttribute('data-x'); var t2 = e.toggleAttribute('data-x'); var r3 = t2 === true && e.getAttribute('data-x') === ''; var t3 = e.toggleAttribute('data-x', true); var r4 = t3 === true && e.hasAttribute('data-x'); var t4 = e.toggleAttribute('data-x', false); var r5 = t4 === false && !e.hasAttribute('data-x'); e.setAttribute('data-y', 'z'); e.removeAttribute('data-y'); var r6 = e.getAttribute('data-y') === null; return (r1 && r2 && r3 && r4 && r5 && r6) ? 'yes' : 'no'; })()"),
        "139: the attribute operations behave through the migrated descriptors, toggleAttribute in both directions with force honoured");
    Check(B139("(function(){ var e = document.createElement('div'); var s = document.createElement('span'); e.append('a', s, 'b'); var r1 = e.childNodes.length === 3 && e.firstChild.nodeType === 3 && e.textContent === 'ab'; e.prepend('z'); var r2 = e.firstChild.textContent === 'z' && e.childNodes.length === 4; e.replaceChildren('only'); var r3 = e.childNodes.length === 1 && e.textContent === 'only'; e.replaceChildren(); var r4 = e.childNodes.length === 0; return (r1 && r2 && r3 && r4) ? 'yes' : 'no'; })()"),
        "139: ParentNode append/prepend/replaceChildren behave through the migrated descriptors with string conversion");
    Check(B139("(function(){ var m = window.__m; var r1 = m.host.querySelector('span') === m.s1 && m.host.querySelectorAll('p').length === 1 && m.host.querySelectorAll('span').length === 1; var frag = document.createDocumentFragment(); var fd = document.createElement('div'); frag.appendChild(fd); var r2 = frag.children.length === 1 && frag.firstElementChild === fd && frag.querySelector('div') === fd; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: querySelector/querySelectorAll and the fragment ParentNode surface behave through the migrated descriptors");
    Check(B139("(function(){ var host = document.getElementById('shadowhost'); var sr = host.attachShadow({ mode: 'open' }); sr.innerHTML = '<i id=\"in1\">x</i>'; var r1 = sr.querySelector('i') !== null && sr.children.length === 1 && sr.childElementCount === 1; var r2 = sr.textContent === 'x' && sr.firstChild !== null && sr.firstElementChild.tagName === 'I'; var extra = document.createElement('u'); sr.appendChild(extra); var r3 = sr.lastChild === extra && sr.contains(extra); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: the shadow root resolves the migrated Node, DocumentFragment and ShadowRoot members through its spliced chain");
    Check(B139("(function(){ var m = window.__m; var r1 = document.getElementById('sib') === m.sib; var imp = document.importNode(m.p1, true); var r2 = imp !== m.p1 && imp.tagName === 'P' && imp.isConnected === false && imp.textContent === 'one'; var one = document.elementFromPoint(5, 5); var all = document.elementsFromPoint(5, 5); var r3 = one !== null && all.length >= 1 && all[0] === one && document.elementFromPoint(100000, 100000) === null && document.elementsFromPoint(100000, 100000).length === 0; return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: Document operations behave through the migrated descriptors (getElementById, importNode deep clone, elementFromPoint/elementsFromPoint hit logic with an honest empty far away)");
    Check(B139("(function(){ var m = window.__m; m.inp.focus(); var r1 = document.activeElement === m.inp; m.inp.blur(); var r2 = document.activeElement === document.body; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: focus/blur behave through the migrated descriptors and document.activeElement follows");
    Check(B139("(function(){ var m = window.__m; window.__savedFC = Object.getOwnPropertyDescriptor(Node.prototype, 'firstChild').get; var marker = document.createElement('b'); window.__fcMarker = marker; Object.defineProperty(Node.prototype, 'firstChild', { get: function () { return marker; }, configurable: true, enumerable: true }); return (m.host.firstChild === marker) ? 'yes' : 'no'; })()"),
        "139: patching Node.prototype.firstChild governs instance lookup (lookup-effect form)");
    Check(B139("(function(){ var m = window.__m; Object.defineProperty(Node.prototype, 'firstChild', { get: window.__savedFC, configurable: true, enumerable: true }); return (m.host.firstChild === m.p1) ? 'yes' : 'no'; })()"),
        "139: restoring Node.prototype.firstChild restores native lookup");
    Check(B139("(function(){ var m = window.__m; var saved = Node.prototype.appendChild; var kid = document.createElement('u'); var calls = 0; Node.prototype.appendChild = function (n) { calls++; return n; }; var viaPatch = m.host.appendChild(kid); var r1 = calls === 1 && kid.parentNode === null; var savedRet = saved.call(m.host, kid); var r2 = savedRet === kid && kid.parentNode === m.host; m.host.removeChild(kid); Node.prototype.appendChild = saved; var kid2 = document.createElement('u'); m.host.appendChild(kid2); var r3 = kid2.parentNode === m.host; m.host.removeChild(kid2); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: patching Node.prototype.appendChild governs lookup, the saved native still invokes against the real receiver, and restore reinstates it");
    Check(B139("(function(){ var m = window.__m; var saved = Object.getOwnPropertyDescriptor(Element.prototype, 'getAttribute') ? Element.prototype.getAttribute : null; var orig = Element.prototype.getAttribute; Element.prototype.getAttribute = function (n) { return 'patched'; }; var r1 = m.host.getAttribute('id') === 'patched'; Element.prototype.getAttribute = orig; var r2 = m.host.getAttribute('id') === 'host'; return (r1 && r2 && saved === orig) ? 'yes' : 'no'; })()"),
        "139: patching Element.prototype.getAttribute governs lookup and restore reinstates the native");
    Check(B139("(function(){ var m = window.__m; var orig = Document.prototype.getElementById; var marker = document.createElement('b'); Document.prototype.getElementById = function (id) { return marker; }; var r1 = document.getElementById('sib') === marker; Document.prototype.getElementById = orig; var r2 = document.getElementById('sib') === m.sib; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: patching Document.prototype.getElementById governs lookup and restore reinstates the native");
    Check(B139("(function(){ var host = document.getElementById('shadowhost'); var sr = host.shadowRoot; var orig = DocumentFragment.prototype.querySelector; var marker = document.createElement('b'); DocumentFragment.prototype.querySelector = function (s) { return marker; }; var r1 = sr.querySelector('i') === marker; DocumentFragment.prototype.querySelector = orig; var r2 = sr.querySelector('i') !== null && sr.querySelector('i').tagName === 'I'; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: patching DocumentFragment.prototype.querySelector governs shadow-root lookup (the shadow chain genuinely traverses the fragment prototype) and restore reinstates it");
    Check(B139("(function(){ try { Node.prototype.appendChild.call({}, document.createElement('div')); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a migrated operation on a plain-object receiver throws TypeError (brand is private data, not the chain)");
    Check(B139("(function(){ var f = Object.create(Node.prototype); try { void f.firstChild; return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: reading a migrated accessor on a forged Object.create(Node.prototype) receiver throws TypeError");
    Check(B139("(function(){ try { Element.prototype.setAttribute.call({}, 'a', 'b'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a migrated Element operation on a plain-object receiver throws TypeError");
    Check(B139("(function(){ var m = window.__m; try { Document.prototype.getElementById.call(m.host, 'sib'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a Document operation invoked with an element receiver throws TypeError (the Document brand is the document node)");
    Check(B139("(function(){ var m = window.__m; try { DocumentFragment.prototype.querySelector.call(m.host, 'div'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a DocumentFragment operation invoked with a plain element receiver throws TypeError (the Fragment brand is fragment-ness)");
    Check(B139("(function(){ var f = Object.create(Node.prototype); try { f.textContent = 'x'; return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: writing a migrated accessor on a forged receiver throws TypeError");
    Check(B139("(function(){ class XMig extends HTMLElement {} customElements.define('x-mig139', XMig); var el = document.createElement('x-mig139'); var migrated = ['appendChild', 'insertBefore', 'removeChild', 'replaceChild', 'cloneNode', 'contains', 'firstChild', 'lastChild', 'childNodes', 'textContent', 'innerHTML', 'children', 'getAttribute', 'setAttribute', 'querySelector', 'append', 'focus']; var own = migrated.filter(function (n) { return el.hasOwnProperty(n); }); return own.length === 0 ? 'yes' : 'no'; })()"),
        "139: repair measurement -- a customized element carries no repaired own property for any migrated name (the migration eliminates the group's dependence on repaired members)");
    Check(B139("(function(){ var el = document.createElement('x-mig139'); return (!el.hasOwnProperty('getElementsByTagName') && el.getElementsByTagName === Element.prototype.getElementsByTagName && !el.hasOwnProperty('click') && el.click === HTMLElement.prototype.click) ? 'yes' : 'no'; })()"),
        "139: repair contrast, S5 form -- the last class-table names (getElementsByTagName, click) no longer repair either: the ElementFunctions table is empty, so a customized element resolves them through the prototypes as the registered functions themselves (the contrast's original premise, an unmigrated table name, no longer exists)");
    Console.WriteLine("Descriptor-migration checks passed");
}
else Console.WriteLine("139: skipped (no Lexbor/JSC)");
    }

    // ---- 140. A3.3 advisor findings A and B, and the setter
    internal static async Task Section140()
    {
// ---- 140. A3.3 advisor findings A and B, and the setter
// verification (finding C): prototype establishment failure is a
// failed construction (the constructor body never runs against
// the wrong prototype); a constructor returning a different
// object fails the construction (Chrome for Testing 158 measured
// at C:\dev\bprobe: no exception reaches page code, the element
// stays uncustomized, no lifecycle, no retry); a custom setter
// under a class-table attribute name runs on assignment.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ce140Fetch = new CE140Fetcher();
    using var view140 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ce140Fetch), ce140Fetch, networkGrant);
    await view140.NavigateAsync(new Uri("https://ce140.test/"));
    await view140.RunScriptsAsync();
    string S140(string s) => view140.Evaluate(s) as string ?? "";
    bool B140(string s) => S140(s) == "yes";
    Check(B140("(function(){ window.__fz = { body: 0, conn: 0 }; class XF extends HTMLElement { constructor() { super(); window.__fz.body++; } connectedCallback() { window.__fz.conn++; } } window.__XF = XF; Object.preventExtensions(document.getElementById('fz')); customElements.define('x-freeze', XF); var el = document.getElementById('fz'); return (window.__fz.body === 0 && window.__fz.conn === 0 && !(el instanceof XF) && Object.getPrototypeOf(el) !== XF.prototype) ? 'yes' : 'no'; })()"),
        "140: a failed prototype establishment (non-extensible element) is a failed construction -- the constructor body never runs, no lifecycle, prototype not adopted");
    Check(B140("(function(){ var ok = document.createElement('x-freeze'); return (window.__fz.body === 1 && ok instanceof window.__XF) ? 'yes' : 'no'; })()"),
        "140: the same class constructs normally on an extensible element (the failure was the establishment, not the class)");
    Check(B140("(function(){ window.__lf = { body: 0 }; function LegF() { window.__lf.body++; } LegF.prototype = Object.create(HTMLElement.prototype); LegF.prototype.constructor = LegF; window.__LegF = LegF; Object.preventExtensions(document.getElementById('lfz')); customElements.define('x-legfrz', LegF); var el = document.getElementById('lfz'); return (window.__lf.body === 0 && !(el instanceof LegF)) ? 'yes' : 'no'; })()"),
        "140: the legacy-constructor path also fails the construction on establishment failure (the constructor is never invoked)");
    Check(B140("(function(){ window.__xr = { conn: 0 }; class XR extends HTMLElement { constructor() { super(); return document.createElement('div'); } connectedCallback() { window.__xr.conn++; } } customElements.define('x-ret', XR); var el = document.getElementById('xr'); var created = document.createElement('x-ret'); document.getElementById('host140').appendChild(created); return (!(el instanceof XR) && !(created instanceof XR) && window.__xr.conn === 0 && el.tagName === 'X-RET' && created.tagName === 'X-RET') ? 'yes' : 'no'; })()"),
        "140: a constructor returning a different object fails the construction on both the parser and createElement paths (Chrome-measured outcome: uncustomized, no lifecycle, insertion does not retry)");
    Check(B140("(function(){ window.__xpConn = 0; class XP extends HTMLElement { constructor() { super(); return 42; } connectedCallback() { window.__xpConn++; } } customElements.define('x-prim140', XP); var el = document.createElement('x-prim140'); document.getElementById('host140').appendChild(el); return (!(el instanceof XP) && Object.getPrototypeOf(el) !== XP.prototype && window.__xpConn === 0) ? 'yes' : 'no'; })()"),
        "140: a primitive return also fails the construction (Chrome-matched: the JSC [[Construct]] result is an object other than the wrapper, so the return-identity guard catches both return kinds)");
    Check(B140("(function(){ window.__setId = []; class XS extends HTMLElement { set id(v) { window.__setId.push(v); } } customElements.define('x-set140', XS); var el = document.createElement('x-set140'); el.id = 'sentinel140'; return (window.__setId.length === 1 && window.__setId[0] === 'sentinel140' && el.getAttribute('id') === null) ? 'yes' : 'no'; })()"),
        "140: a custom setter under a class-table attribute name (id) runs on assignment and the table setter does not write the attribute");
    Console.WriteLine("Establishment/return-identity checks passed");
}
else Console.WriteLine("140: skipped (no Lexbor/JSC)");
    }

    // ---- 142. Iteration protocols I: DOMTokenList + NodeList.
    internal static async Task Section142()
    {
// ---- 142. Iteration protocols I: DOMTokenList + NodeList.
// The kevlar ytd-app connectedCallback died on
// "TypeError: {} is not iterable" iterating
// for (let x of p.classList): DOMTokenList had no
// Symbol.iterator (and no length / item / indexed access at
// all). Chrome measurement (Chrome for Testing 158, fixtures
// recorded in tasks-lists/youtube-capability-programme.md):
// the collection prototypes hold the realm's OWN Array
// iteration functions by identity, so their iterators are
// genuine ArrayIterators over the list object -- index-based
// LIVE semantics (an appended item is visited; removing the
// visited item skips the next), forEach snapshots the length
// at entry, and receivers are generic (no brand check).
// NCT now captures the Array intrinsics at realm
// initialization and installs them on the genuine interface
// prototypes; DOMTokenList and childNodes became dedicated
// callback classes serving live length + indexed access from
// native storage, querySelectorAll NodeLists keep a static
// snapshot storage.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iter142Fetch = new Iter142Fetcher();
    using var view142 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iter142Fetch), iter142Fetch, networkGrant);
    await view142.NavigateAsync(new Uri("https://iter142.test/"));
    await view142.RunScriptsAsync();
    string S142(string s) => view142.Evaluate(s) as string ?? "";
    bool B142(string s) => S142(s) == "yes";
    Check(B142("(function(){ var cl = document.getElementById('host').classList; return (typeof DOMTokenList === 'function' && cl instanceof DOMTokenList && DOMTokenList.prototype.isPrototypeOf(cl)) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList interface exists; classList is an instance with the genuine prototype in its chain");
    Check(B142("(function(){ var P = DOMTokenList.prototype; return (P.values === Array.prototype.values && P[Symbol.iterator] === P.values && P.keys === Array.prototype.keys && P.entries === Array.prototype.entries && P.forEach === Array.prototype.forEach) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList.prototype holds the realm Array intrinsics by identity (Chrome-measured); Symbol.iterator === values");
    Check(B142("(function(){ var di = Object.getOwnPropertyDescriptor(DOMTokenList.prototype, Symbol.iterator); var dv = Object.getOwnPropertyDescriptor(DOMTokenList.prototype, 'values'); return (di.writable && !di.enumerable && di.configurable && dv.writable && dv.enumerable && dv.configurable) ? 'yes' : 'no'; })()"),
        "142: Symbol.iterator is a non-enumerable data property and values an enumerable one on DOMTokenList.prototype (Web IDL shapes)");
    Check(B142("Object.prototype.toString.call(document.getElementById('host').classList) === '[object DOMTokenList]' ? 'yes' : 'no'"),
        "142: Object.prototype.toString of a classList reads [object DOMTokenList]");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; return (cl.length === 3 && cl.item(0) === 'a' && cl.item(2) === 'c' && cl.item(3) === null && cl[0] === 'a' && cl[1] === 'b' && cl.value === 'a b c' && String(cl) === 'a b c') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList length / item / indexed access / value / stringifier over the class attribute");
    Check(B142("(function(){ var h = document.getElementById('host'); return (h.classList === h.classList) ? 'yes' : 'no'; })()"),
        "142: classList identity is stable across repeated access");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var out = []; for (var x of cl) out.push(x); return (out.join(',') === 'a,b,c' && [...cl].join(',') === 'a,b,c' && Array.from(cl).join(',') === 'a,b,c') ? 'yes' : 'no'; })()"),
        "142: for-of, spread and Array.from over classList all yield the token sequence (the kevlar iteration)");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var e = [...cl.entries()]; return (e.length === 3 && e[0][0] === 0 && e[0][1] === 'a' && e[2][1] === 'c' && [...cl.keys()].join(',') === '0,1,2') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList entries yield [index, token] pairs and keys yield indices");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var seen = []; var marker = {}; cl.forEach(function (v, i, l) { seen.push(v + i + (l === cl) + (this === marker)); }, marker); return (seen.join('|') === 'a0truetrue|b1truetrue|c2truetrue') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList forEach passes (value, index, the list) and the thisArg as receiver");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var t = 'sentinel'; cl.forEach(function () { 'use strict'; if (t === 'sentinel') t = this; }); return (t === undefined) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList forEach with no thisArg gives an undefined receiver in strict mode");
    Check(B142("(function(){ var e = document.createElement('div'); e.setAttribute('class', 'x x y'); return (e.classList.length === 2 && [...e.classList].join(',') === 'x,y' && e.classList[1] === 'y' && e.classList.item(1) === 'y') ? 'yes' : 'no'; })()"),
        "142: duplicate tokens collapse at parse (ordered set): class='x x y' has length 2");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.add('z'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,b,c,z') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- a token appended mid-iteration is visited (index-based live semantics, Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.remove('a'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,c') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- removing the visited token skips the next (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.remove('b'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,c') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- removing the next token means it is never yielded (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'p q r'; var out = []; e.classList.forEach(function (v) { out.push(v); e.classList.remove(v); }); return (out.join(',') === 'p,r' && e.classList.length === 1) ? 'yes' : 'no'; })()"),
        "142: forEach removing the current token visits p then r (Array forEach hole-skipping, Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'p q'; var out = []; e.classList.forEach(function (v) { out.push(v); e.classList.add('r'); }); return (out.join(',') === 'p,q') ? 'yes' : 'no'; })()"),
        "142: forEach snapshots the length at entry -- a token appended during forEach is not visited (Chrome-measured)");
    Check(B142("(function(){ var it = DOMTokenList.prototype.values.call({}); return (it.next().done === true) ? 'yes' : 'no'; })()"),
        "142: values on a plain-object receiver yields an immediately-done iterator (generic Array semantics, no brand check)");
    Check(B142("(function(){ try { DOMTokenList.prototype.values.call(null); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "142: values on a null receiver throws the Array TypeError (generic semantics, Chrome-measured)");
    Check(B142("(function(){ var out = []; var it = DOMTokenList.prototype.values.call({ length: 2, 0: 'x', 1: 'y' }); var s; while (!(s = it.next()).done) out.push(s.value); var seen = []; DOMTokenList.prototype.forEach.call({ length: 2, 0: 'x', 1: 'y' }, function (v, i) { seen.push(v + i); }); return (out.join(',') === 'x,y' && seen.join(',') === 'x0,y1') ? 'yes' : 'no'; })()"),
        "142: values / forEach on a plain array-like receiver iterate its length and indices (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); var n = 0; for (var x of e.classList) n++; e.classList.forEach(function () { n += 100; }); return (n === 0 && e.classList.length === 0) ? 'yes' : 'no'; })()"),
        "142: an empty classList iterates and forEach-es to completion with no yields");
    Check(B142("(function(){ var e = document.createElement('div'); e.classList.value = 'x y'; return (e.getAttribute('class') === 'x y' && e.classList.length === 2) ? 'yes' : 'no'; })()"),
        "142: the DOMTokenList value setter writes the class attribute");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var orig = Array.prototype.values; Array.prototype.values = function () { return 'patched'; }; try { return ([...cl].join(',') === 'a,b,c') ? 'yes' : 'no'; } finally { Array.prototype.values = orig; } })()"),
        "142: the installed iterator is the intrinsic captured at realm initialization -- patching Array.prototype.values afterwards does not reach it");
    Check(B142("(function(){ var P = NodeList.prototype; return (P.values === Array.prototype.values && P[Symbol.iterator] === P.values && P.forEach === Array.prototype.forEach && Object.prototype.toString.call(document.getElementById('host').childNodes) === '[object NodeList]') ? 'yes' : 'no'; })()"),
        "142: NodeList.prototype holds the realm Array intrinsics by identity; childNodes stringifies as [object NodeList]");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var ok = (cn instanceof NodeList) && NodeList.prototype.isPrototypeOf(cn) && (h.childNodes === cn) && cn.length === 3 && cn[0].textContent === '1' && cn.item(1).textContent === '2' && cn.item(9) === null; document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes is a genuine NodeList with stable identity, length / item / indexed access");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i>'; document.body.appendChild(h); var cn = h.childNodes; var b = cn.length; var el = document.createElement('i'); h.appendChild(el); var a = cn.length; h.removeChild(el); var ok = (b === 2 && a === 3 && cn.length === 2); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: a held childNodes reference is LIVE -- it reflects later appends and removals (was a per-access snapshot)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var it = cn[Symbol.iterator](); var out = [it.next().value.textContent]; var el = document.createElement('i'); el.textContent = '4'; h.appendChild(el); var s; while (!(s = it.next()).done) out.push(s.value.textContent); var ok = (out.join(',') === '1,2,3,4'); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes iteration is live -- a node appended mid-iteration is visited (Chrome-measured)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var it = cn[Symbol.iterator](); var out = [it.next().value.textContent]; h.removeChild(h.firstChild); var s; while (!(s = it.next()).done) out.push(s.value.textContent); var ok = (out.join(',') === '1,3'); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes iteration -- removing the visited node skips the next (Chrome-measured)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var out = []; h.childNodes.forEach(function (n) { out.push(n.textContent); h.appendChild(document.createElement('i')); }); var ok = (out.join(',') === '1,2,3' && h.childNodes.length === 6); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes forEach snapshots the length at entry -- appended nodes are not visited (Chrome-measured)");
    Check(B142("(function(){ var h = document.getElementById('host'); var q = document.querySelectorAll('#host i'); var b = q.length; var el = document.createElement('i'); h.appendChild(el); var a = q.length; var out = []; for (var n of q) out.push(n.textContent); h.removeChild(el); return (q instanceof NodeList && b === 3 && a === 3 && out.join(',') === '1,2,3' && typeof q.forEach === 'function') ? 'yes' : 'no'; })()"),
        "142: querySelectorAll NodeList is STATIC -- a held reference and its iteration ignore later appends");
    Console.WriteLine("DOMTokenList + NodeList iteration checks passed");
}
else Console.WriteLine("142: skipped (no Lexbor/JSC)");
    }

    // ---- 143. Iteration protocols II: HTMLCollection + children
    internal static async Task Section143()
    {
// ---- 143. Iteration protocols II: HTMLCollection + children
// + NamedNodeMap. Per Web IDL + Chrome these two classes get
// Symbol.iterator ONLY (no values / keys / entries / forEach);
// children becomes a genuine live HTMLCollection (it was a
// plain array snapshot). NamedNodeMap's iterator could live
// on the genuine prototype after all -- the A3.3 splice
// carries the dedicated class onto NamedNodeMap.prototype --
// so no per-instance install and no migration remainder here.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iter143Fetch = new Iter143Fetcher();
    using var view143 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iter143Fetch), iter143Fetch, networkGrant);
    await view143.NavigateAsync(new Uri("https://iter143.test/"));
    await view143.RunScriptsAsync();
    string S143(string s) => view143.Evaluate(s) as string ?? "";
    bool B143(string s) => S143(s) == "yes";
    Check(B143("(function(){ var c = document.getElementsByTagName('i'); return (c instanceof HTMLCollection && HTMLCollection.prototype.isPrototypeOf(c)) ? 'yes' : 'no'; })()"),
        "143: getElementsByTagName result is an HTMLCollection with the genuine prototype in its chain");
    Check(B143("(function(){ var c = document.getElementsByTagName('i'); return (c.values === undefined && c.keys === undefined && c.entries === undefined && c.forEach === undefined && HTMLCollection.prototype.values === undefined && typeof c[Symbol.iterator] === 'function') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection carries Symbol.iterator ONLY -- no values / keys / entries / forEach (advisor matrix, Chrome-measured)");
    Check(B143("(function(){ return (HTMLCollection.prototype[Symbol.iterator] === Array.prototype.values && Object.prototype.toString.call(document.getElementsByTagName('i')) === '[object HTMLCollection]') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection.prototype[Symbol.iterator] is the realm Array values intrinsic; stringifies as [object HTMLCollection]");
    Check(B143("(function(){ var scope = document.createElement('div'); scope.innerHTML = '<b>1</b><b>2</b><b>3</b>'; document.body.appendChild(scope); var c = scope.getElementsByTagName('b'); var it = c[Symbol.iterator](); var out = [it.next().value.textContent]; var el = document.createElement('b'); el.textContent = '4'; scope.appendChild(el); var s; while (!(s = it.next()).done) out.push(s.value.textContent); document.body.removeChild(scope); return (out.join(',') === '1,2,3,4') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection iteration is live -- an element appended mid-iteration is visited (Chrome-measured)");
    Check(B143("(function(){ var ss = [...document.scripts]; return (ss.length === 1 && ss[0].tagName === 'SCRIPT') ? 'yes' : 'no'; })()"),
        "143: document.scripts (an HTMLCollection) spreads to its script element");
    Check(B143("(function(){ return (document.getElementById('host').children instanceof HTMLCollection) ? 'yes' : 'no'; })()"),
        "143: children is a genuine HTMLCollection (was a plain array snapshot)");
    Check(B143("(function(){ var h = document.getElementById('host'); var kids = h.children; var same = (h.children === kids); var b = kids.length; var el = document.createElement('i'); h.appendChild(el); var a = kids.length; h.removeChild(el); return (same && b === 3 && a === 4 && kids.length === 3) ? 'yes' : 'no'; })()"),
        "143: children identity is stable and a held reference is live");
    Check(B143("(function(){ return ([...document.getElementById('host').children].map(function (e) { return e.textContent; }).join(',') === '1,2,3') ? 'yes' : 'no'; })()"),
        "143: children spreads to the element children in order");
    Check(B143("(function(){ var m = document.getElementById('attrs').attributes; return (m instanceof NamedNodeMap && NamedNodeMap.prototype.isPrototypeOf(m)) ? 'yes' : 'no'; })()"),
        "143: attributes is a NamedNodeMap with the genuine prototype in its chain (the dedicated class, spliced)");
    Check(B143("(function(){ var m = document.getElementById('attrs').attributes; return (m.values === undefined && m.keys === undefined && m.entries === undefined && m.forEach === undefined && typeof m[Symbol.iterator] === 'function') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap carries Symbol.iterator ONLY -- no values / keys / entries / forEach (advisor matrix, Chrome-measured)");
    Check(B143("(function(){ return (NamedNodeMap.prototype[Symbol.iterator] === Array.prototype.values && Object.prototype.toString.call(document.getElementById('attrs').attributes) === '[object NamedNodeMap]') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap.prototype[Symbol.iterator] is the realm Array values intrinsic; stringifies as [object NamedNodeMap]");
    Check(B143("(function(){ return ([...document.getElementById('attrs').attributes].map(function (a) { return a.name; }).join(',') === 'id,class,data-x,title') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap for-of yields the Attr objects in attribute order");
    Check(B143("(function(){ var e = document.getElementById('attrs'); var m = e.attributes; var it = m[Symbol.iterator](); var out = [it.next().value.name]; e.setAttribute('data-y', '2'); var s; while (!(s = it.next()).done) out.push(s.value.name); e.removeAttribute('data-y'); return (out.join(',') === 'id,class,data-x,title,data-y') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap iteration is live -- an attribute set mid-iteration is visited at the end (Chrome-measured)");
    Check(B143("(function(){ var e = document.getElementById('attrs'); var m = e.attributes; var it = m[Symbol.iterator](); var out = [it.next().value.name]; e.removeAttribute('id'); var s; while (!(s = it.next()).done) out.push(s.value.name); return (out.join(',') === 'id,data-x,title') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap iteration -- removing the visited attribute skips the next (Chrome-measured)");
    Console.WriteLine("HTMLCollection + NamedNodeMap iteration checks passed");
}
else Console.WriteLine("143: skipped (no Lexbor/JSC)");
    }

    // ---- 144. Collection iteration survives garbage collection.
    internal static async Task Section144()
    {
// ---- 144. Collection iteration survives garbage collection.
// The kevlar "{} is not iterable" mechanism, reduced by the
// operand diagnosis (tasks-lists/youtube-capability-programme.md):
// a class's prototype object is materialized per context by JSC
// and is NOT rooted by the class definition. InstallCollection-
// Iteration splices the collection classes' prototypes onto the
// genuine interface prototypes; a garbage collection that runs
// while no instance of a collection class is alive reclaims the
// spliced prototype object, and the next instance materializes
// with a fresh prototype whose [[Prototype]] is the default --
// the splice silently gone, while the interface prototypes
// (reachable from the global constructors) survive and look
// installed. YouTube's boot allocates heavily before its
// components iterate classList / attributes, which is why the
// app realm threw while every lightly-allocating harness realm
// iterated correctly. The fix roots the spliced class
// prototypes for the bindings' lifetime (DomBindings). This
// section applies heavy allocation pressure BEFORE any
// collection is created in the realm, then checks all four
// collection classes -- and the EventTarget splice beneath every
// element -- still work.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var gc144Fetch = new GC144Fetcher();
    using var view144 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gc144Fetch), gc144Fetch, networkGrant);
    await view144.NavigateAsync(new Uri("https://gc144.test/"));
    await view144.RunScriptsAsync();
    string S144(string s) => view144.Evaluate(s) as string ?? "";
    bool B144(string s) => S144(s) == "yes";
    Check(B144("(function(){ var n = 0; for (var i = 0; i < 80; i++) { var a = []; for (var j = 0; j < 200000; j++) a.push({ x: j, s: 'v' + j }); n += a.length; a = null; } return n > 0 ? 'yes' : 'no'; })()"),
        "144: allocation pressure applied (16M transient objects) before any collection exists in the realm");
    Check(B144("(function(){ try { var out = []; for (var t of document.getElementById('host').classList) out.push(t); return out.join(',') === 'a,b' ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: DOMTokenList still iterates after GC pressure with no prior live instance (the kevlar classList throw site)");
    Check(B144("(function(){ try { return ([...document.getElementById('host').attributes].map(function (a) { return a.name; }).join(',') === 'id,class,title') ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: NamedNodeMap still iterates after GC pressure (the kevlar attributes throw site)");
    Check(B144("(function(){ try { var n = 0; for (var s of document.scripts) n++; return n === 1 ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: HTMLCollection (document.scripts) still iterates after GC pressure");
    Check(B144("(function(){ try { var n = 0; for (var c of document.getElementById('host').childNodes) n++; return n === 1 ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: NodeList (childNodes) still iterates after GC pressure");
    Check(B144("(function(){ var el = document.createElement('div'); return (typeof el.addEventListener === 'function' && typeof el.appendChild === 'function') ? 'yes' : 'no'; })()"),
        "144: the EventTarget class-prototype splice beneath every element also survives GC pressure");
    Console.WriteLine("GC-survival iteration checks passed");
}
else Console.WriteLine("144: skipped (no Lexbor/JSC)");
    }

    // ---- 163. Interface-exposure coherence: the preserved fixtures.
    internal static async Task Section163()
    {
// ---- 163. Interface-exposure coherence: the preserved fixtures.
// The audit phase of the interface-exposure coherence cluster
// (tasks-lists/youtube-capability-programme.md) measured the
// binding layer against Chrome for Testing 158 with a dual-engine
// probe: the surface's identity, prototype placement and receiver
// brands diverge from Chrome's contract in 35 of 35 probed
// expectations, while the behavioural idioms the programme has
// depended on match Chrome exactly. The migration that closes
// the divergence is a separate, advisor-reviewed step; these
// checks pin the behaviour that is CORRECT today and must not
// regress through it -- above all the Polymer conditional
// traversal whose breakage under a strict Element brand is the
// cluster's calibration regression (the A3.3 incident: presence
// plus a rejecting brand threw inside ytd-app's template walk,
// where Chrome's absence is silently guarded). The Chrome-correct
// expectations NCT fails today live in the audit's probe files
// (tools/interface-exposure-probe.html, the measurement page,
// and tools/interface-exposure-expectations.html, the 35
// Chrome-correct expectations NCT passes 0 of today), NOT here:
// the gate stays green.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server163 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok163"));
    server163.SetRoot("""
        <html><head><title>163</title></head><body>
        <div id="host163"><span id="inner163">hi</span><!-- c163 --></div>
        <template id="tpl163"><div class="a" id="t163a">x</div>text-in-template<!-- tc163 --><span id="t163b"></span></template>
        </body></html>
        """);
    var fetcher163 = new PageFetcher();
    using var view163 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher163), fetcher163, networkGrant);
    await view163.NavigateAsync(new Uri($"http://127.0.0.1:{server163.Port}/"));
    await view163.RunScriptsAsync();
    string S163(string s) => view163.Evaluate(s) as string ?? "";
    bool B163(string s) => S163(s) == "yes";
    // The Polymer conditional-traversal shape: a recursive walk
    // over mixed node kinds (elements, text, comments) that reads
    // attribute surface only through truthiness guards. Chrome's
    // outcome: the walk completes and reports exactly the
    // attribute-bearing elements. NCT's outcome measured identical
    // (the registered Element members serve comment nodes under
    // the Node brand and answer false/null; the historical
    // breakage was a rejecting brand behind a present member).
    Check(B163("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.body); return found.join(',') === 'DIV,id:host163,SPAN,id:inner163,TEMPLATE,id:tpl163' ? 'yes' : 'no'; })()"),
        "163: the Polymer conditional traversal over body (elements, text, comments) completes and reports exactly the attribute-bearing elements");
    Check(B163("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('tpl163').content); return found.join(',') === 'DIV,id:t163a,SPAN,id:t163b' ? 'yes' : 'no'; })()"),
        "163: the same traversal over template content (the kevlar stamping shape) completes with the same outcome");
    // The kevlar renderer-data expando idiom: an arbitrary own
    // property assigned to an element wrapper is an expando, read
    // back by identity -- the behaviour the shared table's
    // CharacterData data/length claim silently swallowed before
    // the guide-400/home-feed fix.
    Check(B163("(function(){ var el = document.createElement('div'); var sentinel = { marker: 163 }; el.data = sentinel; return el.data === sentinel ? 'yes' : 'no'; })()"),
        "163: element.data = object creates an expando read back by identity (the kevlar renderer-data idiom)");
    Check(B163("(function(){ var a = document.createElement('div'); var b = document.createElement('div'); a.rendererData = 7; return a.rendererData === 7 && b.rendererData === undefined ? 'yes' : 'no'; })()"),
        "163: expandos are per-instance own properties (no leakage across wrappers or onto the prototype)");
    // CharacterData service on the kinds that declare it: data /
    // length and the data-manipulation methods serve text and
    // comment nodes today (through the shared class table); the
    // migration may move their home but must not lose the service.
    Check(B163("(function(){ var t = document.createTextNode('hello'); var before = t.data === 'hello' && t.length === 5; t.data = 'bye'; return before && t.data === 'bye' && t.length === 3 ? 'yes' : 'no'; })()"),
        "163: text data reads, writes and tracks length (CharacterData service on its own kind)");
    Check(B163("(function(){ var t = document.createTextNode('hello'); var c = document.implementation.createHTMLDocument('x').createComment('page'); return t.substringData(1, 3) === 'ell' && c.substringData(1, 3) === 'age' ? 'yes' : 'no'; })()"),
        "163: substringData serves text and comment nodes");
    Check(B163("(function(){ var t = document.createTextNode('hello'); var rest = t.splitText(2); return t.data === 'he' && rest.data === 'llo' && rest instanceof Text ? 'yes' : 'no'; })()"),
        "163: splitText splits a text node and returns the new Text node");
    // The section-154 style method surface: the declaration
    // store's catch-all lookup must never shadow the methods.
    Check(B163("(function(){ var el = document.createElement('div'); return typeof el.style.setProperty === 'function' && typeof el.style.getPropertyValue === 'function' ? 'yes' : 'no'; })()"),
        "163: el.style.setProperty / getPropertyValue resolve as functions (the section-154 method surface)");
    Check(B163("(function(){ var el = document.createElement('div'); el.style.setProperty('color', 'red'); return el.style.getPropertyValue('color') === 'red' && el.style === el.style ? 'yes' : 'no'; })()"),
        "163: the style round-trip works and the style wrapper identity is stable across reads");
    // Brand rejections that already match Chrome: the one strict
    // brand (ElementStrict, on matches) rejects non-element and
    // forged receivers with a throw, as Chrome's brand check does.
    Check(B163("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('z'); try { Element.prototype.matches.call(c, 'div'); return 'no'; } catch (e) { return 'yes'; } })()"),
        "163: Element.prototype.matches called on a comment node throws (the ElementStrict brand, as in Chrome)");
    Check(B163("(function(){ try { Element.prototype.matches.call({}, 'div'); return 'no'; } catch (e) { return 'yes'; } })()"),
        "163: Element.prototype.matches called on a plain object throws");
    Check(B163("(function(){ var el = document.createElement('div'); return el.matches('div') === true && el.matches('span') === false ? 'yes' : 'no'; })()"),
        "163: matches serves element receivers");
    // Forged receivers (no bindings private data) are rejected by
    // the registered-member brand adapters, as in Chrome.
    Check(B163("(function(){ var el = document.createElement('div'); try { Node.prototype.appendChild.call(Object.create(Node.prototype), el); return 'no'; } catch (e) { return 'yes'; } })()"),
        "163: Node.prototype.appendChild called on a forged Node.prototype object throws");
    Check(B163("(function(){ try { Element.prototype.getAttribute.call(Object.create(Element.prototype), 'id'); return 'no'; } catch (e) { return 'yes'; } })()"),
        "163: Element.prototype.getAttribute called on a forged Element.prototype object throws");
    // The instanceof matrix's correct arms (hasInstance-mediated
    // today): the migration to genuine chains must keep every one.
    Check(B163("(function(){ var t = document.createTextNode('x'); return t instanceof Text && t instanceof CharacterData && t instanceof Node && !(t instanceof Element) ? 'yes' : 'no'; })()"),
        "163: a text node is Text, CharacterData and Node, and not Element");
    Check(B163("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('z'); return c instanceof Comment && c instanceof CharacterData && !(c instanceof Text) ? 'yes' : 'no'; })()"),
        "163: a comment node is Comment and CharacterData, and not Text");
    Check(B163("(function(){ var el = document.createElement('div'); return el instanceof Element && el instanceof HTMLElement && el instanceof HTMLDivElement && !(el instanceof CharacterData) ? 'yes' : 'no'; })()"),
        "163: a div is Element, HTMLElement and HTMLDivElement, and not CharacterData");
    Check(B163("(function(){ var f = document.createDocumentFragment(); var host = document.getElementById('host163'); var sr = host.shadowRoot || host.attachShadow({ mode: 'open' }); return f instanceof DocumentFragment && f instanceof Node && sr instanceof ShadowRoot ? 'yes' : 'no'; })()"),
        "163: a fragment is DocumentFragment and Node; a shadow root is ShadowRoot");
    // The registered members' prototype homes (the A3.3
    // foundation the migration generalizes): the members live as
    // own properties of their interface prototypes, and a page
    // patch of a migrated member governs lookup.
    Check(B163("(function(){ return Object.prototype.hasOwnProperty.call(Element.prototype, 'hasAttributes') && Object.prototype.hasOwnProperty.call(Node.prototype, 'appendChild') && Object.prototype.hasOwnProperty.call(Document.prototype, 'querySelector') && !!Object.getOwnPropertyDescriptor(CharacterData.prototype, 'data') ? 'yes' : 'no'; })()"),
        "163: migrated members are own properties of their interface prototypes (Node, Element, Document, CharacterData)");
    Check(B163("(function(){ var orig = Node.prototype.appendChild; var marker = function (n) { return n; }; Node.prototype.appendChild = marker; var el = document.createElement('div'); var governed = el.appendChild === marker; Node.prototype.appendChild = orig; return governed ? 'yes' : 'no'; })()"),
        "163: a page patch of a migrated prototype member (Node.prototype.appendChild) governs instance lookup");
    // Element attribute service on elements (the right-kind
    // behaviour behind the same registrations).
    Check(B163("(function(){ var el = document.createElement('div'); el.setAttribute('data-k', 'v'); return el.getAttribute('data-k') === 'v' && el.hasAttribute('data-k') && el.hasAttributes() ? 'yes' : 'no'; })()"),
        "163: the attribute service round-trips on an element receiver");

    Console.WriteLine("interface-exposure coherence preserved-fixture checks passed");
}
else Console.WriteLine("163: skipped (no Lexbor/JSC)");
    }

    // ---- 168. Interface migration S3: ancestry correction, brand
    internal static async Task Section168()
    {
// ---- 168. Interface migration S3: ancestry correction, brand
// unification and the Attr interface (tasks-lists/youtube-
// capability-programme.md, interface-exposure coherence
// thread; the advisor consultation's S3 and its H5 ruling).
// (1) Brand unification: the registered layer's Element
// surface (groups 3, 4, 10 and matches) validates against ONE
// population -- the classification's pure elements -- for the
// direct face and the .call face alike; focus/blur home on
// HTMLElement.prototype (and SVGElement.prototype for SVG
// receivers) under their declaring brands, and the A3.3
// duplicate saves on HTMLElement.prototype (children,
// innerHTML, className) and HTMLTemplateElement.prototype
// (innerHTML) are removed: one authoritative operation per
// member, Chrome's own-descriptor landscape. (2) Attr is a
// genuine interface (its class prototype adopted as
// Attr.prototype, parented on Node.prototype) with stable
// canonical identity per (owner, namespace, local name) and
// live value / owner reflection -- the section 141 limitations
// close for element-owned attributes. (3) Ancestry + exact
// immediate identity: the Text, Comment, DocumentFragment and
// ShadowRoot classes' class prototypes are ADOPTED as their
// interface prototypes (the splice inverted), fragments and
// template contents route to the fragment class, shadow roots
// route through WrapElement's classification (X4), and
// membership composes the same pure populations the brands
// validate (X1-X3). (4) S2b: the minimal SVG chain
// (SVGElement, SVGAElement) homes href (an SVGAnimatedString)
// and rel. The checks pin the three faces per family and
// promote the fifteen expectations this step moves on
// tools/interface-exposure-expectations.html (the census goes
// from 12 to 27 of 35; the advisor's promotion rule).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server168 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok168"));
    server168.SetRoot("""
        <html><head><title>168</title></head><body>
        <div id="host168"><span id="a168">A</span>mid<span id="b168">B</span><!-- c168 --></div>
        <div id="div168" data-x="1" title="t168">d</div>
        <div id="one168" data-only="v">o</div>
        <template id="tpl168"><span id="t168">tc</span></template>
        <div id="shhost168"></div>
        <svg id="svg168" width="10" height="10"><rect id="rect168" width="5" height="5"></rect><a id="svga168" href="/sv" rel="srel"><text>sv</text></a><a id="svga168b" href="rel/page.html"><text>sv2</text></a></svg>
        </body></html>
        """);
    var fetcher168 = new PageFetcher();
    using var view168 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher168), fetcher168, networkGrant);
    await view168.NavigateAsync(new Uri($"http://127.0.0.1:{server168.Port}/"));
    await view168.RunScriptsAsync();
    string S168(string s) => view168.Evaluate(s) as string ?? "";
    bool B168(string s) => S168(s) == "yes";
    // The Polymer conditional traversal, unchanged (the
    // section-163 expressions on this section's page, over an
    // element subtree and over a template content -- the walk
    // whose guarded reads the ancestry correction composes
    // with).
    Check(B168("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('host168')); return found.join(',') === 'SPAN,id:a168,SPAN,id:b168' ? 'yes' : 'no'; })()"),
        "168: the Polymer conditional traversal over a subtree completes unchanged after the S3 ancestry correction");
    Check(B168("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('tpl168').content); return found.join(',') === 'SPAN,id:t168' ? 'yes' : 'no'; })()"),
        "168: the Polymer conditional traversal over a template content completes unchanged (the content fragment itself contributes nothing and does not throw)");
    // Attr: the interface and the three faces.
    Check(B168("(function(){ return typeof Attr === 'function' && Object.getPrototypeOf(Attr.prototype) === Node.prototype ? 'yes' : 'no'; })()"),
        "168: window.Attr is a constructor and Attr.prototype chains to Node.prototype (promoted expectation: window.Attr is a constructor)");
    Check(B168("(function(){ var d = document.getElementById('div168'); var a = d.getAttributeNode('data-x'); return a instanceof Attr && a instanceof Node && a instanceof EventTarget && Object.getPrototypeOf(a) === Attr.prototype && Object.prototype.toString.call(a) === '[object Attr]' && a.name === 'data-x' && a.value === '1' && a.localName === 'data-x' && a.prefix === null && a.namespaceURI === null && a.ownerElement === d && a.specified === true ? 'yes' : 'no'; })()"),
        "168: a getAttributeNode result is a genuine Attr (promoted expectations: attr instanceof Attr, attr instanceof Node, getPrototypeOf(attr) === Attr.prototype) with the spec field faces");
    Check(B168("(function(){ var d = document.createElement('div'); d.setAttribute('data-only', 'v'); return d.getAttributeNode('data-only') === d.getAttributeNode('data-only') && d.attributes.getNamedItem('data-only') === d.getAttributeNode('data-only') && d.attributes[0] === d.getAttributeNode('data-only') && d.attributes.item(0) === d.getAttributeNode('data-only') ? 'yes' : 'no'; })()"),
        "168: Attr identity is stable across getAttributeNode, the map's named and indexed entries (the section 141 stable-identity limitation closes)");
    Check(B168("(function(){ var d = document.getElementById('div168'); var a = d.getAttributeNode('title'); d.setAttribute('title', 't2'); var live = a.value === 't2'; d.removeAttribute('title'); return live && a.ownerElement === null && a.value === 't2' ? 'yes' : 'no'; })()"),
        "168: an owned Attr's value reflects the store live, and removal detaches it (last value kept, owner null)");
    Check(B168("(function(){ var d = document.getElementById('div168'); d.setAttributeNS('urn:x', 'p:q', 'nv'); var a = d.getAttributeNodeNS('urn:x', 'q'); return a instanceof Attr && a.name === 'p:q' && a.localName === 'q' && a.prefix === 'p' && a.namespaceURI === 'urn:x' && a.value === 'nv' && d.attributes.getNamedItemNS('urn:x', 'q') === a ? 'yes' : 'no'; })()"),
        "168: a namespaced attribute is a genuine Attr with name/localName/prefix/namespaceURI faces and canonical identity");
    Check(B168("(function(){ var d = document.getElementById('one168'); var created = document.createAttribute('data-only'); created.value = 'nv2'; var replaced = d.setAttributeNode(created); return replaced !== null && replaced.value === 'v' && replaced.ownerElement === null && d.getAttributeNode('data-only') === created && d.getAttribute('data-only') === 'nv2' && created.ownerElement === d ? 'yes' : 'no'; })()"),
        "168: setAttributeNode returns the replaced canonical Attr detached, and the incoming Attr becomes canonical");
    Check(B168("(function(){ var a = document.createAttribute('data-z'); return a instanceof Attr && a.ownerElement === null && Object.getPrototypeOf(a) === Attr.prototype ? 'yes' : 'no'; })()"),
        "168: a createAttribute result is a genuine unowned Attr");
    Check(B168("(function(){ var d = document.getElementById('div168'); var a = d.getAttributeNode('data-x'); return Object.prototype.hasOwnProperty.call(Element.prototype, 'namespaceURI') && d.namespaceURI === 'http://www.w3.org/1999/xhtml' && a.namespaceURI === null ? 'yes' : 'no'; })()"),
        "168: namespaceURI lives on Element and on Attr (the consultation's contract correction)");
    // Ancestry + immediate identity.
    Check(B168("(function(){ var t = document.createTextNode('z'); return Object.getPrototypeOf(t) === Text.prototype && Object.getPrototypeOf(Text.prototype) === CharacterData.prototype && t instanceof Text ? 'yes' : 'no'; })()"),
        "168: a text node's immediate prototype is Text.prototype (promoted expectation: getPrototypeOf(text) === Text.prototype)");
    Check(B168("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('z'); return Object.getPrototypeOf(c) === Comment.prototype && Object.getPrototypeOf(Comment.prototype) === CharacterData.prototype && c instanceof Comment && c instanceof CharacterData && Object.prototype.toString.call(c) === '[object Comment]' ? 'yes' : 'no'; })()"),
        "168: a comment node's immediate prototype is Comment.prototype, chained through CharacterData.prototype (promoted expectations: getPrototypeOf(comment) === Comment.prototype, Comment.prototype chains to CharacterData.prototype)");
    Check(B168("(function(){ var f = document.createDocumentFragment(); return Object.getPrototypeOf(f) === DocumentFragment.prototype && Object.getPrototypeOf(DocumentFragment.prototype) === Node.prototype && f instanceof DocumentFragment && !(f instanceof Element) && !(f instanceof HTMLElement) && !(f instanceof HTMLUnknownElement) && Object.prototype.toString.call(f) === '[object DocumentFragment]' ? 'yes' : 'no'; })()"),
        "168: a fragment's immediate prototype is DocumentFragment.prototype and it is not an Element (promoted expectations: getPrototypeOf(fragment) === DocumentFragment.prototype, fragment is not instanceof Element, fragment is not instanceof HTMLElement)");
    Check(B168("(function(){ var c = document.getElementById('tpl168').content; return Object.getPrototypeOf(c) === DocumentFragment.prototype && c instanceof DocumentFragment && !(c instanceof Element) && typeof c.localName === 'undefined' && typeof c.hasAttributes === 'undefined' && c.nodeType === 11 && c.querySelector('#t168') !== null ? 'yes' : 'no'; })()"),
        "168: a template content is a DocumentFragment by ancestry and identity; the Element surface reads absent on it; its ParentNode surface serves");
    Check(B168("(function(){ var h = document.getElementById('shhost168'); var s = h.attachShadow({mode: 'open'}); return Object.getPrototypeOf(s) === ShadowRoot.prototype && Object.getPrototypeOf(ShadowRoot.prototype) === DocumentFragment.prototype && s instanceof ShadowRoot && s instanceof DocumentFragment && !(s instanceof Element) && h.shadowRoot === s && Object.prototype.toString.call(s) === '[object ShadowRoot]' ? 'yes' : 'no'; })()"),
        "168: a shadow root's immediate prototype is ShadowRoot.prototype, chained through DocumentFragment.prototype (promoted expectations: getPrototypeOf(shadowRoot) === ShadowRoot.prototype, shadowRoot instanceof DocumentFragment, shadowRoot is not instanceof Element)");
    // Brand unification (H5): the .call face enforces the
    // declaring interface's brand identically.
    Check(B168("(function(){ var t = document.createTextNode('z'); var c = document.implementation.createHTMLDocument('x').createComment('z'); var f = document.createDocumentFragment(); function th(fn, r) { try { fn.call(r); return false; } catch (e) { return e instanceof TypeError; } } return th(Element.prototype.getAttribute, t) && th(Element.prototype.getAttribute, c) && th(Element.prototype.hasAttributes, c) && th(Element.prototype.getAttribute, f) && th(Element.prototype.hasAttributes, f) ? 'yes' : 'no'; })()"),
        "168: Element.prototype methods borrowed onto text, comment and fragment receivers throw TypeError (promoted expectations: Element.prototype.getAttribute.call(text) throws, Element.prototype.hasAttributes.call(comment) throws; the H5 unification)");
    Check(B168("(function(){ var t = document.createTextNode('z'); var f = document.createDocumentFragment(); var g = Object.getOwnPropertyDescriptor(Element.prototype, 'children').get; function th(fn, r) { try { fn.call(r); return false; } catch (e) { return e instanceof TypeError; } } return th(g, t) && th(g, f) ? 'yes' : 'no'; })()"),
        "168: an Element accessor borrowed onto text and fragment receivers throws TypeError (the accessor face of the unification)");
    Check(B168("(function(){ var d = document.getElementById('div168'); var t = document.createTextNode('z'); var own = Object.prototype.hasOwnProperty; function th(fn, r) { try { fn.call(r); return false; } catch (e) { return e instanceof TypeError; } } return !own.call(Element.prototype, 'focus') && own.call(HTMLElement.prototype, 'focus') && typeof d.focus === 'function' && th(HTMLElement.prototype.focus, t) ? 'yes' : 'no'; })()"),
        "168: focus homes on HTMLElement.prototype only, serves elements, and throws borrowed onto a text node");
    Check(B168("(function(){ var own = Object.prototype.hasOwnProperty; var d = document.getElementById('div168'); return !own.call(HTMLElement.prototype, 'innerHTML') && !own.call(HTMLElement.prototype, 'children') && !own.call(HTMLElement.prototype, 'className') && own.call(Node.prototype, 'parentElement') && own.call(Element.prototype, 'innerHTML') && d.innerHTML === 'd' && d.children.length === 0 && d.parentElement === document.body ? 'yes' : 'no'; })()"),
        "168: the duplicate saves are gone from HTMLElement.prototype; the authoritative homes on Node.prototype and Element.prototype serve through the chain");
    Check(B168("(function(){ var d = document.getElementById('div168'); var desc = Object.getOwnPropertyDescriptor(Element.prototype, 'localName'); var orig = desc.get; var patched = 0; Object.defineProperty(Element.prototype, 'localName', { get: function() { patched++; return orig.call(this); }, configurable: true, enumerable: true }); var v = d.localName; Object.defineProperty(Element.prototype, 'localName', desc); return patched === 1 && v === 'div' ? 'yes' : 'no'; })()"),
        "168: a page patch of Element.prototype.localName governs lookup (patch governance for the unified surface)");
    // S2b: the minimal SVG chain.
    Check(B168("(function(){ var a = document.getElementById('svga168'); return typeof SVGElement === 'function' && typeof SVGAElement === 'function' && Object.getPrototypeOf(SVGElement.prototype) === Element.prototype && a instanceof SVGAElement && a instanceof SVGElement && a instanceof Element && !(a instanceof HTMLElement) && Object.prototype.hasOwnProperty.call(SVGAElement.prototype, 'href') && Object.prototype.hasOwnProperty.call(SVGAElement.prototype, 'rel') ? 'yes' : 'no'; })()"),
        "168: the SVG chain exists -- SVGElement parents on Element.prototype and an SVG anchor is an SVGAElement, not an HTMLElement; href/rel are homed on SVGAElement.prototype");
    Check(B168("(function(){ var a = document.getElementById('svga168'); var b = document.getElementById('svga168b'); var h = a.href; return typeof h === 'object' && h instanceof SVGAnimatedString && Object.prototype.toString.call(h) === '[object SVGAnimatedString]' && h.baseVal === '/sv' && h.animVal === '/sv' && a.href === h && b.href.baseVal === 'rel/page.html' ? 'yes' : 'no'; })()"),
        "168: SVGAElement.href is a stable per-node SVGAnimatedString whose baseVal is the raw attribute value (Chrome-measured: not URL-resolved)");
    Check(B168("(function(){ var a = document.getElementById('svga168'); a.href.baseVal = '/sv2'; var set = a.getAttribute('href') === '/sv2'; var before = a.rel === 'srel'; a.rel = 'srel2'; return set && before && a.getAttribute('rel') === 'srel2' && a.rel === 'srel2' ? 'yes' : 'no'; })()"),
        "168: setting baseVal writes the href attribute; rel reflects both ways from SVGAElement.prototype");
    Check(B168("(function(){ var r = document.getElementById('rect168'); return r instanceof SVGElement && typeof r.dataset === 'object' && typeof r.style === 'object' && typeof r.focus === 'function' && typeof r.hidden === 'undefined' && typeof r.lang === 'undefined' && Object.prototype.hasOwnProperty.call(SVGElement.prototype, 'focus') ? 'yes' : 'no'; })()"),
        "168: an SVG element serves the mixin surface from SVGElement.prototype and no longer borrows the HTMLElement surface (hidden/lang absent, not brand-throwing)");

    Console.WriteLine("interface migration S3 checks passed");
}
else Console.WriteLine("168: skipped (no Lexbor/JSC)");
    }

    // ---- 169. Interface migration S4: facade classification
    internal static async Task Section169()
    {
// ---- 169. Interface migration S4: facade classification
// across consumers (tasks-lists/youtube-capability-
// programme.md, interface-exposure coherence thread; the
// advisor consultation's S4: the bindings-level distinction
// first, managed-model changes only where the representation
// prevents coherence). The consumer census (recorded in the
// ledger's S4 entry) enumerated every consumer of node-kind /
// classification truth across the bindings and the engine.
// Three product consumers still answered classification
// questions from raw records or private derivations, and all
// three now compose the classification: (a) the insertion
// funnel (InsertChild, and CallPrepend's splice-count
// arithmetic) tested the bindings fragmentIds set alone,
// while the classification's fragment population is the
// tracked fragments plus template contents (the facade
// record) -- the population GetNodeType and the Fragment
// brand compose since S3; the producer-maintained invariant
// (every script door to a template content registers its id
// in fragmentIds first) made the answers agree, and is no
// longer load-bearing; a shadow root is not spliced -- it
// falls through to the facade Insert, which rejects it, as
// before. (b) The clone and import consumers carried a
// clone's fragment classification over only when the source
// id sat in fragmentIds (clone) or in fragmentIds / the
// facade template record (import), and CloneNodeTree copied
// a shadow root's store name onto its clone: a shadow root's
// clone read as an element named #shadow-root where Chrome
// produces a DocumentFragment; the carry-over now reads the
// source's classification and the clone takes the fragment
// store name. (c) GetNodeName derived a fragment's name from
// DisplayName's case mapping, which uppercases the facade's
// "#document-fragment" store name; the fragment-shaped names
// now answer from the classification. (2) Template contents in the ENGINE, verified not
// assumed: no boxes (zero rect), unreachable from document
// queries, no script execution at parse or on stamping, no
// custom-element upgrade while inert, upgrade on entry when
// stamped. (3) X5 detached documents: the census evidence
// records the boundary -- the facade has exactly one
// Document node and no API mints another, and the
// registered Document implementations are main-document-
// bound (getElementById searches the page document,
// activeElement reads page focus, elementFromPoint reads
// the page layout), so no bindings-level distinction gives
// the registered operations a node to act on; the island
// face is pinned as it stands (membership true, the island's
// own surface serving its own tree, the registered Document
// and Node surfaces absent on the island and rejecting it
// when borrowed), as the recorded S4 outcome for X5.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server169 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok169"));
    server169.SetRoot("""
        <html><head><title>169</title></head><body>
        <div id="host169"></div>
        <span id="plain169">x</span>
        <template id="tpl169"><span id="inside169">in</span><script>window.__tplScript169 = (window.__tplScript169 || 0) + 1;</script><x-s4169 id="ce169"></x-s4169></template>
        <div id="shhost169"></div>
        <script>
        window.__ceCtor169 = 0;
        customElements.define('x-s4169', class extends HTMLElement { constructor() { super(); window.__ceCtor169++; } });
        </script>
        </body></html>
        """);
    var fetcher169 = new PageFetcher();
    using var view169 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher169), fetcher169, networkGrant);
    await view169.NavigateAsync(new Uri($"http://127.0.0.1:{server169.Port}/"));
    await view169.RunScriptsAsync();
    string S169(string s) => view169.Evaluate(s) as string ?? "";
    bool B169(string s) => S169(s) == "yes";
    // The Polymer conditional traversal, unchanged (the
    // section-163 expressions on this section's page).
    Check(B169("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.body); return found.indexOf('id:inside169') < 0 && found.indexOf('id:plain169') >= 0 ? 'yes' : 'no'; })()"),
        "169: the Polymer conditional traversal completes unchanged; the walk does not reach template content");
    // Template inertness in the engine: reach, geometry,
    // script execution and upgrade, verified on the live
    // page state (the census's engine rows).
    Check(B169("(function(){ return document.querySelector('#inside169') === null && document.getElementById('inside169') === null && document.querySelector('#ce169') === null ? 'yes' : 'no'; })()"),
        "169: document queries do not reach template content (the engine's descendant walks never enter a contents fragment)");
    Check(B169("(function(){ var s = document.getElementById('tpl169').content.querySelector('#inside169'); var r = s.getBoundingClientRect(); var p = document.getElementById('plain169').getBoundingClientRect(); return r.width === 0 && r.height === 0 && p.height > 0 ? 'yes' : 'no'; })()"),
        "169: template content generates no boxes (zero rect beside a laid-out light-tree span)");
    Check(B169("(function(){ return typeof window.__tplScript169 === 'undefined' ? 'yes' : 'no'; })()"),
        "169: a script inside template content does not execute at parse (the pass's script collection never reaches it)");
    Check(B169("(function(){ return window.__ceCtor169 === 0 ? 'yes' : 'no'; })()"),
        "169: a custom element inside template content is not upgraded while inert");
    // The insertion funnel composes the classification: all
    // three fragment-shaped kinds agree between the
    // classification faces and the insertion behaviour.
    Check(B169("(function(){ var c = document.getElementById('tpl169').content; return c.nodeType === 11 && c instanceof DocumentFragment && !(c instanceof Element) && Object.getPrototypeOf(c) === DocumentFragment.prototype ? 'yes' : 'no'; })()"),
        "169: a template content's classification faces (nodeType, membership, identity) -- the population the insertion funnel now composes");
    Check(B169("(function(){ var f = document.createDocumentFragment(); var c = document.getElementById('tpl169').content; return f.nodeName === '#document-fragment' && c.nodeName === '#document-fragment' ? 'yes' : 'no'; })()"),
        "169: a fragment's and a template content's nodeName is #document-fragment (GetNodeName answers from the classification, not the case-mapped store name)");
    Check(B169("(function(){ var h = document.getElementById('host169'); var c = document.getElementById('tpl169').content; h.appendChild(c); return h.childNodes.length === 3 && c.childNodes.length === 0 && document.querySelector('#inside169') !== null ? 'yes' : 'no'; })()"),
        "169: appendChild of a template content splices its children into the host and leaves the content empty");
    for (int i = 0; i < 40; i++) { view169.PumpScriptTasks(); await Task.Delay(10); }
    Check(B169("(function(){ return typeof window.__tplScript169 === 'undefined' ? 'yes' : 'no'; })()"),
        "169: a script stamped out of template content still does not execute (template scripts are non-executable, at parse and on stamping)");
    Check(B169("(function(){ return window.__ceCtor169 === 1 && document.getElementById('ce169') instanceof HTMLElement ? 'yes' : 'no'; })()"),
        "169: a custom element stamped out of template content upgrades on entry into the tree");
    Check(B169("(function(){ function ids(h){ return Array.prototype.map.call(h.childNodes, function(n){ return n.id || n.nodeName; }).join(','); } var h = document.createElement('div'); var m = document.createElement('u'); m.id = 'm169'; h.appendChild(m); var f = document.createDocumentFragment(); var a = document.createElement('i'); a.id = 'a169'; f.appendChild(a); var b = document.createElement('b'); b.id = 'b169'; f.appendChild(b); h.insertBefore(f, m); var step1 = ids(h) === 'a169,b169,m169' && f.childNodes.length === 0; var f2 = document.createDocumentFragment(); var c2 = document.createElement('s'); c2.id = 'c169'; f2.appendChild(c2); h.replaceChild(f2, m); var step2 = ids(h) === 'a169,b169,c169'; return step1 && step2 ? 'yes' : 'no'; })()"),
        "169: insertBefore and replaceChild splice a document fragment's children in order and leave it empty");
    Check(B169("(function(){ function ids(h){ return Array.prototype.map.call(h.childNodes, function(n){ return n.id || n.nodeName; }).join(','); } var h = document.createElement('div'); var m = document.createElement('u'); m.id = 'pm169'; h.appendChild(m); var f = document.createDocumentFragment(); var a = document.createElement('i'); a.id = 'pa169'; f.appendChild(a); var z = document.createElement('s'); z.id = 'pz169'; h.prepend(f, z); var step1 = ids(h) === 'pa169,pz169,pm169'; var t = document.createElement('template'); t.innerHTML = '<i id=\"ta169\"></i><b id=\"tb169\"></b>'; var h2 = document.createElement('div'); var m2 = document.createElement('u'); m2.id = 'tm169'; h2.appendChild(m2); var z2 = document.createElement('s'); z2.id = 'tz169'; h2.prepend(t.content, z2); var step2 = ids(h2) === 'ta169,tb169,tz169,tm169'; return step1 && step2 ? 'yes' : 'no'; })()"),
        "169: prepend's splice-count arithmetic composes the same classification (fragment and template content arguments land in argument order)");
    Check(B169("(function(){ var h = document.getElementById('shhost169'); var sr = h.attachShadow({mode:'open'}); var inner = document.createElement('i'); sr.appendChild(inner); var threw = false; try { document.body.appendChild(sr); } catch (e) { threw = true; } return threw && h.shadowRoot === sr && sr.childNodes.length === 1 && sr.nodeType === 11 && sr instanceof DocumentFragment && !(sr instanceof Element) ? 'yes' : 'no'; })()"),
        "169: a shadow root is not spliced or inserted (the facade rejects its insertion, as before S4) and remains attached to its host");
    Check(B169("(function(){ var sr = document.getElementById('shhost169').shadowRoot; var cl = sr.cloneNode(true); return sr.nodeName === '#shadow-root' && cl.nodeType === 11 && cl instanceof DocumentFragment && !(cl instanceof Element) && !(cl instanceof ShadowRoot) && cl.nodeName === '#document-fragment' && cl.childNodes.length === 1 && Object.getPrototypeOf(cl) === DocumentFragment.prototype ? 'yes' : 'no'; })()"),
        "169: a shadow root's clone is a DocumentFragment with the fragment's name and its children (the clone consumer carries the source's classification)");
    Check(B169("(function(){ var sr = document.getElementById('shhost169').shadowRoot; var im = document.importNode(sr, true); return im.nodeType === 11 && im instanceof DocumentFragment && !(im instanceof Element) && im.nodeName === '#document-fragment' && im.childNodes.length === 1 ? 'yes' : 'no'; })()"),
        "169: an imported shadow root is a DocumentFragment (the import consumer composes the same classification)");
    // X5: the detached-document island face, pinned as the
    // recorded S4 boundary.
    Check(B169("(function(){ var d = document.implementation.createHTMLDocument('t'); return d instanceof Document && d instanceof Node && d instanceof EventTarget && d.nodeType === 9 && d.nodeName === '#document' ? 'yes' : 'no'; })()"),
        "169: X5 -- a detached document answers Document/Node/EventTarget membership true (the hasInstance marker arm)");
    Check(B169("(function(){ var d = document.implementation.createHTMLDocument('t'); var el = d.createElement('div'); el.id = 'det169'; d.body.appendChild(el); return d.getElementById('det169') === el && d.getElementById('plain169') === null && d.documentElement.tagName === 'HTML' && el.parentNode === d.body && el.ownerDocument === d ? 'yes' : 'no'; })()"),
        "169: X5 -- the island's own surface serves its own tree (createElement, getElementById scoped to the detached tree, documentElement, ownerDocument)");
    // F4 contract change (round 3, deliberate): the WPT
    // Document.body.html fixture prologue (createHTMLDocument +
    // removeChild(documentElement) + appendChild(html)) requires
    // document-level mutation on detached documents, so the four
    // Node mutation methods join the island's curated table --
    // the absence pin below now asserts them PRESENT (their
    // behaviour is pinned in section 365), while the genuinely
    // page-bound surfaces stay absent.
    Check(B169("(function(){ var d = document.implementation.createHTMLDocument('t'); return typeof d.querySelector === 'undefined' && typeof d.querySelectorAll === 'undefined' && typeof d.children === 'undefined' && typeof d.appendChild === 'function' && typeof d.removeChild === 'function' && typeof d.insertBefore === 'function' && typeof d.replaceChild === 'function' && typeof d.currentScript === 'undefined' && typeof d.activeElement === 'undefined' ? 'yes' : 'no'; })()"),
        "169: X5 -- the island keeps its curated table: page-bound surfaces absent, the four F4 mutation methods present");
    Check(B169("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var d = document.implementation.createHTMLDocument('t'); return tt(function () { Document.prototype.querySelector.call(d, 'div'); }) && tt(function () { Node.prototype.appendChild.call(d, document.createElement('div')); }) ? 'yes' : 'no'; })()"),
        "169: X5 -- the registered Document/Node operations borrowed onto a detached document reject with TypeError (the Document brand requires a facade document node; the recorded boundary)");

    Console.WriteLine("interface migration S4 checks passed");
}
else Console.WriteLine("169: skipped (no Lexbor/JSC)");
    }

    // Section 288: the IDL reflection sweep (surface 4). For every
    internal static async Task Section288()
    {
// Section 288: the IDL reflection sweep (surface 4). For every
// HTML element interface, every reflected attribute the HTML
// Standard's IDL declares is pinned round-trip (set IDL, the
// content attribute reads back per the spec mapping; set the
// content attribute, the IDL reads back), plus targeted pins
// for each typed-reflection rule (boolean presence, enumerated
// missing/invalid defaults, URL resolution, numeric
// parse/clamp edges, setter guards and throws). The normative
// reference is the section 288 ledger entry in the capability programme; section 288
// is owned by the reflection sweep and stays pinned here.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string reflPage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"></head><body>
        <select id="sel1"><option id="opt1">Plain</option><option id="opt2" label="Given">Other</option></select>
        <button id="btn1"></button>
        <div id="pop1" popover="manual">Pop</div>
        <form id="form1"></form>
        <input id="in1" type="text">
        <details id="det1"></details>
        <dialog id="dlg1"></dialog>
        <progress id="pg1"></progress>
        <meter id="mt1"></meter>
        <div id="host1"></div>
        </body></html>
        """;
    using var reflView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await reflView.LoadBytesAsync(Encoding.UTF8.GetBytes(reflPage));
    await reflView.RunScriptsAsync();
    reflView.Relayout(800, 600);
    object? REv(string script) => reflView.Evaluate(script);
    string RVal(string script)
    {
        var v = REv(script);
        return v is null ? "null" : v is bool b ? (b ? "true" : "false")
            : v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : v.ToString() ?? "null";
    }
    // The URL-resolution probes need a genuine document base: the
    // LoadBytesAsync view above has no navigation URL, so relative
    // references there fall back to the raw attribute (the
    // harness-only path). This second view serves the same page over
    // the stub transport at https://refl.test/dir/page.html.
    using var reflBaseView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new ReflStubFetcher(Encoding.UTF8.GetBytes(reflPage))), pageCapabilities: networkGrant);
    await reflBaseView.NavigateAsync(new Uri("https://refl.test/dir/page.html"));
    await reflBaseView.RunScriptsAsync();
    object? BEv(string script) => reflBaseView.Evaluate(script);
    string BVal(string script)
    {
        var v = BEv(script);
        return v is null ? "null" : v.ToString() ?? "null";
    }
    // One fresh detached element per probe, so no probe can
    // inherit state from another. The sweep registers IDL
    // names whose content attribute differs (htmlFor/for,
    // dateTime/datetime, ...); every probe below names the
    // content attribute explicitly.
    string SetIdlAttr(string tag, string prop, string attr, string jsValue) =>
        $"(() => {{ const el = document.createElement('{tag}'); el.{prop} = {jsValue}; return el.getAttribute('{attr}') ?? 'null'; }})()";
    string GetIdl(string tag, string prop, string attr, string attrValue) =>
        $"(() => {{ const el = document.createElement('{tag}'); el.setAttribute('{attr}', '{attrValue}'); return el.{prop}; }})()";
    // Plain string reflections: set IDL writes the content
    // attribute verbatim; a missing attribute reads "".
    var strRows = new (string Tag, string Prop, string Attr, string Value)[]
    {
        ("div", "title", "title", "Hello"), ("div", "lang", "lang", "en"),
        ("div", "accessKey", "accesskey", "k"), ("time", "dateTime", "datetime", "2026-01-02"),
        ("ol", "type", "type", "a"), ("li", "type", "type", "circle"),
        ("div", "align", "align", "center"), ("a", "target", "target", "_blank"),
        ("a", "download", "download", "f.txt"), ("a", "type", "type", "text/html"),
        ("a", "hreflang", "hreflang", "fr"), ("base", "target", "target", "_top"),
        ("meta", "name", "name", "author"), ("meta", "content", "content", "x"),
        ("meta", "media", "media", "screen"), ("meta", "scheme", "scheme", "s"),
        ("meta", "httpEquiv", "http-equiv", "refresh"), ("style", "media", "media", "print"),
        ("body", "bgColor", "bgcolor", "red"), ("h1", "align", "align", "left"),
        ("p", "align", "align", "right"), ("hr", "color", "color", "blue"),
        ("hr", "size", "size", "3"), ("hr", "width", "width", "50%"),
        ("blockquote", "cite", "cite", "https://c.test/q"), ("ins", "dateTime", "datetime", "2026-03-04"),
        ("q", "cite", "cite", "https://c.test/r"), ("a", "ping", "ping", "https://p.test/"),
        ("area", "alt", "alt", "A"), ("area", "coords", "coords", "1,2,3"),
        ("area", "shape", "shape", "rect"), ("area", "target", "target", "_self"),
        ("area", "download", "download", "g"), ("link", "media", "media", "screen"),
        ("link", "integrity", "integrity", "sha1"), ("link", "hreflang", "hreflang", "de"),
        ("link", "type", "type", "text/css"), ("link", "imageSrcset", "imagesrcset", "a 1x"),
        ("link", "imageSizes", "imagesizes", "10px"), ("source", "type", "type", "video/mp4"),
        ("source", "srcset", "srcset", "s 1x"), ("source", "sizes", "sizes", "5px"),
        ("source", "media", "media", "screen"), ("img", "alt", "alt", "pic"),
        ("img", "srcset", "srcset", "i 2x"), ("img", "sizes", "sizes", "9px"),
        ("img", "useMap", "usemap", "#m"), ("iframe", "name", "name", "f1"),
        ("iframe", "allow", "allow", "camera"), ("embed", "type", "type", "video/mp4"),
        ("embed", "width", "width", "300"), ("embed", "height", "height", "150"),
        ("object", "type", "type", "application/pdf"), ("object", "name", "name", "o1"),
        ("object", "width", "width", "200"), ("object", "height", "height", "100"),
        ("param", "name", "name", "p"), ("param", "value", "value", "v"),
        ("param", "type", "type", "t"), ("param", "valueType", "valuetype", "data"),
        ("map", "name", "name", "m1"), ("table", "summary", "summary", "s"),
        ("td", "headers", "headers", "h1"), ("td", "abbr", "abbr", "a"),
        ("form", "acceptCharset", "accept-charset", "utf-8"), ("form", "name", "name", "f"),
        ("form", "target", "target", "_blank"), ("label", "htmlFor", "for", "in1"),
        ("input", "accept", "accept", "image/*"), ("input", "alt", "alt", "go"),
        ("input", "dirName", "dirname", "d"), ("input", "name", "name", "n"),
        ("input", "pattern", "pattern", "a+"), ("input", "placeholder", "placeholder", "ph"),
        ("input", "step", "step", "2"), ("button", "name", "name", "b"),
        ("button", "formTarget", "formtarget", "_blank"), ("select", "name", "name", "s"),
        ("optgroup", "label", "label", "g"), ("textarea", "dirName", "dirname", "d"),
        ("textarea", "name", "name", "t"), ("textarea", "placeholder", "placeholder", "ph"),
        ("output", "name", "name", "o"), ("fieldset", "name", "name", "fs"),
        ("details", "name", "name", "dn"), ("legend", "align", "align", "center"),
        ("template", "htmlFor", "for", "in1"),
        ("template", "shadowRootCustomElementRegistry", "shadowrootcustomelementregistry", "r"),
        ("marquee", "behavior", "behavior", "slide"), ("marquee", "direction", "direction", "up"),
        ("marquee", "height", "height", "40"), ("marquee", "width", "width", "60"),
        ("frameset", "cols", "cols", "50%,*"), ("frameset", "rows", "rows", "10,*"),
        ("frame", "name", "name", "fr"), ("frame", "scrolling", "scrolling", "no"),
        ("frame", "marginHeight", "marginheight", "4"), ("frame", "marginWidth", "marginwidth", "6"),
        ("font", "face", "face", "serif"), ("font", "color", "color", "red"),
        ("font", "size", "size", "4"), ("html", "version", "version", "v"),
        ("script", "charset", "charset", "utf-8"), ("script", "event", "event", "onclick"),
        ("script", "htmlFor", "for", "b1"), ("track", "srclang", "srclang", "en"),
        ("track", "label", "label", "English"),
    };
    foreach (var row in strRows)
    {
        Check(RVal(SetIdlAttr(row.Tag, row.Prop, row.Attr, $"'{row.Value}'")) == row.Value,
            $"288: {row.Tag}.{row.Prop} = '{row.Value}' writes the {row.Attr} content attribute");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, row.Value)) == row.Value,
            $"288: {row.Attr} = '{row.Value}' reads back through {row.Tag}.{row.Prop}");
    }
    Check(RVal("(() => { const el = document.createElement('div'); return el.title; })()") == "",
        "288: a missing string attribute reads \"\"");
    Check(RVal("(() => { const el = document.createElement('div'); el.title = ''; return el.getAttribute('title'); })()") == "",
        "288: setting \"\" writes the empty content attribute");
    // Boolean reflections: presence. Set true writes the empty
    // attribute; set false removes it.
    var boolRows = new (string Tag, string Prop, string Attr)[]
    {
        ("div", "autofocus", "autofocus"), ("div", "inert", "inert"),
        ("ol", "reversed", "reversed"), ("ol", "compact", "compact"),
        ("ul", "compact", "compact"), ("menu", "compact", "compact"),
        ("dl", "compact", "compact"), ("hr", "noShade", "noshade"),
        ("input", "disabled", "disabled"), ("input", "multiple", "multiple"),
        ("input", "readOnly", "readonly"), ("input", "required", "required"),
        ("input", "alpha", "alpha"), ("input", "switch", "switch"),
        ("input", "defaultChecked", "checked"), ("button", "disabled", "disabled"),
        ("button", "formNoValidate", "formnovalidate"), ("form", "noValidate", "novalidate"),
        ("select", "disabled", "disabled"), ("select", "multiple", "multiple"),
        ("select", "required", "required"), ("optgroup", "disabled", "disabled"),
        ("option", "disabled", "disabled"), ("option", "defaultSelected", "selected"),
        ("textarea", "disabled", "disabled"), ("textarea", "readOnly", "readonly"),
        ("textarea", "required", "required"), ("fieldset", "disabled", "disabled"),
        ("link", "disabled", "disabled"), ("track", "default", "default"),
        ("img", "isMap", "ismap"), ("iframe", "allowFullscreen", "allowfullscreen"),
        ("video", "controls", "controls"), ("video", "loop", "loop"),
        ("video", "autoplay", "autoplay"), ("video", "defaultMuted", "muted"),
        ("video", "disableRemotePlayback", "disableremoteplayback"),
        ("video", "playsInline", "playsinline"), ("area", "noHref", "nohref"),
        ("frame", "noResize", "noresize"), ("marquee", "trueSpeed", "truespeed"),
        ("details", "open", "open"), ("dialog", "open", "open"),
    };
    foreach (var row in boolRows)
    {
        Check(RVal(SetIdlAttr(row.Tag, row.Prop, row.Attr, "true")) == "",
            $"288: {row.Tag}.{row.Prop} = true writes the empty {row.Attr} attribute");
        Check(RVal($"(() => {{ const el = document.createElement('{row.Tag}'); el.setAttribute('{row.Attr}', ''); el.{row.Prop} = false; return el.getAttribute('{row.Attr}') ?? 'null'; }})()") == "null",
            $"288: {row.Tag}.{row.Prop} = false removes the {row.Attr} attribute");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, "")) == "true",
            $"288: present {row.Attr} reads true through {row.Tag}.{row.Prop}");
    }
    Check(RVal("(() => { const el = document.createElement('div'); return el.autofocus; })()") == "false",
        "288: a missing boolean attribute reads false");
    // URL reflections: missing reads "", resolution against
    // the document base, failure reads "".
    var urlRows = new (string Tag, string Prop, string Attr, string Value)[]
    {
        ("blockquote", "cite", "cite", "https://c.test/q"), ("ins", "cite", "cite", "https://c.test/i"),
        ("q", "cite", "cite", "https://c.test/r"), ("object", "data", "data", "https://c.test/o.pdf"),
        ("frame", "src", "src", "https://c.test/f.html"), ("frame", "longDesc", "longdesc", "https://c.test/d"),
        ("video", "poster", "poster", "https://c.test/p.png"),
    };
    foreach (var row in urlRows)
    {
        Check(RVal(SetIdlAttr(row.Tag, row.Prop, row.Attr, $"'{row.Value}'")) == row.Value,
            $"288: {row.Tag}.{row.Prop} writes the {row.Attr} URL verbatim");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, row.Value)) == row.Value,
            $"288: absolute {row.Attr} resolves to itself through {row.Tag}.{row.Prop}");
    }
    Check(RVal("(() => { const el = document.createElement('blockquote'); return el.cite; })()") == "",
        "288: a missing URL attribute reads \"\"");
    Check(BVal("(() => { const el = document.createElement('img'); el.setAttribute('src', 'i/x.png'); return el.src; })()") == "https://refl.test/dir/i/x.png",
        "288: a relative URL resolves against the document base");
    // form.action / formAction: missing or empty reads the
    // document URL; otherwise resolve, failure reads raw.
    Check(RVal("document.createElement('form').action") == RVal("document.URL"),
        "288: a missing form action reads the document URL");
    Check(RVal("(() => { const el = document.createElement('form'); el.setAttribute('action', ''); return el.action; })()") == RVal("document.URL"),
        "288: an empty form action reads the document URL");
    Check(BVal("(() => { const el = document.createElement('button'); el.setAttribute('formaction', '/s'); return el.formAction; })()") == "https://refl.test/s",
        "288: formAction resolves against the document base");
    // Enumerated reflections: canonical keywords, missing
    // and invalid defaults per attribute.
    var enumRows = new (string Tag, string Prop, string Attr, string Valid, string Missing, string Invalid)[]
    {
        ("div", "dir", "dir", "RTL", "", ""),
        ("div", "enterKeyHint", "enterkeyhint", "Search", "", ""),
        ("div", "inputMode", "inputmode", "Email", "", ""),
        ("div", "popoverTargetAction", "popovertargetaction", "Show", "toggle", "toggle"),
        ("a", "referrerPolicy", "referrerpolicy", "No-Referrer", "", ""),
        ("img", "loading", "loading", "lazy", "eager", "eager"),
        ("img", "decoding", "decoding", "sync", "auto", "auto"),
        ("img", "fetchPriority", "fetchpriority", "high", "auto", "auto"),
        ("img", "crossOrigin", "crossorigin", "use-credentials", "null", "anonymous"),
        ("link", "fetchPriority", "fetchpriority", "low", "auto", "auto"),
        ("link", "crossOrigin", "crossorigin", "anonymous", "null", "anonymous"),
        ("link", "as", "as", "Image", "", ""),
        ("script", "fetchPriority", "fetchpriority", "high", "auto", "auto"),
        ("track", "kind", "kind", "Captions", "subtitles", "metadata"),
        ("td", "scope", "scope", "RowGroup", "auto", "auto"),
        ("form", "method", "method", "POST", "get", "get"),
        ("form", "enctype", "enctype", "multipart/form-data", "application/x-www-form-urlencoded", "application/x-www-form-urlencoded"),
        ("form", "autocomplete", "autocomplete", "off", "on", "on"),
        ("button", "formMethod", "formmethod", "dialog", "", "get"),
        ("input", "colorSpace", "colorspace", "display-p3", "limited-srgb", "limited-srgb"),
        ("input", "formEnctype", "formenctype", "text/plain", "", "application/x-www-form-urlencoded"),
        ("textarea", "wrap", "wrap", "hard", "soft", "soft"),
        ("video", "preload", "preload", "metadata", "metadata", "metadata"),
        ("dialog", "closedBy", "closedby", "none", "", ""),
        ("template", "shadowRootMode", "shadowrootmode", "closed", "", ""),
        ("template", "shadowRootSlotAssignment", "shadowrootslotassignment", "manual", "named", "named"),
        ("div", "popover", "popover", "manual", "null", ""),
        ("area", "referrerPolicy", "referrerpolicy", "same-origin", "", ""),
        ("iframe", "loading", "loading", "eager", "eager", "eager"),
        ("iframe", "referrerPolicy", "referrerpolicy", "origin", "", ""),
    };
    foreach (var row in enumRows)
    {
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, row.Valid)) == row.Valid.ToLowerInvariant(),
            $"288: {row.Attr} = '{row.Valid}' reads the canonical keyword through {row.Tag}.{row.Prop}");
        Check(RVal($"(() => {{ const el = document.createElement('{row.Tag}'); return el.{row.Prop}; }})()") == row.Missing,
            $"288: missing {row.Attr} reads '{row.Missing}' through {row.Tag}.{row.Prop}");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, "bogus-value")) == row.Invalid,
            $"288: invalid {row.Attr} reads '{row.Invalid}' through {row.Tag}.{row.Prop}");
    }
    // Numerics: defaults, clamps, ranges, setter guards and
    // the WebIDL throws (NaN/Infinity, negative where
    // forbidden, contentEditable keywords).
    var numRows = new (string Tag, string Prop, string Attr, string Missing, string Invalid, string Clamped)[]
    {
        ("ol", "start", "start", "1", "1", "-3"),
        ("li", "value", "value", "0", "0", "-3"),
        ("pre", "width", "width", "0", "0", "-5"),
        ("select", "size", "size", "0", "0", "4"),
        ("input", "maxLength", "maxlength", "-1", "-1", "10"),
        ("input", "minLength", "minlength", "-1", "-1", "10"),
        ("input", "size", "size", "20", "20", "30"),
        ("textarea", "cols", "cols", "20", "20", "40"),
        ("textarea", "rows", "rows", "2", "2", "8"),
        ("td", "colSpan", "colspan", "1", "1", "5"),
        ("td", "rowSpan", "rowspan", "1", "1", "5"),
        ("col", "span", "span", "1", "1", "5"),
        ("canvas", "width", "width", "300", "300", "640"),
        ("canvas", "height", "height", "150", "150", "480"),
        ("video", "width", "width", "0", "0", "640"),
        ("h1", "headingOffset", "headingoffset", "0", "0", "3"),
        ("marquee", "hspace", "hspace", "0", "0", "7"),
        ("marquee", "scrollAmount", "scrollamount", "6", "6", "9"),
        ("marquee", "scrollDelay", "scrolldelay", "85", "85", "60"),
    };
    foreach (var row in numRows)
    {
        Check(RVal($"(() => {{ const el = document.createElement('{row.Tag}'); return el.{row.Prop}; }})()") == row.Missing,
            $"288: missing {row.Attr} reads {row.Missing} through {row.Tag}.{row.Prop}");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, "bogus")) == row.Invalid,
            $"288: non-numeric {row.Attr} reads {row.Invalid} through {row.Tag}.{row.Prop}");
        Check(RVal(GetIdl(row.Tag, row.Prop, row.Attr, row.Clamped)) == row.Clamped,
            $"288: {row.Attr} = '{row.Clamped}' reads through {row.Tag}.{row.Prop}");
    }
    Check(RVal(GetIdl("td", "colSpan", "colspan", "0")) == "1",
        "288: colSpan clamps the 0 minimum up to 1");
    Check(RVal(GetIdl("td", "colSpan", "colspan", "2000")) == "1000",
        "288: colSpan clamps above 1000 down to 1000");
    Check(RVal(GetIdl("td", "rowSpan", "rowspan", "0")) == "0",
        "288: rowSpan keeps the 0 minimum");
    Check(RVal(GetIdl("h1", "headingOffset", "headingoffset", "99")) == "8",
        "288: headingOffset clamps to the 0-8 range");
    Check(RVal(SetIdlAttr("td", "colSpan", "colspan", "0")) == "0" && RVal(GetIdl("td", "colSpan", "colspan", "0")) == "1",
        "288: setting colSpan = 0 writes \"0\" but reads back clamped to 1");
    Check(RVal(SetIdlAttr("td", "rowSpan", "rowspan", "-3")) == "1" && RVal(GetIdl("td", "rowSpan", "rowspan", "-3")) == "1",
        "288: setting rowSpan = -3 falls back to the default 1");
    Check(RVal("(() => { try { document.createElement('input').maxLength = -5; return 'no-throw'; } catch (e) { return e.name; } })()") == "IndexSizeError",
        "288: a negative maxLength throws IndexSizeError");
    Check(RVal("(() => { try { document.createElement('input').size = 0; return 'no-throw'; } catch (e) { return e.name; } })()") == "IndexSizeError",
        "288: a zero input size throws IndexSizeError");
    Check(RVal("(() => { const el = document.createElement('progress'); el.max = 0; return el.getAttribute('max') ?? 'null'; })()") == "null",
        "288: setting progress max <= 0 is a no-op");
    Check(RVal("(() => { try { document.createElement('progress').max = NaN; return 'no-throw'; } catch (e) { return e.name; } })()") == "TypeError",
        "288: a non-finite gauge double throws TypeError");
    Check(RVal("(() => { try { document.createElement('meter').value = Infinity; return 'no-throw'; } catch (e) { return e.name; } })()") == "TypeError",
        "288: a non-finite meter value throws TypeError");
    Check(RVal("(() => { try { document.createElement('div').contentEditable = 'bogus'; return 'no-throw'; } catch (e) { return e.name; } })()") == "SyntaxError",
        "288: a bogus contentEditable keyword throws SyntaxError");
    // Marquee loop: parsed >= 1 else -1; setting only lands
    // for values > 0 or exactly -1.
    Check(RVal("document.createElement('marquee').loop") == "-1",
        "288: a missing loop reads -1");
    Check(RVal(GetIdl("marquee", "loop", "loop", "0")) == "-1",
        "288: loop = 0 reads -1");
    Check(RVal(GetIdl("marquee", "loop", "loop", "5")) == "5",
        "288: loop = 5 reads 5");
    Check(RVal(SetIdlAttr("marquee", "loop", "loop", "-1")) == "-1",
        "288: loop = -1 writes \"-1\"");
    Check(RVal("(() => { const el = document.createElement('marquee'); el.loop = 0; return el.getAttribute('loop') ?? 'null'; })()") == "null",
        "288: loop = 0 writes nothing");
    // Prose-defined globals: hidden, translate, draggable,
    // spellcheck, contentEditable, tabIndex, autocapitalize,
    // writingSuggestions, autocorrect.
    Check(RVal("document.createElement('div').hidden") == "false",
        "288: a missing hidden reads false");
    Check(RVal(GetIdl("div", "hidden", "hidden", "until-found")) == "until-found"
        && RVal(GetIdl("div", "hidden", "hidden", "UNTIL-FOUND")) == "until-found",
        "288: hidden = until-found reads back (ASCII case-insensitive)");
    Check(RVal(GetIdl("div", "hidden", "hidden", "yes")) == "true",
        "288: any other present hidden value reads true");
    Check(RVal("(() => { const el = document.createElement('div'); el.hidden = 'until-found'; return el.getAttribute('hidden'); })()") == "until-found",
        "288: hidden = 'until-found' writes the keyword");
    Check(RVal("(() => { const el = document.createElement('div'); el.setAttribute('hidden', ''); el.hidden = false; return el.getAttribute('hidden') ?? 'null'; })()") == "null",
        "288: hidden = false removes the attribute");
    Check(RVal("document.createElement('div').translate") == "true",
        "288: translation defaults to enabled");
    Check(RVal(GetIdl("div", "translate", "translate", "no")) == "false",
        "288: translate = no reads false");
    Check(RVal(SetIdlAttr("div", "translate", "translate", "false")) == "no",
        "288: translate = false writes \"no\"");
    Check(RVal("document.createElement('img').draggable") == "true",
        "288: images are draggable by default");
    Check(RVal("document.createElement('div').draggable") == "false",
        "288: divs are not draggable by default");
    Check(RVal("(() => { const a = document.createElement('a'); a.setAttribute('href', 'https://a.test/'); return a.draggable; })()") == "true",
        "288: links with href are draggable by default");
    Check(RVal("document.createElement('div').spellcheck") == "true",
        "288: spellcheck defaults to true");
    Check(RVal(GetIdl("div", "spellcheck", "spellcheck", "false")) == "false",
        "288: spellcheck = false reads false");
    Check(RVal("document.createElement('div').contentEditable") == "inherit",
        "288: contentEditable defaults to inherit");
    Check(RVal(GetIdl("div", "contentEditable", "contenteditable", "")) == "true",
        "288: empty contenteditable reads true");
    Check(RVal("(() => { const el = document.createElement('div'); el.contentEditable = 'inherit'; return el.getAttribute('contenteditable') ?? 'null'; })()") == "null",
        "288: contentEditable = inherit removes the attribute");
    Check(RVal("document.createElement('div').tabIndex") == "-1",
        "288: a div's default tabIndex is -1");
    Check(RVal("(() => { const a = document.createElement('a'); a.setAttribute('href', 'https://a.test/'); return a.tabIndex; })()") == "0",
        "288: a linked anchor's default tabIndex is 0");
    Check(RVal(GetIdl("input", "tabIndex", "tabindex", "3")) == "3",
        "288: an explicit tabindex reads through");
    Check(RVal("document.createElement('div').autocapitalize") == "",
        "288: autocapitalize defaults to \"\"");
    Check(RVal("document.createElement('div').writingSuggestions") == "true",
        "288: writingSuggestions defaults to true");
    Check(RVal("document.createElement('div').autocorrect") == "true",
        "288: autocorrect defaults to true");
    // input type: limited to known values, text default.
    Check(RVal("document.createElement('input').type") == "text",
        "288: a missing input type reads text");
    Check(RVal(GetIdl("input", "type", "type", "TEXT")) == "text",
        "288: input type lowercases the keyword");
    Check(RVal(GetIdl("input", "type", "type", "bogus")) == "text",
        "288: an invalid input type falls back to text");
    // button type/command: the submit default and the custom
    // command state.
    Check(RVal("document.createElement('button').type") == "submit",
        "288: a missing button type reads submit");
    Check(RVal(GetIdl("button", "type", "type", "reset")) == "reset",
        "288: button type = reset reads reset");
    Check(RVal("(() => { const el = document.createElement('button'); el.setAttribute('type', 'auto'); el.setAttribute('command', 'show-modal'); return el.type; })()") == "button",
        "288: auto with a command reads button");
    Check(RVal("(() => { const sel = document.createElement('select'); const el = document.createElement('button'); el.setAttribute('type', 'auto'); sel.appendChild(el); return el.type; })()") == "button",
        "288: auto in a select reads button (a select parent is never a submit button)");
    Check(RVal(GetIdl("button", "command", "command", "show-modal")) == "show-modal",
        "288: a known command reads its keyword");
    Check(RVal(GetIdl("button", "command", "command", "bogus")) == "",
        "288: an unknown command reads \"\"");
    Check(RVal(GetIdl("button", "command", "command", "--custom")) == "--custom",
        "288: a custom -- command reads its value");
    // autocomplete: content attribute verbatim, missing "on".
    Check(RVal("document.createElement('input').autocomplete") == "on",
        "288: a missing autocomplete reads on");
    Check(RVal(GetIdl("input", "autocomplete", "autocomplete", "email")) == "email",
        "288: autocomplete reads the attribute verbatim");
    // Referrer policy on script was a plain string; it is an
    // enumerated reflection.
    Check(RVal(GetIdl("script", "referrerPolicy", "referrerpolicy", "No-Referrer")) == "no-referrer",
        "288: script referrerPolicy lowercases the keyword");
    Check(RVal(GetIdl("script", "referrerPolicy", "referrerpolicy", "bogus")) == "",
        "288: an invalid script referrerPolicy reads \"\"");
    // option label: the attribute, else the option's text.
    Check(RVal("document.getElementById('opt1').label") == "Plain",
        "288: an option label falls back to the option text");
    Check(RVal("document.getElementById('opt2').label") == "Given",
        "288: an option label reads the attribute first");
    // Element references: commandForElement / popoverTargetElement.
    Check(RVal("(() => { const b = document.getElementById('btn1'); b.popoverTargetElement = document.getElementById('pop1'); return b.getAttribute('popovertarget'); })()") == "",
        "288: setting popoverTargetElement writes the empty attribute");
    Check(RVal("(() => { const b = document.getElementById('btn1'); b.popoverTargetElement = document.getElementById('pop1'); return b.popoverTargetElement.id; })()") == "pop1",
        "288: an explicitly set popoverTargetElement reads back");
    Check(RVal("(() => { const b = document.getElementById('btn1'); b.popoverTargetElement = null; return (b.popoverTargetElement ?? 'null') + '/' + (b.getAttribute('popovertarget') ?? 'null'); })()") == "null/null",
        "288: clearing popoverTargetElement removes the attribute and reads null");
    Check(RVal("(() => { const b = document.createElement('button'); b.setAttribute('commandfor', 'in1'); return b.commandForElement.id; })()") == "in1",
        "288: commandForElement resolves the id content attribute");
    Check(RVal("document.createElement('button').commandForElement") == "null",
        "288: a missing commandForElement reads null");
    // New interfaces and the datalist routing fix: every
    // interface the sweep adds is constructible with its
    // prototype, and datalist is no longer unknown.
    var ifaceRows = new (string Tag, string Iface)[]
    {
        ("body", "HTMLBodyElement"), ("table", "HTMLTableElement"),
        ("caption", "HTMLTableCaptionElement"), ("col", "HTMLTableColElement"),
        ("colgroup", "HTMLTableColElement"), ("thead", "HTMLTableSectionElement"),
        ("tbody", "HTMLTableSectionElement"), ("tfoot", "HTMLTableSectionElement"),
        ("tr", "HTMLTableRowElement"), ("td", "HTMLTableCellElement"),
        ("th", "HTMLTableCellElement"), ("object", "HTMLObjectElement"),
        ("video", "HTMLVideoElement"), ("blockquote", "HTMLQuoteElement"),
        ("q", "HTMLQuoteElement"), ("ins", "HTMLModElement"),
        ("del", "HTMLModElement"), ("ol", "HTMLOListElement"),
        ("ul", "HTMLUListElement"), ("menu", "HTMLMenuElement"),
        ("dl", "HTMLDListElement"), ("pre", "HTMLPreElement"),
        ("p", "HTMLParagraphElement"), ("h2", "HTMLHeadingElement"),
        ("hr", "HTMLHRElement"), ("div", "HTMLDivElement"),
        ("br", "HTMLBRElement"), ("map", "HTMLMapElement"),
        ("param", "HTMLParamElement"), ("font", "HTMLFontElement"),
        ("marquee", "HTMLMarqueeElement"), ("frameset", "HTMLFrameSetElement"),
        ("frame", "HTMLFrameElement"), ("dir", "HTMLDirectoryElement"),
        ("html", "HTMLHtmlElement"), ("meta", "HTMLMetaElement"),
        ("style", "HTMLStyleElement"), ("legend", "HTMLLegendElement"),
        ("optgroup", "HTMLOptGroupElement"), ("time", "HTMLTimeElement"),
        ("datalist", "HTMLDataListElement"), ("xyz", "HTMLUnknownElement"),
    };
    foreach (var row in ifaceRows)
    {
        Check(RVal($"document.createElement('{row.Tag}') instanceof {row.Iface}") == "true",
            $"288: createElement('{row.Tag}') is a {row.Iface}");
    }
}
else Console.WriteLine("288: skipped (native engines unavailable)");
    }
}
