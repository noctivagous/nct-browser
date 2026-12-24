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

/// <summary>Section 69's fetcher: a small structured page for the
/// MutationObserver checks.</summary>
sealed class MutationFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("<html><body><div id=\"root\"><p id=\"a\">one</p><p id=\"b\">two</p></div></body></html>")));
}

internal partial class Program
{

    // ---- 69. MutationObserver (P2): records captured from the
    internal static async Task Section069()
    {
// ---- 69. MutationObserver (P2): records captured from the
// facade's mutation hook at mutation time, delivered batched at
// the microtask checkpoint. Each Evaluate is its own script task
// and JSC drains the job queue when the stack empties, so a
// delivery queued by one Evaluate has run before the next reads
// the log — the assertions are deterministic.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var moView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new MutationFetcher()), pageCapabilities: networkGrant);
    await moView.NavigateAsync(new Uri("https://mo.test/"));
    Check((bool?)moView.Evaluate("new MutationObserver(() => {}) instanceof MutationObserver") == true,
        "mutation: the constructor builds real MutationObserver instances");
    Check((bool?)moView.Evaluate("window.location === location && window.location.pathname === '/' && document.location.href === 'https://mo.test/' && typeof window.location.pathname.indexOf === 'function'") == true,
        "mutation: window.location and document.location read live values on a real-HTML page (the live Slashdot script-25 shape)");
    Check((bool?)moView.Evaluate("new AbortController() instanceof AbortController && new AbortSignal() instanceof AbortSignal && AbortSignal.abort() instanceof AbortSignal") == true,
        "mutation: AbortController/AbortSignal constructors also satisfy instanceof (the section-64 follow-on, closed with the same conversion)");
    moView.Evaluate("window.__log = []; window.__calls = 0; window.__root = document.getElementById('root');" +
        "window.__obs = new MutationObserver(rs => { window.__calls++; for (const r of rs) window.__log.push(r); });" +
        "__obs.observe(__root, { childList: true });" +
        "var s = document.createElement('span'); s.id = 'c'; __root.appendChild(s);");
    Check((double?)moView.Evaluate("__calls") == 1 && (double?)moView.Evaluate("__log.length") == 1,
        "mutation: one append delivers one callback with one record at the checkpoint");
    Check((bool?)moView.Evaluate("__log[0].type === 'childList' && __log[0].target === __root && __log[0].addedNodes.length === 1 && __log[0].addedNodes[0].id === 'c' && __log[0].removedNodes.length === 0 && __log[0].previousSibling.id === 'b' && __log[0].nextSibling === null") == true,
        "mutation: the childList record carries target, added node and exact siblings");
    moView.Evaluate("__log = []; __calls = 0; var d = document.createElement('i'); __root.appendChild(d); var e = document.createElement('i'); __root.appendChild(e);");
    Check((double?)moView.Evaluate("__calls") == 1 && (double?)moView.Evaluate("__log.length") == 2,
        "mutation: two mutations in one task batch into one callback with two records");
    moView.Evaluate("__log = []; __root.removeChild(document.getElementById('a'));");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].removedNodes.length === 1 && __log[0].removedNodes[0].id === 'a' && __log[0].nextSibling.id === 'b' && __log[0].previousSibling === null") == true,
        "mutation: a removal record carries the removed node and its former siblings");
    moView.Evaluate("__obs.disconnect(); __log = []; __calls = 0;" +
        "window.__aobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var b = document.getElementById('b'); __aobs.observe(b, { attributes: true, attributeOldValue: true });" +
        "b.setAttribute('class', 'x');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].type === 'attributes' && __log[0].attributeName === 'class' && __log[0].oldValue === null") == true,
        "mutation: an attribute record names the attribute, oldValue null for a new attribute");
    moView.Evaluate("__log = []; document.getElementById('b').setAttribute('class', 'y');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].oldValue === 'x'") == true,
        "mutation: attributeOldValue reports the previous value");
    moView.Evaluate("__aobs.disconnect(); __log = [];" +
        "window.__fobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var bb = document.getElementById('b'); __fobs.observe(bb, { attributeFilter: ['id'] });" +
        "bb.setAttribute('class', 'z'); bb.setAttribute('id', 'b2');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].attributeName === 'id'") == true,
        "mutation: attributeFilter suppresses unlisted attributes and passes listed ones");
    moView.Evaluate("__fobs.disconnect(); __log = [];" +
        "window.__tobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var t = document.getElementById('b2').firstChild; __tobs.observe(t, { characterData: true, characterDataOldValue: true });" +
        "t.textContent = 'TWO';");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].type === 'characterData' && __log[0].oldValue === 'two'") == true,
        "mutation: a characterData record carries the old text");
    moView.Evaluate("__tobs.disconnect(); __log = [];" +
        "window.__sobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "__sobs.observe(__root, { childList: true, subtree: true });" +
        "document.getElementById('b2').appendChild(document.createElement('u'));");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].target.id === 'b2'") == true,
        "mutation: subtree observation reports a descendant mutation with the descendant as target");
    moView.Evaluate("__sobs.disconnect(); __log = []; __calls = 0;" +
        "window.__dobs = new MutationObserver(rs => { __calls++; });" +
        "__dobs.observe(__root, { childList: true });" +
        "var before = __dobs.takeRecords(); __root.appendChild(document.createElement('s')); var taken = __dobs.takeRecords();" +
        "window.__taken = taken.length; window.__before = before.length;");
    Check((double?)moView.Evaluate("__taken") == 1 && (double?)moView.Evaluate("__before") == 0,
        "mutation: takeRecords returns the pending records and drains them");
    moView.Evaluate("__dobs.disconnect(); __root.appendChild(document.createElement('s'));");
    Check((double?)moView.Evaluate("__calls") == 0,
        "mutation: after disconnect, mutations deliver nothing (and the drained queue stays silent)");
    Console.WriteLine("Browser MutationObserver checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - MutationObserver checks not run");
    }

    // 84: event phases and listener options (web-platform API
    internal static async Task Section084()
    {
// 84: event phases and listener options (web-platform API
// programme, slice 2): capture/target/bubble ordering with
// eventPhase, stopPropagation vs stopImmediatePropagation, once,
// capture-aware removal and dedup — plus MutationObserver
// reentrancy (a callback that mutates again) and disconnect.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var evFetcher = new ApiFetcher();
    var evView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), evFetcher), evFetcher, pageCapabilities: networkGrant);
    await evView.NavigateAsync(new Uri("https://api.test/"));
    string EEv(string script) => evView.Evaluate(script) as string ?? "";
    bool EB(string script) => EEv(script) == "yes";

    evView.Evaluate("window.__log = []; document.body.addEventListener('ev', e => window.__log.push('cap:' + e.eventPhase), true); document.getElementById('x').addEventListener('ev', e => window.__log.push('bub:' + e.eventPhase)); document.getElementById('y').addEventListener('ev', e => window.__log.push('tgt:' + e.eventPhase));");
    evView.Evaluate("document.getElementById('y').dispatchEvent(new Event('ev', { bubbles: true }));");
    Check(EEv("window.__log.join(',')") == "cap:1,tgt:2,bub:3", "84: a bubbling event runs capture, target, bubble with eventPhase 1/2/3");
    evView.Evaluate("window.__log = []; document.getElementById('y').dispatchEvent(new Event('ev'));");
    Check(EEv("window.__log.join(',')") == "cap:1,tgt:2", "84: a non-bubbling event still captures but does not bubble");

    evView.Evaluate("window.__hit = []; document.body.addEventListener('ev2', e => { window.__hit.push('cap'); e.stopPropagation(); }, true); document.getElementById('y').addEventListener('ev2', () => window.__hit.push('tgt')); document.getElementById('y').dispatchEvent(new Event('ev2', { bubbles: true }));");
    Check(EEv("window.__hit.join(',')") == "cap", "84: stopPropagation in capture keeps the event from the target");

    evView.Evaluate("window.__hit2 = []; var x = document.getElementById('x'); x.addEventListener('ev3', e => { window.__hit2.push('first'); e.stopImmediatePropagation(); }); x.addEventListener('ev3', () => window.__hit2.push('second')); document.body.addEventListener('ev3', () => window.__hit2.push('body')); document.getElementById('y').dispatchEvent(new Event('ev3', { bubbles: true }));");
    Check(EEv("window.__hit2.join(',')") == "first", "84: stopImmediatePropagation ends delivery at once");

    evView.Evaluate("window.__hit3 = []; x.addEventListener('ev4', e => { window.__hit3.push('first'); e.stopPropagation(); }); x.addEventListener('ev4', () => window.__hit3.push('second')); document.body.addEventListener('ev4', () => window.__hit3.push('body')); document.getElementById('y').dispatchEvent(new Event('ev4', { bubbles: true }));");
    Check(EEv("window.__hit3.join(',')") == "first,second", "84: stopPropagation leaves same-node listeners alone but stops the bubble");

    evView.Evaluate("window.__once = 0; document.getElementById('y').addEventListener('ev5', () => window.__once++, { once: true }); document.getElementById('y').dispatchEvent(new Event('ev5')); document.getElementById('y').dispatchEvent(new Event('ev5'));");
    Check(EB("window.__once === 1 ? 'yes' : 'no'"), "84: a once listener fires exactly once");

    evView.Evaluate("window.__rm = 0; var rmFn = () => window.__rm++; document.body.addEventListener('ev6', rmFn, true); document.body.removeEventListener('ev6', rmFn, false); document.getElementById('y').dispatchEvent(new Event('ev6', { bubbles: true }));");
    Check(EB("window.__rm === 1 ? 'yes' : 'no'"), "84: removal with the wrong capture flag does not remove the listener");
    evView.Evaluate("document.body.removeEventListener('ev6', rmFn, true); document.getElementById('y').dispatchEvent(new Event('ev6', { bubbles: true }));");
    Check(EB("window.__rm === 1 ? 'yes' : 'no'"), "84: removal with the matching capture flag removes the listener");

    evView.Evaluate("window.__dup = 0; var dupFn = () => window.__dup++; var y = document.getElementById('y'); y.addEventListener('ev7', dupFn); y.addEventListener('ev7', dupFn); y.dispatchEvent(new Event('ev7'));");
    Check(EB("window.__dup === 1 ? 'yes' : 'no'"), "84: registering the same listener twice is a no-op");

    evView.Evaluate("window.__moLog = []; window.__moCount = 0; var mo = new MutationObserver(recs => { window.__moLog.push(recs.length); if (window.__moCount++ === 0) document.getElementById('y').setAttribute('data-a', '1'); }); mo.observe(document.getElementById('x'), { childList: true, subtree: true, attributes: true }); document.getElementById('x').appendChild(document.createElement('i'));");
    evView.Evaluate("0");
    evView.Evaluate("0");
    Check(EEv("window.__moLog.join(',')") == "1,1", "84: a MutationObserver callback that mutates is delivered again, in order");
    evView.Evaluate("mo.disconnect(); document.getElementById('x').appendChild(document.createElement('b'));");
    evView.Evaluate("0");
    Check(EEv("window.__moLog.join(',')") == "1,1", "84: a disconnected MutationObserver stays silent");
    evView.Dispose();
}
else Console.WriteLine("84: skipped (no Lexbor/JSC)");
    }

    // ---- 130. UI event constructors (YouTube parity programme,
    internal static async Task Section130()
    {
// ---- 130. UI event constructors (YouTube parity programme,
// tranche 3, item 1). Event/CustomEvent existed; MouseEvent was
// the homepage polyfill bundle's abort. The family is built as
// real interfaces over the existing event machinery: per-kind
// host classes share EventState, construction flows through
// __nctConstructEvent with a kind tag, and constructed events
// dispatch through the same DispatchEventObject path as
// host-created ones. Prototype chains are the interfaces'
// prototype objects (MouseEvent -> UIEvent -> Event), and
// instanceof is answered by the constructors' Symbol.hasInstance
// from the event's kind.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var evFetch = new Dom8Fetcher();
    using var evView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), evFetch), evFetch, pageCapabilities: networkGrant);
    await evView.NavigateAsync(new Uri("https://dom8.test/events"));
    await evView.RunScriptsAsync();
    string EEv(string s) => evView.Evaluate(s) as string ?? "";
    bool EB(string s) => EEv(s) == "yes";
    Check(EB("typeof UIEvent === 'function' && typeof MouseEvent === 'function' && typeof KeyboardEvent === 'function' && typeof WheelEvent === 'function' && typeof FocusEvent === 'function' && typeof PointerEvent === 'function' && typeof InputEvent === 'function' && typeof CompositionEvent === 'function' ? 'yes' : 'no'"), "130: the UI event constructor family exists");
    Check(EB("(function(){ var e = new MouseEvent('click'); return e instanceof MouseEvent && e instanceof UIEvent && e instanceof Event && !(e instanceof KeyboardEvent) && !(e instanceof CustomEvent) ? 'yes' : 'no'; })()"), "130: MouseEvent instanceof follows the UIEvent -> Event chain");
    Check(EB("(function(){ var k = new KeyboardEvent('keydown'); var w = new WheelEvent('wheel'); var p = new PointerEvent('pointerdown'); return k instanceof UIEvent && !(k instanceof MouseEvent) && w instanceof MouseEvent && p instanceof MouseEvent && !(p instanceof WheelEvent) ? 'yes' : 'no'; })()"), "130: KeyboardEvent/WheelEvent/PointerEvent instanceof shapes are distinct and correct");
    Check(EB("Object.getPrototypeOf(MouseEvent.prototype) === UIEvent.prototype && Object.getPrototypeOf(UIEvent.prototype) === Event.prototype && Object.getPrototypeOf(WheelEvent.prototype) === MouseEvent.prototype && Object.getPrototypeOf(PointerEvent.prototype) === MouseEvent.prototype && Object.getPrototypeOf(KeyboardEvent.prototype) === UIEvent.prototype && Object.getPrototypeOf(FocusEvent.prototype) === UIEvent.prototype ? 'yes' : 'no'"), "130: interface prototype objects chain MouseEvent -> UIEvent -> Event");
    Check(EB("(function(){ var e = new MouseEvent('click', { clientX: 10, clientY: 20, screenX: 1, screenY: 2, button: 1, buttons: 3, ctrlKey: true, shiftKey: true }); return e.clientX === 10 && e.clientY === 20 && e.screenX === 1 && e.screenY === 2 && e.button === 1 && e.buttons === 3 && e.ctrlKey === true && e.shiftKey === true && e.altKey === false && e.metaKey === false ? 'yes' : 'no'; })()"), "130: MouseEvent init dictionary fields read back");
    Check(EB("(function(){ var e = new MouseEvent('x'); return e.clientX === 0 && e.clientY === 0 && e.button === 0 && e.buttons === 0 && e.bubbles === false && e.cancelable === false && e.detail === 0 && e.relatedTarget === null ? 'yes' : 'no'; })()"), "130: MouseEvent defaults (0 coordinates, no buttons, Event init defaults)");
    Check(EB("(function(){ var e = new MouseEvent('click', { ctrlKey: true, shiftKey: true }); return e.getModifierState('Control') === true && e.getModifierState('Shift') === true && e.getModifierState('Alt') === false && e.getModifierState('Meta') === false ? 'yes' : 'no'; })()"), "130: getModifierState reflects the init modifier keys");
    Check(EB("(function(){ var e = new MouseEvent('mouseout', { relatedTarget: document.getElementById('second') }); return e.relatedTarget !== null && e.relatedTarget.id === 'second' ? 'yes' : 'no'; })()"), "130: MouseEvent relatedTarget carries the given target");
    Check(EB("(function(){ var seen = []; var a = document.getElementById('a'); a.addEventListener('click', function (ev) { seen.push(ev.type + ':' + ev.clientX + ':' + (ev.target === a) + ':' + (ev instanceof MouseEvent)); }); a.dispatchEvent(new MouseEvent('click', { clientX: 42 })); return seen.join(',') === 'click:42:true:true' ? 'yes' : 'no'; })()"), "130: a constructed MouseEvent dispatches through the existing path with its fields");
    Check(EB("(function(){ var hits = []; document.getElementById('root').addEventListener('click', function () { hits.push('root'); }); var a = document.getElementById('a'); a.dispatchEvent(new MouseEvent('click', { bubbles: false })); var n = hits.length; a.dispatchEvent(new MouseEvent('click', { bubbles: true })); return n === 0 && hits.length === 1 ? 'yes' : 'no'; })()"), "130: constructed events honour the bubbles flag in dispatch");
    Check(EB("(function(){ var e = new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', location: 1, repeat: true, altKey: true }); return e.key === 'Enter' && e.code === 'Enter' && e.location === 1 && e.repeat === true && e.isComposing === false && e.altKey === true && e.getModifierState('Alt') === true && e.getModifierState('Control') === false ? 'yes' : 'no'; })()"), "130: KeyboardEvent init fields and modifiers");
    Check(EB("(function(){ var e = new WheelEvent('wheel', { deltaX: 0, deltaY: 120, deltaZ: 0, deltaMode: 1, clientX: 5 }); return e.deltaX === 0 && e.deltaY === 120 && e.deltaMode === 1 && e.clientX === 5 ? 'yes' : 'no'; })()"), "130: WheelEvent delta fields (construction only; dispatch integration is the DOM-events programme's)");
    Check(EB("(function(){ var e = new FocusEvent('focus', { relatedTarget: document.getElementById('second') }); return e instanceof UIEvent && !(e instanceof MouseEvent) && e.relatedTarget !== null && e.relatedTarget.id === 'second' ? 'yes' : 'no'; })()"), "130: FocusEvent relatedTarget and chain");
    Check(EB("(function(){ var e = new PointerEvent('pointerdown', { pointerId: 7, pointerType: 'pen', isPrimary: true, pressure: 0.5, clientX: 3 }); return e.pointerId === 7 && e.pointerType === 'pen' && e.isPrimary === true && e.pressure === 0.5 && e.clientX === 3 && e.width === 1 && e.height === 1 ? 'yes' : 'no'; })()"), "130: PointerEvent fields over the MouseEvent shape");
    Check(EB("(function(){ var e = new InputEvent('input', { data: 'x', inputType: 'insertText', isComposing: false }); return e.data === 'x' && e.inputType === 'insertText' && e.isComposing === false && e instanceof UIEvent ? 'yes' : 'no'; })()"), "130: InputEvent fields");
    Check(EB("(function(){ var e = new CompositionEvent('compositionstart', { data: 'abc' }); return e.data === 'abc' && e instanceof UIEvent ? 'yes' : 'no'; })()"), "130: CompositionEvent data");
    Check(EB("(function(){ var e = new UIEvent('scroll', { detail: 3 }); return e.detail === 3 && e.view === window && e instanceof Event && !(e instanceof MouseEvent) ? 'yes' : 'no'; })()"), "130: UIEvent detail and view (the realm window)");
    Check(EB("(function(){ var e = new MouseEvent('click', { cancelable: true }); e.preventDefault(); return e.defaultPrevented === true ? 'yes' : 'no'; })()"), "130: constructed events carry the working preventDefault state");
    Check(EB("(function(){ var a = new MouseEvent('mousedown', { which: 2 }); var b = new MouseEvent('mousedown'); var c = new MouseEvent('click'); var d = new MouseEvent('mousemove', { buttons: 1 }); var e = new MouseEvent('mousemove'); var f = new MouseEvent('x'); return a.which === 2 && b.which === 1 && c.which === 1 && d.which === 1 && e.which === 0 && f.which === 0 ? 'yes' : 'no'; })()"), "130: MouseEvent.which reads the init value, else button+1 on press-type events, 1 while held on move-type events, else 0 (Leaflet's drag gate)");
    Check(EB("(function(){ var a = new KeyboardEvent('keydown', { keyCode: 37 }); var b = new KeyboardEvent('keydown'); var c = new KeyboardEvent('keydown', { keyCode: 13, which: 0 }); var d = new KeyboardEvent('keypress', { charCode: 65 }); return a.keyCode === 37 && a.which === 37 && b.keyCode === 0 && b.which === 0 && c.which === 0 && d.charCode === 65 ? 'yes' : 'no'; })()"), "130: KeyboardEvent keyCode/which/charCode read the init values, with which defaulting to keyCode");
    Check(EB("(function(){ var h = document.getElementById('a').outerHTML; return h.indexOf('<p') === 0 && h.indexOf('id=\"a\"') > 0 && h.indexOf('one') > 0 && h.slice(-4) === '</p>' ? 'yes' : 'no:' + h.slice(0, 60); })()"), "130: outerHTML serializes the element itself (open tag, attributes, children, close tag)");
}
else Console.WriteLine("130: skipped (no Lexbor/JSC)");
    }

    // ---- 374. Event-model remainder (census round 4, tranche G3).
    // v7 lanes: click post-click state, createEvent gap
    // (cancelBubble/defaultPrevented/bubbles/detached-click),
    // window.event during dispatch, post-dispatch cleanup,
    // bubbled-to-window delivery, ErrorEvent. The ordering
    // lane stays stale (registration order at target is the
    // spec) and is not pinned here; mixin/DOM gaps are
    // remainder. Origin noted per pin.
    internal static async Task Section374()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var g3Fetch = new Dom8Fetcher();
    using var g3View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), g3Fetch), g3Fetch, pageCapabilities: networkGrant);
    await g3View.NavigateAsync(new Uri("https://dom8.test/events"));
    await g3View.RunScriptsAsync();
    string G3(string s) => g3View.Evaluate(s) as string ?? "";
    bool G3B(string s) => G3(s) == "yes";
    Check(G3B("(function(){ var e = document.createEvent('Event'); e.initEvent('foo', true, false); return e instanceof Event && e.type === 'foo' && e.bubbles === true && e.cancelable === false ? 'yes' : 'no'; })()"), "374: createEvent('Event') plus initEvent round-trips type/bubbles/cancelable (cancelBubble lane origin)");
    Check(G3B("(function(){ var a = document.createEvent('Events'); var m = document.createEvent('MouseEvent'); var bad = ''; try { document.createEvent('Nope'); } catch (e) { bad = e.name; } return a instanceof Event && m instanceof MouseEvent && m instanceof Event && bad === 'NotSupportedError' ? 'yes' : 'no'; })()"), "374: createEvent legacy aliases map to kinds and unknown names throw NotSupportedError");
    Check(G3B("(function(){ var e = document.createEvent('Event'); e.initEvent('x', true, true); var init = e.cancelBubble; e.stopPropagation(); var stopped = e.cancelBubble; e.cancelBubble = false; var kept = e.cancelBubble; e.cancelBubble = true; var set = e.cancelBubble; e.initEvent('y', false, false); var cleared = e.cancelBubble; return [init, stopped, kept, set, cleared].join(',') === 'false,true,true,true,false' ? 'yes' : 'no'; })()"), "374: cancelBubble tracks the stop flag, true-only writes, and initEvent clears (cancelBubble lane origin)");
    Check(G3B("(function(){ var e = document.createEvent('Event'); e.initEvent('x', true, true); e.stopPropagation(); var t = document.createElement('div'); t.dispatchEvent(e); return e.cancelBubble === false ? 'yes' : 'no'; })()"), "374: dispatch unsets the stop flag at the end (whatwg/dom dispatch step 14, cancelBubble lane origin)");
    Check(G3B("(function(){ var a = document.createEvent('Event'); a.initEvent('x', false, false); a.preventDefault(); var pd = a.defaultPrevented; a.returnValue = false; var rv = a.defaultPrevented; var b = document.createEvent('Event'); b.initEvent('y', false, true); b.returnValue = false; return [pd, rv, b.defaultPrevented, b.returnValue].join(',') === 'false,false,true,false' ? 'yes' : 'no'; })()"), "374: preventDefault and returnValue=false honor cancelability (defaultPrevented lane origin)");
    Check(G3B("Event.NONE === 0 && Event.CAPTURING_PHASE === 1 && Event.AT_TARGET === 2 && Event.BUBBLING_PHASE === 3 ? 'yes' : 'no'"), "374: the Event phase constants read 0/1/2/3 (order-at-target lane origin)");
    Check(G3B("(function(){ var el = document.createElement('div'); var o = []; el.addEventListener('click', function (e) { o.push('b:' + (e.eventPhase === Event.AT_TARGET)); }, false); el.addEventListener('click', function (e) { o.push('c:' + (e.eventPhase === Event.AT_TARGET)); }, true); el.dispatchEvent(new Event('click', { bubbles: true })); return o.join(',') === 'b:true,c:true' ? 'yes' : 'no'; })()"), "374: at-target listeners fire in registration order at phase AT_TARGET (spec; the lane file expects pre-2019 capture-first and stays remainder)");
    Check(G3B("(function(){ var own = Object.prototype.hasOwnProperty.call(window, 'event'); var init = window.event; return own && init === undefined ? 'yes' : 'no'; })()"), "374: window owns event, initially undefined (event-global lane origin)");
    Check(G3B("(function(){ var d = document.createElement('div'); var seen = 'none', inner = 'none'; d.addEventListener('x', function (e) { seen = (window.event === e) ? 'same' : 'other'; var n = document.createElement('i'); var e2 = new Event('y'); n.addEventListener('y', function (ev) { inner = (window.event === ev) ? 'inner' : 'outer'; }); n.dispatchEvent(e2); }); d.dispatchEvent(new Event('x')); return [seen, inner, String(window.event)].join(',') === 'same,inner,undefined' ? 'yes' : 'no'; })()"), "374: window.event tracks the dispatched event, nests, and restores to undefined");
    Check(G3B("(function(){ var parent = document.createElement('div'); var root = parent.attachShadow({ mode: 'open' }); document.body.append(parent); var span = document.createElement('span'); root.append(span); var shadowNode = root.firstElementChild; var got = []; shadowNode.addEventListener('e', function () { got.push(String(window.event)); }); parent.addEventListener('e', function (e) { got.push(window.event === e ? 'host' : 'miss'); }); shadowNode.dispatchEvent(new Event('e', { composed: true, bubbles: true })); parent.remove(); return got.join(',') === 'undefined,host' ? 'yes' : 'no'; })()"), "374: window.event hides inside shadow trees and exposes at the host (event-global lane origin)");
    Check(G3B("(function(){ var i = document.createElement('input'); i.type = 'checkbox'; document.body.append(i); var c = new MouseEvent('click'); var out = ''; i.onchange = function () { out = c.eventPhase + '|' + c.currentTarget + '|' + c.composedPath().length + '|' + (c.target === i) + '|' + (c.srcElement === i); }; i.dispatchEvent(c); i.remove(); return out === '0|null|0|true|true' ? 'yes' : 'no'; })()"), "374: post-click handlers read reset state -- phase NONE, no currentTarget, empty path, target kept (click lane origin)");
    Check(G3B("(function(){ var order = []; function rec(e) { order.push(e.currentTarget === window ? 'w' + e.eventPhase : e.currentTarget.nodeName + e.eventPhase); } window.addEventListener('w', rec, true); window.addEventListener('w', rec, false); document.addEventListener('w', rec, true); document.addEventListener('w', rec, false); document.body.addEventListener('w', rec, true); document.body.addEventListener('w', rec, false); var d = document.createElement('div'); document.body.append(d); d.addEventListener('w', rec, true); d.addEventListener('w', rec, false); d.dispatchEvent(new Event('w', { bubbles: true })); window.removeEventListener('w', rec, true); window.removeEventListener('w', rec, false); document.removeEventListener('w', rec, true); document.removeEventListener('w', rec, false); document.body.removeEventListener('w', rec, true); document.body.removeEventListener('w', rec, false); d.remove(); return order.join(',') === 'w1,#document1,BODY1,DIV2,DIV2,BODY3,#document3,w3' ? 'yes' : 'no'; })()"), "374: bubbled node events traverse window capture-first and bubble-last (bubbles lane origin)");
    Check(G3B("(function(){ var e = new ErrorEvent('error', { message: 'm', filename: 'f', lineno: 3, colno: 4 }); return e instanceof ErrorEvent && e instanceof Event && e.message === 'm' && e.filename === 'f' && e.lineno === 3 && e.colno === 4 ? 'yes' : 'no'; })()"), "374: the ErrorEvent constructor carries its payload (event-global lane origin)");
    Check(G3B("(function(){ var seen = []; var a = document.getElementById('a'); a.addEventListener('err', function (e) { seen.push(window.event === e ? 'win' : 'miss'); }); a.dispatchEvent(new ErrorEvent('err')); return seen.join(',') === 'win' ? 'yes' : 'no'; })()"), "374: a dispatched ErrorEvent exposes itself as window.event in listeners");
    g3View.Dispose();
}
else Console.WriteLine("374: skipped (no Lexbor/JSC)");
    }

    // 375: classic-script MIME blocking (fetch block-mime-as-script
    // lane origin). Blocked essences fire error and never execute;
    // the two allowed legacy types and JavaScript load and execute.
    internal static async Task Section375()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var g4Fetch = new G4ScriptMimeFetcher();
    using var g4View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), g4Fetch), g4Fetch, pageCapabilities: networkGrant);
    await g4View.NavigateAsync(new Uri("https://g4.test/g4/scripts"));
    await g4View.RunScriptsAsync();
    string G4(string s) => g4View.Evaluate(s) as string ?? "";
    async Task<bool> WaitFor375(Func<bool> condition)
    {
        // The 373 shape: drain queued host tasks (the script
        // fetch completions) every poll, so the wait holds in
        // every regime, owner pump or not.
        for (var i = 0; i < 200; i++)
        {
            g4View.PumpScriptTasks();
            if (condition()) return true;
            await Task.Delay(10);
        }
        g4View.PumpScriptTasks();
        return condition();
    }
    Check(G4("(function(){ window.__g4 = {}; function t(name, src){ var s = document.createElement('script'); s.onload = function(){ window.__g4[name] = 'load:' + (window['__g4ran_' + name] ? 'ran' : 'norun'); }; s.onerror = function(){ window.__g4[name] = 'error:' + (window['__g4ran_' + name] ? 'ran' : 'norun'); }; s.src = src; document.head.appendChild(s); } t('csv', '/g4/blocked-csv.js'); t('audio', '/g4/blocked-audio.js'); t('video', '/g4/blocked-video.js'); t('image', '/g4/blocked-image.js'); t('empty', '/g4/blocked-empty.js'); t('html', '/g4/allowed-html.js'); t('plain', '/g4/allowed-plain.js'); t('js', '/g4/allowed-js.js'); return 'yes'; })()") == "yes"
        && await WaitFor375(() => G4("'' + Object.keys(window.__g4).length") == "8"),
        "375: all eight MIME-probe scripts settle exactly one event each (block-mime-as-script lane origin)");
    Check(G4("window.__g4.csv") == "error:norun",
        "375: text/csv errors and never executes");
    Check(G4("window.__g4.audio") == "error:norun",
        "375: audio/* errors and never executes");
    Check(G4("window.__g4.video") == "error:norun",
        "375: video/* errors and never executes");
    Check(G4("window.__g4.image") == "error:norun",
        "375: image/* errors and never executes");
    Check(G4("window.__g4.empty") == "error:norun",
        "375: an empty blocked body still errors without executing");
    Check(G4("window.__g4.html") == "load:ran",
        "375: text/html loads and executes (the lane's allowed legacy type)");
    Check(G4("window.__g4.plain") == "load:ran",
        "375: text/plain loads and executes (the lane's allowed legacy type)");
    Check(G4("window.__g4.js") == "load:ran",
        "375: text/javascript loads and executes (predicate regression guard)");
    g4View.Dispose();
}
else Console.WriteLine("375: skipped (no Lexbor/JSC)");
    }

    // 377: initCustomEvent legacy semantics (CustomEvent.html
    // origin). The type parameter is mandatory; an absent
    // detail defaults to null everywhere a CustomEvent detail
    // surfaces (legacy init, fresh createEvent, constructor).
    internal static async Task Section377()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var g6Fetch = new Dom8Fetcher();
    using var g6View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), g6Fetch), g6Fetch, pageCapabilities: networkGrant);
    await g6View.NavigateAsync(new Uri("https://dom8.test/events"));
    await g6View.RunScriptsAsync();
    string G6(string s) => g6View.Evaluate(s) as string ?? "";
    bool G6B(string s) => G6(s) == "yes";
    Check(G6B("(function(){ var e = document.createEvent('CustomEvent'); try { e.initCustomEvent(); return 'no'; } catch (err) { return err.name === 'TypeError' ? 'yes' : 'no:' + err.name; } })()"), "377: initCustomEvent with no arguments throws TypeError (CustomEvent.html origin)");
    Check(G6B("(function(){ var e = document.createEvent('CustomEvent'); e.initCustomEvent('foo'); return e.type === 'foo' && e.bubbles === false && e.cancelable === false && e.detail === null ? 'yes' : 'no'; })()"), "377: initCustomEvent defaults are type-only with null detail (CustomEvent.html origin)");
    Check(G6B("(function(){ var e = document.createEvent('CustomEvent'); e.initCustomEvent('b', true, true, 7); return e.type === 'b' && e.bubbles === true && e.cancelable === true && e.detail === 7 ? 'yes' : 'no'; })()"), "377: initCustomEvent carries all four arguments including detail");
    Check(G6B("document.createEvent('CustomEvent').detail === null ? 'yes' : 'no'"), "377: a fresh createEvent CustomEvent reads detail null, not undefined");
    Check(G6B("(function(){ var a = new CustomEvent('x'); var b = new CustomEvent('y', { detail: 5 }); var c = new CustomEvent('z', {}); return a.detail === null && b.detail === 5 && c.detail === null ? 'yes' : 'no'; })()"), "377: the CustomEvent constructor defaults a missing or undefined detail to null");
    g6View.Dispose();
}
else Console.WriteLine("377: skipped (no Lexbor/JSC)");
    }
}
