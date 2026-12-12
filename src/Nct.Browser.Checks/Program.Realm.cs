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

/// <summary>Section 133's fetcher: one element per interface
/// family the tranche-4 census exposed, plus a named slot and
/// a fencedframe (an unknown element to this engine).</summary>
sealed class Iface133Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<slot id=\"sl\" name=\"hdr\">fallback</slot>"
        + "<div id=\"d\"></div><video id=\"v\"></video><audio id=\"au\"></audio>"
        + "<img id=\"im\"><input id=\"in\"><h1 id=\"h\">t</h1>"
        + "<table id=\"t\"><tr><td id=\"td\">c</td></tr></table>"
        + "<iframe id=\"fr\"></iframe><fencedframe id=\"ff\"></fencedframe>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 129's fetcher: a page with two templates -
/// one holding a span, a script and a custom element, one holding
/// a paragraph - plus ordinary siblings to stamp into and
/// compare against.</summary>
sealed class Tpl129Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"></div>"
        + "<template id=\"tpl\"><span class=\"in\">hello</span><script>window.__tplScriptRan = (window.__tplScriptRan || 0) + 1;</script><x-tpl id=\"xt\">T</x-tpl></template>"
        + "<template id=\"tpl2\"><p id=\"p2\">second</p></template>"
        + "<div id=\"after\">after</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 129. HTMLTemplateElement, document.implementation /
    internal static async Task Section129()
    {
// ---- 129. HTMLTemplateElement, document.implementation /
// createHTMLDocument, importNode/adoptNode (tranche 2, Part B).
// Template contents live in the facade store as an inert
// fragment that is never a child of the template element, so
// parsing, script execution, layout and custom-element upgrade
// all skip them until the content is cloned or stamped into the
// tree. Detached documents are independent documents over the
// same store with JS-level ownership (DomBindings).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tplFetch = new Tpl129Fetcher();
    using var tplView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tplFetch), tplFetch, pageCapabilities: networkGrant);
    await tplView.NavigateAsync(new Uri("https://tpl129.test/page"));
    await tplView.RunScriptsAsync();
    string TEv129(string s) => tplView.Evaluate(s) as string ?? "";
    bool TB129(string s) => TEv129(s) == "yes";
    Check(TB129("typeof HTMLTemplateElement === 'function' && typeof DocumentFragment === 'function' && document.createElement('template') instanceof HTMLTemplateElement && (document.createElement('div') instanceof HTMLTemplateElement) === false ? 'yes' : 'no'"),
        "129: HTMLTemplateElement and DocumentFragment are real interfaces (instanceof identity)");
    Check(TB129("(function(){ var tpl = document.getElementById('tpl'); return tpl instanceof HTMLTemplateElement && tpl.content instanceof DocumentFragment && tpl.content.nodeType === 11 && tpl.content === tpl.content ? 'yes' : 'no'; })()"),
        "129: a parsed template's content is a stable DocumentFragment (nodeType 11)");
    Check(TB129("(function(){ var tpl = document.getElementById('tpl'); return tpl.childNodes.length === 0 && tpl.content.childNodes.length === 3 && tpl.content.querySelector('.in').textContent === 'hello' && document.querySelector('.in') === null ? 'yes' : 'no'; })()"),
        "129: parsed template contents are content, not children (unreachable from the document, reachable from content)");
    Check(TB129("typeof window.__tplScriptRan === 'undefined' ? 'yes' : 'no'"),
        "129: a script inside template content does not execute");
    var tplLayout = tplView.Relayout(800, 600)!;
    Check(!tplLayout.Fragments.Any(f => f.Text is not null && f.Text.Contains("hello")),
        "129: template content produces no layout fragments (not rendered)");
    Check(tplLayout.Fragments.Any(f => f.Text is not null && f.Text.Contains("after")),
        "129: the ordinary sibling after the templates renders normally");
    tplView.Evaluate("window.__ctor = 0; window.__conn = 0; window.XTpl = class extends HTMLElement { constructor() { super(); window.__ctor++; } connectedCallback() { window.__conn++; } }; customElements.define('x-tpl', window.XTpl);");
    Check(TB129("(function(){ var n = document.getElementById('tpl').content.childNodes.length; return n === 3 && window.__ctor === 0 && window.__conn === 0 ? 'yes' : 'no'; })()"),
        "129: wrapping template content does not upgrade its custom elements (no constructor, no callbacks while inert)");
    tplView.Evaluate("document.getElementById('host').appendChild(document.getElementById('tpl').content); 'stamped'");
    Check(TB129("(function(){ var stamped = document.getElementById('host').querySelector('.in'); return stamped !== null && stamped.textContent === 'hello' ? 'yes' : 'no'; })()"),
        "129: stamping content inserts its children into the host");
    Check(TB129("document.getElementById('tpl').content.childNodes.length === 0 ? 'yes' : 'no'"),
        "129: stamping empties the template content");
    Check(TB129("window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'"),
        "129: the stamped custom element upgrades and connects exactly once, at stamping time");
    Check(TB129("typeof window.__tplScriptRan === 'undefined' ? 'yes' : 'no'"),
        "129: the stamped content's script does not run");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var deep = t.cloneNode(true); var shallow = t.cloneNode(false); return deep !== t && deep.content !== t.content && deep.content.querySelector('#p2').textContent === 'second' && shallow.content.childNodes.length === 0 && t.content.childNodes.length === 1 ? 'yes' : 'no'; })()"),
        "129: cloneNode(true) clones template contents into the clone's own fragment; cloneNode(false) leaves them empty");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var before = t.innerHTML.indexOf('second') >= 0 && t.textContent === 'second' && t.childNodes.length === 0; t.innerHTML = '<b id=\"nb\">new</b>'; return before && t.content.querySelector('#nb') !== null && t.content.childNodes.length === 1 && t.textContent === 'new' && t.childNodes.length === 0 ? 'yes' : 'no'; })()"),
        "129: a template's innerHTML and textContent operate on its contents");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var i = document.createElement('i'); i.id = 'appended-i'; t.appendChild(i); return t.childNodes.length === 0 && t.content.querySelector('#appended-i') === i ? 'yes' : 'no'; })()"),
        "129: appendChild on a template inserts into its contents");
    Check(TB129("document.body.ownerDocument === document && document.getElementById('tpl2').content.ownerDocument === document && document.ownerDocument === null ? 'yes' : 'no'"),
        "129: ownerDocument resolves to the page document (and null for the document itself)");
    Check(TB129("document.implementation === document.implementation && typeof document.implementation.createHTMLDocument === 'function' && document.implementation.hasFeature('HTML', '1.0') === true && document.implementation.hasFeature() === true ? 'yes' : 'no'"),
        "129: document.implementation is a stable document-associated object; hasFeature returns true (modern spec)");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument('My Title'); window.__d129 = d; return d !== document && d.nodeType === 9 && d instanceof Document && d.documentElement.nodeName === 'HTML' && d.head.nodeName === 'HEAD' && d.body.nodeName === 'BODY' && d.title === 'My Title' && d.head.querySelector('title').textContent === 'My Title' && d.ownerDocument === null && d.doctype === null && d.implementation !== document.implementation && d.implementation === d.implementation ? 'yes' : 'no'; })()"),
        "129: createHTMLDocument returns an independent detached document with html/head/title/body structure");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument(); return d.title === '' && d.head.querySelector('title') === null && d.body !== null ? 'yes' : 'no'; })()"),
        "129: createHTMLDocument() without a title has no title element");
    Check(TB129("(function(){ var d = window.__d129; var el = d.createElement('div'); el.id = 'dd129'; d.body.appendChild(el); var before = document.getElementById('dd129') === null && d.getElementById('dd129') === el && el.ownerDocument === d; d.title = 'Retitled'; return before && d.title === 'Retitled' ? 'yes' : 'no'; })()"),
        "129: a detached document is independent (its ids are invisible to the page document) and its title is settable");
    Check(TB129("(function(){ var dt = document.implementation.createDocumentType('html', '-//W3C//DTD HTML 4.01//EN', 'http://www.w3.org/TR/html4/strict.dtd'); return dt.name === 'html' && dt.publicId === '-//W3C//DTD HTML 4.01//EN' && dt.systemId === 'http://www.w3.org/TR/html4/strict.dtd' && dt.nodeType === 10 && dt instanceof DocumentType && dt.ownerDocument === document ? 'yes' : 'no'; })()"),
        "129: createDocumentType returns a DocumentType with name/publicId/systemId (nodeType 10)");
    Check(TB129("(function(){ var src = document.getElementById('after'); var deep = document.importNode(src, true); var shallow = document.importNode(src, false); return deep !== src && deep.textContent === 'after' && deep.childNodes.length === 1 && shallow.childNodes.length === 0 && deep.ownerDocument === document && src.parentNode === document.body ? 'yes' : 'no'; })()"),
        "129: importNode clones (deep and shallow) without moving the source");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var imp = document.importNode(t, true); return imp instanceof HTMLTemplateElement && imp.content !== t.content && imp.content.childNodes.length === t.content.childNodes.length && imp.content.querySelector('#nb') !== null ? 'yes' : 'no'; })()"),
        "129: importNode of a template clones its contents too");
    Check(TB129("(function(){ var d = window.__d129; var ad = d.adoptNode(document.getElementById('after')); var gone = document.getElementById('after') === null && ad.ownerDocument === d; d.body.appendChild(ad); var there = d.getElementById('after') === ad; var back = document.adoptNode(ad); return gone && there && back.ownerDocument === document && d.getElementById('after') === null ? 'yes' : 'no'; })()"),
        "129: adoptNode moves a node between documents and re-owns it (both directions)");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument('holder'); window.__d129b = d; var t = d.createElement('template'); t.innerHTML = '<x-tpl id=\"xt3\">D</x-tpl><span id=\"sp3\">detached-span</span>'; window.__t129 = t; return t.ownerDocument === d && t.content.ownerDocument === d && t.content.childNodes.length === 2 && window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'; })()"),
        "129: a template built in a detached document holds its contents inert, owned by that document (no constructor, no connectedCallback)");
    Check(TB129("(function(){ var imported = document.importNode(window.__t129, true); window.__t129i = imported; return imported.ownerDocument === document && imported.content.childNodes.length === 2 && window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'; })()"),
        "129: importing the detached template into the active document clones its contents, still without lifecycle callbacks");
    tplView.Evaluate("document.body.appendChild(window.__t129i.content); 'stamped'");
    Check(TB129("(function(){ var sp = document.getElementById('sp3'); return sp !== null && sp.textContent === 'detached-span' && window.__ctor === 2 && window.__conn === 2 && window.__t129i.content.childNodes.length === 0 ? 'yes' : 'no'; })()"),
        "129: stamping the imported template's content into the active document fires the lifecycle exactly then");
    var tplLayout2 = tplView.Relayout(800, 600)!;
    Check(tplLayout2.Fragments.Any(f => f.Text is not null && f.Text.Contains("detached-span")),
        "129: the stamped detached-template content renders in the active document");
    Check(TB129("(function(){ var d = window.__d129b; var t = d.createElement('template'); t.innerHTML = '<span id=\"sp4\">adopted-span</span>'; var adopted = document.adoptNode(t); var owned = adopted.ownerDocument === document && adopted.content.ownerDocument === document; document.body.appendChild(adopted); document.body.appendChild(adopted.content); var sp = document.getElementById('sp4'); return owned && sp !== null && sp.textContent === 'adopted-span' ? 'yes' : 'no'; })()"),
        "129: adoptNode moves a detached document's template (contents included) into the active document, where it stamps normally");
    Console.WriteLine("Browser template/detached-document checks passed");
}
else Console.WriteLine("129: skipped (no Lexbor/JSC)");
    }

    // ---- 133. Missing-interface census exposure (tranche 4).
    internal static async Task Section133()
    {
// ---- 133. Missing-interface census exposure (tranche 4).
// The interfaces the served YouTube bundles reference that
// the bindings did not expose: the ShadyDOM patch table's
// CDATASection / ProcessingInstruction / Window /
// HTMLSlotElement, the CustomElementRegistry identity, the
// HTML*Element family the kevlar build names in decorator
// metadata, a constructible DOMException, and the CSS
// namespace object. Exposure depth follows the census:
// real tag-backed instanceof for element kinds the engine
// creates, honest empty slot assignment (no distribution),
// shells where a bundle only patches or names the global.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iFetch = new Iface133Fetcher();
    using var iView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iFetch), iFetch, pageCapabilities: networkGrant);
    await iView.NavigateAsync(new Uri("https://iface133.test/page"));
    await iView.RunScriptsAsync();
    string IEv(string s) => iView.Evaluate(s) as string ?? "";
    bool IB(string s) => IEv(s) == "yes";
    Check(IB("['CDATASection','ProcessingInstruction','Window','CustomElementRegistry','DOMException','HTMLSlotElement','HTMLDivElement','HTMLMediaElement','HTMLVideoElement','HTMLUnknownElement','HTMLFencedFrameElement'].every(function (k) { return typeof window[k] === 'function'; }) && typeof CSS === 'object' ? 'yes' : 'no'"), "133: the census interfaces exist as constructor globals (and CSS as a namespace object)");
    Check(IB("Object.getPrototypeOf(HTMLSlotElement.prototype) === HTMLElement.prototype && Object.getPrototypeOf(HTMLDivElement.prototype) === HTMLElement.prototype && Object.getPrototypeOf(HTMLHeadingElement.prototype) === HTMLElement.prototype ? 'yes' : 'no'"), "133: element interface prototypes chain to HTMLElement.prototype");
    Check(IB("Object.getPrototypeOf(HTMLVideoElement.prototype) === HTMLMediaElement.prototype && Object.getPrototypeOf(HTMLAudioElement.prototype) === HTMLMediaElement.prototype && Object.getPrototypeOf(HTMLMediaElement.prototype) === HTMLElement.prototype ? 'yes' : 'no'"), "133: the media interfaces chain through HTMLMediaElement");
    Check(IB("Object.getPrototypeOf(CDATASection.prototype) === Text.prototype && Object.getPrototypeOf(ProcessingInstruction.prototype) === CharacterData.prototype && Object.getPrototypeOf(Window.prototype) === EventTarget.prototype && Object.getPrototypeOf(DOMException.prototype) === Error.prototype ? 'yes' : 'no'"), "133: CDATASection, ProcessingInstruction, Window and DOMException prototypes chain per spec");
    Check(IB("Object.getPrototypeOf(customElements) === CustomElementRegistry.prototype && (customElements instanceof CustomElementRegistry) ? 'yes' : 'no'"), "133: the customElements object's prototype is CustomElementRegistry.prototype");
    Check(IB("(function(){ var d = document.getElementById('d'); return (d instanceof HTMLDivElement) && !(d instanceof HTMLSpanElement) && (d instanceof HTMLElement) && (d instanceof Element) ? 'yes' : 'no'; })()"), "133: a div resolves to HTMLDivElement and not to sibling interfaces");
    Check(IB("(function(){ var s = document.getElementById('sl'); var v = document.getElementById('v'); var td = document.getElementById('td'); var h = document.getElementById('h'); return (s instanceof HTMLSlotElement) && (v instanceof HTMLVideoElement) && (v instanceof HTMLMediaElement) && !(v instanceof HTMLAudioElement) && (td instanceof HTMLTableCellElement) && (h instanceof HTMLHeadingElement) ? 'yes' : 'no'; })()"), "133: slot, video, table-cell and heading elements resolve to their interfaces");
    Check(IB("(function(){ var f = document.getElementById('ff'); var w = document.createElement('wibble'); var c = document.createElement('x-t4'); return (f instanceof HTMLUnknownElement) && !(f instanceof HTMLFencedFrameElement) && (w instanceof HTMLUnknownElement) && (c instanceof HTMLElement) && !(c instanceof HTMLUnknownElement) ? 'yes' : 'no'; })()"), "133: unknown tags (incl. fencedframe) resolve to HTMLUnknownElement; custom names resolve to HTMLElement");
    Check(IB("(function(){ var t = document.createTextNode('x'); return !(t instanceof CDATASection) && (t instanceof Text) && (window instanceof Window) && (window instanceof EventTarget) ? 'yes' : 'no'; })()"), "133: text nodes are not CDATASection; the global object resolves as Window and EventTarget");
    Check(IB("(function(){ var names = ['HTMLDivElement','HTMLSlotElement','Window','CDATASection','ProcessingInstruction','CustomElementRegistry']; return names.every(function (n) { try { new window[n](); return false; } catch (e) { return e instanceof TypeError; } }) ? 'yes' : 'no'; })()"), "133: the illegal constructors throw TypeError");
    Check(IB("(function(){ var f = function () { return 'wrapped'; }; HTMLDivElement.prototype.__t4mark = f; var ok = HTMLDivElement.prototype.__t4mark === f && HTMLDivElement.prototype.__t4mark() === 'wrapped'; delete HTMLDivElement.prototype.__t4mark; return ok ? 'yes' : 'no'; })()"), "133: patch tolerance - a script-assigned prototype member is stored and invoked through the prototype");
    Check(IB("(function(){ Object.defineProperty(Window.prototype, '__t4probe', { value: 42, configurable: true }); var ok = Window.prototype.__t4probe === 42; delete Window.prototype.__t4probe; return ok ? 'yes' : 'no'; })()"), "133: patch tolerance - defineProperty on Window.prototype stores the value on the prototype object");
    Check(IB("(function(){ var s = document.getElementById('sl'); return s.name === 'hdr' ? 'yes' : 'no'; })()"), "133: slot.name reflects the name attribute");
    Check(IB("(function(){ var s = document.getElementById('sl'); s.name = 'zz'; var ok = s.getAttribute('name') === 'zz' && s.name === 'zz'; s.name = 'hdr'; return ok && document.createElement('slot').name === '' ? 'yes' : 'no'; })()"), "133: slot.name writes through to the attribute; an unnamed slot reads empty");
    Check(IB("(function(){ var s = document.getElementById('sl'); var a = s.assignedNodes(); var b = s.assignedElements(); var c = s.assignedNodes({ flatten: true }); return Array.isArray(a) && a.length === 0 && Array.isArray(b) && b.length === 0 && c.length === 0 ? 'yes' : 'no'; })()"), "133: assignedNodes / assignedElements return the honest empty state (no distribution is implemented)");
    Check(IB("(function(){ var s = document.getElementById('sl'); var d = document.getElementById('d'); var t = document.createTextNode('x'); return s.assignedSlot === null && d.assignedSlot === null && t.assignedSlot === null ? 'yes' : 'no'; })()"), "133: assignedSlot is null for elements and text (nothing is distributed)");
    Check(IB("(function(){ var e = new DOMException('m', 'AbortError'); return e.name === 'AbortError' && e.message === 'm' && e.code === 20 && (e instanceof DOMException) && (e instanceof Error) ? 'yes' : 'no'; })()"), "133: DOMException constructs with name, message and legacy code, and resolves as an Error");
    Check(IB("(function(){ var e = new DOMException(); return e.name === 'Error' && e.message === '' && e.code === 0 && DOMException.ABORT_ERR === 20 && DOMException.prototype.QUOTA_EXCEEDED_ERR === 22 ? 'yes' : 'no'; })()"), "133: DOMException defaults and the legacy code constants on constructor and prototype");
    Check(IB("CSS.escape('a b') === 'a\\\\ b' && CSS.escape('1a') === '\\\\31 a' && CSS.escape('-') === '\\\\-' && CSS.escape('a_b-c') === 'a_b-c' && typeof CSS.supports === 'undefined' ? 'yes' : 'no'"), "133: CSS.escape implements the spec algorithm; CSS.supports stays absent (the guards' handled case)");
    Check(IB("(function(){ window.__t4ctor = 0; class T4El extends HTMLElement { constructor() { super(); window.__t4ctor++; } } customElements.define('x-t4', T4El); var el = document.createElement('x-t4'); return window.__t4ctor === 1 && customElements.get('x-t4') === T4El && (el instanceof HTMLElement) ? 'yes' : 'no'; })()"), "133: the registry still defines and upgrades after the CustomElementRegistry binding");
    Check(IB("typeof Range === 'function' && typeof AbstractRange === 'function' && Object.getPrototypeOf(Range.prototype) === AbstractRange.prototype ? 'yes' : 'no'"), "133: the Range shell exists on its AbstractRange chain (kevlar-referenced; no range machinery behind it)");
    Check(IB("(function(){ var e = new AnimationEvent('animationend', { animationName: 'spin', elapsedTime: 0.5, pseudoElement: '::before' }); return e.animationName === 'spin' && e.elapsedTime === 0.5 && e.pseudoElement === '::before' && (e instanceof AnimationEvent) && (e instanceof Event) && !(e instanceof UIEvent) && Object.getPrototypeOf(AnimationEvent.prototype) === Event.prototype ? 'yes' : 'no'; })()"), "133: AnimationEvent constructs with its init dictionary on the Event chain (kevlar metadata reference)");
}
else Console.WriteLine("133: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("before section 107");
    }

    // ---- 134. Realm acceptance (YouTube parity programme,
    internal static async Task Section134()
    {
// ---- 134. Realm acceptance (YouTube parity programme,
// reintegration stage 8; Agenda A, A2 acceptance, asserted against
// the Option E realm): the construction-returned prototypes are
// authoritative, a script's save/patch/restore cycle on
// EventTarget.prototype affects lookup for existing wrappers,
// future wrappers and the window receiver (the ShadyDOM installer's
// Gb() read-back and patch pattern), the saved original stays
// callable, brand validation rejects invalid receivers, and the
// global's [[Prototype]] stays immutable. The patch assertions are
// the audit strengthening in lookup-effect form: where earlier
// sections asserted a patch is STORED on a prototype, these assert
// the patch is what a member lookup on an instance RESOLVES to.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view134 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view134.LoadBytesAsync(Encoding.UTF8.GetBytes("<div id='d'></div>"));
    await view134.RunScriptsAsync();
    string S134Ev(string s) => view134.Evaluate(s) as string ?? "";
    bool S134B(string s) => S134Ev(s) == "yes";
    Check(S134B("Object.getPrototypeOf(window) === Window.prototype && Object.getPrototypeOf(Window.prototype) === EventTarget.prototype ? 'yes' : 'no'"),
        "134: the global's chain is window -> Window.prototype -> EventTarget.prototype (the construction-returned objects)");
    Check(S134B("(Object.getPrototypeOf(Node.prototype) === EventTarget.prototype && Object.getPrototypeOf(Node.prototype) === Object.getPrototypeOf(Window.prototype) && (function(){ var o = document; for (var i = 0; i < 12 && o; i++) { if (o === EventTarget.prototype) return true; o = Object.getPrototypeOf(o); } return false; })()) ? 'yes' : 'no'"),
        "134: the node chain and the window chain reach the SAME construction-returned EventTarget.prototype; the document's chain reaches it too");
    Check(S134B("(function(){ window.__el134 = document.getElementById('d'); window.__orig134 = EventTarget.prototype.addEventListener; window.__hits134 = 0; EventTarget.prototype.addEventListener = function (t, f, o) { window.__hits134++; return window.__orig134.call(this, t, f, o); }; fired = 0; window.__el134.addEventListener('x', function () { fired++; }); window.__el134.dispatchEvent(new Event('x')); return (window.__hits134 === 1 && fired === 1) ? 'yes' : 'no'; })()"),
        "134: a patch on EventTarget.prototype is what an EXISTING wrapper's addEventListener lookup resolves to (and the wrapped original still registers)");
    Check(S134B("(function(){ var el = document.createElement('div'); var before = window.__hits134; el.addEventListener('x', function () {}); return window.__hits134 === before + 1 ? 'yes' : 'no'; })()"),
        "134: the patch also governs FUTURE wrappers created after it was installed");
    Check(S134B("(function(){ var before = window.__hits134; window.addEventListener('x', function () {}); return window.__hits134 === before + 1 ? 'yes' : 'no'; })()"),
        "134: the window receiver's addEventListener lookup resolves through the same patched prototype");
    Check(S134B("(function(){ EventTarget.prototype.addEventListener = window.__orig134; return EventTarget.prototype.addEventListener === window.__orig134 ? 'yes' : 'no'; })()"),
        "134: restoring the saved original restores lookup (the installer's save/patch/restore cycle completes)");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; window.__orig134.apply(el, ['x', function () { n++; }]); el.dispatchEvent(new Event('x')); return n === 1 ? 'yes' : 'no'; })()"),
        "134: the saved original is callable via apply on another receiver and registers a working listener");
    Check(S134B("(function(){ try { EventTarget.prototype.addEventListener.call({}, 'x', function () {}); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "134: an invalid receiver is rejected with a TypeError (brand validation)");
    Check(S134B("(function(){ var t = new EventTarget(); var n = 0; t.addEventListener('x', function () { n++; }); t.dispatchEvent(new Event('x')); return (n === 1 && (t instanceof EventTarget) && Object.getPrototypeOf(t) !== null) ? 'yes' : 'no'; })()"),
        "134: new EventTarget() constructs a functional standalone target");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; el.addEventListener = function () { n = 99; }; el.addEventListener('x', function () { n = 1; }); var shadowed = n === 99; delete el.addEventListener; el.addEventListener('x', function () { n = 2; }); el.dispatchEvent(new Event('x')); return (shadowed && n === 2) ? 'yes' : 'no'; })()"),
        "134: an own property shadows the prototype member for that instance only; deleting it restores prototype lookup");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; var f = function () { n++; }; el.addEventListener('x', f); el.removeEventListener('x', f); el.dispatchEvent(new Event('x')); return n === 0 ? 'yes' : 'no'; })()"),
        "134: removeEventListener unregisters (dispatch after removal fires nothing)");
    Check(S134B("(function(){ var p = document.createElement('div'); var c = document.createElement('span'); p.appendChild(c); document.body.appendChild(p); var order = []; p.addEventListener('x', function () { order.push('p'); }); c.addEventListener('x', function () { order.push('c'); }); c.dispatchEvent(new Event('x', { bubbles: true })); var bubbled = order.join(',') === 'c,p'; var order2 = []; p.addEventListener('y', function () { order2.push('p'); }); c.addEventListener('y', function (e) { order2.push('c'); e.stopPropagation(); }); c.dispatchEvent(new Event('y', { bubbles: true })); var stopped = order2.join(',') === 'c'; var el = document.createElement('div'); el.addEventListener('z', function (e) { e.preventDefault(); }); var ev = new Event('z', { cancelable: true }); var r = el.dispatchEvent(ev); return (bubbled && stopped && r === false && ev.defaultPrevented === true) ? 'yes' : 'no'; })()"),
        "134: dispatch propagates child -> parent, stopPropagation halts it, preventDefault makes dispatch return false and sets defaultPrevented");
    Check(S134B("(function(){ var before = Object.getPrototypeOf(window); var r = Reflect.setPrototypeOf(window, {}); return (r === false && Object.getPrototypeOf(window) === before && before === Window.prototype) ? 'yes' : 'no'; })()"),
        "134: the global's [[Prototype]] is immutable (Reflect.setPrototypeOf reports false; the chain is unchanged)");
    Check(S134B("(function(){ class MyT extends EventTarget {} var m = new MyT(); var n = 0; m.addEventListener('x', function () { n++; }); m.dispatchEvent(new Event('x')); return ((m instanceof EventTarget) && n === 1 && Object.getPrototypeOf(m) === MyT.prototype) ? 'yes' : 'no'; })()"),
        "134: a JS subclass of EventTarget constructs instances that resolve as EventTarget with working listeners");
    using var view134b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view134b.LoadBytesAsync(Encoding.UTF8.GetBytes("<div id='d'></div>"));
    await view134b.RunScriptsAsync();
    Check((view134b.Evaluate("(function(){ var el = document.getElementById('d'); var n = 0; el.addEventListener('x', function () { n++; }); el.dispatchEvent(new Event('x')); return (typeof window.__hits134 === 'undefined' && n === 1 && EventTarget.prototype.addEventListener !== window.__orig134) ? 'yes' : 'no'; })()") as string) == "yes",
        "134: realm separation - a second realm's EventTarget.prototype is a different object, untouched by the first realm's patch");
    var probe134 = S134Ev("(function(){ window.__pctor134 = 'unset'; class ProbeEl extends HTMLElement { constructor() { super(); window.__pctor134 = (Object.getPrototypeOf(this) === ProbeEl.prototype) ? 'ctor-visible' : 'ctor-not-visible'; } } customElements.define('x-probe134', ProbeEl); var el = document.createElement('x-probe134'); return window.__pctor134 + '/' + (Object.getPrototypeOf(el) === ProbeEl.prototype ? 'after-proto' : 'after-other'); })()");
    Check(probe134 == "ctor-visible/after-proto",
        $"134: ProbeElement: the class prototype is established at construction entry (visible inside the constructor immediately after super()) and kept after return = {probe134}");
    Console.WriteLine("Browser realm-acceptance checks passed");
}
else Console.WriteLine("134: skipped (no Lexbor/JSC)");
    }
}
