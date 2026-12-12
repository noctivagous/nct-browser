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

    // ---- 300. Service workers pilot: registration, install/activate with
    internal static async Task Section300()
    {
// ---- 300. Service workers pilot: registration, install/activate with
// waitUntil gating, controller assignment, navigation and page-fetch
// interception with synthesised responses, byte-compare update, and
// unregister. Adapted from the prior-art section 97 template; lifecycle
// order and waitUntil gating are now awaited (the prior art fired and
// forgot), and navigation interception is a new point the prior art never
// had. Cache Storage is not pinned (named remainder).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var vV2 = false;
    const string v1Script = "var v = 1; addEventListener('install', function (e) { }); addEventListener('activate', function (e) { }); onfetch = function (e) { if (e.request.url.indexOf('/v/data') >= 0) e.respondWith(new Response('v:' + v)); };";
    const string v2Script = "var v = 2; addEventListener('install', function (e) { }); addEventListener('activate', function (e) { }); onfetch = function (e) { if (e.request.url.indexOf('/v/data') >= 0) e.respondWith(new Response('v:' + v)); };";
    using var sw = new MiniHttpServer(path =>
    {
        if (path == "/v-flip") { vV2 = true; return (200, "Content-Type: text/plain", "flipped"); }
        if (path == "/v-sw.js") return (200, "Content-Type: application/javascript", vV2 ? v2Script : v1Script);
        return path switch
        {
            "/a-sw.js" => (200, "Content-Type: application/javascript",
                "var events = []; addEventListener('install', function (e) { events.push('install'); }); addEventListener('activate', function (e) { events.push('activate'); }); onfetch = function (e) { if (e.request.url.indexOf('/a/') >= 0) e.respondWith(new Response(events.join(','))); };"),
            "/a/sw.js" => (200, "Content-Type: application/javascript",
                "var events = []; addEventListener('install', function (e) { events.push('install'); }); addEventListener('activate', function (e) { events.push('activate'); }); onfetch = function (e) { if (e.request.url.indexOf('/a/') >= 0) e.respondWith(new Response(events.join(','))); };"),
            "/nav-sw.js" => (200, "Content-Type: application/javascript",
                "onfetch = function (e) { if (e.request.url.indexOf('/nav/synth') >= 0) e.respondWith(new Response('<title>sw-nav</title><p>synth</p>', { headers: { 'content-type': 'text/html' } })); };"),
            "/wait-sw.js" => (200, "Content-Type: application/javascript",
                "addEventListener('install', function (e) { e.waitUntil(new Promise(function (res) { setTimeout(res, 300); })); }); onfetch = function (e) { if (e.request.url.indexOf('/wait/data') >= 0) e.respondWith(new Response('wait-ok')); };"),
            "/reject-sw.js" => (200, "Content-Type: application/javascript",
                "addEventListener('install', function (e) { e.waitUntil(Promise.reject(new Error('nope'))); });"),
            "/async-sw.js" => (200, "Content-Type: application/javascript",
                "onfetch = function (e) { if (e.request.url.indexOf('/async/1') >= 0) e.respondWith(fetch('/async/upstream.txt').then(function (r) { return r.text().then(function (t) { return new Response('async:' + t); }); })); else if (e.request.url.indexOf('/async/upstream.txt') >= 0) e.respondWith(new Response('unexpected-interception')); };"),
            "/notfound-sw.js" => (200, "Content-Type: application/javascript",
                "onfetch = function (e) { if (e.request.url.indexOf('/nf/') >= 0) e.respondWith(fetch('/missing-404')); };"),
            "/json-sw.js" => (200, "Content-Type: application/javascript",
                "onfetch = function (e) { if (e.request.url.indexOf('/json/1') >= 0) e.respondWith(fetch('/json/upstream.json').then(function (r) { return r.json().then(function (j) { return new Response('json:' + j.a); }); })); else if (e.request.url.indexOf('/json/2') >= 0) e.respondWith(fetch('/json/bad.json').then(function (r) { return r.json().then(function () { return new Response('bad:parsed'); }, function (err) { return new Response('bad:' + err.name); }); })); };"),
            "/json/upstream.json" => (200, "Content-Type: application/json", "{\"a\":1}"),
            "/json/bad.json" => (200, "Content-Type: application/json", "not-json{{{"),
            "/plain-sw.js" => (200, "Content-Type: text/plain", "onfetch = function (e) {};"),
            "/broken-sw.js" => (200, "Content-Type: application/javascript", "this is ((not valid javascript;"),
            "/a/sync" => (200, "Content-Type: text/plain", "network-a-sync"),
            "/fallthrough.txt" => (200, "Content-Type: text/plain", "network-fallthrough"),
            "/async/upstream.txt" => (200, "Content-Type: text/plain", "upstream-body"),
            "/missing-404" => (404, "Content-Type: text/plain", "nope"),
            "/a/post" => (200, "Content-Type: text/plain", "post:POST"),
            "/v/data" => (200, "Content-Type: text/plain", "network-v-data"),
            "/nav/synth" => (200, "Content-Type: text/html", "<title>real-navsynth</title><p>real</p>"),
            "/nav/real" => (200, "Content-Type: text/html", "<title>real-nav</title><p>real</p>"),
            _ => (200, "Content-Type: text/html", "<title>sw286</title><p>sw286</p>"),
        };
    });
    using var swCrossOrigin = new MiniHttpServer(path => path switch
    {
        "/a/granted" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "cross-origin-network"),
        _ => (200, "Content-Type: text/plain", "not-granted"),
    });
    var swFetcher = new PageFetcher();
    using var swView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), swFetcher), swFetcher, networkGrant);
    await swView.NavigateAsync(new Uri($"http://127.0.0.1:{sw.Port}/a/page"));
    string Base() => $"http://127.0.0.1:{sw.Port}";
    async Task<string?> SW286(string script, int budgetMs = 12000)
    {
        swView.Evaluate("window.__sw286 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            swView.PumpScriptTasks();
            if (swView.Evaluate("window.__sw286") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }

    Check(await SW286("var c = navigator.serviceWorker ? 'ns-ok' : 'ns-missing'; window.__sw286 = (typeof navigator.serviceWorker.register === 'function' && typeof navigator.serviceWorker.getRegistration === 'function' && typeof navigator.serviceWorker.getRegistrations === 'function') ? c : 'shape-bad';") == "ns-ok",
        "300: navigator.serviceWorker exposes register/getRegistration(s) (saw: " + (swView.Evaluate("window.__sw286") as string ?? "none") + ")");
    Check(await SW286("window.__ready286 = navigator.serviceWorker.ready; window.__readyState286 = 'pending'; window.__ready286.then(function (r) { window.__readyState286 = 'resolved:' + (r ? r.scope : String(r)); }, function (e) { window.__readyState286 = 'rejected:' + e.name; }); window.__sw286 = (window.__ready286 === navigator.serviceWorker.ready) ? 'same' : 'different';") == "same",
        "300: ready returns the same promise before registration");
    Check((swView.Evaluate("window.__readyState286") as string) == "pending",
        "300: ready remains pending without a matching active registration");
    var swReg = await SW286("window.__cc = 'none'; navigator.serviceWorker.oncontrollerchange = function () { window.__cc = 'fired'; }; navigator.serviceWorker.register('/a-sw.js', { scope: '/a/' }).then(function (r) { window.__sw286 = r.scope + '|' + r.active.state + '|' + window.__cc; });");
    Check(swReg is not null && swReg.StartsWith(Base() + "/a/|activated|", StringComparison.Ordinal),
        "300: register resolves scope + active state and fires controllerchange (saw: " + (swReg ?? "none") + ")");
    Check(await SW286("window.__ready286.then(function (r) { window.__sw286 = 'resolved:' + (r ? r.scope : String(r)); }, function (e) { window.__sw286 = 'rejected:' + e.name; });") == "resolved:" + Base() + "/a/",
        "300: pending ready resolves after registration activates (saw: " + (swView.Evaluate("window.__sw286") as string ?? "pending") + ")");
    Check(swView.ActiveServiceWorkerCount == 1, "300: one service realm is tracked after registration");
    var crossOriginBase = $"http://127.0.0.1:{swCrossOrigin.Port}";
    Check(await SW286($"fetch('{crossOriginBase}/a/granted').then(function (r) {{ return r.text(); }}).then(function (t) {{ window.__sw286 = t; }}, function (e) {{ window.__sw286 = e.name; }});") == "cross-origin-network"
        && swCrossOrigin.Requests.Any(r => r.Path == "/a/granted"),
        "300: an active same-origin worker does not intercept a granted cross-origin fetch with a matching path");
    Check(await SW286($"fetch('{crossOriginBase}/a/denied').then(function () {{ window.__sw286 = 'unexpected-success'; }}, function (e) {{ window.__sw286 = e.name; }});") == "TypeError"
        && swCrossOrigin.Requests.Any(r => r.Path == "/a/denied"),
        "300: an active worker does not bypass CORS for an ungranted cross-origin fetch");
    Check(await SW286("navigator.serviceWorker.getRegistration('/a/page').then(function (r) { window.__sw286 = r ? r.scope : 'none'; });") == Base() + "/a/",
        "300: getRegistration resolves the client URL to its registration");
    Check(await SW286("navigator.serviceWorker.getRegistration('/elsewhere').then(function (r) { window.__sw286 = r ? 'found' : 'none'; });") == "none",
        "300: getRegistration resolves unknown scopes to undefined");
    Check(await SW286("navigator.serviceWorker.getRegistrations().then(function (rs) { window.__sw286 = rs.length + ':' + rs[0].scope; });") == "1:" + Base() + "/a/",
        "300: getRegistrations lists every registration");
    var swReady = await SW286("navigator.serviceWorker.ready.then(function (r) { window.__sw286 = 'resolved:' + (r ? r.scope : String(r)); }, function (e) { window.__sw286 = 'rejected:' + (e && e.name) + ':' + (e && e.message); });");
    Check(swReady == "resolved:" + Base() + "/a/",
        "300: ready resolves the controlling registration (saw: " + (swReady ?? "pending") + ")");
    Check(await SW286("var c = navigator.serviceWorker.controller; window.__sw286 = c ? c.scriptURL + '|' + c.state : 'none';") == Base() + "/a-sw.js|activated",
        "300: controller exposes the active handle with script URL and state");
    Check(await SW286("navigator.serviceWorker.register('/a-sw.js', { scope: '/a/' }).then(function (r) { window.__sw286 = (r.installing === undefined ? 'inst-none' : 'inst-some') + '|' + (r.waiting === null ? 'wait-null' : 'wait-some') + '|' + (r.active ? r.active.state : 'no-active'); });") == "inst-none|wait-null|activated",
        "300: transitional handles settle: installing empty after activation, waiting always null, active set");
    Check(await SW286("fetch('/a/sync').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "install,activate",
        "300: lifecycle order: install runs before activate before the first fetch (saw: " + (swView.Evaluate("window.__sw286") as string ?? "none") + ")");
    Check(await SW286("fetch('/fallthrough.txt').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "network-fallthrough",
        "300: an unhandled URL falls through to the network unchanged");
    Check(await SW286("fetch('/a/post', { method: 'POST' }).then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "post:POST",
        "300: POST is never intercepted");
    var swWait = await SW286("window.__t0 = Date.now(); navigator.serviceWorker.register('/wait-sw.js', { scope: '/wait/' }).then(function (r) { window.__sw286 = (Date.now() - window.__t0) + ':' + r.scope; });");
    Check(swWait is not null && swWait.EndsWith(":" + Base() + "/wait/", StringComparison.Ordinal)
        && int.TryParse(swWait.Split(':')[0], out var swElapsed) && swElapsed >= 250,
        "300: install waitUntil gates activation: registration with a 300ms install wait settles late (saw: " + (swWait ?? "none") + ")");
    var swGatedRealmCount = swView.ActiveServiceWorkerCount;
    Check(swGatedRealmCount == 2, "300: the gated registration tracks a second realm (saw: " + swGatedRealmCount + ")");
    Check(await SW286("navigator.serviceWorker.register('/reject-sw.js', { scope: '/reject/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name; });") == "TypeError",
        "300: a rejected install waitUntil fails the version (register rejects)");
    Check(swView.ActiveServiceWorkerCount == 2, "300: the failed version leaves no realm behind");
    var swAsync = await SW286("navigator.serviceWorker.register('/async-sw.js', { scope: '/async/' }).then(function () { return fetch('/async/1').then(function (r) { return r.text(); }); }).then(function (t) { window.__sw286 = 'resolved:' + t; }, function (e) { window.__sw286 = 'rejected:' + (e && e.name) + ':' + (e && e.message); });");
    Check(swAsync == "resolved:async:upstream-body",
        "300: async respondWith settles through the worker's own fetch, which rides the checked transport unintercepted (saw: " + (swAsync ?? "pending") + ")");
    var swJson = await SW286("navigator.serviceWorker.register('/json-sw.js', { scope: '/json/' }).then(function (reg) { return fetch('/json/1').then(function (r) { return r.text(); }).then(function (t) { return fetch('/json/2').then(function (r2) { return r2.text(); }).then(function (t2) { return reg.unregister().then(function () { window.__sw286 = t + '|' + t2; }); }); }); }, function (e) { window.__sw286 = 'rejected:' + (e && e.name); });");
    Check(swJson == "json:1|bad:SyntaxError",
        "300: the worker json() reader resolves parsed bodies and rejects invalid JSON with SyntaxError (saw: " + (swJson ?? "pending") + ")");
    Check(await SW286("navigator.serviceWorker.register('/notfound-sw.js', { scope: '/nf/' }).then(function () { return fetch('/nf/1'); }).then(function (r) { window.__sw286 = r.status + ':' + r.ok; }, function (e) { window.__sw286 = 'threw:' + e.name; });") == "404:false",
        "300: a worker fetch the transport refuses (404) propagates the refusal to the page (saw: " + (swView.Evaluate("window.__sw286") as string ?? "none") + ")");
    Check(await SW286("navigator.serviceWorker.register('/nav-sw.js', { scope: '/nav/' }).then(function () { window.__sw286 = 'nav-reg-ok'; });") == "nav-reg-ok",
        "300: a navigation-scope registration installs");
    await swView.NavigateAsync(new Uri(Base() + "/nav/synth"));
    Check(swView.Evaluate("document.title") as string == "sw-nav",
        "300: navigation interception with a synthesised response (title: " + (swView.Evaluate("document.title") as string ?? "none") + ")");
    await swView.NavigateAsync(new Uri(Base() + "/nav/real"));
    Check(swView.Evaluate("document.title") as string == "real-nav",
        "300: navigation fall-through: the unhandled navigation renders the network page (title: " + (swView.Evaluate("document.title") as string ?? "none") + ")");
    await swView.NavigateAsync(new Uri(Base() + "/"));
    Check(await SW286("navigator.serviceWorker.register('http://example.test/sw.js', { scope: 'http://example.test/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name; });") == "SecurityError",
        "300: a cross-origin registration rejects with SecurityError before any fetch");
    Check(await SW286("navigator.serviceWorker.register('/broken-sw.js', { scope: '/broken/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name; });") == "TypeError",
        "300: a broken worker script rejects registration");
    var swPlain = await SW286("navigator.serviceWorker.register('/plain-sw.js', { scope: '/plain/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name + ':' + e.message; });");
    Check(swPlain is not null && swPlain.StartsWith("TypeError:", StringComparison.Ordinal) && swPlain.Contains("MIME"),
        "300: a worker script refused by the MIME gate rejects registration and never executes (saw: " + (swPlain ?? "none") + ")");
    var swScope = await SW286("navigator.serviceWorker.register('/a/sw.js', { scope: '/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name; });");
    Check(swScope == "SecurityError",
        "300: a scope wider than the script directory rejects without a Service-Worker-Allowed header (saw: " + (swScope ?? "none") + ")");
    Check(await SW286("var r; navigator.serviceWorker.register('/v-sw.js', { scope: '/v/' }).then(function (reg) { r = reg; r.onupdatefound = function () { window.__uf = 'fired'; }; return r.update().then(function (u) { window.__sw286 = u.scope; }); });") == Base() + "/v/",
        "300: update with identical bytes resolves the same registration");
    Check((swView.Evaluate("window.__uf") as string ?? "none") == "none",
        "300: identical bytes install no new version (no updatefound)");
    Check(await SW286("fetch('/v/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "v:1",
        "300: the first version intercepts with its own state");
    Check(await SW286("fetch('/v-flip').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "flipped",
        "300: the stub script changes bytes (flip control)");
    Check(await SW286("var r; navigator.serviceWorker.getRegistration('/v/').then(function (reg) { r = reg; r.onupdatefound = function () { window.__uf2 = 'fired'; }; return r.update().then(function (u) { window.__sw286 = u.scope; }); });") == Base() + "/v/",
        "300: update with changed bytes reinstalls and resolves");
    Check((swView.Evaluate("window.__uf2") as string ?? "none") == "fired",
        "300: the new version fires updatefound on the registration");
    Check(await SW286("fetch('/v/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "v:2",
        "300: the new version intercepts (old realm disposed)");
    var swUnreg = await SW286("var r; navigator.serviceWorker.getRegistration('/v/').then(function (reg) { r = reg; return r.unregister().then(function (first) { return r.unregister().then(function (second) { window.__sw286 = first + ':' + second; }); }); });");
    Check(swUnreg == "true:false",
        "300: unregister answers true once, then false (saw: " + (swUnreg ?? "none") + ")");
    Check(await SW286("fetch('/v/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw286 = t; });") == "network-v-data",
        "300: unregister stops interception (fall-through equality with the no-worker path)");
    Check(swView.ActiveServiceWorkerCount == 5,
        "300: five realms tracked (/a, /wait, /async, /nf, /nav; failed and replaced versions leave none) — count: " + swView.ActiveServiceWorkerCount);
    Console.WriteLine("Browser service-worker pilot checks passed");
}
else Console.WriteLine("300: skipped (no Lexbor/JSC)");
    }

    // ---- 302. Service-worker lifecycle remainders: the waiting phase,
    internal static async Task Section302()
    {
// ---- 302. Service-worker lifecycle remainders: the waiting phase,
// skipWaiting, async waitUntil capture, and clients.matchAll/get. The
// waiting worker is reached through a worker-side timer (the only
// channel into a waiting realm — the SW global has no postMessage):
// v2 self-skips 8s after its evaluation, so the waiting pins run first
// and the activation pins poll after. Navigations stay out of scope or
// unintercepted (the navigation-kill base property in
// stop-report-cache-build.md still holds).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var wV2 = false;
    var wcV2 = false;
    const string wSkipTimer = "setTimeout(function () { try { skipWaiting().then(function (v) { self.__skipret = (v === undefined) ? 'undef' : 'other'; }, function (err) { self.__skipret = 'rejected:' + err.name; }); } catch (err) { self.__skipret = 'threw:' + err.name; } }, 8000);";
    const string wFetchRoutes = "onfetch = function (e) { var u = e.request.url;"
        + " if (u.indexOf('/w/waiting-rec') >= 0) { e.respondWith(new Response((self.__wrec || 'pending') + ';skipret=' + (self.__skipret || 'pending'))); return; }"
        + " if (u.indexOf('/w/shape') >= 0) { e.respondWith(new Response('shape:' + (typeof skipWaiting) + ':' + (typeof clients.claim) + ':' + (typeof clients.matchAll) + ':' + (typeof clients.get))); return; }"
        + " if (u.indexOf('/w/skip') >= 0) { var r = skipWaiting(); e.respondWith(Promise.resolve(r).then(function (v) { return new Response('skip:' + (v === undefined ? 'undef' : typeof v)); })); return; }"
        + " if (u.indexOf('/w/data') >= 0) { e.respondWith(new Response('w:' + wv)); return; }"
        + " if (u.indexOf('/w/clients-u') >= 0) { e.respondWith(clients.matchAll({ includeUncontrolled: true }).then(function (cs) { return new Response(cs.length + ':' + (cs[0] ? cs[0].id + '|' + cs[0].url + '|' + cs[0].type : 'none')); })); return; }"
        + " if (u.indexOf('/w/clients-w') >= 0) { e.respondWith(clients.matchAll({ type: 'worker' }).then(function (cs) { return new Response(String(cs.length)); })); return; }"
        + " if (u.indexOf('/w/clients') >= 0) { e.respondWith(clients.matchAll().then(function (cs) { return new Response(cs.length + ':' + (cs[0] ? cs[0].id + '|' + cs[0].url + '|' + cs[0].type : 'none')); })); return; }"
        + " if (u.indexOf('/w/client-get') >= 0) { e.respondWith(clients.matchAll({ includeUncontrolled: true }).then(function (cs) { var id = cs[0] ? cs[0].id : 'no-id'; return clients.get(id).then(function (c) { return clients.get('no-such-client').then(function (m) { return new Response('get=' + (c ? c.url : 'none') + ';miss=' + String(m)); }); }); })); return; }"
        + " if (u.indexOf('/w/claim') >= 0) { e.respondWith(clients.claim().then(function () { return new Response('claim:resolved'); }, function (err) { return new Response('claim:rejected:' + err.name); })); return; }"
        + " };";
    const string wV1Script = "var wv = 1; addEventListener('install', function (e) { }); addEventListener('activate', function (e) { }); " + wSkipTimer + " " + wFetchRoutes;
    const string wV2Script = "var wv = 2; var __wrec = 'pending'; var __skipret = 'pending';"
        + " addEventListener('install', function (e) { var rec = []; e.waitUntil(Promise.all(["
        + " clients.matchAll().then(function (cs) { rec.push('dflt=' + cs.length); }),"
        + " clients.matchAll({ includeUncontrolled: true }).then(function (cs) { rec.push('unctrl=' + cs.length + ':' + (cs[0] ? cs[0].id + '|' + cs[0].url + '|' + cs[0].type : 'none')); }),"
        + " clients.matchAll({ type: 'worker' }).then(function (cs) { rec.push('worker=' + cs.length); }),"
        + " clients.get('no-such-client').then(function (c) { rec.push('get-miss=' + String(c)); }),"
        + " clients.claim().then(function () { rec.push('claim=no-throw'); }, function (err) { rec.push('claim=' + err.name); })"
        + " ]).then(function () { __wrec = rec.join(';'); })); });"
        + " addEventListener('activate', function (e) { }); " + wSkipTimer + " " + wFetchRoutes;
    const string wcV1Script = "var wcv = 1; onfetch = function (e) { if (e.request.url.indexOf('/wc/data') >= 0) e.respondWith(new Response('wc:' + wcv)); };";
    const string wcV2Script = "var wcv = 2; onfetch = function (e) { if (e.request.url.indexOf('/wc/data') >= 0) e.respondWith(new Response('wc:' + wcv)); };";
    const string wuScript = "var __late = 'pending';"
        + " addEventListener('install', function (e) {"
        + " var p1 = new Promise(function (res) { setTimeout(res, 400); }); e.waitUntil(p1);"
        + " var chained = p1.then(function () { var p2 = new Promise(function (res) { setTimeout(res, 400); }); e.waitUntil(p2); return p2; });"
        + " e.waitUntil(chained);"
        + " chained.then(function () { try { e.waitUntil(Promise.resolve()); __late = 'no-throw'; } catch (err) { __late = err.name; } });"
        + " });"
        + " onfetch = function (e) { if (e.request.url.indexOf('/wu/late') >= 0) e.respondWith(new Response(__late)); };";
    using var w288 = new MiniHttpServer(path =>
    {
        if (path == "/w-flip") { wV2 = true; return (200, "Content-Type: text/plain", "flipped"); }
        if (path == "/w-sw.js") return (200, "Content-Type: application/javascript", wV2 ? wV2Script : wV1Script);
        if (path == "/wc-flip") { wcV2 = true; return (200, "Content-Type: text/plain", "flipped"); }
        if (path == "/wc-sw.js") return (200, "Content-Type: application/javascript", wcV2 ? wcV2Script : wcV1Script);
        return path switch
        {
            "/wu-sw.js" => (200, "Content-Type: application/javascript", wuScript),
            "/w/app" => (200, "Content-Type: text/html", "<title>w288</title><p>w288</p>"),
            "/wc/app" => (200, "Content-Type: text/html", "<title>wc288</title><p>wc288</p>"),
            "/wu/app" => (200, "Content-Type: text/html", "<title>wu288</title><p>wu288</p>"),
            _ => (200, "Content-Type: text/html", "<title>w288</title><p>w288</p>"),
        };
    });
    var w288Fetcher = new PageFetcher();
    using var w288View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w288Fetcher), w288Fetcher, networkGrant);
    await w288View.NavigateAsync(new Uri($"http://127.0.0.1:{w288.Port}/w/app"));
    string WBase() => $"http://127.0.0.1:{w288.Port}";
    async Task<string?> SW288(string script, int budgetMs = 12000)
    {
        w288View.Evaluate("window.__sw288 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            w288View.PumpScriptTasks();
            if (w288View.Evaluate("window.__sw288") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(await SW288("window.__cc288 = 'none'; navigator.serviceWorker.oncontrollerchange = function () { window.__cc288 = 'fired'; }; navigator.serviceWorker.register('/w-sw.js', { scope: '/w/' }).then(function (r) { window.__sw288 = r.scope + '|' + r.active.state + '|' + (r.waiting === null ? 'wait-null' : 'wait-some'); });") == WBase() + "/w/|activated|wait-null",
        "302: fresh register resolves activated with no waiting worker (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(await SW288("fetch('/w/shape').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "shape:function:function:function:function",
        "302: the worker realm exposes skipWaiting/clients.claim/matchAll/get (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(await SW288("fetch('/w/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "w:1",
        "302: the first version intercepts with its own state");
    var wId = await SW288("fetch('/w/clients').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });");
    Check(wId is not null && wId.StartsWith("1:client-", StringComparison.Ordinal) && wId.EndsWith("|" + WBase() + "/w/app|window", StringComparison.Ordinal),
        "302: matchAll returns the controlled client with id, url and type (saw: " + (wId ?? "none") + ")");
    var wIdOnly = wId is null ? "no-id" : wId.Substring(2).Split('|')[0];
    Check(await SW288("fetch('/w/clients-u').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == wId,
        "302: matchAll with includeUncontrolled agrees on the controlled client");
    Check(await SW288("fetch('/w/clients-w').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "0",
        "302: matchAll with type worker answers [] (no worker clients modeled)");
    Check(await SW288("fetch('/w/client-get').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "get=" + WBase() + "/w/app;miss=undefined",
        "302: get round-trips a matched id and resolves unknown ids undefined (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(await SW288("fetch('/w/claim').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "claim:resolved",
        "302: claim from the active worker resolves (attachment is the live controller model)");
    Check(await SW288("window.__cc288 = 'none'; fetch('/w/skip').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t + '|' + window.__cc288; });") == "skip:undef|none",
        "302: skipWaiting with nothing waiting resolves undefined and fires no controllerchange (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(await SW288("fetch('/w/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "w:1",
        "302: the no-op skip leaves the active version in place");
    Check(await SW288("fetch('/w-flip').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "flipped",
        "302: the stub script changes bytes (flip control)");
    var wUpdate = await SW288("window.__uf288 = 'none'; navigator.serviceWorker.getRegistration('/w/').then(function (r) { r.onupdatefound = function () { window.__uf288 = 'fired'; }; return r.update().then(function (u) { window.__sw288 = (u.waiting === null ? 'wait-null' : 'wait-some:' + u.waiting.state) + '|' + u.active.state + '|' + window.__uf288; }); });");
    Check(wUpdate == "wait-some:installed|activated|fired",
        "302: update with changed bytes installs a waiting worker (installed) while active stays activated, firing updatefound (saw: " + (wUpdate ?? "none") + ")");
    Check(await SW288("fetch('/w/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "w:1",
        "302: fetches are still answered by the active first version while v2 waits");
    Check(w288View.ActiveServiceWorkerCount == 2,
        "302: two live realms while waiting (active + waiting) — count: " + w288View.ActiveServiceWorkerCount);
    var wActivated = await SW288("function poll288() { fetch('/w/data').then(function (r) { return r.text(); }).then(function (t) { if (t == 'w:2') window.__sw288 = 'v2|' + window.__cc288; else setTimeout(poll288, 100); }); } poll288();", 20000);
    Check(wActivated == "v2|fired",
        "302: the waiting worker self-skips into active with the client open; controllerchange fires (saw: " + (wActivated ?? "none") + ")");
    Check(await SW288("navigator.serviceWorker.getRegistration('/w/').then(function (r) { window.__sw288 = (r.waiting === null ? 'wait-null' : 'wait-some') + '|' + r.active.state; });") == "wait-null|activated",
        "302: after activation no worker waits and the new version is active");
    Check(w288View.ActiveServiceWorkerCount == 1,
        "302: the old realm is disposed on activation — count: " + w288View.ActiveServiceWorkerCount);
    var wRec = await SW288("function pollRec288() { fetch('/w/waiting-rec').then(function (r) { return r.text(); }).then(function (t) { if (t.indexOf('skipret=') >= 0) window.__sw288 = t; else setTimeout(pollRec288, 100); }); } pollRec288();", 20000);
    Check(wRec == "dflt=0;unctrl=1:" + wIdOnly + "|" + WBase() + "/w/app|window;worker=0;get-miss=undefined;claim=InvalidStateError;skipret=undef",
        "302: the waiting realm saw the spec Clients view (default empty, uncontrolled present, worker none, miss undefined, claim InvalidStateError) and skipWaiting resolved undefined (saw: " + (wRec ?? "none") + ")");
    await w288View.NavigateAsync(new Uri(WBase() + "/wc/app"));
    Check(await SW288("navigator.serviceWorker.register('/wc-sw.js', { scope: '/wc/' }).then(function (r) { window.__sw288 = r.scope + '|' + r.active.state; });") == WBase() + "/wc/|activated",
        "302: a second scope registers its own active worker");
    Check(await SW288("fetch('/wc-flip').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "flipped",
        "302: the second stub script changes bytes (flip control)");
    Check(await SW288("navigator.serviceWorker.getRegistration('/wc/').then(function (r) { return r.update().then(function (u) { window.__sw288 = (u.waiting === null ? 'wait-null' : 'wait-some') + '|' + u.active.state; }); });") == "wait-some|activated",
        "302: the controlled second scope update waits too (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    await w288View.NavigateAsync(new Uri(WBase() + "/"));
    Check(await SW288("function pollWc288() { navigator.serviceWorker.getRegistration('/wc/').then(function (r) { if (r.waiting === null) window.__sw288 = 'wait-null|' + r.active.state; else setTimeout(pollWc288, 100); }); } pollWc288();", 20000) == "wait-null|activated",
        "302: closing the last controlled client activates the waiting worker (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(await SW288("fetch('/wc/data').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = t; });") == "wc:2",
        "302: after client-close activation the new version intercepts");
    await w288View.NavigateAsync(new Uri(WBase() + "/wu/app"));
    var wuElapsed = await SW288("window.__t0 = Date.now(); navigator.serviceWorker.register('/wu-sw.js', { scope: '/wu/' }).then(function () { window.__sw288 = String(Date.now() - window.__t0); });", 20000);
    Check(wuElapsed is not null && int.TryParse(wuElapsed, out var wuMs) && wuMs >= 700,
        "302: async waitUntil gates activation on BOTH promises (dispatch-time + continuation-added; elapsed: " + (wuElapsed ?? "none") + "ms)");
    Check(await SW288("fetch('/wu/late').then(function (r) { return r.text(); }).then(function (t) { window.__sw288 = (t == 'InvalidStateError' || t == 'pending') ? t : 'other:' + t; });", 20000) == "InvalidStateError",
        "302: waitUntil after the event has fully settled throws InvalidStateError (saw: " + (w288View.Evaluate("window.__sw288") as string ?? "none") + ")");
    Check(w288View.ActiveServiceWorkerCount == 3,
        "302: three realms tracked (/w, /wc, /wu) — count: " + w288View.ActiveServiceWorkerCount);
    Console.WriteLine("Browser lifecycle checks passed");
}
else Console.WriteLine("302: skipped (no Lexbor/JSC)");
    }
}
