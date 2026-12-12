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

    // ---- 301. Cache Storage: realm Cache/CacheStorage (window + service
    internal static async Task Section301()
    {
// ---- 301. Cache Storage: realm Cache/CacheStorage (window + service
// worker) over a host origin-scoped in-memory store, with the spec's
// match semantics (ignoreSearch/ignoreMethod/ignoreVary, Vary rules)
// and add/addAll riding the checked transport. Page-direct pins drive
// window caches; worker-mediated pins synthesise through a fetch handler
// (the SW global has no postMessage); the shared-map and end-to-end pins
// prove one name-to-cache map across realms that outlives the realm.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var c287V2 = false;
    const string c287SwV1 = "var c287v = 1; addEventListener('install', function (e) { e.waitUntil(caches.open('install-cache').then(function (c) { return c.put('/c/data', new Response('<title>cached</title><p>cached-body</p>', { headers: { 'content-type': 'text/html' } })); })); }); onfetch = function (e) { if (e.request.url.indexOf('/c/double') >= 0) { e.respondWith(caches.match('/c/data').then(function (r) { return r.text().then(function (t1) { return caches.match('/c/data').then(function (r2) { return r2.text().then(function (t2) { return new Response(t1 + '|' + t2); }); }); }); })); } else { caches.match(e.request).then(function (r) { if (r) e.respondWith(r); }); } };";
    const string c287SwV2 = "var c287v = 2; /* byte-changed update: no install work, cache must persist */ onfetch = function (e) { if (e.request.url.indexOf('/c/double') >= 0) { e.respondWith(caches.match('/c/data').then(function (r) { return r.text().then(function (t1) { return caches.match('/c/data').then(function (r2) { return r2.text().then(function (t2) { return new Response(t1 + '|' + t2); }); }); }); })); } else { caches.match(e.request).then(function (r) { if (r) e.respondWith(r); }); } };";
    using var c287 = new MiniHttpServer(path =>
    {
        if (path == "/c-sw.js") return (200, "Content-Type: application/javascript", c287V2 ? c287SwV2 : c287SwV1);
        return path switch
        {
            "/shape-sw.js" => (200, "Content-Type: application/javascript",
                "var shapeCache = null; caches.open('shape-cache').then(function (c) { shapeCache = c; }); onfetch = function (e) { var f = ['open','has','delete','keys','match'].map(function (k) { return typeof caches[k]; }).join(','); e.respondWith(new Response(f + '|' + (typeof Cache !== 'undefined') + '|' + (typeof CacheStorage !== 'undefined') + '|' + (shapeCache instanceof Cache) + '|' + (caches instanceof CacheStorage))); };"),
            "/c/upstream.txt" => (200, "Content-Type: text/plain", "upstream-body"),
            "/c/404" => (404, "Content-Type: text/plain", "nope"),
            "/c/star" => (200, "Content-Type: text/plain\r\nVary: *", "star-body"),
            "/c/206" => (206, "Content-Type: text/plain", "partial"),
            "/c/vary.txt" => (200, "Content-Type: text/plain", "vary-body"),
            "/c/data" => (200, "Content-Type: text/plain", "network-data"),
            "/c/other" => (200, "Content-Type: text/html", "<title>other</title><p>other</p>"),
            "/o/other" => (200, "Content-Type: text/html", "<title>other</title><p>other</p>"),
            "/c/app" => (200, "Content-Type: text/html", "<title>c287</title><p>c287</p>"),
            _ => (200, "Content-Type: text/plain", "default-body"),
        };
    });
    var c287Fetcher = new PageFetcher();
    using var c287View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), c287Fetcher), c287Fetcher, networkGrant);
    await c287View.NavigateAsync(new Uri($"http://127.0.0.1:{c287.Port}/c/app"));
    string CBase() => $"http://127.0.0.1:{c287.Port}";
    async Task<string?> C287(string script, int budgetMs = 15000)
    {
        c287View.Evaluate("window.__c287 = 'pending';" + script);
        for (int i = 0; i < budgetMs / 25; i++)
        {
            c287View.PumpScriptTasks();
            if (c287View.Evaluate("window.__c287") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(await C287("var f = ['open','has','delete','keys','match'].map(function (k) { return typeof caches[k]; }).join(','); window.__c287 = (typeof caches !== 'undefined' ? f : 'no-caches');") == "function,function,function,function,function",
        "301: window caches exposes open/has/delete/keys/match (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('ctor-probe').then(function (c) { window.__c287 = (typeof Cache !== 'undefined') + '|' + (typeof CacheStorage !== 'undefined') + '|' + (c instanceof Cache) + '|' + (caches instanceof CacheStorage); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "true|true|true|true",
        "301: Cache and CacheStorage constructors are present — open mints Cache instances and caches is the Storage instance, like the tree's Request/Response constructors (ctor objects report typeof object on this build, Checks section 83; saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("try { new Cache(); window.__c287 = 'no-throw'; } catch (e) { window.__c287 = e.name; }") == "TypeError",
        "301: direct Cache construction throws TypeError");
    Check(await C287("try { new CacheStorage(); window.__c287 = 'no-throw'; } catch (e) { window.__c287 = e.name; }") == "TypeError",
        "301: direct CacheStorage construction throws TypeError");
    Check(await C287("navigator.serviceWorker.register('/shape-sw.js', { scope: '/shape/' }).then(function () { window.__c287 = 'reg-ok'; }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "reg-ok",
        "301: the shape-probe worker registers (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("fetch('/shape/probe').then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "function,function,function,function,function|true|true|true|true",
        "301: SW-global caches exposes the same five functions with present Cache/CacheStorage constructors and instanceof wrappers (synthesised through the fetch handler; saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('ord-a').then(function () { return caches.open('ord-b'); }).then(function () { return caches.keys(); }).then(function (k) { window.__c287 = k.slice(-2).join(','); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "ord-a,ord-b",
        "301: storage keys list in creation order (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.has('ord-a').then(function (h) { window.__c287 = h ? 'has-true' : 'has-false'; }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "has-true",
        "301: has answers true for a known cache");
    Check(await C287("caches.has('ord-nope').then(function (h) { window.__c287 = h ? 'has-true' : 'has-false'; }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "has-false",
        "301: has answers false for an unknown cache");
    Check(await C287("var c4x, c4y; caches.open('shared-4').then(function (c) { c4x = c; return caches.open('shared-4'); }).then(function (c) { c4y = c; return c4x.put('/c/s4', new Response('shared-body')); }).then(function () { return c4y.match('/c/s4'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "shared-body",
        "301: open is idempotent — two wrappers share one list (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("navigator.serviceWorker.register('/c-sw.js', { scope: '/c/' }).then(function () { window.__c287 = 'reg-ok'; }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "reg-ok",
        "301: the cache worker registers (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.match('/c/data').then(function (r) { return r ? r.text() : 'none'; }).then(function (t) { window.__c287 = (t.indexOf('cached-body') >= 0) ? 'shared-ok' : t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "shared-ok",
        "301: the worker's install-time put is readable from window caches — one name-to-cache map across realms (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var rc; caches.open('rt-6').then(function (c) { rc = c; return c.put('/c/rt', new Response('rt-body')); }).then(function () { return rc.match('/c/rt'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "rt-body",
        "301: put + match round trip by string URL (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var rc; caches.open('rt-6').then(function (c) { rc = c; return c.put(new Request('/c/rt2'), new Response('rt2-body')); }).then(function () { return rc.match(new Request('/c/rt2')); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "rt2-body",
        "301: put + match round trip by Request (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('rt-6').then(function (c) { return c.match('/c/missing'); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: match misses resolve undefined");
    Check(await C287("var mc; caches.open('m-7').then(function (c) { mc = c; return c.put('/c/m1', new Response('one')); }).then(function () { return mc.put('/c/m2', new Response('two')); }).then(function () { return mc.put('/c/m3', new Response('three')); }).then(function () { return mc.matchAll(); }).then(function (rs) { var out = []; var p = Promise.resolve(); rs.forEach(function (r) { p = p.then(function () { return r.text().then(function (t) { out.push(t); }); }); }); return p.then(function () { window.__c287 = out.join('|'); }); }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "one|two|three",
        "301: matchAll without a request returns every response in insertion order (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('m-7').then(function (c) { return c.matchAll('/c/m2'); }).then(function (rs) { window.__c287 = String(rs.length); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "1",
        "301: matchAll with a request filters to hits");
    Check(await C287("var sc; caches.open('s-8').then(function (c) { sc = c; return c.put('/c/item', new Response('item-body')); }).then(function () { return sc.match('/c/item?x=1'); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: match without ignoreSearch misses on a query difference");
    Check(await C287("caches.open('s-8').then(function (c) { return c.match('/c/item?x=1', { ignoreSearch: true }); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "item-body",
        "301: match with ignoreSearch hits across the query (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var sc; caches.open('m-9').then(function (c) { sc = c; return c.put('/c/m9', new Response('m9-body')); }).then(function () { return sc.put(new Request('/c/m9post', { method: 'POST' }), new Response('x')); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with a non-GET request rejects TypeError");
    Check(await C287("caches.open('m-9').then(function (c) { return c.match(new Request('/c/m9', { method: 'POST' })); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: a POST-constructed query matches nothing without ignoreMethod");
    Check(await C287("caches.open('m-9').then(function (c) { return c.match(new Request('/c/m9', { method: 'POST' }), { ignoreMethod: true }); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "m9-body",
        "301: the same POST query hits with ignoreMethod (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var dc; caches.open('m-9').then(function (c) { dc = c; return c.delete(new Request('/c/m9', { method: 'POST' })); }).then(function (d) { window.__c287 = String(d); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "false",
        "301: delete with a POST query answers false without ignoreMethod");
    Check(await C287("caches.open('m-9').then(function (c) { return c.delete(new Request('/c/m9', { method: 'POST' }), { ignoreMethod: true }); }).then(function (d) { window.__c287 = String(d); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "true",
        "301: delete with a POST query answers true with ignoreMethod");
    Check(await C287("var vc; caches.open('v-10').then(function (c) { vc = c; return c.put(new Request('/c/vary', { headers: { 'Accept-Language': 'en' } }), new Response('vary-body', { headers: { 'Vary': 'Accept-Language' } })); }).then(function () { return vc.match(new Request('/c/vary', { headers: { 'Accept-Language': 'en' } })); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "vary-body",
        "301: Vary named-field hit — same header value matches (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('v-10').then(function (c) { return c.match(new Request('/c/vary', { headers: { 'Accept-Language': 'fr' } })); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: Vary named-field mismatch — a different header value misses");
    Check(await C287("caches.open('v-10').then(function (c) { return c.match(new Request('/c/vary', { headers: { 'Accept-Language': 'fr' } }), { ignoreVary: true }); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "vary-body",
        "301: the Vary mismatch hits with ignoreVary (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var sc; caches.open('s-11').then(function (c) { sc = c; return sc.put('/c/s11', new Response('x', { headers: { 'Vary': '*' } })); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with Vary:* rejects TypeError");
    Check(await C287("caches.open('s-11').then(function (c) { return c.put('/c/s11b', new Response('x', { headers: { 'Vary': 'Accept-Language, *' } })); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with a multi-value Vary containing * rejects TypeError");
    Check(await C287("var ac; caches.open('a-12').then(function (c) { ac = c; return c.add('/c/upstream.txt'); }).then(function () { return ac.match('/c/upstream.txt'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "upstream-body",
        "301: add fetches through the transport and stores the bytes (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(c287.Requests.Any(r => r.Path == "/c/upstream.txt" && r.Method == "GET"),
        "301: the add above rode the checked transport (a GET for /c/upstream.txt reached the stub)");
    Check(await C287("caches.open('a-12').then(function (c) { return c.add('/c/404'); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: add of a 404 URL rejects TypeError (transport supremacy — the refusal is not cached)");
    var c287UpstreamBefore = c287.Requests.Count(r => r.Path == "/c/upstream.txt");
    Check(await C287("caches.open('a-12').then(function (c) { return c.add(new Request('/c/upstream.txt', { method: 'POST' })); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: add with a non-GET Request rejects TypeError");
    Check(c287.Requests.Count(r => r.Path == "/c/upstream.txt") == c287UpstreamBefore,
        "301: the refused add above attempted no fetch (stub count unchanged)");
    Check(await C287("var tc; caches.open('t-13').then(function (c) { tc = c; return c.addAll(['/c/upstream.txt', '/c/404']); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: addAll with one good and one 404 URL rejects");
    Check(await C287("caches.open('t-13').then(function (c) { return c.match('/c/upstream.txt'); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: addAll atomicity — the good URL was stored nowhere");
    Check(await C287("caches.open('t-14').then(function (c) { return c.addAll(['/c/upstream.txt', '/c/star']); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: addAll with a Vary:* response rejects");
    Check(await C287("caches.open('t-14').then(function (c) { return c.match('/c/upstream.txt'); }).then(function (r) { window.__c287 = String(r); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "undefined",
        "301: the Vary:* addAll stored nothing");
    Check(await C287("caches.open('t-14').then(function (c) { return c.addAll(['/c/206']); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: addAll with a 206 response rejects");
    Check(await C287("var pc; caches.open('p-16').then(function (c) { pc = c; return pc.put(new Request('/c/p16', { method: 'POST' }), new Response('x')); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with a POST Request rejects TypeError");
    Check(await C287("caches.open('p-16').then(function (c) { return c.put('ftp://example.test/x', new Response('x')); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with a non-http(s) URL rejects TypeError");
    Check(await C287("caches.open('p-16').then(function (c) { return c.add('data:text/plain,hi'); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: add with a data: URL rejects TypeError");
    Check(await C287("caches.open('p-16').then(function (c) { return c.put('/c/p16', new Response('x', { status: 206 })); }).then(function () { window.__c287 = 'no-throw'; }, function (e) { window.__c287 = e.name; });") == "TypeError",
        "301: put with a 206 Response rejects TypeError at the cache layer (the subset constructor accepts 206; the cache does not)");
    Check(await C287("var ec; caches.open('e-17').then(function (c) { ec = c; return c.put('/c/e17', new Response('e')); }).then(function () { return ec.delete('/c/e17'); }).then(function (d) { window.__c287 = String(d); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "true",
        "301: delete answers true for a stored entry");
    Check(await C287("caches.open('e-17').then(function (c) { return c.delete('/c/e17'); }).then(function (d) { window.__c287 = String(d); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "false",
        "301: delete answers false on repeat");
    Check(await C287("caches.delete('zz-unknown-17').then(function (d) { window.__c287 = String(d); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "false",
        "301: CacheStorage.delete answers false for an unknown name");
    Check(await C287("caches.open('gone-17').then(function () { return caches.delete('gone-17'); }).then(function (d) { return caches.has('gone-17').then(function (h) { window.__c287 = String(d) + ':' + String(h); }); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "true:false",
        "301: CacheStorage.delete answers true for a known name and has is false after");
    Check(await C287("var fc; caches.open('f-18').then(function (c) { fc = c; return c.put('/c/f18', new Response('fresh-bytes')); }).then(function () { return fc.match('/c/f18'); }).then(function (r) { return r.text().then(function (t1) { return fc.match('/c/f18').then(function (r2) { return r2.text().then(function (t2) { window.__c287 = t1 + '|' + t2; }); }); }); }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "fresh-bytes|fresh-bytes",
        "301: fresh-Response-on-match — consuming one match body leaves the next match whole (page-direct; saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    const string c287CachedHtml = "<title>cached</title><p>cached-body</p>";
    Check(await C287("fetch('/c/double').then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == c287CachedHtml + "|" + c287CachedHtml,
        "301: fresh-Response-on-match through the worker realm — the handler consumes one match and serves the next (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var kc; caches.open('k-19').then(function (c) { kc = c; return c.put('/c/k1', new Response('a')); }).then(function () { return kc.put('/c/k2?a=1', new Response('b')); }).then(function () { return kc.put(new Request('/c/k3', { method: 'POST' }).url, new Response('c')); }).then(function () { return kc.keys(); }).then(function (rs) { window.__c287 = rs.map(function (r) { return r.url; }).join(','); }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == CBase() + "/c/k1," + CBase() + "/c/k2?a=1," + CBase() + "/c/k3",
        "301: keys returns request snapshots in insertion order (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('k-19').then(function (c) { return c.keys('/c/k2?a=1'); }).then(function (rs) { window.__c287 = String(rs.length); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "1",
        "301: keys with a request filters to exact hits");
    Check(await C287("caches.open('k-19').then(function (c) { return c.keys('/c/k2', { ignoreSearch: true }); }).then(function (rs) { window.__c287 = String(rs.length); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "1",
        "301: keys with a query-only difference filters to hits under ignoreSearch");
    Check(await C287("caches.open('k-19').then(function (c) { return c.keys(new Request('/c/k1', { method: 'POST' })); }).then(function (rs) { window.__c287 = String(rs.length); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "0",
        "301: keys with a non-GET query answers []");
    Check(await C287("caches.open('k-19').then(function (c) { return c.keys(new Request('/c/k1', { method: 'POST' }), { ignoreMethod: true }); }).then(function (rs) { window.__c287 = String(rs.length); }, function (e) { window.__c287 = 'rejected:' + e.name; });") == "1",
        "301: keys with a non-GET query and ignoreMethod answers the URL hit");
    Check(await C287("var xa, xb; caches.open('x-a').then(function (c) { xa = c; return caches.open('x-b'); }).then(function (c) { xb = c; return xa.put('/c/x', new Response('A-body')); }).then(function () { return xb.put('/c/x', new Response('B-body')); }).then(function () { return caches.match('/c/x'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "A-body",
        "301: cross-cache match honours creation order — the first cache wins (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.open('cn-2').then(function (c) { return c.put('/c/x', new Response('CN2-body')); }).then(function () { return caches.match('/c/x', { cacheName: 'cn-2' }); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "CN2-body",
        "301: CacheStorage.match with cacheName targets that cache (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("caches.delete('x-a').then(function () { return caches.match('/c/x'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "B-body",
        "301: after deleting the first cache the next cache answers (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    Check(await C287("var dw; caches.open('det-22').then(function (c) { dw = c; return c.put('/c/dw', new Response('detached')); }).then(function () { return caches.delete('det-22'); }).then(function () { return dw.match('/c/dw'); }).then(function (r) { return r.text(); }).then(function (t) { window.__c287 = t; }, function (e) { window.__c287 = 'rejected:' + (e && e.name); });") == "detached",
        "301: detached wrappers keep working after CacheStorage.delete (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    await c287View.NavigateAsync(new Uri(CBase() + "/c/data"));
    Check(c287View.Evaluate("document.title") as string == "cached",
        "301: end-to-end — install-time cache entry serves the navigation (title: " + (c287View.Evaluate("document.title") as string ?? "none") + ")");
    await c287View.NavigateAsync(new Uri(CBase() + "/o/other"));
    Check(c287View.Evaluate("document.title") as string == "other",
        "301: end-to-end — an uncached navigation falls through to the network (title: " + (c287View.Evaluate("document.title") as string ?? "none") + ")");
    await c287View.NavigateAsync(new Uri(CBase() + "/c/other"));
    Check(c287View.Evaluate("document.title") as string == "other",
        "301: end-to-end — an uncached in-scope navigation falls through the silent handler to the network (title: " + (c287View.Evaluate("document.title") as string ?? "none") + ")");
    await c287View.NavigateAsync(new Uri(CBase() + "/c/app"));
    c287V2 = true;
    Check(await C287("navigator.serviceWorker.getRegistration('/c/').then(function (r) { return r.update().then(function () { window.__c287 = 'updated'; }, function (e) { window.__c287 = 'update-rejected:' + e.name; }); }, function (e) { window.__c287 = 'no-reg:' + e.name; });") == "updated",
        "301: the byte-changed update reinstalls (saw: " + (c287View.Evaluate("window.__c287") as string ?? "none") + ")");
    await c287View.NavigateAsync(new Uri(CBase() + "/c/data"));
    Check(c287View.Evaluate("document.title") as string == "cached",
        "301: the update keeps serving the cache — the store outlives the realm (title: " + (c287View.Evaluate("document.title") as string ?? "none") + ")");
    Console.WriteLine("Browser Cache Storage checks passed");
}
else Console.WriteLine("301: skipped (no Lexbor/JSC)");
    }
}
