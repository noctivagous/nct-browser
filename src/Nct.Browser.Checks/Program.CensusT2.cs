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

internal partial class Program
{
    // ---- 327. Image load/error delivery + completion surface (T2a) ----
    internal static async Task Section327()
    {
// ---- 327. Image load/error delivery + completion surface (T2a)
// WHATWG HTML 4.8.3: an img fires load/error when its current source
// settles, and exposes complete/naturalWidth/naturalHeight/currentSrc
// plus decode(). Until T2a the engine fetched and decoded yet fired
// zero events and left complete false (bcomplete-diagnosis img-firing
// probe). Pins: the load path (data: URL), the error path (undecodable
// bytes from the fetcher), the property surface, and decode().
if (JavaScriptCoreEngine.IsAvailable)
{
    var png1x1 = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
    var fetch = new RecordingFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    // The imgs are created from script with their listeners attached
    // BEFORE any src is set: a parse-time img would settle during the
    // load above, before any script could listen, and its event would
    // be missed. Setting src from script bumps the document version,
    // so the pump loop's image-discovery tail collects the new
    // targets and their settle posts deliver to the attached listeners.
    view.Evaluate("(function(){ var seen = []; function track(im){ im.addEventListener('load', function(){ seen.push('load:' + im.getAttribute('src').slice(0, 5)); }); im.addEventListener('error', function(){ seen.push('error:' + im.getAttribute('src')); }); } var good = document.createElement('img'); track(good); var bad = document.createElement('img'); track(bad); document.documentElement.appendChild(good); document.documentElement.appendChild(bad); good.src = '" + png1x1 + "'; bad.src = 'missing.png'; globalThis.__seen327 = seen; return 'yes'; })()");
    for (var i = 0; i < 100; i++) { view.PumpScriptTasks(); await Task.Delay(10); }
    Check(view.Evaluate("__seen327.slice().sort().join(',')") as string == "error:missing.png,load:data:", "327: the good data: image fires load and the undecodable one fires error (saw " + view.Evaluate("__seen327.join(',')") + ")");
    Check(view.Evaluate("(function(){ var imgs = document.querySelectorAll('img'); return (imgs[0].complete === true && imgs[1].complete === true) ? 'yes' : 'no'; })()") as string == "yes", "327: complete is true after settle (broken counts as complete)");
    Check(view.Evaluate("(function(){ var im = document.querySelectorAll('img')[0]; return [im.naturalWidth, im.naturalHeight].join(','); })()") as string == "1,1", "327: naturalWidth/naturalHeight read the decoded size");
    Check(view.Evaluate("(function(){ var imgs = document.querySelectorAll('img'); return [imgs[1].naturalWidth, imgs[1].naturalHeight].join(','); })()") as string == "0,0", "327: a broken image reads 0x0");
    Check(view.Evaluate("(function(){ var im = document.querySelectorAll('img')[0]; return im.currentSrc.slice(0, 14); })()") as string == "data:image/png", "327: currentSrc reads the collected source");
    Check(view.Evaluate("(function(){ var im = document.createElement('img'); return (im.complete === true && im.naturalWidth === 0 && im.currentSrc === '') ? 'yes' : 'no'; })()") as string == "yes", "327: an img with no source is complete with absent size and source");
    Check(view.Evaluate("(function(){ var im = document.querySelectorAll('img')[1]; var r; im.decode().then(function(){ r = 'resolved'; }, function(e){ r = 'rejected:' + e.name; }); globalThis.__dec327 = function(){ return r; }; return 'yes'; })()") as string == "yes", "327: decode probe installed on the broken image");
    Check(view.Evaluate("(function(){ var im = document.querySelectorAll('img')[0]; var r; im.decode().then(function(v){ r = 'resolved:' + String(v); }, function(e){ r = 'rejected:' + e.name; }); globalThis.__dec327b = function(){ return r; }; return 'yes'; })()") as string == "yes", "327: decode probe installed on the good image");
    for (var i = 0; i < 100; i++) { view.PumpScriptTasks(); await Task.Delay(10); }
    Check(view.Evaluate("__dec327()") as string == "rejected:EncodingError", "327: decode() on the broken image rejects EncodingError (saw " + view.Evaluate("__dec327()") + ")");
    Check(view.Evaluate("__dec327b()") as string == "resolved:undefined", "327: decode() on the good image resolves undefined (saw " + view.Evaluate("__dec327b()") + ")");
    Console.WriteLine("Browser image-load checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - image-load checks not run");
    }

    // ---- 328. form.elements + form.length + form.reset() (T2b) ----
    internal static async Task Section328()
    {
// ---- 328. form.elements + form.length + form.reset() (T2b)
// WHATWG HTML 4.10.3: form.elements is the live HTMLFormControlsCollection
// (length, indexed and named getters, RadioNodeList for radio groups),
// form.length mirrors it, and form.reset() fires a cancelable reset event
// then restores the parse-time defaults. Until T2b .elements was absent
// (scorecard U1, seed gap batch-3 #2) and only the reset BUTTON path
// (section 12) restored anything; script-called reset() did not exist.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var view = new BrowserPageView(new BrowserSession(new FakeParser()), pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formid:https://example.test/sub:f1\nninput:name:Ada\nncheck:flag:1\nradio:grp:1\nradio:grp:0\nselect:0:Red,Green,Blue\ntextarea:note\nnsubmit:go:Go\nendform\nxinput:f1:outsider:hi\ntext:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("(function(){ var f = document.querySelector('form'); return (typeof f.elements === 'object' && f.elements.length === 8 && f.length === 8) ? 'yes' : 'no'; })()") as string == "yes", "328: elements has the seven listed descendants plus the form= owner, and form.length mirrors it");
    Check(view.Evaluate("(function(){ var els = document.querySelector('form').elements; return (els[0].name === 'name' && els[7].name === 'outsider' && els.item(1).type === 'checkbox' && els.length === 8) ? 'yes' : 'no'; })()") as string == "yes", "328: indexed access and item() walk the live collection in tree order");
    Check(view.Evaluate("(function(){ var els = document.querySelector('form').elements; return (els.namedItem('name').value === 'Ada' && els.namedItem('outsider').value === 'hi') ? 'yes' : 'no'; })()") as string == "yes", "328: namedItem resolves by name including the form= owner");
    Check(view.Evaluate("(function(){ var els = document.querySelector('form').elements; var n = els.length; var ok = (els[n - 1].name === 'outsider' && els[n - 2].name === 'go'); var extra = document.createElement('input'); extra.name = 'late'; document.querySelector('form').appendChild(extra); return (ok && els.length === n + 1 && els[n - 1].name === 'late' && els[n].name === 'outsider') ? 'yes' : 'no'; })()") as string == "yes", "328: the collection is live across appends (a form child lands before the form= owner)");
    Check(view.Evaluate("(function(){ var els = document.querySelector('form').elements; var g = els.namedItem('grp'); return (typeof g.value === 'string' && g.value === 'on' && g.length === 2) ? 'yes' : 'no'; })()") as string == "yes", "328: a same-name radio pair reads as a RadioNodeList whose value is the checked member");
    Check(view.Evaluate("(function(){ try { HTMLFormElement.prototype.elements; return 'no-throw'; } catch (e) { return e.name; } })()") as string == "TypeError", "328: reading elements off the prototype throws a catchable TypeError");
    Check(view.Evaluate("(function(){ var f = document.querySelector('form'); f.querySelector('[name=name]').value = 'Changed'; f.querySelector('[name=flag]').checked = false; f.querySelector('select').selectedIndex = 2; f.querySelector('textarea').value = 'edited'; f.reset(); var els = f.elements; return (els.namedItem('name').value === 'Ada' && els.namedItem('flag').checked === true && f.querySelector('select').selectedIndex === 0 && f.querySelector('textarea').value === 'note') ? 'yes' : 'no'; })()") as string == "yes", "328: reset() restores value/checked/selectedIndex/textarea to the parse-time defaults");
    Check(view.Evaluate("(function(){ var f = document.querySelector('form'); var seen = []; f.addEventListener('reset', function(e){ seen.push('reset'); e.preventDefault(); }); f.querySelector('[name=name]').value = 'Changed'; f.reset(); return (seen.join(',') === 'reset' && f.querySelector('[name=name]').value === 'Changed') ? 'yes' : 'no'; })()") as string == "yes", "328: the reset event fires and a canceled reset restores nothing");
    Check(view.Evaluate("(function(){ var f = document.querySelector('form'); var r = f.reset(); return (r === undefined && f.elements.namedItem('missing') === null) ? 'yes' : 'no'; })()") as string == "yes", "328: reset() returns undefined and namedItem misses read null");
    Console.WriteLine("Browser form-elements checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - form-elements checks not run");
    }

    // ---- 329. attachInternals + ElementInternals (T2c) ----
    internal static async Task Section329()
    {
// ---- 329. attachInternals + ElementInternals (T2c)
// WHATWG HTML 4.11: form-associated custom elements opt in with
// `static formAssociated = true`, attach an ElementInternals, expose
// validity, join the submission data set, and hear association and
// reset callbacks. Until T2c the whole surface was absent (scorecard
// headline gap 10, seed gap batch-3 #3).
if (JavaScriptCoreEngine.IsAvailable)
{
    var fetch = new RecordingFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formid:https://example.test/sub:myform\nninput:q:x\nnsubmit:go:Go\nendform\ntext:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("(function(){ return (typeof HTMLElement.prototype.attachInternals === 'function' && typeof ElementInternals === 'function') ? 'yes' : 'no'; })()") as string == "yes", "329: attachInternals and the ElementInternals constructor are installed");
    Check(view.Evaluate("(function(){ try { new ElementInternals(); return 'no-throw'; } catch (e) { return e.name; } })()") as string == "TypeError", "329: ElementInternals is not constructible");
    Check(view.Evaluate("(function(){ try { document.createElement('div').attachInternals(); return 'no-throw'; } catch (e) { return e.name; } })()") as string == "NotSupportedError", "329: attachInternals on an autonomous element throws NotSupportedError");
    view.Evaluate(("(function(){ class MyEl extends HTMLElement { static formAssociated = true; formAssociatedCallback(f){ this.__form = f ? f.id : 'null'; } formResetCallback(){ this.__resets = (this.__resets || 0) + 1; } } customElements.define('my-el', MyEl); var el = document.createElement('my-el'); el.setAttribute('name', 'ce'); document.querySelector('form').appendChild(el); var internals = el.attachInternals(); globalThis.__el329 = el; globalThis.__in329 = internals; return 'yes'; })()"));
    for (var i = 0; i < 100; i++) { view.PumpScriptTasks(); await Task.Delay(10); }
    Check(view.Evaluate("(__el329.__form === 'myform' && __in329 instanceof ElementInternals && __in329.form === document.querySelector('form') && __in329.willValidate === true && __in329.labels.length === 0 && __in329.shadowRoot === null) ? 'yes' : 'no'") as string == "yes", "329: association fires on insert; form/willValidate/labels/shadowRoot read correctly");
    Check(view.Evaluate("(function(){ try { __el329.attachInternals(); return 'no-throw'; } catch (e) { return e.name; } })()") as string == "NotSupportedError", "329: a second attachInternals() throws NotSupportedError");
    Check(view.Evaluate("(__in329.validity.valid === true && __in329.checkValidity() === true && __in329.validationMessage === '') ? 'yes' : 'no'") as string == "yes", "329: a fresh internals is valid with no message");
    Check(view.Evaluate("(__in329.setValidity({ valueMissing: true }, 'need it'), (__in329.validity.valueMissing === true && __in329.validity.valid === false && __in329.checkValidity() === false && __in329.validationMessage === 'need it')) ? 'yes' : 'no'") as string == "yes", "329: setValidity drives the flags, checkValidity and the message");
    Check(view.Evaluate("(function(){ var seen = []; __el329.addEventListener('invalid', function(e){ seen.push(e.type + ':' + e.cancelable); }); var r = __in329.reportValidity(); return (r === false && seen.join(',') === 'invalid:true') ? 'yes' : 'no'; })()") as string == "yes", "329: reportValidity returns false and fires a cancelable invalid event");
    Check(view.Evaluate("(__in329.setValidity({}, ''), (__in329.validity.valid === true)) ? 'yes' : 'no'") as string == "yes", "329: clearing the flags restores validity");
    Check(view.Evaluate("(function(){ var f = document.querySelector('form'); f.reset(); return (__el329.__resets === 1) ? 'yes' : 'no'; })()") as string == "yes", "329: owner-form reset fires formResetCallback");
    view.Evaluate("(function(){ document.querySelector('form').removeChild(__el329); return 'yes'; })()");
    for (var i = 0; i < 100; i++) { view.PumpScriptTasks(); await Task.Delay(10); }
    Check(view.Evaluate("(__el329.__form === 'null' && __in329.form === null && __in329.willValidate === false) ? 'yes' : 'no'") as string == "yes", "329: removal disassociates (callback with null; form null; willValidate false)");
    // Submission runs last: it navigates the page away, so no
    // page pin may follow it. The host is re-inserted first (a
    // move re-fires association through the mutation hook), then
    // the value is stored and the owner submits.
    view.Evaluate("(function(){ document.querySelector('form').appendChild(__el329); return 'yes'; })()");
    for (var i = 0; i < 100; i++) { view.PumpScriptTasks(); await Task.Delay(10); }
    view.Evaluate("__in329.setFormValue('42'); document.querySelector('form').requestSubmit();");
    await view.LastSubmissionTask!;
    // requestSubmit() names no submitter, so the submit button's
    // own value is (correctly) absent from the data set: only the
    // text field and the internals' stored value submit.
    Check(fetch.Requests.Count == 1 && fetch.Requests[0].Url == "https://example.test:443/sub?q=x&ce=42", "329: the stored form value submits under the host name (" + (fetch.Requests.Count > 0 ? fetch.Requests[0].Url : "no request") + ")");
    Console.WriteLine("Browser element-internals checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - element-internals checks not run");
    }

    // ---- 330. XPath (T2d) ----
    internal static async Task Section330()
    {
// ---- 330. document.evaluate + XPathEvaluator (T2d)
// DOM Standard xpath: evaluate/createExpression/createNSResolver over
// the light tree, backed by a snapshot projection (seed gap batch-3
// #1; zero XPath support before this step). Pins: the shape, identity
// with getElementById, the attribute axis, namespaces, axes and
// predicates, scalar types, error names, and scope (context node,
// detached documents, iterator invalidation).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var view = new BrowserPageView(new BrowserSession(new FakeParser()), pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "box:item:hello\nbox:other:\nscript:document.body.setAttribute('id', 'bd');\ntext:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("(function(){ return (typeof document.evaluate === 'function' && typeof XPathEvaluator === 'function' && typeof XPathExpression === 'function' && typeof XPathResult === 'function' && XPathResult.NUMBER_TYPE === 1 && XPathResult.FIRST_ORDERED_NODE_TYPE === 9) ? 'yes' : 'no'; })()") as string == "yes", "330: the XPath surface and result-type constants are installed");
    Check(view.Evaluate("(function(){ var r = document.evaluate(\"//*[@id='item']\", document, null, 9, null); return (r.resultType === 9 && r.singleNodeValue === document.getElementById('item')) ? 'yes' : 'no'; })()") as string == "yes", "330: single-node results wrap the live node");
    Check(view.Evaluate("(function(){ var r = document.evaluate('//div', document, null, 7, null); return (r.resultType === 7 && r.snapshotLength === 2 && r.snapshotItem(0).textContent === 'hello' && r.snapshotItem(9) === null) ? 'yes' : 'no'; })()") as string == "yes", "330: ordered snapshots carry length and indexed access with null past the end");
    Check(view.Evaluate("(function(){ document.body.setAttribute('title', 't'); var r = document.evaluate('//@title', document, null, 7, null); var a = r.snapshotItem(0); return (r.snapshotLength === 1 && a.nodeType === 2 && a.value === 't' && a.ownerElement === document.body) ? 'yes' : 'no'; })()") as string == "yes", "330: the attribute axis reads nodeType/ownerElement/value");
    Check(view.Evaluate("(function(){ var it = document.evaluate('//div', document, null, 5, null); var first = it.iterateNext(); var second = it.iterateNext(); var third = it.iterateNext(); return (first.textContent === 'hello' && second.textContent === '' && third === null && it.invalidIteratorState === false) ? 'yes' : 'no'; })()") as string == "yes", "330: iterators walk and exhaust to null");
    Check(view.Evaluate("(function(){ var it = document.evaluate('//div', document, null, 5, null); it.iterateNext(); document.body.setAttribute('data-x', '1'); return (it.invalidIteratorState === true && it.iterateNext() === null) ? 'yes' : 'no'; })()") as string == "yes", "330: mutation invalidates live iterators");
    Check(view.Evaluate("(function(){ var n = document.evaluate('count(//div)', document, null, 1, null); var s = document.evaluate('string(//*[@id=\\'item\\'])', document, null, 2, null); var b = document.evaluate('boolean(//div)', document, null, 3, null); return (n.numberValue === 2 && n.resultType === 1 && s.stringValue === 'hello' && b.booleanValue === true) ? 'yes' : 'no'; })()") as string == "yes", "330: scalar types coerce count/string/boolean");
    Check(view.Evaluate("(function(){ var r = document.evaluate(\"//div[1]/ancestor::body\", document, null, 9, null); var ps = document.evaluate('//div[text()=\\'hello\\']/following-sibling::*', document, null, 7, null); return (r.singleNodeValue === document.body && ps.snapshotLength === 3 && ps.snapshotItem(0).id === 'other') ? 'yes' : 'no'; })()") as string == "yes", "330: axes and text() predicates resolve");
    Check(view.Evaluate("(function(){ var out = []; try { document.evaluate('///', document, null, 0, null); out.push('no-throw'); } catch (e) { out.push(e.name); } try { document.evaluate('//div', document, null, 1, null); out.push('no-throw'); } catch (e) { out.push(e.name); } return out.join(','); })()") as string == "SyntaxError,TypeError", "330: malformed expressions throw SyntaxError and node-to-number results throw TypeError");
    Check(view.Evaluate("(function(){ var d = document.implementation.createHTMLDocument('t'); d.body.setAttribute('id', 'db'); var r = d.evaluate(\"//*[@id='db']\", d, null, 9, null); var e2 = new XPathEvaluator(); var r2 = e2.evaluate('count(//div)', document, null, 1, null); return (r.singleNodeValue !== null && r2.numberValue === 2) ? 'yes' : 'no'; })()") as string == "yes", "330: detached documents evaluate and XPathEvaluator evaluates against a document");
    Check(view.Evaluate("(function(){ var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg:rect'); svg.setAttribute('id', 'r1'); document.body.appendChild(svg); var nsr = document.createNSResolver(svg); var r = document.evaluate('//svg:rect', document, function(p){ return nsr.lookupNamespaceURI(p); }, 9, null); return (r.singleNodeValue === svg) ? 'yes' : 'no'; })()") as string == "yes", "330: function-form resolvers bridge lookupNamespaceURI for prefixed paths");
    Console.WriteLine("Browser XPath checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - XPath checks not run");
    }
}
