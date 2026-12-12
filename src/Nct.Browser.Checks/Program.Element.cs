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

/// <summary>Section 132's fetcher: an inline SVG sprite (a defs
/// rect and a parsed use) plus a plain HTML div, for the
/// namespace attribute surface checks.</summary>
sealed class Svg132Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<svg id=\"s\" width=\"120\" height=\"120\"><defs><rect id=\"shape\" width=\"30\" height=\"40\"/></defs><use id=\"u\" href=\"#shape\"/></svg>"
        + "<div id=\"plain\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class CE141Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-app141 id=\"app\"><template id=\"t\"><template is=\"dom-if\" data-y=\"2\"></template><span>x</span></template></x-app141>"
        + "<div id=\"d\" class=\"a\" title=\"t\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 132. Namespace attribute surface (tranche 3, item 3;
    internal static async Task Section132()
    {
// ---- 132. Namespace attribute surface (tranche 3, item 3;
// the watch player bundle's blocker). The engine store keeps
// plain attributes under their qualified name and namespaced
// ones under a control-character key encoding
// (namespace, localName, prefix), so the two never collide;
// plain getAttribute(qualifiedName) still finds a namespaced
// attribute (the SVG painter's xlink:href lookup depends on
// it). Element namespaceURI/prefix/localName read from the
// node's store namespace and name.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nsFetch = new Svg132Fetcher();
    using var nsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nsFetch), nsFetch, pageCapabilities: networkGrant);
    await nsView.NavigateAsync(new Uri("https://ns132.test/page"));
    await nsView.RunScriptsAsync();
    string NEv(string s) => nsView.Evaluate(s) as string ?? "";
    bool NB(string s) => NEv(s) == "yes";
    string NProbe(string expr) => NEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");
    Check(NB("(function(){ var el = document.getElementById('plain'); return ['setAttributeNS','getAttributeNS','hasAttributeNS','removeAttributeNS','getAttributeNodeNS','setAttributeNodeNS','getAttributeNode','setAttributeNode'].every(function (k) { return typeof el[k] === 'function'; }) ? 'yes' : 'no'; })()"), "132: the namespace attribute surface exists on Element");
    Check(NB("(function(){ var svg = document.getElementById('s'); var rect = document.getElementById('shape'); return svg.namespaceURI === 'http://www.w3.org/2000/svg' && svg.localName === 'svg' && svg.prefix === null && rect.namespaceURI === 'http://www.w3.org/2000/svg' && rect.localName === 'rect' ? 'yes' : 'no'; })()"), "132: parsed SVG elements carry their namespace, localName and null prefix");
    Check(NB("(function(){ var d = document.getElementById('plain'); return d.namespaceURI === 'http://www.w3.org/1999/xhtml' && d.localName === 'div' && d.prefix === null ? 'yes' : 'no'; })()"), "132: parsed HTML elements read the XHTML namespace");
    Check(NB("(function(){ var u = document.createElementNS('http://www.w3.org/2000/svg', 'use'); return u.namespaceURI === 'http://www.w3.org/2000/svg' && u.localName === 'use' ? 'yes' : 'no'; })()"), "132: createElementNS elements carry their namespace and local name");
    Check(NB("(function(){ var u = document.getElementById('u'); u.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#shape'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'href') === '#shape' && u.getAttribute('xlink:href') === '#shape' && u.hasAttributeNS('http://www.w3.org/1999/xlink', 'href') === true && u.hasAttribute('xlink:href') === true ? 'yes' : 'no'; })()"), "132: setAttributeNS is readable through getAttributeNS and plain getAttribute(qualifiedName)");
    Check(NB("(function(){ var u = document.getElementById('u'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'title') === null && u.getAttributeNS('urn:other', 'href') === null && u.hasAttributeNS('urn:other', 'href') === false ? 'yes' : 'no'; })()"), "132: absent (namespace, localName) pairs read null / false");
    Check(NB("(function(){ var u = document.getElementById('u'); var a = u.getAttributeNodeNS('http://www.w3.org/1999/xlink', 'href'); return a !== null && a.value === '#shape' && a.name === 'xlink:href' && a.localName === 'href' && a.prefix === 'xlink' && a.namespaceURI === 'http://www.w3.org/1999/xlink' && a.ownerElement === u && a.specified === true ? 'yes' : 'no'; })()"), "132: getAttributeNodeNS returns an Attr with the full namespace identity");
    Check(NB("(function(){ var u = document.getElementById('u'); u.removeAttributeNS('http://www.w3.org/1999/xlink', 'href'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'href') === null && u.getAttribute('xlink:href') === null ? 'yes' : 'no'; })()"), "132: removeAttributeNS removes it from both lookup paths");
    Check(NB("(function(){ var el = document.getElementById('plain'); var at = document.createAttributeNS('urn:test', 't:flag'); at.value = 'on'; var old = el.setAttributeNodeNS(at); return old === null && el.getAttributeNS('urn:test', 'flag') === 'on' && at.ownerElement === el ? 'yes' : 'no'; })()"), "132: setAttributeNodeNS attaches a created Attr and reports no replaced node");
    Check(NB("(function(){ var el = document.getElementById('plain'); el.setAttributeNS(null, 'data-ns', 'v'); return el.getAttribute('data-ns') === 'v' && el.getAttributeNS(null, 'data-ns') === 'v' && el.getAttributeNS('', 'data-ns') === 'v' ? 'yes' : 'no'; })()"), "132: a null namespace is the empty namespace (plain attribute semantics)");
    Check(NProbe("(function(){ var el = document.getElementById('plain'); el.setAttributeNS(null, 'p:bad', 'v'); return 'no-throw'; })()").StartsWith("ERR"), "132: a prefixed qualified name with a null namespace throws");
    Check(NProbe("(function(){ var el = document.getElementById('plain'); el.setAttributeNS('http://www.w3.org/2000/xmlns/', 'xmlns:foo', 'urn:x'); return el.getAttributeNS('http://www.w3.org/2000/xmlns/', 'foo'); })()") == "urn:x", "132: the XMLNS namespace accepts xmlns-prefixed declarations");
    // End to end: an SVG <use> built entirely through the NS
    // surface joins the document, lays out as the svg replaced
    // leaf, and its xlink:href resolves through the painter's
    // plain-name lookup at the engine level.
    var before132 = nsView.Layout!.Fragments.Count;
    nsView.Evaluate("(function(){ var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('width', '120'); svg.setAttribute('height', '120'); var use = document.createElementNS('http://www.w3.org/2000/svg', 'use'); use.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#shape'); svg.appendChild(use); document.body.appendChild(svg); return 'ok'; })()");
    nsView.Relayout(1024, 768);
    var useNode = nsView.Document!.Descendants(nsView.Document.DocumentNode).FirstOrDefault(n => n.Name == "use" && n.GetAttribute("xlink:href") == "#shape");
    Check(useNode is not null && nsView.Layout!.Fragments.Count > before132, "132: an NS-built svg <use> joins the tree, lays out, and its xlink:href resolves by plain name");
}
else Console.WriteLine("132: skipped (no Lexbor/JSC)");
    }

    // ---- 141. Element.attributes + NamedNodeMap (the kevlar
    internal static async Task Section141()
    {
// ---- 141. Element.attributes + NamedNodeMap (the kevlar
// ytd-app upgrade fix): NCT had get/setAttribute and
// getAttributeNode but no attributes property at all --
// el.attributes read undefined on every element. Polymer's
// template parse (_parseTemplateChildNodes in the served kevlar
// bundle) reads a nested template element's attributes.length
// unguarded while constructing against the PARSED element (its
// light DOM carries the template child), so the define-time
// upgrade died in the constructor with "undefined is not an
// object (evaluating 'N.attributes.length')" and the element was
// marked failed; a bare createElement product never runs that
// parse during construction, which is why fresh construction
// completed in A3.4. The fixture reproduces the discriminated
// condition (a parsed element, define-time upgrade, the parse in
// the constructor) plus the direct map surface. Diagnosis record:
// tasks-lists/youtube-capability-programme.md.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ce141Fetch = new CE141Fetcher();
    using var view141 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ce141Fetch), ce141Fetch, networkGrant);
    await view141.NavigateAsync(new Uri("https://ce141.test/"));
    await view141.RunScriptsAsync();
    string S141(string s) => view141.Evaluate(s) as string ?? "";
    bool B141(string s) => S141(s) == "yes";
    _ = S141("(function(){ window.__r141 = {}; try {"
        + " class XApp141 extends HTMLElement {"
        + "   constructor() { super();"
        + "     var tpl = this.querySelector('template');"
        + "     var content = tpl.content;"
        + "     for (var n = content.firstChild; n; n = n.nextSibling) {"
        + "       if (n.localName === 'template') {"
        + "         var is = n.getAttribute('is');"
        + "         if (is === 'dom-if' || is === 'dom-repeat') {"
        + "           window.__r141.count = n.attributes.length;"
        + "           var first = n.attributes[0];"
        + "           window.__r141.firstName = first && first.name; window.__r141.firstValue = first && first.value;"
        + "           window.__r141.fromNames = Array.from(n.attributes).map(function(a){ return a.name; }).join(',');"
        + "         }"
        + "       }"
        + "     }"
        + "     window.__r141.ctorDone = true;"
        + "   }"
        + "   connectedCallback() { window.__r141.connected = true; }"
        + " }"
        + " window.__XApp141 = XApp141;"
        + " customElements.define('x-app141', XApp141);"
        + " } catch (e) { window.__r141.error = e.name + ': ' + e.message; }"
        + " return 'done'; })()");
    Check(B141("(function(){ return (window.__r141.ctorDone === true && !window.__r141.error) ? 'yes' : 'no'; })()"),
        "141: define-time upgrade of a parsed element whose constructor performs the Polymer template-child attribute parse completes (the kevlar ytd-app failure shape)");
    Check(B141("(function(){ var r = window.__r141; return (r.count === 2 && r.firstName === 'is' && r.firstValue === 'dom-if' && r.fromNames === 'is,data-y') ? 'yes' : 'no'; })()"),
        "141: the constructor's attribute reads are correct -- length, indexed destructure of name/value, and Array.from over the map");
    Check(B141("(function(){ return (window.__r141.connected === true && document.getElementById('app') instanceof window.__XApp141) ? 'yes' : 'no'; })()"),
        "141: the upgraded parsed element is an instance of its class and its connectedCallback ran");
    Check(B141("(function(){ try { return (typeof document.getElementById('t').attributes === 'object' && document.getElementById('t').attributes.length === 1) ? 'yes' : 'no'; } catch (e) { return 'threw'; } })()"),
        "141: a parsed template element's attributes.length reads without throwing (the exact expression species that threw on kevlar)");
    Check(B141("(function(){ var e = document.getElementById('d'); return (typeof NamedNodeMap === 'function' && e.attributes === e.attributes && e.attributes instanceof NamedNodeMap) ? 'yes' : 'no'; })()"),
        "141: el.attributes is one stable object per element and an instance of the NamedNodeMap interface");
    Check(B141("(function(){ var m = document.getElementById('d').attributes; return (m.length === 3 && m[0].name === 'id' && m[1].name === 'class' && m[2].name === 'title' && m.item(1).name === 'class' && m.item(99) === null) ? 'yes' : 'no'; })()"),
        "141: the map enumerates the parsed attributes in order through indexed access and item(), with item() out of range returning null");
    Check(B141("(function(){ var m = document.getElementById('d').attributes; return (m['title'].value === 't' && m.getNamedItem('class').value === 'a' && m.getNamedItem('nope') === null) ? 'yes' : 'no'; })()"),
        "141: named access and getNamedItem resolve values; a missing name returns null");
    Check(B141("(function(){ var e = document.getElementById('d'); var m = e.attributes; e.setAttribute('data-z', '9'); var a = m.length; e.removeAttribute('data-z'); return (a === 4 && m.length === 3) ? 'yes' : 'no'; })()"),
        "141: the map is live -- setAttribute/removeAttribute move the same map object's length");
    Check(B141("(function(){ var e = document.getElementById('d'); var at = document.createAttribute('data-new'); at.value = 'v1'; var prev = e.attributes.setNamedItem(at); var got = e.getAttribute('data-new'); var rem = e.attributes.removeNamedItem('data-new'); var gone = e.getAttribute('data-new') === null && e.attributes.length === 3; var threw = 'no'; try { e.attributes.removeNamedItem('nope'); } catch (err) { threw = err.name; } return (prev === null && got === 'v1' && rem !== null && rem.name === 'data-new' && rem.value === 'v1' && gone && threw === 'NotFoundError') ? 'yes' : 'no'; })()"),
        "141: setNamedItem/removeNamedItem round-trip through document.createAttribute; removing a missing name throws NotFoundError");
    Check(B141("(function(){ var b = document.createElement('div'); var r1 = b.hasAttributes() === false; b.setAttribute('a', '1'); var r2 = b.hasAttributes() === true; b.removeAttribute('a'); var r3 = b.hasAttributes() === false; var r4 = document.getElementById('d').hasAttributes() === true; return (r1 && r2 && r3 && r4) ? 'yes' : 'no'; })()"),
        "141: hasAttributes tracks attribute presence (the guarded companion read in Polymer's template parse)");
    Check(B141("(function(){ window.__bare141 = {}; class XBare141 extends HTMLElement { constructor() { super(); window.__bare141.len = this.attributes.length; } } customElements.define('x-bare141', XBare141); var el = document.createElement('x-bare141'); return (window.__bare141.len === 0 && el instanceof XBare141) ? 'yes' : 'no'; })()"),
        "141: a bare createElement product's constructor reads this.attributes.length === 0 without throwing (the fresh-construction side)");
    Console.WriteLine("NamedNodeMap checks passed");
}
else Console.WriteLine("141: skipped (no Lexbor/JSC)");
    }

    // ---- 167. Interface migration S2: the 47 ElementValues table
    internal static async Task Section167()
    {
// ---- 167. Interface migration S2: the 47 ElementValues table
// accessors move home (tasks-lists/youtube-capability-
// programme.md, interface-exposure coherence thread). Node's
// four are registered on Node.prototype (Node brand), Element's
// eleven plus assignedSlot on Element.prototype (Element
// brand), assignedSlot also on Text.prototype (Text brand),
// dataset and style on HTMLElement.prototype (Element brand --
// their mixins cover every element kind), lang / hidden /
// offsetWidth / offsetHeight on HTMLElement.prototype
// (HTMLElement brand), and the per-element-interface accessors
// on their individual interfaces under per-interface brands,
// behind dedicated wrapper classes spliced onto the interface
// prototypes; the shared element class now splices onto
// HTMLElement.prototype, so the character-data chains no
// longer pass a serving copy of the HTMLElement-homed members.
// The S0 inventory's over-serving corrections land in the same
// change: checked is input-only, selection* is input+textarea,
// the validity set is input/button/textarea/select/fieldset/
// output (form excluded, fieldset and output included), the
// rel gate gains form, labels serves the labelable set only,
// and value's population extends to data/li/option/output with
// input's max/min as string reflections. The checks pin the
// three faces per family -- absent where Chrome leaves them
// absent, present and serving on the declaring kinds,
// TypeError when borrowed onto wrong receivers -- the two
// expectations this step promotes out of
// tools/interface-exposure-expectations.html (the advisor's
// promotion rule), patch governance for moved accessors, and
// the Polymer conditional traversal unchanged (the
// consultation's rule: if it fails, the branch difference is
// investigated -- the table claims are not restored). Two
// branch differences WERE found and fixed in this step, in the
// branches: the TreeWalker shim's filter order (section 123's
// crash) and the createDocumentType masquerade's assignment
// order (section 129's crash); both are recorded in the
// ledger. SVGAElement's href/rel are the recorded S2b removal:
// no SVG interface chain exists to home them on.
    // The step also pulled one S3 piece forward on landmark
    // evidence: CharacterData.prototype's parent is now
    // Node.prototype (the ancestry inversion removed), with the
    // NonDocumentTypeChildNode pair homed on
    // CharacterData.prototype in the same change; the checks
    // below pin the new faces, including the interim face this
    // step retired (text.clientWidth now reads absent).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server167 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok167"));
    server167.SetRoot("""
        <html><head><title>167</title></head><body>
        <div id="host167"><span id="a167">A</span>mid<span id="b167">B</span><!-- c167 --></div>
        <label id="lab167" for="in167">L</label><input id="in167" type="text" value="v1" max="10" min="2">
        <input id="chk167" type="checkbox" checked>
        <select id="sel167"><option id="opt167a">first</option><option id="opt167b" value="bv" selected>second</option></select>
        <fieldset id="fs167"><input id="fsin167" type="text"></fieldset>
        <output id="out167">out-text</output>
        <meter id="met167" value="5" max="10" low="2" high="8" optimum="9"></meter>
        <progress id="prg167" value="1" max="4"></progress>
        <data id="dat167" value="dv">x</data>
        <ul><li id="li167" value="7">item</li></ul>
        <form id="frm167" rel="fr"><button id="btn167" type="button">B</button><textarea id="ta167">tv</textarea></form>
        <details id="det167"><summary>s</summary>body</details>
        <dialog id="dlg167">d</dialog>
        <template id="tpl167"><span id="t167">tc</span></template>
        <slot id="slot167" name="sn"></slot>
        <svg id="svg167" width="10" height="10"><rect id="rect167" width="5" height="5"></rect><a id="svga167" href="/sv"><text>sv</text></a></svg>
        <iframe id="ifr167" src="/frame.html"></iframe>
        <a id="anc167" href="/x" rel="ar">a</a>
        <img id="img167" src="/i.png">
        </body></html>
        """);
    var fetcher167 = new PageFetcher();
    using var view167 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher167), fetcher167, networkGrant);
    await view167.NavigateAsync(new Uri($"http://127.0.0.1:{server167.Port}/"));
    await view167.RunScriptsAsync();
    for (int i = 0; i < 100 && view167.ChildFrameCount < 1; i++) await Task.Delay(50);
    string S167(string s) => view167.Evaluate(s) as string ?? "";
    bool B167(string s) => S167(s) == "yes";
    // The Polymer conditional traversal, unchanged by the move
    // (the section-163 expressions on this section's page).
    Check(B167("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('host167')); return found.join(',') === 'SPAN,id:a167,SPAN,id:b167' ? 'yes' : 'no'; })()"),
        "167: the Polymer conditional traversal over a subtree completes unchanged after the S2 move");
    Check(B167("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('tpl167').content); return found.join(',') === 'SPAN,id:t167' ? 'yes' : 'no'; })()"),
        "167: the same traversal over template content completes unchanged after the S2 move");
    // Node's four: registered homes, serving, borrowed faces.
    Check(B167("(function(){ var np = Node.prototype; function acc(n) { var d = Object.getOwnPropertyDescriptor(np, n); return d && typeof d.get === 'function'; } return acc('nodeType') && acc('nodeName') && acc('nodeValue') && acc('ownerDocument') && typeof Object.getOwnPropertyDescriptor(np, 'nodeValue').set === 'function' && !Object.prototype.hasOwnProperty.call(np, 'tagName') ? 'yes' : 'no'; })()"),
        "167: nodeType/nodeName/nodeValue/ownerDocument are own accessors of Node.prototype (promoted expectation: Node.prototype carries nodeValue as an own accessor)");
    Check(B167("(function(){ var host = document.getElementById('host167'); var mid = host.childNodes[1]; var com = host.childNodes[3]; return host.nodeType === 1 && host.nodeName === 'DIV' && mid.nodeType === 3 && mid.nodeValue === 'mid' && com.nodeValue === ' c167 ' && host.nodeValue === null && host.ownerDocument === document && document.ownerDocument === null ? 'yes' : 'no'; })()"),
        "167: the Node accessors serve elements, text and comment nodes from Node.prototype");
    Check(B167("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var g = Object.getOwnPropertyDescriptor(Node.prototype, 'nodeType').get; return tt(function () { g.call({}); }) && g.call(document.getElementById('host167')) === 1 ? 'yes' : 'no'; })()"),
        "167: Node.prototype.nodeType borrowed onto a plain object throws TypeError; onto an element it serves (one authoritative operation)");
    Check(B167("(function(){ var t = document.createTextNode('aa'); var s = Object.getOwnPropertyDescriptor(Node.prototype, 'nodeValue').set; s.call(t, 'bb'); return t.data === 'bb' && t.nodeValue === 'bb' ? 'yes' : 'no'; })()"),
        "167: the nodeValue setter serves a text node through the registered descriptor");
    // Element's eleven plus assignedSlot.
    Check(B167("(function(){ var ep = Element.prototype; var names = ['tagName', 'namespaceURI', 'prefix', 'localName', 'id', 'classList', 'shadowRoot', 'clientWidth', 'clientHeight', 'clientLeft', 'clientTop', 'assignedSlot']; for (var i = 0; i < names.length; i++) { var d = Object.getOwnPropertyDescriptor(ep, names[i]); if (!d || typeof d.get !== 'function') return 'no'; } return typeof Object.getOwnPropertyDescriptor(ep, 'id').set === 'function' && Object.prototype.hasOwnProperty.call(Text.prototype, 'assignedSlot') ? 'yes' : 'no'; })()"),
        "167: Element's eleven and assignedSlot are own accessors of Element.prototype; assignedSlot is also an own accessor of Text.prototype");
    Check(B167("(function(){ var d = document.createElement('div'); d.id = 'x167'; var r = document.getElementById('rect167'); return d.tagName === 'DIV' && r.tagName === 'rect' && d.namespaceURI === 'http://www.w3.org/1999/xhtml' && d.localName === 'div' && d.prefix === null && d.id === 'x167' && d.getAttribute('id') === 'x167' && d.classList === d.classList && typeof d.clientWidth === 'number' && d.shadowRoot === null && d.assignedSlot === null ? 'yes' : 'no'; })()"),
        "167: the Element accessors serve HTML and SVG elements from Element.prototype");
    Check(B167("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var t = document.createTextNode('z'); var c = document.implementation.createHTMLDocument('x').createComment('z'); var g = Object.getOwnPropertyDescriptor(Element.prototype, 'tagName').get; var s = Object.getOwnPropertyDescriptor(Element.prototype, 'id').set; return tt(function () { g.call(t); }) && tt(function () { g.call(document); }) && tt(function () { s.call(c, 'x'); }) ? 'yes' : 'no'; })()"),
        "167: Element.prototype accessors borrowed onto text, document and comment receivers throw TypeError (the Element brand)");
    // The ancestry face (the recorded interim face until this
    // step): a text node's chain passed through
    // Element.prototype (the CharacterData inversion), so an
    // Element accessor read on a text node threw instead of
    // reading absent. S2's pulled-forward re-parenting removed
    // the inversion (S3's scope shrinks by this piece), so the
    // read now reads absent -- Chrome's shape.
    Check(B167("(function(){ var t = document.createTextNode('z'); return typeof t.clientWidth === 'undefined' ? 'yes' : 'no'; })()"),
        "167: text.clientWidth is absent, not throwing (promoted expectation: text.clientWidth is absent; the CharacterData ancestry inversion removed by S2's pulled-forward re-parenting; Chrome: absent)");
    // The pulled-forward re-parenting's own faces (the S2
    // landmark evidence): character data no longer reaches the
    // Element brand at all, and CharacterData's own service is
    // intact on its new chain. S3 supersedes the template-
    // content face recorded here in S2: template contents are
    // DocumentFragments by ancestry now (the fragment class),
    // so localName reads ABSENT on a content fragment --
    // Chrome's shape, and the shape the kevlar stamp walk's
    // guarded reads compose with (the walk reads localName on
    // every visited node; section 168 carries the S3 faces).
    Check(B167("(function(){ var c = document.getElementById('tpl167').content; return typeof c.localName === 'undefined' ? 'yes' : 'no'; })()"),
        "167: template content localName is absent under S3 ancestry (supersedes the S2 arm-change face recorded here; Chrome: absent)");
    Check(B167("(function(){ var t = document.createTextNode('z'); var c = document.implementation.createHTMLDocument('x').createComment('z'); return typeof t.localName === 'undefined' && typeof c.localName === 'undefined' ? 'yes' : 'no'; })()"),
        "167: localName is absent on text and comment nodes, no throw (the re-parenting removed the chain that reached the rejecting getter)");
    Check(B167("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('page'); var before = c.data === 'page' && c.length === 4 && c.substringData(1, 2) === 'ag'; c.appendData('!'); return before && c.data === 'page!' && c.length === 5 ? 'yes' : 'no'; })()"),
        "167: a comment node's data/length and CharacterData methods serve intact after the re-parenting");
    Check(B167("(function(){ var host = document.getElementById('host167'); var mid = host.childNodes[1]; var com = host.childNodes[3]; return mid.previousElementSibling.id === 'a167' && mid.nextElementSibling.id === 'b167' && com.previousElementSibling.id === 'b167' && com.nextElementSibling === null ? 'yes' : 'no'; })()"),
        "167: the NonDocumentTypeChildNode pair serves text and comment nodes from CharacterData.prototype (homed with the re-parenting)");
    // Promoted expectations (this change's census movement:
    // the re-parenting took the expectations census from 6 to
    // 12 of 35, and the advisor's rule promotes each newly
    // passing expectation into the suite in the same change --
    // the sixth, text.clientWidth is absent, is the
    // ancestry-face check above).
    Check(B167("(function(){ return Object.getPrototypeOf(CharacterData.prototype) === Node.prototype ? 'yes' : 'no'; })()"),
        "167: CharacterData.prototype chains to Node.prototype (promoted expectation)");
    Check(B167("(function(){ var t = document.createTextNode('z'); var c = document.implementation.createHTMLDocument('x').createComment('z'); return typeof t.hasAttributes === 'undefined' && typeof t.getAttribute === 'undefined' && typeof c.hasAttributes === 'undefined' && typeof c.getAttribute === 'undefined' ? 'yes' : 'no'; })()"),
        "167: hasAttributes and getAttribute are absent on text and comment nodes (promoted expectations: text.hasAttributes, text.getAttribute, comment.hasAttributes and comment.getAttribute are absent)");
    // The mixin members and HTMLElement's own.
    Check(B167("(function(){ var hp = HTMLElement.prototype; var names = ['dataset', 'style', 'lang', 'hidden', 'offsetWidth', 'offsetHeight']; for (var i = 0; i < names.length; i++) { var d = Object.getOwnPropertyDescriptor(hp, names[i]); if (!d || typeof d.get !== 'function') return 'no'; } return !Object.prototype.hasOwnProperty.call(Element.prototype, 'dataset') && !Object.prototype.hasOwnProperty.call(Element.prototype, 'style') ? 'yes' : 'no'; })()"),
        "167: dataset/style/lang/hidden/offsetWidth/offsetHeight are own accessors of HTMLElement.prototype, not of Element.prototype");
    Check(B167("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('z'); var t = document.createTextNode('z'); return typeof c.dataset === 'undefined' && typeof t.dataset === 'undefined' && typeof c.style === 'undefined' ? 'yes' : 'no'; })()"),
        "167: dataset and style are absent on comment and text nodes (promoted expectation: comment.dataset is absent)");
    Check(B167("(function(){ var d = document.getElementById('host167'); d.setAttribute('data-foo-bar', '1'); var v = d.dataset.fooBar; d.dataset.baz = '2'; return v === '1' && d.getAttribute('data-baz') === '2' && d.dataset === d.dataset ? 'yes' : 'no'; })()"),
        "167: dataset serves reads and writes against the data-* attributes, one wrapper per element");
    Check(B167("(function(){ var d = document.getElementById('host167'); d.style.setProperty('color', 'red'); return d.style === d.style && d.style.getPropertyValue('color') === 'red' && (d.getAttribute('style') || '').indexOf('color: red') >= 0 ? 'yes' : 'no'; })()"),
        "167: the style accessor serves the element's CSSStyleDeclaration (section 154's idiom) from HTMLElement.prototype");
    Check(B167("(function(){ var d = document.createElement('div'); d.hidden = true; var a = d.hidden === true && d.hasAttribute('hidden'); d.hidden = false; d.lang = 'en'; return a && d.hidden === false && !d.hasAttribute('hidden') && d.lang === 'en' && d.getAttribute('lang') === 'en' && typeof d.offsetWidth === 'number' && typeof d.offsetHeight === 'number' ? 'yes' : 'no'; })()"),
        "167: hidden and lang reflect from HTMLElement.prototype; the offset accessors serve numbers");
    Check(B167("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var rect = document.getElementById('rect167'); var t = document.createTextNode('z'); var dg = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'dataset').get; var hg = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'hidden').get; return tt(function () { dg.call(t); }) && tt(function () { hg.call(rect); }) && typeof dg.call(document.createElement('div')) === 'object' && typeof rect.dataset === 'object' && typeof rect.style === 'object' ? 'yes' : 'no'; })()"),
        "167: dataset borrowed onto a text node and hidden borrowed onto an SVG element throw TypeError; both serve SVG elements directly (the mixin population)");
    // Patch governance for moved accessors: the members are
    // real prototype accessors, so a page patch governs lookup.
    Check(B167("(function(){ var ep = Element.prototype; var d0 = Object.getOwnPropertyDescriptor(ep, 'id'); Object.defineProperty(ep, 'id', { configurable: true, enumerable: true, get: function () { return 'patched'; } }); var div = document.createElement('div'); var v = div.id; Object.defineProperty(ep, 'id', d0); return v === 'patched' && div.id === '' ? 'yes' : 'no'; })()"),
        "167: a page patch of Element.prototype.id governs element lookup");
    Check(B167("(function(){ var hp = HTMLElement.prototype; var d0 = Object.getOwnPropertyDescriptor(hp, 'dataset'); Object.defineProperty(hp, 'dataset', { configurable: true, enumerable: true, get: function () { return 'patched'; } }); var div = document.createElement('div'); var v = div.dataset; Object.defineProperty(hp, 'dataset', d0); return v === 'patched' && typeof div.dataset === 'object' ? 'yes' : 'no'; })()"),
        "167: a page patch of HTMLElement.prototype.dataset governs element lookup");
    // checked: input only (over-serving correction).
    Check(B167("(function(){ function own(iface, n) { return Object.prototype.hasOwnProperty.call(window[iface].prototype, n); } return own('HTMLInputElement', 'checked') && !own('HTMLButtonElement', 'checked') && !own('HTMLTextAreaElement', 'checked') && !own('HTMLSelectElement', 'checked') ? 'yes' : 'no'; })()"),
        "167: checked is an own accessor of HTMLInputElement.prototype only");
    Check(B167("(function(){ var b = document.getElementById('btn167'); var t = document.getElementById('ta167'); var s = document.getElementById('sel167'); var chk = document.getElementById('chk167'); var before = chk.checked === true; chk.checked = false; return before && chk.checked === false && typeof b.checked === 'undefined' && typeof t.checked === 'undefined' && typeof s.checked === 'undefined' ? 'yes' : 'no'; })()"),
        "167: checked serves input elements and is absent on button, textarea and select (correction)");
    Check(B167("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var g = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'checked').get; var t = document.getElementById('ta167'); return tt(function () { g.call(t); }) && g.call(document.getElementById('chk167')) === false ? 'yes' : 'no'; })()"),
        "167: the checked getter borrowed onto a textarea throws TypeError; onto an input it serves");
    // selection*: input + textarea only (correction).
    Check(B167("(function(){ function own(iface, n) { return Object.prototype.hasOwnProperty.call(window[iface].prototype, n); } return own('HTMLInputElement', 'selectionStart') && own('HTMLTextAreaElement', 'selectionStart') && !own('HTMLSelectElement', 'selectionStart') && !own('HTMLButtonElement', 'selectionStart') && typeof document.getElementById('sel167').selectionStart === 'undefined' && typeof document.getElementById('btn167').selectionDirection === 'undefined' && typeof document.getElementById('ta167').selectionDirection === 'string' ? 'yes' : 'no'; })()"),
        "167: selectionStart/selectionEnd/selectionDirection are homed on input and textarea only, absent on select and button (correction)");
    // validity set: six candidates, form excluded (correction).
    Check(B167("(function(){ function own(iface) { return Object.prototype.hasOwnProperty.call(window[iface].prototype, 'validity'); } return own('HTMLInputElement') && own('HTMLButtonElement') && own('HTMLTextAreaElement') && own('HTMLSelectElement') && own('HTMLFieldSetElement') && own('HTMLOutputElement') && !own('HTMLFormElement') && !own('HTMLDivElement') ? 'yes' : 'no'; })()"),
        "167: validity is an own accessor of the six candidate interfaces, not of HTMLFormElement or HTMLDivElement");
    Check(B167("(function(){ var f = document.getElementById('frm167'); var fs = document.getElementById('fs167'); var o = document.getElementById('out167'); return typeof f.validity === 'undefined' && typeof f.validationMessage === 'undefined' && typeof fs.validity === 'object' && fs.validity.valid === true && fs.validity.valueMissing === false && fs.validationMessage === '' && typeof o.validity === 'object' && o.validity.valid === true ? 'yes' : 'no'; })()"),
        "167: form.validity is absent (correction); fieldset and output serve an all-clear ValidityState and an empty validationMessage");
    Check(B167("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var g = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'validity').get; return tt(function () { g.call(document.getElementById('btn167')); }) ? 'yes' : 'no'; })()"),
        "167: the validity getter borrowed across interfaces (input's onto a button) throws TypeError -- one authoritative operation per interface");
    // rel: the gate gains form (correction).
    Check(B167("(function(){ var f = document.getElementById('frm167'); var before = f.rel; f.rel = 'nofollow'; var a = document.getElementById('anc167'); return before === 'fr' && f.getAttribute('rel') === 'nofollow' && a.rel === 'ar' && Object.prototype.hasOwnProperty.call(HTMLFormElement.prototype, 'rel') && typeof document.createElement('div').rel === 'undefined' ? 'yes' : 'no'; })()"),
        "167: rel reflects on form (the gained gate), anchor and link; absent on div");
    // labels: the labelable set only (correction).
    Check(B167("(function(){ var i = document.getElementById('in167'); var lab = document.getElementById('lab167'); return i.labels.length === 1 && i.labels[0] === lab && lab.control === i && document.getElementById('btn167').labels.length === 0 && typeof document.createElement('div').labels === 'undefined' && typeof lab.labels === 'undefined' && typeof document.getElementById('fs167').labels === 'undefined' && Object.prototype.hasOwnProperty.call(HTMLLabelElement.prototype, 'control') ? 'yes' : 'no'; })()"),
        "167: labels serves the labelable set with the associated label; absent on div, label and fieldset (correction); label.control resolves the labeled control");
    // value: the extended population.
    Check(B167("(function(){ var i = document.getElementById('in167'); var before = i.value; i.value = 'v2'; return before === 'v1' && i.value === 'v2' ? 'yes' : 'no'; })()"),
        "167: input.value serves through the bridge-backed state from HTMLInputElement.prototype");
    Check(B167("(function(){ var d = document.getElementById('dat167'); var li = document.getElementById('li167'); var before = d.value === 'dv' && li.value === 7 && typeof li.value === 'number'; d.value = 'dv2'; li.value = 9; return before && d.getAttribute('value') === 'dv2' && li.getAttribute('value') === '9' ? 'yes' : 'no'; })()"),
        "167: data.value is a string reflection and li.value a long reflection (population extension)");
    Check(B167("(function(){ var a = document.getElementById('opt167a'); var b = document.getElementById('opt167b'); var o = document.getElementById('out167'); var before = a.value === 'first' && b.value === 'bv' && o.value === 'out-text'; a.value = 'zz'; o.value = 'new'; return before && a.getAttribute('value') === 'zz' && o.textContent === 'new' ? 'yes' : 'no'; })()"),
        "167: option.value is its value attribute or its text; output.value is its text content (population extension)");
    Check(B167("(function(){ var m = document.getElementById('met167'); var p = document.getElementById('prg167'); return m.value === 5 && m.min === 0 && m.max === 10 && m.low === 2 && m.high === 8 && m.optimum === 9 && p.value === 1 && p.max === 4 && p.position === 0.25 ? 'yes' : 'no'; })()"),
        "167: the gauge accessors serve meter and progress from their own interfaces");
    Check(B167("(function(){ var i = document.getElementById('in167'); var before = i.max === '10' && i.min === '2' && typeof i.max === 'string'; i.max = '42'; return before && i.getAttribute('max') === '42' ? 'yes' : 'no'; })()"),
        "167: input.max and input.min are string reflections (population extension; the gauge getters answer them ahead of the gauge gate)");
    Check(B167("(function(){ var s = document.getElementById('sel167'); return s.selectedIndex === 1 && Object.prototype.hasOwnProperty.call(HTMLSelectElement.prototype, 'selectedIndex') && typeof document.getElementById('in167').selectedIndex === 'undefined' ? 'yes' : 'no'; })()"),
        "167: selectedIndex is homed on HTMLSelectElement.prototype and serves the selected option");
    // src / href / iframe realm accessors.
    Check(B167("(function(){ var img = document.getElementById('img167'); var a = document.getElementById('anc167'); var f = document.getElementById('ifr167'); return Object.prototype.hasOwnProperty.call(HTMLImageElement.prototype, 'src') && img.src.indexOf('/i.png') >= 0 && a.href.indexOf('/x') >= 0 && f.contentDocument !== null && f.contentDocument instanceof Document && f.contentWindow === null && Object.prototype.hasOwnProperty.call(HTMLIFrameElement.prototype, 'contentDocument') && typeof document.createElement('div').src === 'undefined' && typeof document.createElement('div').href === 'undefined' && typeof document.createElement('div').contentDocument === 'undefined' ? 'yes' : 'no'; })()"),
        "167: src/href are homed per interface; a loaded same-origin iframe exposes its document (instanceof Document) while contentWindow reads null");
    Check(B167("(function(){ return Object.prototype.hasOwnProperty.call(HTMLMediaElement.prototype, 'src') && !Object.prototype.hasOwnProperty.call(HTMLAudioElement.prototype, 'src') && typeof document.createElement('audio').src === 'string' && typeof document.createElement('video').src === 'string' ? 'yes' : 'no'; })()"),
        "167: the media src accessor is homed on HTMLMediaElement.prototype and serves audio and video through their chains");
    // details / dialog / template / slot.
    Check(B167("(function(){ var d = document.getElementById('det167'); var g = document.getElementById('dlg167'); var before = d.open === false && g.open === false; d.open = true; g.returnValue = 'rv'; return before && d.open === true && d.hasAttribute('open') && g.returnValue === 'rv' && typeof document.createElement('div').open === 'undefined' ? 'yes' : 'no'; })()"),
        "167: open serves details and dialog from their interfaces; dialog returnValue round-trips");
    Check(B167("(function(){ var t = document.getElementById('tpl167'); return t instanceof HTMLTemplateElement && t.content.nodeType === 11 && t.content === t.content && Object.prototype.hasOwnProperty.call(HTMLTemplateElement.prototype, 'content') && typeof document.createElement('div').content === 'undefined' ? 'yes' : 'no'; })()"),
        "167: template.content is homed on HTMLTemplateElement.prototype and serves the stable content fragment");
    Check(B167("(function(){ var s = document.getElementById('slot167'); var before = s.name === 'sn'; s.name = 'sn2'; return before && s.getAttribute('name') === 'sn2' && Object.prototype.hasOwnProperty.call(HTMLSlotElement.prototype, 'name') && typeof document.createElement('div').name === 'undefined' ? 'yes' : 'no'; })()"),
        "167: slot.name reflects from HTMLSlotElement.prototype; name is absent on div");
    // S2b closed by S3: the minimal SVG interface chain exists
    // (section 168 carries its faces); an SVG anchor's href is
    // an SVGAnimatedString object and rel reflects.
    Check(B167("(function(){ var a = document.getElementById('svga167'); return typeof a.href === 'object' && a.href.baseVal === '/sv' && a.rel === '' ? 'yes' : 'no'; })()"),
        "167: S2b closed -- an SVG anchor's href is an SVGAnimatedString and rel reflects (supersedes the recorded absence face)");
    // Identity through the routed chains.
    Check(B167("(function(){ var i = document.getElementById('in167'); var d = document.createElement('div'); return i.constructor === HTMLInputElement && Object.prototype.toString.call(i) === '[object HTMLInputElement]' && i instanceof HTMLInputElement && i instanceof HTMLElement && i instanceof Element && d.constructor === HTMLDivElement && Object.getPrototypeOf(d) === HTMLDivElement.prototype ? 'yes' : 'no'; })()"),
        "167: a routed element's chain carries its interface identity (constructor, @@toStringTag, instanceof); since S5 every mapped tag routes -- a div's constructor is HTMLDivElement and its immediate prototype is that interface's prototype object");

    Console.WriteLine("interface migration S2 checks passed");
}
else Console.WriteLine("167: skipped (no Lexbor/JSC)");
    }
}
