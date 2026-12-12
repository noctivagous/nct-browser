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

    // 89: window.postMessage (web-platform API programme, slice 6):
    internal static async Task Section089()
    {
// 89: window.postMessage (web-platform API programme, slice 6):
// same-realm delivery as a task, with the JSON-clone subset for
// data and the targetOrigin rules (mismatch drops silently,
// malformed syntax throws).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pmFetcher = new ApiFetcher();
    var pmView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pmFetcher), pmFetcher, pageCapabilities: networkGrant);
    await pmView.NavigateAsync(new Uri("https://api.test/"));
    string PEv(string script) => pmView.Evaluate(script) as string ?? "";
    bool PB(string script) => PEv(script) == "yes";
    // Regime-aware (Gate D completion, Report 9): observer/message
    // delivery is a queued task - with the owner claimed it lands
    // on the owner asynchronously, not inside PumpScriptTasks.
    // Poll the asserted outcome (bounded); the pump calls remain
    // as the synchronous regime's executor / claimed signal.
    async Task<bool> PW(string script, string expected)
    {
        for (int i = 0; i < 300; i++) { if (PEv(script) == expected) return true; pmView.PumpScriptTasks(); await Task.Delay(10); }
        return PEv(script) == expected;
    }
    string PProbe(string expr) => PEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");

    pmView.Evaluate("window.__msg = []; window.addEventListener('message', e => window.__msg.push(e.data && e.data.n + '@' + e.origin + '@' + (e.source === window))); postMessage({ n: 42 }, '*'); window.__syncLen = window.__msg.length;");
    Check(PB("window.__syncLen === 0 ? 'yes' : 'no'"), "89: postMessage does not deliver synchronously");
    pmView.PumpScriptTasks();
    Check(await PW("window.__msg.join(',')", "42@https://api.test@true"), "89: the message task delivers data, origin and source");
    pmView.Evaluate("postMessage({ n: 1 }, 'https://other.test'); postMessage({ n: 2 }, '/');");
    pmView.PumpScriptTasks();
    Check(await PW("window.__msg.join(',')", "42@https://api.test@true,2@https://api.test@true"), "89: a mismatched targetOrigin drops silently; '/' delivers");
    Check(PProbe("postMessage({}, 'not a url')") == "ERR:SyntaxError", "89: a malformed targetOrigin is a SyntaxError");
    // Surface 3 SUPERSEDES the JSON subset here (deliberate): cyclic data
    // now clones with identity instead of throwing DataCloneError.
    pmView.Evaluate("window.__cyc = null; window.addEventListener('message', e => { if (e.data && e.data.marker === 7) window.__cyc = (e.data.self === e.data) ? 'cyclic-ok' : 'flat'; }); var o = { marker: 7 }; o.self = o; postMessage(o, '*');");
    pmView.PumpScriptTasks();
    Check(await PW("window.__cyc", "cyclic-ok"), "89: cyclic data now clones with identity (surface 3 supersedes the JSON-subset DataCloneError)");
    pmView.Dispose();
}
else Console.WriteLine("89: skipped (no Lexbor/JSC)");
    }

    // ---- 125. MessageChannel / MessagePort (phase 8). Ports are
    internal static async Task Section125()
    {
// ---- 125. MessageChannel / MessagePort (phase 8). Ports are
// entangled pairs; postMessage clones through the realm's
// structuredClone (DataCloneError on cycles) and delivers a
// message event to the other port as a page task - never
// synchronously. onmessage assignment implicitly starts the
// port; messages posted before start() are queued, not lost;
// a closed port delivers nothing further.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mcFetch = new Dom8Fetcher();
    using var mcView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mcFetch), mcFetch, pageCapabilities: networkGrant);
    await mcView.NavigateAsync(new Uri("https://dom8.test/channel"));
    await mcView.RunScriptsAsync();
    string MEv(string s) => mcView.Evaluate(s) as string ?? "";
    bool MB(string s) => MEv(s) == "yes";
    async Task<bool> MUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)mcView.Evaluate(expr) == true) return true; } catch { }
            mcView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    Check(MB("typeof MessageChannel === 'function' && typeof MessagePort === 'function' ? 'yes' : 'no'"), "125: MessageChannel and MessagePort constructors exist");
    mcView.Evaluate("window.__mc = []; window.__ch = new MessageChannel(); __ch.port2.onmessage = function (e) { __mc.push(\'p2:\' + e.data); }; \'ok\'");
    // The not-synchronous property is asserted INSIDE one script:
    // postMessage and the length read happen in the same task, so
    // a queued delivery cannot interleave. (The previous shape -
    // post in one Evaluate, assert in the next - raced the
    // delivery task against the assertion Evaluate itself: on a
    // cold view the delivery lands first in ANY regime, and the
    // NCT_FRAG_INDEX=0 suite run resolved the race the other way
    // deterministically. Tranche-2 harness correction; the
    // property asserted is unchanged.)
    Check(MB("(function(){ __ch.port1.postMessage(\'hello\'); return __ch.port1 !== __ch.port2 && __mc.length === 0 ? \'yes\' : \'no\'; })()"), "125: ports are distinct and delivery is not synchronous");
    Check(await MUntil("__mc.length === 1") && MB("__mc[0] === 'p2:hello' ? 'yes' : 'no'"), "125: onmessage assignment implicitly starts the port and delivery arrives as a task");
    mcView.Evaluate("window.__mc2 = []; __ch.port1.addEventListener('message', function (e) { __mc2.push(e.data); }); __ch.port1.start(); __ch.port2.postMessage('back'); 'ok'");
    Check(await MUntil("__mc2.length === 1") && MB("__mc2[0] === 'back' ? 'yes' : 'no'"), "125: delivery runs in the reverse direction after explicit start()");
    mcView.Evaluate("window.__mc3 = []; window.__ch3 = new MessageChannel(); __ch3.port2.addEventListener('message', function (e) { __mc3.push(e.data); }); __ch3.port1.postMessage(1); __ch3.port1.postMessage(2); __ch3.port1.postMessage(3); 'ok'");
    for (var i = 0; i < 20; i++) { mcView.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB("__mc3.length === 0 ? 'yes' : 'no'"), "125: messages posted before start() are queued, not delivered");
    mcView.Evaluate("__ch3.port2.start(); 'ok'");
    Check(await MUntil("__mc3.length === 3") && MB("__mc3.join(',') === '1,2,3' ? 'yes' : 'no'"), "125: queued messages flush in order on start()");
    mcView.Evaluate("window.__mc4 = null; window.__sent4 = { list: [1, 2], nested: { s: 'v' } }; window.__ch4 = new MessageChannel(); __ch4.port2.onmessage = function (e) { __mc4 = e.data; }; __ch4.port1.postMessage(__sent4); 'ok'");
    Check(await MUntil("__mc4 !== null") && MB("__mc4.list.join(',') === '1,2' && __mc4.nested.s === 'v' && __mc4 !== __sent4 && __mc4.list !== __sent4.list ? 'yes' : 'no'"), "125: message data is structured-cloned, not shared");
    mcView.Evaluate("window.__mcCyc = null; window.__chCyc = new MessageChannel(); __chCyc.port2.onmessage = function (e) { __mcCyc = e.data; }; var cyc = { n: 7 }; cyc.self = cyc; __chCyc.port1.postMessage(cyc); 'ok'");
    Check(await MUntil("__mcCyc !== null") && MB("__mcCyc.n === 7 && __mcCyc.self === __mcCyc ? 'yes' : 'no'"), "125: a cyclic value clones with its cycle preserved");
    Check(MB("(function(){ try { __ch4.port1.postMessage(function () {}); return 'no-throw'; } catch (e) { return e.name; } })() === 'DataCloneError' ? 'yes' : 'no'"), "125: posting an uncloneable value (a function) throws DataCloneError");
    mcView.Evaluate("window.__mc5 = []; window.__ch5 = new MessageChannel(); __ch5.port2.onmessage = function (e) { __mc5.push(e.data); }; __ch5.port2.close(); __ch5.port1.postMessage('lost'); 'ok'");
    for (var i = 0; i < 20; i++) { mcView.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB("__mc5.length === 0 ? 'yes' : 'no'"), "125: a closed port delivers nothing further");
    // Retirement: delivery queued for a document that is then
    // replaced must not crash and must not arrive.
    mcView.Evaluate("localStorage.removeItem('mcRetired'); window.__ch6 = new MessageChannel(); __ch6.port2.addEventListener('message', function () { localStorage.setItem('mcRetired', 'fired'); }); __ch6.port1.postMessage('x'); 'ok'");
    await mcView.NavigateAsync(new Uri("https://dom8.test/channel-b"));
    await mcView.RunScriptsAsync();
    for (var i = 0; i < 30; i++) { mcView.PumpScriptTasks(); await Task.Delay(10); }
    Check(MEv("localStorage.getItem('mcRetired')") is var mcRetired && mcRetired is null or "", "125: delivery after document retirement does not crash or arrive");
}
else Console.WriteLine("125: skipped (no Lexbor/JSC)");
    }

    // ---- 303. Structured-clone messaging + MessageChannel/MessagePort -------
    internal static async Task Section303()
    {
// ---- 303. Structured-clone messaging + MessageChannel/MessagePort -------
// Workers Remainder surface 3: worker postMessage (both directions) and
// window postMessage serialise through the structured-clone envelope
// (WHATWG HTML §2.7 + §9.3–§9.4, Living Standard as fetched 2026-12-10);
// MessagePorts are host-backed entangled endpoints with transfer.
// Deliberate supersessions of the JSON subset live in §89 (cyclic
// postMessage) and §285 (cyclic worker message); history stays on the
// subset by split (surface checklist plans/ports-checklist.md).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mc289Fetch = new Dom8Fetcher();
    using var mc289View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mc289Fetch), mc289Fetch, pageCapabilities: networkGrant);
    await mc289View.NavigateAsync(new Uri("https://dom8.test/channel289"));
    await mc289View.RunScriptsAsync();
    string MEv289(string s) => mc289View.Evaluate(s) as string ?? "";
    bool MB289(string s) => MEv289(s) == "yes";
    async Task<bool> MUntil289(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)mc289View.Evaluate(expr) == true) return true; } catch { }
            mc289View.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    Check(MB289("typeof MessageChannel === 'function' && typeof MessagePort === 'function' ? 'yes' : 'no'"), "303: MessageChannel and MessagePort constructors exist");
    mc289View.Evaluate("window.__m289 = []; window.__chA = new MessageChannel(); window.__chA.port2.onmessage = function (e) { window.__m289.push(e.data.n + '|' + e.ports.length); }; window.__chA.port1.postMessage({ n: 1 }); 'ok'");
    Check(await MUntil289("__m289.length === 1") && MB289("__m289[0] === '1|0' ? 'yes' : 'no'"), "303: page-to-page port round trip delivers data with empty ports");
    mc289View.Evaluate("window.__d1 = []; window.__d2 = []; window.__chD = new MessageChannel(); window.__chD.port1.onmessage = function (e) { window.__d1.push(e.data); }; window.__chD.port2.onmessage = function (e) { window.__d2.push(e.data); }; window.__chD.port1.postMessage('one-way'); 'ok'");
    for (var i = 0; i < 20; i++) { mc289View.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB289("__d2.join(',') === 'one-way' && __d1.length === 0 ? 'yes' : 'no'"), "303: entanglement is directional (the posting port receives nothing)");
    mc289View.Evaluate("window.__q = []; window.__chQ = new MessageChannel(); window.__chQ.port2.addEventListener('message', function (e) { window.__q.push(e.data); }); window.__chQ.port1.postMessage(1); window.__chQ.port1.postMessage(2); window.__chQ.port1.postMessage(3); 'ok'");
    for (var i = 0; i < 20; i++) { mc289View.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB289("__q.length === 0 ? 'yes' : 'no'"), "303: early messages are held until start()");
    mc289View.Evaluate("window.__chQ.port2.start(); 'ok'");
    Check(await MUntil289("__q.length === 3") && MB289("__q.join(',') === '1,2,3' ? 'yes' : 'no'"), "303: queued messages flush in order on start()");
    mc289View.Evaluate("window.__cl = []; window.__chC = new MessageChannel(); window.__chC.port2.onmessage = function (e) { window.__cl.push(e.data); }; window.__chC.port2.close(); window.__chC.port1.postMessage('lost'); 'ok'");
    for (var i = 0; i < 20; i++) { mc289View.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB289("__cl.length === 0 ? 'yes' : 'no'"), "303: close() stops delivery");
    mc289View.Evaluate("window.__t5 = []; window.__t5p = null; window.__chT = new MessageChannel(); window.__chU = new MessageChannel(); window.__chT.port2.onmessage = function (e) { var p = e.ports[0]; window.__t5p = (p instanceof MessagePort) ? 'is-port' : 'not-port'; p.onmessage = function (ev) { window.__t5.push(ev.data); }; }; window.__chT.port1.postMessage('carry', { transfer: [window.__chU.port1] }); 'ok'");
    Check(await MUntil289("__t5p !== null") && MB289("__t5p === 'is-port' ? 'yes' : 'no'"), "303: a transferred port arrives in event.ports as a MessagePort");
    mc289View.Evaluate("window.__chU.port2.postMessage('via-transfer'); 'ok'");
    Check(await MUntil289("__t5.length === 1") && MB289("__t5[0] === 'via-transfer' ? 'yes' : 'no'"), "303: the transferred port arrives usable (replies route through it)");
    mc289View.Evaluate("window.__t5r = String(window.__chU.port1.postMessage('lost')); 'ok'");
    for (var i = 0; i < 20; i++) { mc289View.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB289("__t5r === 'undefined' && __t5.length === 1 ? 'yes' : 'no'"), "303: post on the transferred sender is a silent no-op, never a throw");
    mc289View.Evaluate("window.__t6 = (function () { var outs = []; var c6 = new MessageChannel(); try { c6.port1.postMessage('x', { transfer: [c6.port1] }); outs.push('self:no-throw'); } catch (e) { outs.push('self:' + e.name); } var c6b = new MessageChannel(); c6b.port1.close(); try { c6b.port2.postMessage('x', { transfer: [c6b.port1] }); outs.push('closed:no-throw'); } catch (e) { outs.push('closed:' + e.name); } try { c6.port1.postMessage('x', { transfer: [{}] }); outs.push('plain:no-throw'); } catch (e) { outs.push('plain:' + e.name); } try { c6.port1.postMessage('x', { transfer: [new ArrayBuffer(2)] }); outs.push('buffer:no-throw'); } catch (e) { outs.push('buffer:' + e.name); } try { c6.port1.postMessage('x', [c6.port2, c6.port2]); outs.push('dup:no-throw'); } catch (e) { outs.push('dup:' + e.name); } return outs.join(','); })(); 'ok'");
    Check(MB289("__t6 === 'self:DataCloneError,closed:DataCloneError,plain:DataCloneError,buffer:DataCloneError,dup:DataCloneError' ? 'yes' : 'no'"), "303: self/closed/plain/buffer/duplicate transfers fail closed with DataCloneError");
    mc289View.Evaluate("window.__doom = []; var c7 = new MessageChannel(); c7.port2.onmessage = function (e) { window.__doom.push(e.data); }; c7.port1.postMessage('gone', { transfer: [c7.port2] }); 'ok'");
    for (var i = 0; i < 20; i++) { mc289View.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB289("__doom.length === 0 ? 'yes' : 'no'"), "303: a transfer containing the entangled target is silently dropped");
    mc289View.Evaluate("window.__unl = (function () { var c8a = new MessageChannel(); var c8b = new MessageChannel(); try { c8a.port1.postMessage({ p: c8b.port1 }); return 'no-throw'; } catch (e) { return e.name; } })(); 'ok'");
    Check(MB289("__unl === 'DataCloneError' ? 'yes' : 'no'"), "303: an unlisted port in the graph fails closed with DataCloneError");
    mc289View.Evaluate("window.__w9 = null; window.__w9p = null; window.__c9 = null; window.addEventListener('message', function (e) { if (e.data === 'carry9') { window.__w9 = (e.ports.length === 1 && e.ports[0] instanceof MessagePort) ? 'ports-ok' : 'ports-bad'; window.__w9p = e.ports[0]; } }); var c9 = new MessageChannel(); window.__c9 = c9; postMessage('carry9', { transfer: [c9.port1] }); 'ok'");
    Check(await MUntil289("__w9 !== null") && MB289("__w9 === 'ports-ok' ? 'yes' : 'no'"), "303: window.postMessage carries transfer ports in event.ports");
    mc289View.Evaluate("window.__w9b = 'pending'; window.__c9.port2.onmessage = function (e) { window.__w9b = e.data; }; window.__w9p.postMessage('back9'); 'ok'");
    Check(await MUntil289("__w9b === 'back9'") && MB289("String(window.__c9.port1.postMessage('lost')) === 'undefined' ? 'yes' : 'no'"), "303: the window-transferred port is usable and its sender is detached");
    mc289View.Evaluate("window.__bl = null; window.__blt = ''; var cb = new MessageChannel(); cb.port2.onmessage = function (e) { var b = e.data.b; window.__bl = (b instanceof Blob && b.size === 5 && b.type === 'text/plain') ? 'blob-ok' : 'blob-bad'; if (window.__bl === 'blob-ok') b.text().then(function (t) { window.__blt = t; }); }; cb.port1.postMessage({ b: new Blob(['hello'], { type: 'text/plain' }) }); 'ok'");
    Check(await MUntil289("__bl !== null") && MB289("__bl === 'blob-ok' ? 'yes' : 'no'"), "303: a Blob round-trips page-to-page with type and size");
    Check(await MUntil289("__blt === 'hello'"), "303: a transferred Blob keeps its bytes");
    mc289View.Evaluate("window.__fl = null; var cf = new MessageChannel(); cf.port2.onmessage = function (e) { var f = e.data; window.__fl = (f.size === 3 && f.name === 'n.txt' && f.type === 'text/plain' && typeof f.lastModified === 'number') ? 'file-ok' : 'file-bad'; }; cf.port1.postMessage(new File(['abc'], 'n.txt', { type: 'text/plain', lastModified: 123 })); 'ok'");
    Check(await MUntil289("__fl !== null") && MB289("__fl === 'file-ok' ? 'yes' : 'no'"), "303: a File round-trips page-to-page with name, type and lastModified");
    mc289View.Dispose();
}
else Console.WriteLine("303: skipped (no Lexbor/JSC)");
    }

    // ---- 303b. Structured-clone messaging page<->worker (surface 3) ---------
    internal static async Task Section303b()
    {
// ---- 303b. Structured-clone messaging page<->worker (surface 3) ---------
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var w289 = new MiniHttpServer(path => path switch
    {
        "/echo289.js" => (200, "Content-Type: application/javascript", "onmessage = function (e) { postMessage(e.data); };"),
        "/port-worker.js" => (200, "Content-Type: application/javascript", "var __wp = null; onmessage = function (e) { __wp = e.ports[0]; __wp.onmessage = function (ev) { __wp.postMessage('wback:' + ev.data); postMessage({ got: ev.data, via: 'worker-port' }); }; postMessage({ received: true, hasPort: !!__wp }); };"),
        "/offer-worker.js" => (200, "Content-Type: application/javascript", "var __och = new MessageChannel(); __och.port2.onmessage = function (e) { __och.port2.postMessage('wback:' + e.data); }; postMessage('ready', { transfer: [__och.port1] });"),
        "/blob-worker.js" => (200, "Content-Type: application/javascript", "onmessage = function (e) { postMessage('arrived-unexpected'); }; onmessageerror = function (e) { postMessage('messageerror-seen'); };"),
        _ => (200, "Content-Type: text/html", "<title>w289</title><p>w289</p>"),
    });
    var w289Fetcher = new PageFetcher();
    using var w289View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w289Fetcher), w289Fetcher, networkGrant);
    await w289View.NavigateAsync(new Uri($"http://127.0.0.1:{w289.Port}/"));
    async Task<string?> W289(string script, int budgetMs = 8000)
    {
        w289View.Evaluate("window.__w289 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            w289View.PumpScriptTasks();
            if (w289View.Evaluate("window.__w289") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    void EndWorker289()
    {
        try { w289View.Evaluate("try { window.__w.terminate(); } catch (e) { } try { window.__w2.terminate(); } catch (e) { } window.__w = undefined; window.__w2 = undefined;"); } catch { }
        w289View.PumpScriptTasks();
    }
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__w.onmessage = function (e) { var c = e.data; window.__w289 = (c.self === c && c.marker === 11 && c.pair[0] === c && c.pair[1] === c) ? 'cyc-ok' : 'cyc-bad'; }; var o = { marker: 11 }; o.self = o; o.pair = [o, o]; window.__w.postMessage(o);") == "cyc-ok",
        "303: page-to-worker-to-page preserves cycles and shared references");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__k = { x: 1 }; window.__sv = { y: 2 }; window.__w.onmessage = function (e) { var c = e.data; var me = Array.from(c.m.entries())[0]; var sv = Array.from(c.s)[0]; window.__w289 = (c.d instanceof Date && c.d.getTime() === 0 && c.r instanceof RegExp && c.r.source === 'ab+' && c.r.flags === 'gi' && c.r.lastIndex === 0 && me[1] === 'v' && me[0].x === 1 && me[0] !== window.__k && sv.y === 2 && sv !== window.__sv) ? 'types-ok' : 'types-bad'; }; window.__w.postMessage({ d: new Date(0), m: new Map([[window.__k, 'v']]), s: new Set([window.__sv]), r: new RegExp('ab+', 'gi') });") == "types-ok",
        "303: Map (with object keys), Set, Date and RegExp round-trip with shape");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__w.onmessage = function (e) { var c = e.data; window.__w289 = ('u' in c && c.u === undefined && c.n === null && c.nan !== c.nan && 1 / c.z === -Infinity && c.b === 10n && c.inf === Infinity && c.ninf === -Infinity && c.t === 's' && c.num === 42 && c.bo === true) ? 'prims-ok' : 'prims-bad'; }; window.__w.postMessage({ u: undefined, n: null, nan: NaN, z: -0, b: 10n, inf: Infinity, ninf: -Infinity, t: 's', num: 42, bo: true });") == "prims-ok",
        "303: undefined, BigInt, NaN, negative zero and infinities round-trip (the JSON subset drops them)");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); var __b = new Uint8Array([1,2,3]).buffer; window.__w.onmessage = function (e) { var c = e.data; window.__w289 = (c.b instanceof ArrayBuffer && c.b.byteLength === 3 && new Uint8Array(c.b)[2] === 3 && c.b2 === c.b && c.v instanceof Uint16Array && c.v.length === 2 && c.v[0] === 20 && c.v.byteOffset === 2 && c.v.buffer !== c.b && c.d instanceof DataView && c.d.getUint8(0) === 7) ? 'bufs-ok' : 'bufs-bad'; }; var __v = new Uint16Array([10,20,30,40]).subarray(1,3); var __d = new DataView(new Uint8Array([7]).buffer); window.__w.postMessage({ b: __b, b2: __b, v: __v, d: __d });") == "bufs-ok",
        "303: ArrayBuffers copy, views keep offset and length, shared buffers stay shared");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__w.onmessage = function (e) { var c = e.data; var syms = Object.getOwnPropertySymbols(c); window.__w289 = (c.e instanceof TypeError && c.e.message === 'boom' && c.e.cause === 7 && c.e.foo === undefined && c.ce instanceof Error && c.ce.name === 'Error' && c.bx instanceof Number && Number(c.bx) === 5 && c.h.length === 2 && !(0 in c.h) && Object.getPrototypeOf(c.np) === null && c.np.k === 1 && 'undef' in c && c.undef === undefined && syms.length === 1 && syms[0].description === 'k' && c[syms[0]] === 9) ? 'errs-ok' : 'errs-bad'; }; var __e = new TypeError('boom', { cause: 7 }); __e.foo = 1; function __MyErr() {} __MyErr.prototype = Object.create(Error.prototype); var __ce = new __MyErr(); __ce.message = 'x'; var __o = { e: __e, ce: __ce, bx: new Number(5), h: new Array(2), np: Object.create(null), undef: undefined }; __o.np.k = 1; var __sym = Symbol('k'); __o[__sym] = 9; window.__w.postMessage(__o);") == "errs-ok",
        "303: Errors keep constructor/message/cause (custom names normalise), boxed/holes/symbols/undefined-props survive");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__w.onmessage = function (e) { window.__w289 = 'echo:' + e.data; }; window.__w289x = (function () { var outs = []; try { window.__w.postMessage(function () {}); outs.push('fn:no-throw'); } catch (e) { outs.push('fn:' + e.name); } try { window.__w.postMessage(Symbol('s')); outs.push('sym:no-throw'); } catch (e) { outs.push('sym:' + e.name); } try { window.__w.postMessage(document.body); outs.push('dom:no-throw'); } catch (e) { outs.push('dom:' + e.name); } return outs.join(','); })(); window.__w289 = window.__w289x;") == "fn:DataCloneError,sym:DataCloneError,dom:DataCloneError",
        "303: functions, symbols and DOM nodes fail closed with DataCloneError");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/echo289.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; var __buf = new ArrayBuffer(4); new Uint8Array(__buf).set([1,2,3,4]); try { window.__w.postMessage(__buf, { transfer: [__buf] }); window.__w289 = 'no-throw'; } catch (e) { window.__w289 = e.name + ':' + __buf.byteLength; }") == "DataCloneError:4",
        "303: a transferred ArrayBuffer fails closed with DataCloneError and the sender keeps its bytes");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/blob-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.postMessage(new Blob(['nope'], { type: 'text/plain' }));") == "messageerror-seen",
        "303: a page-sent Blob surfaces as messageerror on the worker, never as message");
    EndWorker289();
    Check(await W289("window.__w = new Worker('/port-worker.js'); window.__w.onmessage = function (e) { if (e.data && e.data.received) window.__w289 = 'rx:' + e.data.hasPort; else if (e.data && e.data.got) window.__w289 = 'got:' + e.data.got; }; window.__ch = new MessageChannel(); window.__w.postMessage('init', { transfer: [window.__ch.port1] });") == "rx:true",
        "303: a port transferred into a worker is adopted with its entanglement");
    Check(await W289("window.__w289got = null; window.__wpBack = null; function __bothPortReplies() { if (window.__w289got !== null && window.__wpBack !== null) window.__w289 = 'back:' + window.__wpBack + '|got:' + window.__w289got; } window.__w.onmessage = function (e) { if (e.data && e.data.got) { window.__w289got = e.data.got; __bothPortReplies(); } }; window.__ch.port2.onmessage = function (e) { window.__wpBack = e.data; __bothPortReplies(); }; window.__ch.port2.postMessage('ping');") == "back:wback:ping|got:ping",
        "303: the worker-held port receives and its replies arrive on both paths");
    EndWorker289();
    Check(await W289("window.__w2 = new Worker('/offer-worker.js'); window.__w2.onmessage = function (e) { if (e.data === 'ready' && e.ports.length === 1) { window.__op = e.ports[0]; window.__op.onmessage = function (ev) { window.__w289 = ev.data; }; window.__op.postMessage('hello'); } };") == "wback:hello",
        "303: a port offered by a worker arrives usable on the page");
    EndWorker289();
    Check(w289View.ActiveWorkerCount == 0, "303: no worker realms leak past the suite");
    Console.WriteLine("Browser structured-clone messaging checks passed");
}
else Console.WriteLine("303: skipped (no Lexbor/JSC)");
    }
}
