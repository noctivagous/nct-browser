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

    // ---- 289. Dedicated workers pilot: construction, a real round-trip,
    internal static async Task Section289()
    {
// ---- 289. Dedicated workers pilot: construction, a real round-trip,
// ordering, error events, terminate() semantics and fetch-gate refusal,
// each pinned end to end through the checked transport with the stub
// fetcher. The worker realm runs on its own thread (the recorded design);
// the host never pumps it. Service workers are census-only: no pins here.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var w289 = new MiniHttpServer(path => path switch
    {
        "/echo-worker.js" => (200, "Content-Type: application/javascript", "onmessage = function (e) { postMessage('echo:' + e.data); };"),
        "/counter-worker.js" => (200, "Content-Type: application/javascript", "var n = 0; onmessage = function (e) { n++; postMessage('n=' + n + ':' + e.data); };"),
        "/error-worker.js" => (200, "Content-Type: application/javascript", "onmessage = function (e) { throw new Error('worker boom ' + e.data); };"),
        "/parse-error-worker.js" => (200, "Content-Type: application/javascript", "this is ((not valid javascript;"),
        "/timer-worker.js" => (200, "Content-Type: application/javascript", "onmessage = function (e) { var m = e.data; setTimeout(function () { postMessage('late:' + m); }, 30); };"),
        "/self-worker.js" => (200, "Content-Type: application/javascript", "postMessage(typeof self === 'object' && self === globalThis && typeof window === 'undefined' && typeof document === 'undefined' ? 'self-ok' : 'self-bad');"),
        "/import-worker.js" => (200, "Content-Type: application/javascript", "importScripts('/x.js'); postMessage('imported');"),
        "/plain-worker.js" => (200, "Content-Type: text/plain", "onmessage = function (e) { postMessage('should-never-run'); };"),
        "/missing-worker.js" => (404, "Content-Type: text/plain", "nope"),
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
    void EndWorker()
    {
        try { w289View.Evaluate("try { window.__w.terminate(); } catch (e) { } window.__w = undefined;"); } catch { }
        w289View.PumpScriptTasks();
    }

    Check(await W289("window.__w = new Worker('/echo-worker.js'); window.__w289 = (typeof Worker !== 'undefined' && window.__w instanceof Worker) ? 'ctor-ok' : 'ctor-bad';") == "ctor-ok",
        "289: Worker constructor exists and its instances satisfy instanceof");
    EndWorker();
    Check(w289View.ActiveWorkerCount == 0, "289: terminate() drops the worker realm (count back to 0)");
    Check(await W289("window.__w = new Worker('/echo-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data + '|' + e.type + '|' + (e.source === window.__w); }; window.__w.postMessage('hi');") == "echo:hi|message|true",
        "289: postMessage round-trips through the worker realm with type and source (saw: " + (w289View.Evaluate("window.__w289") as string ?? "none") + "; workers: " + w289View.ActiveWorkerCount + ")");
    EndWorker();
    Check(await W289("window.__w = new Worker('/echo-worker.js'); var seen = []; window.__w.addEventListener('message', function (e) { seen.push(e.data); if (seen.length === 2) window.__w289 = seen.join(','); }); window.__w.postMessage('a'); window.__w.postMessage('b');") == "echo:a,echo:b",
        "289: addEventListener receives every posted message in order");
    EndWorker();
    Check(await W289("var a = new Worker('/counter-worker.js'); var b = new Worker('/counter-worker.js'); window.__w = a; window.__w2 = b; var out = []; function done(e) { out.push(e.data); if (out.length === 2) window.__w289 = out.sort().join(','); } a.onmessage = done; b.onmessage = done; a.postMessage('x'); b.postMessage('x');") == "n=1:x,n=1:x",
        "289: two workers from one script hold separate states (separate script contexts)");
    try { w289View.Evaluate("try { window.__w.terminate(); } catch (e) { } try { window.__w2.terminate(); } catch (e) { } window.__w = undefined; window.__w2 = undefined;"); } catch { }
    w289View.PumpScriptTasks();
    Check(await W289("window.__w = new Worker('/error-worker.js'); window.__w.onerror = function (e) { window.__w289 = e.type + ':' + e.message + ':' + e.filename; }; window.__w.postMessage('Z');") is { } w289err
        && w289err.StartsWith("error:", StringComparison.Ordinal) && w289err.Contains("worker boom Z") && w289err.EndsWith("error-worker.js", StringComparison.Ordinal),
        "289: a runtime error in the worker fires an error event with type, message and filename (saw: " + (w289View.Evaluate("window.__w289") as string ?? "none") + ")");
    EndWorker();
    Check(await W289("window.__w = new Worker('/parse-error-worker.js'); window.__w.onerror = function (e) { window.__w289 = e.type + ':' + e.message; };") is { } w289parse
        && w289parse.StartsWith("error:", StringComparison.Ordinal),
        "289: a worker script parse failure fires an error event without any postMessage");
    EndWorker();
    Check(await W289("window.__w = new Worker('/timer-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.postMessage('x'); window.__w.terminate();", 600) is null,
        "289: terminate() clears the queue: a timer posted before termination never fires");
    Check(w289View.ActiveWorkerCount == 0, "289: the terminated-while-loading worker leaves no realm behind");
    Check(await W289("window.__w = new Worker('/echo-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.postMessage('first'); window.__w.terminate(); window.__w.postMessage('second');", 600) is null,
        "289: no message is delivered after terminate(), and posting afterwards stays silent");
    Check(w289View.ActiveWorkerCount == 0, "289: terminate() during a live worker drops the realm");
    {
        var cyclesOk = true;
        for (var i = 0; i < 5; i++)
        {
            var got = await W289("window.__w = new Worker('/echo-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.postMessage('c" + i + "');", 8000);
            if (got != "echo:c" + i) { cyclesOk = false; break; }
            EndWorker();
            if (w289View.ActiveWorkerCount != 0) { cyclesOk = false; break; }
        }
        Check(cyclesOk, "289: repeated construct/terminate cycles answer every round-trip and leak no engines (count back to 0 each time)");
    }
    Check(await W289("try { new Worker('http://example.test/x.js'); window.__w289 = 'no-throw'; } catch (e) { window.__w289 = e.name; }") == "SecurityError",
        "289: a cross-origin Worker URL throws SecurityError at construction");
    Check(await W289("try { new Worker('/echo-worker.js', { type: 'module' }); window.__w289 = 'no-throw'; } catch (e) { window.__w289 = e.name; }") == "NotSupportedError",
        "289: a module worker throws named not-supported, never a silent classic fallback");
    Check(await W289("window.__w = new Worker('/echo-worker.js', { type: 'classic', name: 'w' }); window.__w289 = (window.__w instanceof Worker) ? 'classic-ok' : 'classic-bad';") == "classic-ok",
        "289: classic options construct normally");
    EndWorker();
    Check(await W289("window.__w = new Worker('/self-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; };") == "self-ok",
        "289: the worker realm exposes self (and no window or document)");
    EndWorker();
    Check(await W289("window.__w = new Worker('/echo-worker.js'); try { window.__w.postMessage('x', { transfer: [] }); window.__w289 = 'empty-ok'; } catch (e) { window.__w289 = 'err:' + e.name; }") == "empty-ok",
        "289: an empty transfer list posts normally");
    EndWorker();
    Check(await W289("window.__w = new Worker('/echo-worker.js'); try { window.__w.postMessage('x', { transfer: [{}] }); window.__w289 = 'no-throw'; } catch (e) { window.__w289 = e.name; }") == "DataCloneError",
        "289: a non-empty transfer list fails closed with DataCloneError");
    EndWorker();
    // Surface 3 SUPERSEDES the JSON subset here (deliberate): a cyclic
    // message now clones (and the echo worker answers it) instead of
    // failing closed with DataCloneError.
    Check(await W289("window.__w = new Worker('/echo-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.onerror = function (e) { window.__w289 = 'worker-error:' + e.message; }; var o = {}; o.self = o; try { window.__w.postMessage(o); } catch (e) { window.__w289 = 'threw:' + e.name; }") == "echo:[object Object]",
        "289: a cyclic message now clones and is delivered (surface 3 supersedes the JSON-subset DataCloneError)");
    EndWorker();
    Check(await W289("window.__w = new Worker('/import-worker.js'); window.__w.onerror = function (e) { window.__w289 = e.message; };") is { } w289imp
        && w289imp.Contains("/x.js"),
        "289: importScripts resolves through the checked transport (surface 6 closes the old explicit-error row; the refused import's report carries its URL)");
    EndWorker();
    Check(await W289("window.__w = new Worker('/plain-worker.js'); window.__w.onerror = function (e) { window.__w289 = e.type + ':' + e.message; }; window.__w.postMessage('go');", 6000) is { } w289mime
        && w289mime.StartsWith("error:", StringComparison.Ordinal) && w289mime.Contains("MIME"),
        "289: a worker script refused by the MIME gate fires an error event and never executes (saw: " + (w289View.Evaluate("window.__w289") as string ?? "none") + ")");
    Check(w289View.ActiveWorkerCount == 1, "289: the refused worker's record stays until termination");
    EndWorker();
    Check(w289View.ActiveWorkerCount == 0, "289: the refused worker leaves no realm behind");
    Check(await W289("window.__w = new Worker('/missing-worker.js'); window.__w.onerror = function (e) { window.__w289 = e.type + ':' + e.message; };", 6000) is { } w289miss
        && w289miss.StartsWith("error:", StringComparison.Ordinal),
        "289: a worker script the checked transport refuses (404) fires an error event and never executes");
    EndWorker();
    Check(await W289("window.__w = new Worker('/counter-worker.js'); window.__w.onmessage = function (e) { window.__w289 = e.data; }; window.__w.postMessage('before-nav');") == "n=1:before-nav",
        "289: the navigation-lifetime worker loads and answers before navigation");
    Check(w289View.ActiveWorkerCount == 1, "289: the page holds one live worker before navigation");
    await w289View.NavigateAsync(new Uri($"http://127.0.0.1:{w289.Port}/page2"));
    Check(w289View.ActiveWorkerCount == 0, "289: navigation terminates the previous page's workers with its context");
    Check((w289View.Evaluate("1 + 1") as double?) == 2, "289: the new page's realm works after its workers were torn down");
    Check(w289View.ActiveWorkerCount == 0, "289: no worker realms leak past the suite");
    Console.WriteLine("Browser dedicated-worker pilot checks passed");
}
else Console.WriteLine("289: skipped (no Lexbor/JSC)");
    }

    // ---- 296. Dedicated workers from blob: and data: URLs (OSM map diagnosis:
    internal static async Task Section296()
    {
// ---- 296. Dedicated workers from blob: and data: URLs (OSM map diagnosis:
// the MapLibre worker is constructed from a blob: URL, which the pilot
// rejected; the bundle aborted before its namespace assignments and Leaflet
// never booted). The constructor accepts blob: URLs whose inner URL
// establishes the page's origin and all data: URLs; the resolved source
// feeds the existing realm machinery unchanged. Chrome 158 behaviour was
// measured first and is pinned where it diverges from a throw: revoked
// blob: URLs construct and then fire an error event (no sync throw).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var w296 = new MiniHttpServer(path => path switch
    {
        _ => (200, "Content-Type: text/html", "<title>w296</title><p>w296</p>"),
    });
    var w296Fetcher = new PageFetcher();
    using var w296View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w296Fetcher), w296Fetcher, networkGrant);
    await w296View.NavigateAsync(new Uri($"http://127.0.0.1:{w296.Port}/"));
    async Task<string?> W296(string script, int budgetMs = 8000)
    {
        w296View.Evaluate("window.__w296 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            w296View.PumpScriptTasks();
            if (w296View.Evaluate("window.__w296") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    void EndWorker296()
    {
        try { w296View.Evaluate("try { window.__w296w.terminate(); } catch (e) { } window.__w296w = undefined;"); } catch { }
        w296View.PumpScriptTasks();
    }

    Check(await W296("window.__w296w = new Worker(URL.createObjectURL(new Blob([\"void 0;\"], { type: 'text/javascript' }))); window.__w296 = (window.__w296w instanceof Worker) ? 'ctor-ok' : 'not-a-worker';") == "ctor-ok",
        "296: a blob: worker constructs (saw: " + (w296View.Evaluate("window.__w296") as string ?? "none") + ")");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker(URL.createObjectURL(new Blob([\"onmessage = function (e) { postMessage('blob:' + e.data); };\"], { type: 'text/javascript' }))); window.__w296w.onmessage = function (e) { window.__w296 = e.data; }; window.__w296w.postMessage('hi');") == "blob:hi",
        "296: a blob: worker runs and its message round-trips (saw: " + (w296View.Evaluate("window.__w296") as string ?? "none") + ")");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker(URL.createObjectURL(new Blob([\"onmessage = function (e) { postMessage('plain:' + e.data); };\"], { type: 'text/plain' }))); window.__w296w.onmessage = function (e) { window.__w296 = e.data; }; window.__w296w.postMessage('x');") == "plain:x",
        "296: a blob: worker with a non-JavaScript type still runs (Chrome parity: no MIME gate on blob: loads)");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker('data:text/javascript,onmessage = function (e) { postMessage(\\'data:\\' + e.data); };'); window.__w296 = (window.__w296w instanceof Worker) ? 'ctor-ok' : 'not-a-worker';") == "ctor-ok",
        "296: a data: worker constructs (saw: " + (w296View.Evaluate("window.__w296") as string ?? "none") + ")");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker('data:text/javascript,onmessage = function (e) { postMessage(\\'data:\\' + e.data); };'); window.__w296w.onmessage = function (e) { window.__w296 = e.data; }; window.__w296w.postMessage('d');") == "data:d",
        "296: a data: worker runs and its message round-trips");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker('data:text/plain,onmessage = function (e) { postMessage(\\'pt:\\' + e.data); };'); window.__w296w.onmessage = function (e) { window.__w296 = e.data; }; window.__w296w.postMessage('p');") == "pt:p",
        "296: a data: worker with a non-JavaScript mediatype still runs (Chrome parity)");
    EndWorker296();
    Check(await W296("window.__w296w = new Worker('data:,onmessage = function (e) { postMessage(\\'e:\\' + e.data); };'); window.__w296w.onmessage = function (e) { window.__w296 = e.data; }; window.__w296w.postMessage('q');") == "e:q",
        "296: a data: worker with an empty mediatype still runs (Chrome parity)");
    EndWorker296();
    Check(await W296("try { new Worker('file:///x.js'); window.__w296 = 'no-throw'; } catch (e) { window.__w296 = e.name; }") == "TypeError",
        "296: an unsupported scheme still throws TypeError at construction");
    Check(await W296("try { new Worker('frob://example/x.js'); window.__w296 = 'no-throw'; } catch (e) { window.__w296 = e.name; }") == "TypeError",
        "296: an unknown scheme still throws TypeError at construction");
    Check(await W296("try { new Worker('blob:http://example.test/00000000-0000-4000-8000-000000000000'); window.__w296 = 'no-throw'; } catch (e) { window.__w296 = e.name; }") == "SecurityError",
        "296: a cross-origin blob: URL throws SecurityError at construction (Chrome parity)");
    Check(w296View.ActiveWorkerCount == 0, "296: refused constructions leave no worker realm behind");
    Check(await W296("var u = URL.createObjectURL(new Blob([\"postMessage('revoked-ran');\"], { type: 'text/javascript' })); URL.revokeObjectURL(u); try { window.__w296w = new Worker(u); } catch (e) { window.__w296 = 'ctor-threw:' + e.name; } if (window.__w296w instanceof Worker) { window.__w296w.onerror = function (e) { window.__w296 = e.type; }; }") == "error",
        "296: a revoked blob: URL constructs (Chrome parity: no sync throw) and then fires an error event without executing (saw: " + (w296View.Evaluate("window.__w296") as string ?? "none") + ")");
    EndWorker296();
    Check(await W296("try { window.__w296w = new Worker('data:text/javascript;base64,!!!not-base64!!!'); } catch (e) { window.__w296 = 'ctor-threw:' + e.name; } if (window.__w296w instanceof Worker) { window.__w296w.onerror = function (e) { window.__w296 = e.type; }; }") == "error",
        "296: a malformed data: URL constructs and then fires an error event without executing (Chrome parity)");
    Check(w296View.ActiveWorkerCount == 1, "296: the failed load keeps its record until termination");
    EndWorker296();
    Check(w296View.ActiveWorkerCount == 0, "296: the failed load leaves no realm behind");
    Check(await W296("try { window.__ns296 = {}; window.__w296w = new Worker(URL.createObjectURL(new Blob([\"onmessage = function (e) { postMessage('w'); };\"] , { type: 'text/javascript' }))); window.__ns296.store = function () { return 'stored'; }; window.__w296 = 'bundle1-ok'; } catch (e) { window.__w296 = 'bundle1-threw:' + e.name; }") == "bundle1-ok",
        "296: with the worker constructing, the first bundle runs past it and defines the namespace");
    Check(w296View.Evaluate("window.__ns296.store()") as string == "stored",
        "296: the second bundle reads the surviving namespace instead of throwing");
    EndWorker296();
    try { w296View.Evaluate("window.__ns296 = undefined;"); } catch { }
    Check(w296View.ActiveWorkerCount == 0, "296: no worker realms leak past the suite");
    Console.WriteLine("Browser blob:/data: worker checks passed");
}
else Console.WriteLine("296: skipped (no Lexbor/JSC)");


// ---------------------------------------------------------------------
    }

    // ---- 304. Worker-realm fetch: fetch/Request/Response/Headers on the
    internal static async Task Section304()
    {
// ---- 304. Worker-realm fetch: fetch/Request/Response/Headers on the
// dedicated global plus SW-realm alignment, through the host's
// SkipServiceWorkers bridge (checked transport supremacy: every path
// rides the transport's gates; worker fetches never re-enter a
// registration). The fetch-worker answers commands inside its message
// handler (the handler-fetch pin is structural: every async pin below
// runs there); the slow worker proves terminate-during-flight.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    const string FetchWorkerJs =
        "onmessage = function (e) { var cmd = e.data; " +
        "if (cmd === 'get') { fetch('/w/data').then(function (r) { var imm; try { r.headers.set('x','y'); imm = 'no-throw'; } catch (err) { imm = err.name; } return r.text().then(function (t) { postMessage('get:' + r.status + '|' + r.ok + '|' + r.url + '|' + r.headers.get('content-type') + '|' + r.type + '|' + imm + '|' + t); }); }, function (err) { postMessage('get:rejected:' + err.name); }); } " +
        "else if (cmd === 'post') { fetch('/w/echo', { method: 'POST', body: 'payload-123' }).then(function (r) { return r.text().then(function (t) { postMessage('post:' + r.status + '|' + t); }); }, function (err) { postMessage('post:rejected:' + err.name); }); } " +
        "else if (cmd === 'json') { fetch('/w/json').then(function (r) { return r.json().then(function (j) { postMessage('json:' + j.a + '|' + r.headers.get('content-type')); }); }, function (err) { postMessage('json:rejected:' + err.name); }); } " +
        "else if (cmd === 'method') { fetch('/w/echo', { method: 'delete' }).then(function (r) { return r.text().then(function (t) { postMessage('method:' + r.status + '|' + t); }); }, function (err) { postMessage('method:rejected:' + err.name); }); } " +
        "else if (cmd === 'redir') { fetch('/w/redir-src').then(function (r) { return r.text().then(function (t) { postMessage('redir:' + r.status + '|' + r.redirected + '|' + r.url + '|' + r.type + '|' + t); }); }, function (err) { postMessage('redir:rejected:' + err.name); }); } " +
        "else if (cmd === 'refused') { fetch('http://lan.test/w/data').then(function (r) { return r.text().then(function (t) { postMessage('refused:resolved:' + r.status); }); }, function (err) { postMessage('refused:' + err.name); }); } " +
        "else if (cmd === 'resp-text') { new Response('hi').text().then(function (t) { postMessage('resp-text:' + t); }); } " +
        "else if (cmd === 'resp-badjson') { new Response('nope').json().then(function () { postMessage('resp-badjson:no-throw'); }, function (err) { postMessage('resp-badjson:' + err.name); }); } " +
        "else if (cmd.indexOf('probe:') === 0) { var out; try { out = runProbe(cmd.slice(6)); } catch (err) { out = 'threw:' + err.name; } postMessage('probe:' + cmd.slice(6) + ':' + out); } }; " +
        "function runProbe(name) { " +
        "if (name === 'exposure') return typeof fetch + '|' + typeof Request + '|' + typeof Response + '|' + typeof Headers; " +
        "if (name === 'req-url') return new Request('/w/data').url; " +
        "if (name === 'req-copy') { var q = new Request('/w/data', { method: 'POST', body: 'x' }); var c = new Request(q); return c.url + '|' + c.method + '|' + c.headers.get('content-type'); } " +
        "if (name === 'method-norm') return new Request('/w/data', { method: 'delete' }).method; " +
        "if (name === 'method-keep') return new Request('/w/data', { method: 'patch' }).method; " +
        "if (name === 'method-forbidden') { var o = []; try { new Request('/w/data', { method: 'CONNECT' }); o.push('no-throw'); } catch (err) { o.push(err.name); } try { fetch('/w/data', { method: 'TRACE' }); o.push('no-throw'); } catch (err) { o.push(err.name); } return o.join('|'); } " +
        "if (name === 'body-bar') { try { new Request('/w/data', { method: 'GET', body: 'x' }); return 'no-throw'; } catch (err) { return err.name; } } " +
        "if (name === 'creds') { try { new Request('http://u:p@example.test/'); return 'no-throw'; } catch (err) { return err.name; } } " +
        "if (name === 'init-replace') { var r = new Request('/a', { headers: { a: '1' } }); var c = new Request(r, { headers: { b: '2' } }); return c.headers.get('a') + '|' + c.headers.get('b'); } " +
        "if (name === 'guard-drop') { var r = new Request('/w/data', { headers: { cookie: 'c', 'x-ok': '1', 'x-http-method-override': 'TRACE' } }); return r.headers.get('cookie') + '|' + r.headers.has('cookie') + '|' + r.headers.get('x-ok') + '|' + r.headers.has('x-http-method-override'); } " +
        "if (name === 'guard-standalone') { var h = new Headers({ cookie: 'c' }); return h.get('cookie'); } " +
        "if (name === 'resp-guard') { var r = new Response('x', { headers: { 'set-cookie': 'a=1', 'x-ok': '1' } }); return r.headers.get('set-cookie') + '|' + r.headers.get('x-ok'); } " +
        "if (name === 'delete') { var h = new Headers({ a: '1', b: '2' }); h.delete('a'); var o = h.get('a') + '|' + h.has('b'); try { h.delete('a b'); o += '|no-throw'; } catch (err) { o += '|' + err.name; } return o; } " +
        "if (name === 'iter') { var h = new Headers({ b: '2', a: '1' }); return [...h.keys()].join(',') + '|' + [...h.values()].join(',') + '|' + [...h].map(function (p) { return p.join('='); }).join(','); } " +
        "if (name === 'foreach') { var h = new Headers({ b: '2', a: '1' }); var s = []; h.forEach(function (v, k) { s.push(k + '=' + v); }); return s.join(','); } " +
        "if (name === 'getsetcookie') return new Headers({ 'set-cookie': 'a' }).getSetCookie().join(','); " +
        "if (name === 'value-norm') { var h = new Headers({ a: '  x  ' }); var o = h.get('a'); try { h.set('a', 'x\\ny'); o += '|no-throw'; } catch (err) { o += '|' + err.name; } return o; } " +
        "if (name === 'get-invalid') { var o = []; try { new Headers().get('a b'); o.push('no-throw'); } catch (err) { o.push(err.name); } try { new Headers().has('a(b)'); o.push('no-throw'); } catch (err) { o.push(err.name); } return o.join('|'); } " +
        "if (name === 'resp-ctor') { var r = new Response('hi', { status: 201, statusText: 'Created', headers: { 'x-a': 'b' } }); return r.status + '|' + r.ok + '|' + r.statusText + '|' + r.headers.get('x-a') + '|' + r.headers.get('content-type'); } " +
        "if (name === 'resp-nullbody') { var o = ''; try { new Response('x', { status: 204 }); o += 'no-throw'; } catch (err) { o += err.name; } return o + '|' + new Response(null, { status: 204 }).status; } " +
        "if (name === 'resp-range') { var o = ''; try { new Response('x', { status: 99 }); o += 'no-throw'; } catch (err) { o += err.name; } return o + '|' + new Response().status; } " +
        "if (name === 'req-zero') { var o = []; try { new Request(); o.push('no-throw'); } catch (err) { o.push(err.name); } try { new Headers(null); o.push('no-throw'); } catch (err) { o.push(err.name); } try { fetch(); o.push('no-throw'); } catch (err) { o.push(err.name); } return o.join('|'); } " +
        "if (name === 'mode') return new Request('/w/data').mode; " +
        "return 'unknown-probe'; }";
    const string Sw290Js =
        "onfetch = function (e) { var u = e.request.url; " +
        "if (u.indexOf('/swr/req') >= 0) { e.respondWith(new Response(new Request('/swr/req').url)); } " +
        "else if (u.indexOf('/swr/guard') >= 0) { var r = new Request('/x', { headers: { cookie: 'c', 'x-ok': '1' } }); e.respondWith(new Response(r.headers.has('cookie') + '|' + r.headers.get('x-ok') + '|' + r.method + '|' + r.mode)); } " +
        "else if (u.indexOf('/swr/imm') >= 0) { e.respondWith(fetch('/swr/data').then(function (r) { var t; try { r.headers.set('x', 'y'); t = 'no-throw'; } catch (err) { t = err.name; } return new Response(t + '|' + r.type + '|' + r.redirected + '|' + r.status); })); } " +
        "else if (u.indexOf('/swr/redir-probe') >= 0) { e.respondWith(fetch('/swr/redir-src').then(function (r) { return r.text().then(function (t) { return new Response(r.redirected + '|' + r.url + '|' + r.type + '|' + t); }); })); } };";
    using var w290 = new MiniHttpServer(path =>
    {
        if (path == "/w/slow") return MiniHttpServer.Gated;
        return path switch
        {
            "/fetch-worker.js" => (200, "Content-Type: application/javascript", FetchWorkerJs),
            "/slow-worker.js" => (200, "Content-Type: application/javascript", "fetch('/w/slow').then(function (r) { return r.text().then(function (t) { postMessage('slow:settled:' + t); }); }, function (e) { postMessage('slow:rejected:' + e.name); });"),
            "/sw290.js" => (200, "Content-Type: application/javascript", Sw290Js),
            "/w/data" => (200, "Content-Type: text/plain", "w-data"),
            "/w/json" => (200, "Content-Type: application/json", "{\"a\":42}"),
            "/w/echo" => (200, "Content-Type: text/plain", "echo-ok"),
            "/w/redir-src" => (302, "Location: /w/data", ""),
            "/swr/data" => (200, "Content-Type: text/plain", "swr-data"),
            "/swr/redir-src" => (302, "Location: /swr/data", ""),
            _ => (200, "Content-Type: text/html", "<title>w290</title><p>w290</p>"),
        };
    });
    var w290Fetcher = new PageFetcher();
    using var w290View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w290Fetcher), w290Fetcher, networkGrant);
    await w290View.NavigateAsync(new Uri($"http://127.0.0.1:{w290.Port}/"));
    string WBase() => $"http://127.0.0.1:{w290.Port}";
    async Task<string?> W290(string script, int budgetMs = 15000)
    {
        w290View.Evaluate("window.__w290 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            w290View.PumpScriptTasks();
            if (w290View.Evaluate("window.__w290") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    void EndWorker290()
    {
        try { w290View.Evaluate("try { window.__w.terminate(); } catch (e) { } try { window.__w2.terminate(); } catch (e) { } window.__w = undefined; window.__w2 = undefined;"); } catch { }
        w290View.PumpScriptTasks();
    }
    // Constructor objects report typeof object on this build (Checks
    // section 83, pinned again by 287 for Cache/CacheStorage); fetch
    // stays a genuine function.
    Check(await W290("window.__w = new Worker('/fetch-worker.js'); window.__w.onmessage = function (e) { window.__w290 = e.data; }; window.__w.postMessage('probe:exposure');") == "probe:exposure:function|object|object|object",
        "304: the dedicated global exposes fetch/Request/Response/Headers (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('get');") == $"get:200|true|{WBase()}/w/data|text/plain|basic|TypeError|w-data",
        "304: dedicated fetch() GET round trip (status, ok, url, headers, type, immutable set, text) from inside the message handler (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('post');") == "post:200|echo-ok"
        && w290.Requests.Any(r => r.Path == "/w/echo" && r.Method == "POST" && Encoding.UTF8.GetString(r.Body ?? []) == "payload-123"),
        "304: POST with a string body arrives intact (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('json');") == "json:42|application/json",
        "304: json() resolves parsed bodies (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('method');") == "method:200|echo-ok"
        && w290.Requests.Any(r => r.Path == "/w/echo" && r.Method == "DELETE"),
        "304: the init method normalises on the wire (delete arrives as DELETE; saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('redir');") == $"redir:200|true|{WBase()}/w/data|basic|w-data",
        "304: a same-origin redirect follows with redirected and the final url and type mapped (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:req-url');") == "probe:req-url:" + WBase() + "/w/data",
        "304: Request resolves a relative URL against the worker location (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:req-copy');") == "probe:req-copy:" + WBase() + "/w/data|POST|text/plain;charset=UTF-8",
        "304: new Request(Request) copies url, method and the implied content type (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:method-norm');") == "probe:method-norm:DELETE",
        "304: the constructor normalises delete to DELETE (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:method-keep');") == "probe:method-keep:patch",
        "304: the constructor keeps patch's case (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:method-forbidden');") == "probe:method-forbidden:TypeError|TypeError",
        "304: forbidden methods throw at construction, sync from fetch too (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:body-bar');") == "probe:body-bar:TypeError",
        "304: GET with a body throws (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:creds');") == "probe:creds:TypeError",
        "304: a credentials-bearing input URL throws (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:init-replace');") == "probe:init-replace:null|2",
        "304: init headers replace copied headers (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:guard-drop');") == "probe:guard-drop:null|false|1|false",
        "304: the request guard drops cookie and the value-conditional override (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:guard-standalone');") == "probe:guard-standalone:c",
        "304: standalone Headers carry no guard (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:resp-guard');") == "probe:resp-guard:null|1",
        "304: the response guard drops set-cookie (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:delete');") == "probe:delete:null|true|TypeError",
        "304: delete() removes, and an invalid name throws (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:iter');") == "probe:iter:a,b|1,2|a=1,b=2",
        "304: keys/values/entries iterate the sorted snapshot (spread works: Symbol.iterator is tagged; saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:foreach');") == "probe:foreach:a=1,b=2",
        "304: forEach visits (value, key) in sorted order (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:getsetcookie');") == "probe:getsetcookie:a",
        "304: getSetCookie reads back (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:value-norm');") == "probe:value-norm:x|TypeError",
        "304: values trim HTTP whitespace and reject newlines (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:get-invalid');") == "probe:get-invalid:TypeError|TypeError",
        "304: get/has validate the name (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:resp-ctor');") == "probe:resp-ctor:201|true|Created|b|text/plain;charset=UTF-8",
        "304: Response construction (status, ok, statusText, headers, implied content type; saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:resp-nullbody');") == "probe:resp-nullbody:TypeError|204",
        "304: a null-body status cannot carry a body (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:resp-range');") == "probe:resp-range:RangeError|200",
        "304: an out-of-range status throws RangeError (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:req-zero');") == "probe:req-zero:TypeError|TypeError|TypeError",
        "304: missing input throws (Request, null Headers init, fetch URL; saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('probe:mode');") == "probe:mode:cors",
        "304: the Request mode member is cors (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('resp-text');") == "resp-text:hi",
        "304: Response text() reads (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("window.__w.postMessage('resp-badjson');") == "resp-badjson:SyntaxError",
        "304: Response json() rejects invalid JSON with SyntaxError (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    w290View.SetAddressResolverOverride((host, _) => Task.FromResult(host == "lan.test" ? new[] { IPAddress.Parse("192.168.1.20") } : new[] { IPAddress.Parse("93.184.216.34") }));
    Check(await W290("window.__w.postMessage('refused');") == "refused:TypeError",
        "304: the private-network gate refuses the worker fetch with a TypeError, never a hang or crash (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    w290View.SetAddressResolverOverride(null);
    Check(w290.Requests.All(r => !r.Path.Contains("lan.test")),
        "304: the refused request was never sent");
    Check(await W290("window.__w.postMessage('get');") == $"get:200|true|{WBase()}/w/data|text/plain|basic|TypeError|w-data",
        "304: the realm survives the refusal (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("navigator.serviceWorker.register('/sw290.js', { scope: '/swr/' }).then(function () { window.__w290 = 'reg-ok'; }, function (e) { window.__w290 = 'rejected:' + e.name; });") == "reg-ok",
        "304: the fetch-alignment service worker registers (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("fetch('/swr/req').then(function (r) { return r.text().then(function (t) { window.__w290 = t; }); });") == WBase() + "/swr/req",
        "304: SW Request stores the resolved URL (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("fetch('/swr/guard').then(function (r) { return r.text().then(function (t) { window.__w290 = t; }); });") == "false|1|GET|cors",
        "304: SW Request shares the guard, method and mode alignment (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("fetch('/swr/imm').then(function (r) { return r.text().then(function (t) { window.__w290 = t; }); });") == "TypeError|basic|false|200",
        "304: SW fetch responses are immutable with type and redirected mapped (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    Check(await W290("fetch('/swr/redir-probe').then(function (r) { return r.text().then(function (t) { window.__w290 = t; }); });") == "true|" + WBase() + "/swr/data|basic|swr-data",
        "304: SW fetch maps a followed redirect (saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    w290View.Evaluate("window.__w290 = 'pending'; window.__w2 = new Worker('/slow-worker.js'); window.__w2.onmessage = function (e) { window.__w290 = e.data; };");
    for (int i = 0; i < 200 && !w290.Requests.Any(r => r.Path == "/w/slow"); i++) { w290View.PumpScriptTasks(); await Task.Delay(25); }
    Check(w290.Requests.Any(r => r.Path == "/w/slow"), "304: the slow fetch reaches the transport before termination");
    w290View.Evaluate("try { window.__w2.terminate(); } catch (e) { } window.__w2 = undefined;");
    for (int i = 0; i < 20; i++) { w290View.PumpScriptTasks(); await Task.Delay(25); }
    Check((w290View.Evaluate("window.__w290") as string ?? "none") == "pending" && w290View.ActiveWorkerCount == 1,
        "304: terminate() during an in-flight fetch settles nothing on the dead realm (workers: " + w290View.ActiveWorkerCount + ", saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    w290.ReleaseGate();
    for (int i = 0; i < 20; i++) { w290View.PumpScriptTasks(); await Task.Delay(25); }
    Check((w290View.Evaluate("window.__w290") as string ?? "none") == "pending" && w290View.ActiveWorkerCount == 1,
        "304: the late transport completion still settles nothing (workers: " + w290View.ActiveWorkerCount + ", saw: " + (w290View.Evaluate("window.__w290") as string ?? "none") + ")");
    EndWorker290();
    Check(w290View.ActiveWorkerCount == 0, "304: the fetch workers leave no realms (count back to 0)");
    Console.WriteLine("Browser worker-realm fetch checks passed");
}
else Console.WriteLine("304: skipped (no Lexbor/JSC)");
    }

    // ---- 305. importScripts(): synchronous classic-script import (Workers
    internal static async Task Section305()
    {
// ---- 305. importScripts(): synchronous classic-script import (Workers
// Remainder surface 6, Option B with A's cancellation discipline). The
// worker thread blocks on the host's checked worker-script fetch Task
// per URL in argument order, evaluating on the worker thread; the
// per-scope import CTS (cancelled by Close before the gate) releases a
// parked import on terminate. Refusals map to the decided TypeError
// (user ruling 2026-12-09), NOT the spec's NetworkError DOMException —
// the MIME rule itself is spec-aligned (webappapis "fetch a classic
// worker-imported script" MIME-checks), only the name diverges.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    const string ImportMainJs =
        "var order = []; importScripts('/i-a.js','/i-b.js','/i-c.js'); order.push('marker'); postMessage(order.join(',') + '|' + (globalThis.gA + globalThis.gB + globalThis.gC));";
    const string ImportMidJs =
        "var order = []; try { importScripts('/i-1.js','/i-404.js','/i-3.js'); order.push('no-throw'); } catch (e) { order.push('threw:' + e.name + ':' + e.message); } order.push('done'); postMessage(order.join(','));";
    const string ImportParseMainJs =
        "var order = []; try { importScripts('/i-1.js','/i-broken.js','/i-3.js'); order.push('no-throw'); } catch (e) { order.push('threw:' + e.name); } order.push('done'); postMessage(order.join(','));";
    const string ImportHandlerMainJs =
        "onmessage = function (e) { importScripts('/i-h.js'); postMessage('h:' + globalThis.H + ':' + e.data); };";
    const string ImportSlowMainJs =
        "importScripts('/i-slow.js'); postMessage('imported');";
    const string ImportMimeMainJs =
        "try { importScripts('/i-plain.txt'); postMessage('no-throw'); } catch (e) { postMessage('mime:' + e.name); }";
    const string ImportNestedMainJs =
        "var order = []; importScripts('/i-outer.js'); order.push('main-after'); postMessage(order.join(','));";
    const string ImportCloseMainJs =
        "onmessage = function (e) { postMessage('closing'); close(); var r = importScripts('/i-never.js'); };";
    const string ImportSwJs =
        "importScripts('/i-swlib.js'); onfetch = function (e) { if (e.request.url.indexOf('/swi/probe') >= 0) { e.respondWith(new Response('sw:' + globalThis.SWL)); } };";
    using var w291 = new MiniHttpServer(path =>
    {
        if (path == "/i-slow.js") return MiniHttpServer.Gated;
        return path switch
        {
            "/import-main.js" => (200, "Content-Type: application/javascript", ImportMainJs),
            "/i-a.js" => (200, "Content-Type: application/javascript", "order.push('a'); globalThis.gA = '1';"),
            "/i-b.js" => (200, "Content-Type: application/javascript", "order.push('b'); globalThis.gB = '2';"),
            "/i-c.js" => (200, "Content-Type: application/javascript", "order.push('c'); globalThis.gC = '3';"),
            "/import-mid.js" => (200, "Content-Type: application/javascript", ImportMidJs),
            "/i-1.js" => (200, "Content-Type: application/javascript", "order.push('A');"),
            "/i-404.js" => (404, "Content-Type: application/javascript", "missing"),
            "/i-3.js" => (200, "Content-Type: application/javascript", "order.push('C');"),
            "/import-pmain.js" => (200, "Content-Type: application/javascript", ImportParseMainJs),
            "/i-broken.js" => (200, "Content-Type: application/javascript", "this is ((not valid;"),
            "/import-hmain.js" => (200, "Content-Type: application/javascript", ImportHandlerMainJs),
            "/i-h.js" => (200, "Content-Type: application/javascript", "globalThis.H = 42;"),
            "/import-slowmain.js" => (200, "Content-Type: application/javascript", ImportSlowMainJs),
            "/import-mimemain.js" => (200, "Content-Type: application/javascript", ImportMimeMainJs),
            "/i-plain.txt" => (200, "Content-Type: text/plain", "globalThis.X = 1;"),
            "/import-nmain.js" => (200, "Content-Type: application/javascript", ImportNestedMainJs),
            "/i-outer.js" => (200, "Content-Type: application/javascript", "order.push('outer-before'); importScripts('/i-inner.js'); order.push('outer-after');"),
            "/i-inner.js" => (200, "Content-Type: application/javascript", "order.push('inner');"),
            "/import-cmain.js" => (200, "Content-Type: application/javascript", ImportCloseMainJs),
            "/i-never.js" => (200, "Content-Type: application/javascript", "postMessage('never-ran');"),
            "/import-sw.js" => (200, "Content-Type: application/javascript", ImportSwJs),
            "/i-swlib.js" => (200, "Content-Type: application/javascript", "globalThis.SWL = 'lib-ok';"),
            _ => (200, "Content-Type: text/html", "<title>w291</title><p>w291</p>"),
        };
    });
    var w291Fetcher = new PageFetcher();
    using var w291View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w291Fetcher), w291Fetcher, networkGrant);
    await w291View.NavigateAsync(new Uri($"http://127.0.0.1:{w291.Port}/"));
    async Task<string?> W291(string script, int budgetMs = 8000)
    {
        w291View.Evaluate("window.__w291 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            w291View.PumpScriptTasks();
            if (w291View.Evaluate("window.__w291") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    void EndWorker291()
    {
        try { w291View.Evaluate("try { window.__w.terminate(); } catch (e) { } window.__w = undefined;"); } catch { }
        w291View.PumpScriptTasks();
    }
    Check(await W291("window.__w = new Worker('/import-main.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; };") == "a,b,c,marker|123",
        "305: multi-script in-order evaluation pins exact order a,b,c,marker, with imported globals visible to later worker code (saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    EndWorker291();
    var w291Mid = await W291("window.__w = new Worker('/import-mid.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; };");
    Check(w291Mid is not null && w291Mid.StartsWith("A,threw:TypeError", StringComparison.Ordinal) && w291Mid.Contains("/i-404.js") && w291Mid.EndsWith(",done", StringComparison.Ordinal) && !w291Mid.Contains("no-throw") && !w291Mid.Contains(",C,"),
        "305: the 404 middle import throws TypeError (the decided mapping, not NetworkError); script1's effect stands, script3 never ran, the report carries script2's URL (saw: " + (w291Mid ?? "none") + ")");
    Check(w291.Requests.Any(r => r.Path == "/i-404.js") && !w291.Requests.Any(r => r.Path == "/i-3.js"),
        "305: the failing import was fetched, the later one never was");
    EndWorker291();
    var w291Parse = await W291("window.__w = new Worker('/import-pmain.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; };");
    Check(w291Parse == "A,threw:SyntaxError,done" && !w291.Requests.Any(r => r.Path == "/i-3.js"),
        "305: the parse-error middle import throws the original SyntaxError with the same ordering guarantees (saw: " + (w291Parse ?? "none") + ")");
    EndWorker291();
    Check(await W291("window.__w = new Worker('/import-hmain.js'); var seen = []; window.__w.onmessage = function (e) { seen.push(e.data); if (seen.length === 2) window.__w291 = seen.join(','); }; window.__w.postMessage('m1'); window.__w.postMessage('m2');") == "h:42:m1,h:42:m2",
        "305: importScripts from a message handler round-trips the imported value, preserving order with the second posted message (saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    EndWorker291();
    w291View.Evaluate("window.__w291 = 'pending'; window.__w291e = 'none'; window.__w = new Worker('/import-slowmain.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; }; window.__w.onerror = function (e) { window.__w291e = 'err:' + e.message; };");
    for (int i = 0; i < 200 && !w291.Requests.Any(r => r.Path == "/i-slow.js"); i++) { w291View.PumpScriptTasks(); await Task.Delay(25); }
    Check(w291.Requests.Any(r => r.Path == "/i-slow.js"), "305: the slow import reaches the transport before termination");
    var w291TermWatch = System.Diagnostics.Stopwatch.StartNew();
    w291View.Evaluate("try { window.__w.terminate(); } catch (e) { } window.__w = undefined;");
    w291View.PumpScriptTasks();
    w291TermWatch.Stop();
    var w291TermMs = w291TermWatch.ElapsedMilliseconds;
    Check(w291View.ActiveWorkerCount == 0 && w291TermMs < 5000,
        "305: terminate() during a slow import drops the realm (count back to 0; terminate took " + w291TermMs + "ms, vs the 5 s join worst case)");
    Check((w291View.Evaluate("window.__w291") as string ?? "none") == "pending",
        "305: the slow script's effects never appear (no 'imported' posted)");
    Check((w291View.Evaluate("window.__w291e") as string ?? "none") == "none",
        "305: no error event fires after termination during a slow import");
    w291.ReleaseGate();
    for (int i = 0; i < 20; i++) { w291View.PumpScriptTasks(); await Task.Delay(25); }
    Check((w291View.Evaluate("window.__w291") as string ?? "none") == "pending" && (w291View.Evaluate("window.__w291e") as string ?? "none") == "none" && w291View.ActiveWorkerCount == 0,
        "305: the late import completion stays silent (observed terminate settle: " + w291TermMs + "ms)");
    Check(await W291("window.__w = new Worker('/import-mimemain.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; };") == "mime:TypeError",
        "305: non-JS MIME import throws the decided TypeError shape (same family as 285's /plain-worker.js row), not a hang or silent skip (saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    EndWorker291();
    Check(await W291("window.__w = new Worker('/import-nmain.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; };") == "outer-before,inner,outer-after,main-after",
        "305: nested import evaluates the nested script in place, in order (saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    EndWorker291();
    Check(await W291("window.__w = new Worker('/import-cmain.js'); window.__w.onmessage = function (e) { window.__w291 = e.data; }; window.__w.postMessage('go');") == "closing"
        && !w291.Requests.Any(r => r.Path == "/i-never.js"),
        "305: importScripts on a closed scope returns undefined via the closed guard and evaluates nothing (no fetch for the never-URL; saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    EndWorker291();
    Check(w291View.ActiveWorkerCount == 0, "305: the closed worker leaves no realm behind");
    Check(await W291("navigator.serviceWorker.register('/import-sw.js', { scope: '/swi/' }).then(function () { return fetch('/swi/probe').then(function (r) { return r.text(); }); }).then(function (t) { window.__w291 = t; }, function (e) { window.__w291 = 'rejected:' + e.name; });") == "sw:lib-ok",
        "305: a service worker whose top-level script runs importScripts registers and intercepts with the imported binding (saw: " + (w291View.Evaluate("window.__w291") as string ?? "none") + ")");
    Check(w291View.ActiveWorkerCount == 0, "305: no worker realms leak past the suite");
    Check(w291View.ActiveServiceWorkerCount == 1, "305: one service realm tracked after the import registration");
    Console.WriteLine("Browser worker importScripts checks passed");
}
else Console.WriteLine("305: skipped (no Lexbor/JSC)");




















































/// <summary>Serves fixed bytes as the section-288 reflection page, so
/// the section's URL-resolution pins run against a real document
/// base (https://refl.test/dir/page.html).</summary>
    }
}
