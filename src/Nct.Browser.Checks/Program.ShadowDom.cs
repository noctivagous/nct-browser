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

sealed class ShadowDomFetcher : PageFetcher

{
    private const string Html = "<html><head><style>"
        + ".tint { color: #0000ff; }"
        + "</style></head><body>"
        + "<x-panel id=\"p1\" data-level=\"3\"><span id=\"light1\">light</span></x-panel>"
        + "<x-closed id=\"c1\"></x-closed>"
        + "<span class=\"tint\" id=\"lighttint\">light-tint</span>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 118. Custom Elements + Shadow DOM: define/upgrade (parser,
    internal static async Task Section118()
    {
// ---- 118. Custom Elements + Shadow DOM: define/upgrade (parser,
// createElement), constructor invocation and prototype adoption,
// connected/disconnected/attributeChanged callbacks,
// customElements.get/whenDefined, name validation, attachShadow
// open/closed, shadow rendering, scoped shadow styles and shadow
// innerHTML. The fixture carries a parser-created custom element
// (upgraded at define), a closed host and light controls; all
// behaviour is driven through Evaluate and layout is re-resolved
// explicitly.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var shadowFetch = new ShadowDomFetcher();
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), shadowFetch), shadowFetch, networkGrant);
    await sView.NavigateAsync(new Uri("https://shadow.test/"));
    sView.Evaluate("window.__log = []; window.__constructed = 0; window.MyPanel = class extends HTMLElement { constructor() { super(); window.__constructed++; var root = this.attachShadow({mode: 'open'}); var style = document.createElement('style'); style.textContent = '.tint { color: #ff0000; }'; root.appendChild(style); var s = document.createElement('span'); s.setAttribute('class', 'tint'); s.setAttribute('id', 'shadows1'); s.textContent = 'shadow-hi'; root.appendChild(s); } myMethod() { return 'proto-ok'; } connectedCallback() { window.__log.push('connected:' + this.id); } disconnectedCallback() { window.__log.push('disconnected:' + this.id); } attributeChangedCallback(n,o,v) { window.__log.push('attr:' + this.id + ':' + n + ':' + o + ':' + v); } }; window.MyPanel.observedAttributes = ['data-level']; customElements.define('x-panel', window.MyPanel);");
    Check((double?)sView.Evaluate("window.__constructed") == 1, "118: define upgrades the parser-created element (constructor ran)");
    Check((string?)sView.Evaluate("document.getElementById('p1').myMethod()") == "proto-ok", "118: the upgraded wrapper gains the constructor prototype (custom method callable)");
    Check((bool?)sView.Evaluate("document.getElementById('p1') instanceof window.MyPanel") == true, "118: the upgraded wrapper passes instanceof against the constructor");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("connected:p1") == true, "118: connectedCallback fires on upgrade while connected");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:null:3") == true, "118: observed attributes present at upgrade replay attributeChangedCallback");
    sView.Evaluate("document.getElementById('p1').setAttribute('data-level', '4');");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:3:4") == true, "118: setAttribute fires attributeChangedCallback for an observed attribute");
    sView.Evaluate("document.getElementById('p1').removeAttribute('data-level');");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:4:null") == true, "118: removeAttribute fires attributeChangedCallback with null");
    sView.Evaluate("window.__el2 = document.createElement('x-panel'); window.__el2.id = 'p2'; document.body.appendChild(window.__el2);");
    Check((double?)sView.Evaluate("window.__constructed") == 2, "118: createElement after define upgrades the new element");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("connected:p2") == true, "118: connectedCallback fires when a customized element is inserted into the connected tree");
    sView.Evaluate("document.body.removeChild(window.__el2);");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("disconnected:p2") == true, "118: disconnectedCallback fires on removal from the connected tree");
    sView.Evaluate("document.getElementById('p1').appendChild(document.createElement('b'));");
    Check((bool?)sView.Evaluate("document.getElementById('p1').querySelector('b') !== null") == true, "118: element statics survive prototype adoption (appendChild/querySelector on the upgraded wrapper)");
    Check((bool?)sView.Evaluate("customElements.get('x-panel') === window.MyPanel") == true, "118: customElements.get returns the constructor");
    Check((bool?)sView.Evaluate("customElements.get('x-nope') === undefined") == true, "118: customElements.get is undefined for an unknown name");
    Check((bool?)sView.Evaluate("customElements.whenDefined('x-panel') instanceof Promise") == true, "118: whenDefined returns a Promise, resolved immediately when already defined");
    sView.Evaluate("window.__wdSettled = false; customElements.whenDefined('x-late').then(function(){ window.__wdSettled = true; });");
    Check((bool?)sView.Evaluate("customElements.whenDefined('x-late') instanceof Promise") == true, "118: whenDefined returns a Promise before the definition exists");
    sView.Evaluate("window.LateCtor = class extends HTMLElement {}; customElements.define('x-late', window.LateCtor);");
    var wdSettled = false;
    for (int i = 0; i < 20 && !wdSettled; i++) wdSettled = (bool?)sView.Evaluate("window.__wdSettled") == true;
    Check(wdSettled, "118: whenDefined resolves when the name is defined");
    sView.Evaluate("window.__rejName = null; customElements.whenDefined('novalidname').then(function(){ window.__rejName = 'resolved'; }, function(e){ window.__rejName = e.name; });");
    string? rejName = null;
    for (int i = 0; i < 20 && rejName is null; i++) rejName = sView.Evaluate("window.__rejName") as string;
    Check(rejName == "SyntaxError", "118: whenDefined rejects with SyntaxError for an invalid name (got " + rejName + ")");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('foo', class extends HTMLElement {}); return 'none'; } catch (e) { return e.name; } })()") == "SyntaxError", "118: defining an invalid name throws SyntaxError");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('x-panel', class extends HTMLElement {}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: redefining a name throws NotSupportedError");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('x-other', window.MyPanel); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: reusing a constructor throws NotSupportedError");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot !== null") == true, "118: an open shadow root is visible via .shadowRoot");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.host === document.getElementById('p1')") == true, "118: shadowRoot.host reaches the host element");
    sView.Evaluate("window.__closedBuilt = 0; window.ClosedCtor = class extends HTMLElement { constructor() { super(); window.__closedBuilt++; var r = this.attachShadow({mode: 'closed'}); var s = document.createElement('span'); s.textContent = 'closed-hi'; r.appendChild(s); } }; customElements.define('x-closed', window.ClosedCtor);");
    Check((double?)sView.Evaluate("window.__closedBuilt") == 1, "118: a closed host upgrades (constructor ran)");
    Check((bool?)sView.Evaluate("document.getElementById('c1').shadowRoot === null") == true, "118: a closed shadow root reads as null from script");
    Check((string?)sView.Evaluate("(function(){ try { document.getElementById('p1').attachShadow({mode: 'open'}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: a second attachShadow throws NotSupportedError");
    sView.Evaluate("window.BadCtor = class extends HTMLElement { constructor() { super(); throw new Error('boom'); } }; customElements.define('x-bad', window.BadCtor);");
    Check((bool?)sView.Evaluate("document.createElement('x-bad') instanceof window.BadCtor") == false, "118: a throwing constructor leaves the element uncustomized");
    sView.Relayout(800, 600);
    var sDoc = sView.Document!;
    var p1Host = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "p1");
    var p1Shadow = sDoc.ShadowRootOf(p1Host);
    Check(p1Shadow is not null, "118: the engine holds the shadow root for the upgraded host");
    var shadowTextId = sDoc.Descendants(p1Shadow!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "shadow-hi").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == shadowTextId), "118: shadow content renders (layout fragment exists for the shadow child)");
    var lightTextId = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "light").Id;
    Check(!sView.Layout!.Fragments.Any(f => f.SourceNodeId == lightTextId), "118: a light child without a slot produces no fragment");
    Check(string.Equals(sView.Layout!.Fragments.First(f => f.SourceNodeId == shadowTextId).Color, "#ff0000", StringComparison.OrdinalIgnoreCase), "118: a shadow <style> styles the shadow child");
    var lightTintId = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "light-tint").Id;
    Check(string.Equals(sView.Layout!.Fragments.First(f => f.SourceNodeId == lightTintId).Color, "#0000ff", StringComparison.OrdinalIgnoreCase), "118: the same document-level rule still styles light content (and does not reach the shadow child)");
    var c1Host = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "c1");
    var closedTextId = sDoc.Descendants(sDoc.ShadowRootOf(c1Host)!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "closed-hi").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == closedTextId), "118: closed shadow content renders (mode gates script visibility, not rendering)");
    Check((bool?)sView.Evaluate("document.querySelector('#shadows1') === null") == true, "118: document.querySelector does not find shadow content");
    Check((bool?)sView.Evaluate("document.querySelector('.tint').id === 'lighttint'") == true, "118: document selectors match light content only");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.querySelector('#shadows1') !== null") == true, "118: shadowRoot.querySelector finds shadow content");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.getElementById('shadows1') !== null") == true, "118: shadowRoot.getElementById finds shadow content");
    Check((bool?)sView.Evaluate("document.getElementById('shadows1') === null") == true, "118: document.getElementById does not find shadow content");
    sView.Evaluate("document.getElementById('p1').shadowRoot.innerHTML = '<b id=\"innerb\">bold</b>';");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.querySelector('#innerb') !== null") == true, "118: innerHTML on a shadow root replaces its children");
    Check(((string?)sView.Evaluate("document.getElementById('p1').shadowRoot.innerHTML"))?.Contains("innerb") == true, "118: shadowRoot.innerHTML serializes its children");
    sView.Relayout(800, 600);
    var innerTextId = sDoc.Descendants(p1Shadow!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "bold").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == innerTextId), "118: shadow innerHTML content renders");
    Console.WriteLine("Browser shadow-dom checks passed");
}
    }

    // ---- 295. Shadow DOM sweep: the rote surface. attachShadow accepts
    internal static async Task Section295()
    {
// ---- 295. Shadow DOM sweep: the rote surface. attachShadow accepts
// the full ShadowOptions init (mode required, slotAssignment enum,
// delegatesFocus/clonable/serializable stored) and rejects non-host
// names; Event gains composed/composedPath with the shadow-crossing
// path; :host/:host()/:host-context() style the host from shadow
// sheets. Slot distribution, ::slotted, slotchange firing and the
// declarative template form stay out (checklist sections 8-9).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var shPage = """
        <html><head><style>
        body { margin: 0; font-family: Arial; }
        #hh { color: #ff0000; }
        .tie { color: #ff0000; }
        .plain { color: #ff0000; }
        :host { color: #123456; }
        </style></head><body>
        <div class="ctx" id="ctxwrap"><div id="chc"></div></div>
        <div id="hh"></div>
        <div id="tiehost" class="tie"></div>
        <div id="plainhost" class="plain"></div>
        <div id="spechost" class="special"></div>
        <div id="outer"><div id="mid"><button id="btn" type="button">go</button></div></div>
        </body></html>
        """;
    var shFetch = new StorageFetcher();
    using var shView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), shFetch), shFetch, networkGrant);
    await shView.LoadBytesAsync(Encoding.UTF8.GetBytes(shPage));
    shView.Evaluate("window.__fired = false;");
    shView.Evaluate("""
        (function () {
          function mkStyle(css) { var st = document.createElement('style'); st.textContent = css; return st; }
          function hostSpan(root, id, text) { var s = document.createElement('span'); s.id = id; s.textContent = text; root.appendChild(s); return s; }
          var hh = document.getElementById('hh');
          var hr = hh.attachShadow({ mode: 'open' });
          hr.appendChild(mkStyle(':host { color: #00ff00; }'));
          window.__hs = hostSpan(hr, 'hs', 'host-hi');
          var tie = document.getElementById('tiehost');
          var tier = tie.attachShadow({ mode: 'open' });
          tier.appendChild(mkStyle(':host { color: #00ff00; }'));
          window.__ts = hostSpan(tier, 'ts', 'tie-hi');
          var spec = document.getElementById('spechost');
          var specr = spec.attachShadow({ mode: 'open' });
          specr.appendChild(mkStyle(':host(.special) { color: #0000ff; }'));
          window.__ss = hostSpan(specr, 'ss', 'spec-hi');
          var plain = document.getElementById('plainhost');
          var plainr = plain.attachShadow({ mode: 'open' });
          plainr.appendChild(mkStyle(':host(.special) { color: #0000ff; }'));
          window.__ps = hostSpan(plainr, 'ps', 'plain-hi');
          var chc = document.getElementById('chc');
          var chcr = chc.attachShadow({ mode: 'open' });
          chcr.appendChild(mkStyle(':host-context(.ctx) { color: #ff00ff; }'));
          window.__cs = hostSpan(chcr, 'cs', 'ctx-hi');
          var slotHost = document.createElement('div');
          slotHost.id = 'slothost';
          document.body.appendChild(slotHost);
          var slotRoot = slotHost.attachShadow({ mode: 'open', slotAssignment: 'manual' });
          slotRoot.innerHTML = '<slot name="s1"></slot>';
          window.__slot = slotRoot.querySelector('slot');
          var light = document.createElement('b');
          light.id = 'lb';
          light.textContent = 'light-b';
          slotHost.appendChild(light);
          window.__slot.addEventListener('slotchange', function () { window.__fired = true; });
          var ch = document.createElement('div');
          ch.id = 'clonehost';
          document.body.appendChild(ch);
          var chr = ch.attachShadow({ mode: 'open', clonable: true });
          var csp = document.createElement('span');
          csp.textContent = 'clone-hi';
          chr.appendChild(csp);
          window.__cloneHost = ch;
          var btn = document.getElementById('btn');
          btn.addEventListener('tpath', function (e) {
            window.__path = e.composedPath();
            window.__composedFlag = e.composed;
          });
          btn.addEventListener('click', function (e) { window.__clickComposed = e.composed; });
        })();
        """);
    Check((bool?)shView.Evaluate("document.querySelector(':host') === null") == true, "295: document.querySelector(':host') is valid and matches nothing (no throw)");
    Check((bool?)shView.Evaluate("document.getElementById('hh').querySelector(':host') === null") == true, "295: element.querySelector(':host') matches nothing outside shadow evaluation");
    Check((bool?)shView.Evaluate("document.getElementById('hh').matches(':host') === false") == true, "295: matches(':host') is false without a shadow context");
    Check((bool?)shView.Evaluate("window.__hs && (function(){ try { window.__hs.getRootNode; return true; } catch(e){ return false; } })()") == true, "295: shadow span is reachable for traversal checks");
    Check((bool?)shView.Evaluate("window.__hs.getRootNode() === document.getElementById('hh').shadowRoot") == true, "295: getRootNode() stops at the shadow root");
    Check((bool?)shView.Evaluate("window.__hs.getRootNode({composed:true}) === document") == true, "295: getRootNode({composed:true}) crosses into the host tree");
    Check((bool?)shView.Evaluate("document.getElementById('hh').getRootNode() === document") == true, "295: getRootNode() on the host is the document");
    Check((bool?)shView.Evaluate("window.__hs.isConnected === true") == true, "295: isConnected is true inside a connected shadow tree");
    Check((bool?)shView.Evaluate("new Event('e').composed === false") == true, "295: Event.composed defaults to false");
    Check((bool?)shView.Evaluate("new Event('e', {composed:true}).composed === true") == true, "295: Event.composed reads the init dictionary");
    Check((bool?)shView.Evaluate("new CustomEvent('c', {composed:true}).composed === true") == true, "295: CustomEvent.composed reads the init dictionary");
    Check((bool?)shView.Evaluate("new Event('x').composedPath().length === 0") == true, "295: composedPath() outside dispatch is empty");
    Check((string?)shView.Evaluate("(function(){ try { document.createElement('input').attachShadow({mode:'open'}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "295: attachShadow on an input rejects (not a valid shadow host)");
    Check((string?)shView.Evaluate("(function(){ try { document.createElement('slot').attachShadow({mode:'open'}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "295: attachShadow on a slot rejects (not a valid shadow host)");
    Check((bool?)shView.Evaluate("document.createElement('span').attachShadow({mode:'open'}) !== null") == true, "295: attachShadow accepts a listed host name (span)");
    Check((string?)shView.Evaluate("(function(){ try { document.createElement('div').attachShadow({}); return 'none'; } catch (e) { return e.name; } })()") == "TypeError", "295: attachShadow without a mode throws TypeError");
    Check((string?)shView.Evaluate("(function(){ try { document.createElement('div').attachShadow({mode:'x'}); return 'none'; } catch (e) { return e.name; } })()") == "TypeError", "295: attachShadow with a bad mode throws TypeError");
    Check(((string?)shView.Evaluate("(function(){ try { document.createElement('div').attachShadow({mode:'open', slotAssignment:'bogus'}); return 'none'; } catch (e) { return e.name + '|' + e.message; } })()") ?? "").Contains("TypeError"), "295: a bad slotAssignment throws TypeError");
    Check(((string?)shView.Evaluate("(function(){ try { document.createElement('div').attachShadow({mode:'open', slotAssignment:'bogus'}); return 'none'; } catch (e) { return e.message; } })()") ?? "").Contains("enum value"), "295: the slotAssignment TypeError names the enum violation");
    Check((bool?)shView.Evaluate("document.createElement('div').attachShadow({mode:'open', slotAssignment:'manual', delegatesFocus:true, clonable:false, serializable:false}).mode === 'open'") == true, "295: a manual slotAssignment init is accepted (no distribution follows)");
    Check((bool?)shView.Evaluate("window.__slot.assignedNodes().length === 0 && window.__slot.assignedElements().length === 0") == true, "295: assignedNodes/assignedElements stay honestly empty without distribution");
    Check((bool?)shView.Evaluate("document.getElementById('lb').assignedSlot === null") == true, "295: assignedSlot is honestly null without distribution");
    Check((bool?)shView.Evaluate("window.__slot.name === 's1'") == true, "295: slot.name reflects the attribute");
    shView.Evaluate("window.__slot.name = 's2';");
    Check((bool?)shView.Evaluate("window.__slot.name === 's2' && window.__slot.getAttribute('name') === 's2'") == true, "295: slot.name writes through to the attribute");
    Check((bool?)shView.Evaluate("window.__hs.getRootNode().querySelector(':host span') !== null") == true, "295: shadowRoot.querySelector(':host span') reaches the shadow span through the host hop");
    Check((bool?)shView.Evaluate("window.__hs.getRootNode().querySelector(':host') === null") == true, "295: shadowRoot.querySelector(':host') matches nothing (the host is not a descendant)");
    Check((bool?)shView.Evaluate("(function(){ try { document.querySelector(':host('); return false; } catch (e) { return true; } })()") == true, "295: an unterminated :host() throws");
    Check((bool?)shView.Evaluate("(function(){ try { document.querySelector(':host(div span)'); return false; } catch (e) { return true; } })()") == true, "295: :host() rejects a complex (non-compound) argument");
    Check((bool?)shView.Evaluate("window.__cloneHost.cloneNode(true).shadowRoot !== null && window.__cloneHost.cloneNode(true).shadowRoot.querySelector('span') !== null") == true, "295: a deep clone copies a clonable shadow root with its children");
    Check((bool?)shView.Evaluate("window.__cloneHost.cloneNode(false).shadowRoot === null") == true, "295: a shallow clone never copies shadow content");
    Check((bool?)shView.Evaluate("document.getElementById('hh').cloneNode(true).shadowRoot === null") == true, "295: a deep clone drops a non-clonable shadow root");
    Check((bool?)shView.Evaluate("(function(){ try { document.adoptNode(document.getElementById('hh').shadowRoot); return false; } catch (e) { return true; } })()") == true, "295: adoptNode of a shadow root throws");
    shView.Evaluate("document.getElementById('btn').dispatchEvent(new Event('tpath', {bubbles:true, composed:true}));");
    Check((bool?)shView.Evaluate("window.__composedFlag === true") == true, "295: the composed flag survives dispatch");
    Check((bool?)shView.Evaluate("window.__path[0] === document.getElementById('btn')") == true, "295: composedPath starts at the target");
    Check((bool?)shView.Evaluate("window.__path[window.__path.length-1] === window") == true, "295: a document-reaching path ends with the window");
    shView.Evaluate("document.getElementById('btn').click();");
    Check((bool?)shView.Evaluate("window.__clickComposed === true") == true, "295: the synthetic click is composed");
    shView.Evaluate("""
        window.__hs.addEventListener('tshadow2', function (e) {
          window.__spath = e.composedPath();
        });
        window.__hs.dispatchEvent(new Event('tshadow2', {bubbles:true, composed:true}));
        """);
    Check((bool?)shView.Evaluate("window.__spath.indexOf(document.getElementById('hh')) !== -1") == true, "295: a composed shadow path crosses from the root to the host");
    Check((bool?)shView.Evaluate("window.__spath.some(function(n){ return n.nodeName === '#shadow-root'; })") == true, "295: a composed shadow path includes the shadow root");
    shView.Evaluate("""
        window.__hs.addEventListener('tshadow3', function (e) {
          window.__spath3 = e.composedPath();
        });
        window.__hs.dispatchEvent(new Event('tshadow3', {bubbles:true}));
        """);
    Check((bool?)shView.Evaluate("window.__spath3.indexOf(document.getElementById('hh')) === -1") == true, "295: a non-composed shadow path never reaches the host");
    Check((string?)shView.Evaluate("window.__spath3[window.__spath3.length-1].nodeName") == "#shadow-root", "295: a non-composed shadow path stops at the shadow root");
    shView.Evaluate("window.__slot.dispatchEvent(new Event('slotchange', {bubbles:true}));");
    Check((bool?)shView.Evaluate("window.__fired === true") == true, "295: a manually dispatched slotchange reaches the slot listener");
    shView.Relayout(800, 600);
    var shDoc = shView.Document!;
    string? ShColor(string text, string hostId)
    {
        var host = shDoc.Descendants(shDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == hostId);
        var shadow = shDoc.ShadowRootOf(host)!;
        var id = shDoc.Descendants(shadow).First(n => n.Kind == BrowserNodeKind.Text && n.Text == text).Id;
        return shView.Layout!.Fragments.First(f => f.SourceNodeId == id).Color;
    }
    Check(string.Equals(ShColor("host-hi", "hh"), "#ff0000", StringComparison.OrdinalIgnoreCase), "295: a document #id rule beats :host on specificity (host-hi reads " + ShColor("host-hi", "hh") + ")");
    Check(string.Equals(ShColor("tie-hi", "tiehost"), "#ff0000", StringComparison.OrdinalIgnoreCase), "295: a document rule wins an exact-specificity tie with shadow :host (tie-hi reads " + ShColor("tie-hi", "tiehost") + ")");
    Check(string.Equals(ShColor("spec-hi", "spechost"), "#0000ff", StringComparison.OrdinalIgnoreCase), "295: :host(.special) styles the matching host (spec-hi reads " + ShColor("spec-hi", "spechost") + ")");
    Check(string.Equals(ShColor("plain-hi", "plainhost"), "#ff0000", StringComparison.OrdinalIgnoreCase), "295: :host(.special) does not leak onto a host without the class (plain-hi reads " + ShColor("plain-hi", "plainhost") + ")");
    Check(string.Equals(ShColor("ctx-hi", "chc"), "#ff00ff", StringComparison.OrdinalIgnoreCase), "295: :host-context(.ctx) styles through an outer ancestor (ctx-hi reads " + ShColor("ctx-hi", "chc") + ")");
    Console.WriteLine("Browser shadow-dom sweep checks passed");
}
else Console.WriteLine("295: skipped (no Lexbor/JSC)");
    }

    internal static async Task Section381()
    {
// ---- 381. Shadow :host overlay reads the enclosing scope, per document.
// archive.org's header painted wrong two ways. First, the only stashed
// document match was a single shared slot, so a late pass on another
// document poisoned it, the overlay silently stayed off, and the topnav
// host lost its :host background and customs (white band). Second, the
// overlay re-offered nothing for a nested host and ranked shadow :host
// above outer rules, so the subnav :host grid beat the enclosing scope's
// .hidden and six hidden panels painted over the hero. The overlay now
// re-offers the enclosing scope's stashed match (document snapshot for
// a light-DOM host, containing shadow scope for a nested one) with its
// native order, so at equal specificity the outer tree wins the tie.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nxPage = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<div id=\"top\"></div>"
        + "</body></html>";
    var nxFetch = new StorageFetcher();
    using var nxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nxFetch), nxFetch, networkGrant);
    await nxView.LoadBytesAsync(Encoding.UTF8.GetBytes(nxPage));
    nxView.Evaluate("""
        (function () {
          var top = document.getElementById('top');
          var troot = top.attachShadow({ mode: 'open' });
          troot.innerHTML = '<style>.hidden { display: none; } #midid { color: #ff0000; }</style>'
            + '<div id="mid" class="hidden"></div>'
            + '<div id="midid"></div>'
            + '<div id="midplain"></div>';
          function hostWith(id) {
            for (var i = 0; i < troot.children.length; i++)
              if (troot.children[i].id === id) return troot.children[i];
            return null;
          }
          function attachGrid(h, text) {
            var r = h.attachShadow({ mode: 'open' });
            r.innerHTML = '<style>:host { display: grid; color: #00ff00; }</style><span>' + text + '</span>';
            return r;
          }
          window.__midr = attachGrid(hostWith('mid'), 'hidden-leaf');
          window.__plainr = attachGrid(hostWith('midplain'), 'plain-leaf');
          var rid = hostWith('midid').attachShadow({ mode: 'open' });
          rid.innerHTML = '<style>:host { display: grid; color: #00ff00; }</style><span>spec-leaf</span>';
          window.__specr = rid;
        })();
        """);
    nxView.Relayout(800, 600);
    Check(((double?)nxView.Evaluate("window.__midr.querySelector('span').getBoundingClientRect().width") ?? -1) == 0,
        "381: the enclosing scope's .hidden beats a nested :host grid at equal specificity (hidden leaf has no box)");
    Check((double?)nxView.Evaluate("window.__plainr.querySelector('span').getBoundingClientRect().width") > 0,
        "381: :host grid still applies with no competing outer rule (plain leaf renders)");
    var nxDoc = nxView.Document!;
    var topHost = nxDoc.Descendants(nxDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "top");
    var topRoot = nxDoc.ShadowRootOf(topHost)!;
    var specHost = nxDoc.Descendants(topRoot).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "midid");
    var specRoot = nxDoc.ShadowRootOf(specHost)!;
    string? NxColor(string text, BrowserDocument.Node root)
    {
        var tid = nxDoc.Descendants(root).First(n => n.Kind == BrowserNodeKind.Text && n.Text == text).Id;
        return nxView.Layout!.Fragments.First(f => f.SourceNodeId == tid).Color;
    }
    Check(string.Equals(NxColor("spec-leaf", specRoot), "#ff0000", StringComparison.OrdinalIgnoreCase),
        "381: a higher-specificity outer rule beats nested :host (spec leaf reads red)");
    // Two-document isolation: a plain page's pass must not steal
    // the first page's document snapshot (pre-fix the shared slot
    // read the other document, the overlay stayed off, :host lost).
    var isoPage = "<html><head><style>body { margin: 0; }</style></head><body><div id=\"h1\"></div></body></html>";
    var isoFetch = new StorageFetcher();
    using var isoView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), isoFetch), isoFetch, networkGrant);
    await isoView.LoadBytesAsync(Encoding.UTF8.GetBytes(isoPage));
    isoView.Evaluate("""
        (function () {
          var h = document.getElementById('h1');
          var r = h.attachShadow({ mode: 'open' });
          r.innerHTML = '<style>:host { color: #00ff00; }</style><span>iso-hi</span>';
        })();
        """);
    isoView.Relayout(400, 300);
    var isoDoc = isoView.Document!;
    var isoRoot = isoDoc.ShadowRootOf(isoDoc.Descendants(isoDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "h1"))!;
    string? IsoColor()
    {
        var tid = isoDoc.Descendants(isoRoot).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "iso-hi").Id;
        return isoView.Layout!.Fragments.First(f => f.SourceNodeId == tid).Color;
    }
    Check(string.Equals(IsoColor(), "#00ff00", StringComparison.OrdinalIgnoreCase), "381: :host color applies before any second document (iso reads green)");
    using var otherView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new StorageFetcher()), new StorageFetcher(), networkGrant);
    await otherView.LoadBytesAsync(Encoding.UTF8.GetBytes("<html><head><style>body { margin: 0; }</style></head><body><p>other</p></body></html>"));
    otherView.Relayout(400, 300);
    isoView.Relayout(400, 300);
    Check(string.Equals(IsoColor(), "#00ff00", StringComparison.OrdinalIgnoreCase), "381: :host color survives another document's pass (iso still reads green)");
    Console.WriteLine("Browser shadow overlay scope checks passed");
}
else Console.WriteLine("381: skipped (no Lexbor/JSC)");
    }

    internal static async Task Section295b()
    {
// ---- 295b. Nested slot distribution renders + shadow image discovery.
// A slot nested inside the shadow tree (not only a direct shadow-root
// child) renders its host's assigned light children in place, and an
// img anywhere in a shadow tree is an image-collection target: both
// failed on archive.org's search page (tab content dropped, tile
// covers never fetched), where slots sit several divs deep and every
// tile image lives under four shadow roots.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nxPage = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<div id=\"nest\"></div>"
        + "</body></html>";
    var nxFetch = new StorageFetcher();
    using var nxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nxFetch), nxFetch, networkGrant);
    await nxView.LoadBytesAsync(Encoding.UTF8.GetBytes(nxPage));
    nxView.Evaluate("""
        (function () {
          var host = document.getElementById('nest');
          var root = host.attachShadow({ mode: 'open' });
          root.innerHTML = '<section><div><slot name="deep"></slot></div></section><slot></slot>';
          var b = document.createElement('b'); b.id = 'deepb'; b.setAttribute('slot', 'deep'); b.textContent = 'DEEP';
          var i = document.createElement('i'); i.id = 'plaini'; i.textContent = 'PLAIN';
          var u = document.createElement('u'); u.id = 'lostu'; u.setAttribute('slot', 'nowhere'); u.textContent = 'LOST';
          host.appendChild(b); host.appendChild(i); host.appendChild(u);
          var im = document.createElement('img'); im.id = 'shadowim';
          root.appendChild(im);
          im.src = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==';
          window.__nx = { b: b, i: i, u: u, im: im };
          return 'yes';
        })();
        """);
    nxView.Relayout(400, 300);
    Check((double?)nxView.Evaluate("window.__nx.b.getBoundingClientRect().width") > 0, "295b: a slot nested in the shadow tree renders its assigned light child");
    Check((double?)nxView.Evaluate("window.__nx.i.getBoundingClientRect().width") > 0, "295b: a top-level default slot still renders its unassigned light child");
    Check((double?)nxView.Evaluate("window.__nx.u.getBoundingClientRect().width") == 0, "295b: a light child naming no slot renders nothing");
    for (var i = 0; i < 100; i++) { nxView.PumpScriptTasks(); await Task.Delay(10); }
    Check((bool?)nxView.Evaluate("window.__nx.im.complete === true && window.__nx.im.naturalWidth === 1") == true, "295b: an img inside a shadow tree is discovered, fetched and decoded");
    Console.WriteLine("Browser nested-slot shadow checks passed");
}
else Console.WriteLine("295b: skipped (no Lexbor/JSC)");
    }
}
