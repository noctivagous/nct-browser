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

/// <summary>Serves one canned resource through the CHECKED path (the
/// policy delegate runs first), and a dummy document through the plain
/// path (FakeParser ignores the bytes).</summary>
sealed class FetchStubFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("hello fetch")));
    }

    /// <summary>Script fetch: the same canned response, with no
    /// header set — a cross-origin result therefore carries no
    /// CORS grant and the bridge blocks it (section 34 exercises
    /// the real transport's grants).</summary>
    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("hello fetch")));
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:stub")));
}

internal partial class Program
{

    // ---- 22. fetch(): the minimal Fetch-facing slice over the
    internal static async Task Section022()
    {
    if (JavaScriptCoreEngine.IsAvailable)
    {
    // ---- 22. fetch(): the minimal Fetch-facing slice over the
    // checked transport, plus the capability denial.
    var fStub = new FetchStubFetcher();
    using var fView = new BrowserPageView(new BrowserSession(new FakeParser(), fStub), fStub, networkGrant);
    await fView.NavigateAsync(new Uri("https://f.test/"));
    await fView.RunScriptsAsync();
    fView.Evaluate("window.__fr = 'pending'; fetch('https://f.test/data').then(r => { window.__fs = r.status; window.__fo = r.ok; window.__fc = r.headers.get('content-type'); return r.text(); }).then(t => { window.__fr = t; }).catch(e => { window.__fr = 'error:' + e.name; });");
    for (int i = 0; i < 20 && Equals(fView.Evaluate("window.__fr"), "pending"); i++) { fView.PumpScriptTasks(); await Task.Delay(10); }
    Check(Equals(fView.Evaluate("window.__fr"), "hello fetch"), "f: fetch resolves and text() decodes the body");
    Check(Equals(fView.Evaluate("window.__fs"), 200.0) && Equals(fView.Evaluate("window.__fo"), true), "f: status and ok exposed");
    Check(Equals(fView.Evaluate("window.__fc"), "text/plain; charset=utf-8"), "f: content-type header readable");
    fView.Evaluate("window.__fx = 'pending'; fetch('https://example.test/data').then(() => { window.__fx = 'resolved'; }).catch(e => { window.__fx = 'error:' + e.name; });");
    for (int i = 0; i < 20 && Equals(fView.Evaluate("window.__fx"), "pending"); i++) { fView.PumpScriptTasks(); await Task.Delay(10); }
    Check(Equals(fView.Evaluate("window.__fx"), "error:TypeError"), "f: a cross-origin fetch rejects when the response carries no CORS grant (sections 31/34 cover the transport)");
    using var fDenied = new BrowserPageView(new BrowserSession(new FakeParser(), fStub), fStub);
    await fDenied.NavigateAsync(new Uri("https://f.test/"));
    await fDenied.RunScriptsAsync();
    fDenied.Evaluate("window.__fr = 'pending'; fetch('https://example.test/data').then(() => { window.__fr = 'resolved'; }).catch(e => { window.__fr = 'error:' + e.name; });");
    for (int i = 0; i < 20 && Equals(fDenied.Evaluate("window.__fr"), "pending"); i++) { fDenied.PumpScriptTasks(); await Task.Delay(10); }
    Check(Equals(fDenied.Evaluate("window.__fr"), "error:TypeError"), "f: without the network grant fetch rejects");
    Console.WriteLine("Browser fetch checks passed");
    }
    else Console.WriteLine("skip: JavaScriptCore unavailable - scheduling/abort/fetch checks not run");
    }

    // ---- 71. fetch() P3 surface: methods, author headers, string
    internal static async Task Section071()
    {
// ---- 71. fetch() P3 surface: methods, author headers, string
// bodies, preflight, credentials modes, mode: same-origin, abort
// and Response.json() — over the real transport against two
// loopback origins, with the servers' request records as evidence.
Check(CorsPolicy.IsSimpleRequest("POST", [new KeyValuePair<string, string>("Content-Type", "text/plain")]),
    "fetch p3: a POST with a safelisted content type is a simple request");
Check(!CorsPolicy.IsSimpleRequest("PUT", []) && !CorsPolicy.IsSimpleRequest("GET", [new KeyValuePair<string, string>("X-Token", "1")]),
    "fetch p3: a PUT, or a non-safelisted header, makes a request non-simple (preflight)");
if (JavaScriptCoreEngine.IsAvailable)
{
    // B's grant headers name A's origin, whose port exists only
    // once A is constructed; the responder closures read the
    // variable per request, by which time it is assigned (the
    // section-34 pattern).
    string aOrigin = "";
    using var fetchB = new MiniHttpServer(path => path switch
    {
        "/simple" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "simple-ok"),
        "/cred-set" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin}\r\nAccess-Control-Allow-Credentials: true\r\nSet-Cookie: sess=1; Path=/", "set"),
        "/cred" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin}\r\nAccess-Control-Allow-Credentials: true", "cred-ok"),
        "/cred-star" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Credentials: true", "star-cred"),
        _ => (200, "Content-Type: text/html", "<title>b</title><p>page b</p>"),
    });
    using var fetchA = new MiniHttpServer(path => path switch
    {
        "/data" => (200, "Content-Type: text/plain", "a-data"),
        "/json" => (200, "Content-Type: application/json", "{\"v\":7}"),
        "/gate" => MiniHttpServer.Gated,
        _ => (200, "Content-Type: text/html", "<title>a</title><p>page a</p>"),
    });
    aOrigin = $"http://127.0.0.1:{fetchA.Port}";
    fetchB.MethodResponder = (path, method) => (path, method) switch
    {
        ("/pf-ok", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin}\r\nAccess-Control-Allow-Methods: PUT\r\nAccess-Control-Allow-Headers: X-Token", ""),
        ("/pf-ok", "PUT") => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin}", "put-done"),
        ("/pf-deny", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin}\r\nAccess-Control-Allow-Methods: GET", ""),
        _ => null,
    };
    var fetchHtml = $$"""
        <html><head><title>fetch p3</title></head><body><script>
        window.__r = {};
        window.__run = (async () => {
          try { var r = await fetch('http://127.0.0.1:{{fetchB.Port}}/pf-ok', { method: 'PUT', headers: { 'X-Token': 'abc' }, body: 'payload' }); window.__r.putOk = 'ok:' + (await r.text()); } catch (e) { window.__r.putOk = 'err:' + e.name; }
          try { await fetch('http://127.0.0.1:{{fetchB.Port}}/pf-deny', { method: 'PUT', headers: { 'X-Token': 'abc' } }); window.__r.putDeny = 'resolved'; } catch (e) { window.__r.putDeny = 'err'; }
          try { var r2 = await fetch('http://127.0.0.1:{{fetchB.Port}}/simple', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'a=b' }); window.__r.simple = 'ok:' + (await r2.text()); } catch (e) { window.__r.simple = 'err'; }
          try { await fetch('http://127.0.0.1:{{fetchB.Port}}/cred-set', { credentials: 'include' }); window.__r.credSet = 'ok'; } catch (e) { window.__r.credSet = 'err'; }
          try { var r3 = await fetch('http://127.0.0.1:{{fetchB.Port}}/cred', { credentials: 'include' }); window.__r.cred = 'ok:' + (await r3.text()); } catch (e) { window.__r.cred = 'err'; }
          try { await fetch('http://127.0.0.1:{{fetchB.Port}}/cred-star', { credentials: 'include' }); window.__r.credStar = 'resolved'; } catch (e) { window.__r.credStar = 'err'; }
          try { var r4 = await fetch('http://127.0.0.1:{{fetchB.Port}}/cred', { credentials: 'omit' }); window.__r.omit = 'ok:' + (await r4.text()); } catch (e) { window.__r.omit = 'err'; }
          try { var r5 = await fetch('/json'); var j = await r5.json(); window.__r.json = 'v' + j.v; } catch (e) { window.__r.json = 'err'; }
          var c = new AbortController(); c.abort();
          try { await fetch('/data', { signal: c.signal }); window.__r.abortPre = 'resolved'; } catch (e) { window.__r.abortPre = 'err:' + e.name; }
          var c2 = new AbortController();
          var pending = fetch('/gate', { signal: c2.signal }).then(() => { window.__r.abortMid = 'resolved'; }, e => { window.__r.abortMid = 'err:' + e.name; });
          c2.abort();
          await pending;
          try { await fetch('http://127.0.0.1:{{fetchB.Port}}/simple', { mode: 'same-origin' }); window.__r.modeSO = 'resolved'; } catch (e) { window.__r.modeSO = 'err'; }
        })();
        </script></body></html>
        """;
    fetchA.SetRoot(fetchHtml);
    var fetchFetcher = new PageFetcher();
    using var fetchView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetchFetcher), fetchFetcher, networkGrant);
    await fetchView.NavigateAsync(new Uri($"http://127.0.0.1:{fetchA.Port}/"));
    async Task<string?> FResult(string key)
    {
        for (int i = 0; i < 200; i++)
        {
            fetchView.PumpScriptTasks();
            if (fetchView.Evaluate($"window.__r && window.__r.{key}") is string s) return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(await FResult("putOk") == "ok:put-done", "fetch p3: a preflighted cross-origin PUT with an author header and body resolves");
    var pfOk = fetchB.Requests.Where(r => r.Path == "/pf-ok").ToList();
    Check(pfOk.Count == 2 && pfOk[0].Method == "OPTIONS" && pfOk[0].Headers.TryGetValue("Access-Control-Request-Method", out var acrm) && acrm == "PUT"
        && pfOk[0].Headers.TryGetValue("Access-Control-Request-Headers", out var acrh) && acrh.Contains("x-token"),
        "fetch p3: the preflight asked about the PUT method and the x-token header before the actual request");
    Check(pfOk.Count == 2 && pfOk[1].Method == "PUT" && pfOk[1].Headers.TryGetValue("X-Token", out var xt) && xt == "abc"
        && System.Text.Encoding.UTF8.GetString(pfOk[1].Body ?? []) == "payload",
        "fetch p3: the actual request carried the author header and the string body");
    Check(await FResult("putDeny") == "err", "fetch p3: a preflight that does not allow the method rejects the fetch");
    Check(fetchB.Requests.Count(r => r.Path == "/pf-deny") == 1 && fetchB.Requests.Single(r => r.Path == "/pf-deny").Method == "OPTIONS",
        "fetch p3: after a failed preflight the actual request was never sent");
    Check(await FResult("simple") == "ok:simple-ok", "fetch p3: a simple cross-origin POST resolves under its grant");
    Check(fetchB.Requests.Count(r => r.Path == "/simple") == 1 && fetchB.Requests.Single(r => r.Path == "/simple").Method == "POST",
        "fetch p3: a simple request sends no preflight — and the mode:'same-origin' fetch sent nothing either");
    Check(await FResult("modeSO") == "err", "fetch p3: mode 'same-origin' rejects a cross-origin fetch before sending");
    Check(await FResult("credSet") == "ok" && await FResult("cred") == "ok:cred-ok",
        "fetch p3: credentials 'include' stores the cross-origin cookie and exposes the credentialed response under its grant");
    var credRequests = fetchB.Requests.Where(r => r.Path == "/cred").ToList();
    Check(credRequests.Count == 2 && credRequests[0].Cookie is { } sent && sent.Contains("sess=1"),
        "fetch p3: the credentialed request carried the stored cookie cross-origin");
    Check(credRequests.Count == 2 && credRequests[1].Cookie is null && await FResult("omit") == "ok:cred-ok",
        "fetch p3: credentials 'omit' sends no cookie, and its response is evaluated without credentials");
    Check(await FResult("credStar") == "err", "fetch p3: a wildcard grant is invalid under credentials 'include', even with Allow-Credentials");
    Check(await FResult("json") == "v7", "fetch p3: Response.json() parses the body");
    Check(await FResult("abortPre") == "err:AbortError", "fetch p3: an already-aborted signal rejects with the abort reason");
    Check(fetchA.Requests.Count(r => r.Path == "/data") == 0,
        "fetch p3: the pre-aborted fetch sent no request");
    Check(await FResult("abortMid") == "err:AbortError", "fetch p3: aborting mid-flight settles the promise with the abort reason");
    fetchA.ReleaseGate();
    for (int i = 0; i < 40; i++) { fetchView.PumpScriptTasks(); await Task.Delay(25); }
    Check((string?)fetchView.Evaluate("window.__r.abortMid") == "err:AbortError",
        "fetch p3: the gated response arriving after the abort does not overwrite the settlement");
    Console.WriteLine("Browser fetch-P3 checks passed");
}
else Console.WriteLine("skip: JSC unavailable - fetch P3 checks not run");
    }

    // 87: XMLHttpRequest and FormData (web-platform API programme,
    internal static async Task Section087()
    {
// 87: XMLHttpRequest and FormData (web-platform API programme,
// slice 4b): XHR rides the fetch bridge — same transport, same
// policy — with the classic readyState/event sequence; FormData
// entries encode as multipart for both XHR and fetch sends.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var xhrFetcher = new XhrFetcher();
    var xhrView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), xhrFetcher), xhrFetcher, pageCapabilities: networkGrant);
    await xhrView.NavigateAsync(new Uri("https://xhr.test/"));
    string XEv(string script) => xhrView.Evaluate(script) as string ?? "";
    bool XB(string script) => XEv(script) == "yes";
    string XProbe(string expr) => XEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");
    async Task<bool> Until(string expr)
    {
        for (int i = 0; i < 100 && XEv(expr) != "yes"; i++) { xhrView.PumpScriptTasks(); await Task.Delay(15); }
        return XEv(expr) == "yes";
    }

    Check(XB("typeof XMLHttpRequest === 'function' && typeof FormData === 'function' && XMLHttpRequest.DONE === 4 ? 'yes' : 'no'"), "87: the constructors and state constants exist");
    Check(XProbe("(function(){ var x = new XMLHttpRequest(); x.send(); })()") == "ERR:InvalidStateError", "87: send before open is an InvalidStateError");
    Check(XProbe("(function(){ var x = new XMLHttpRequest(); x.open('GET', '/data', false); })()") == "ERR:InvalidAccessError", "87: synchronous XHR is refused by name");

    xhrView.Evaluate("window.__seq = []; var x = new XMLHttpRequest(); x.addEventListener('readystatechange', () => window.__seq.push('rs' + x.readyState)); x.addEventListener('load', () => window.__seq.push('load')); x.addEventListener('loadend', () => window.__seq.push('loadend')); x.open('GET', '/data'); x.send(); window.__x = x;");
    Check(await Until("window.__x.readyState === 4 ? 'yes' : 'no'"), "87: a GET completes");
    Check(XEv("window.__seq.join(',')") == "rs1,rs2,rs3,rs4,load,loadend", "87: the readyState/event sequence is the classic one");
    Check(XB("window.__x.status === 200 && window.__x.statusText === 'OK' && window.__x.responseText === '{\"a\":1}' && window.__x.response === window.__x.responseText ? 'yes' : 'no'"), "87: status, statusText and responseText read back");
    Check(XB("window.__x.getResponseHeader('x-mark') === 'yes' && window.__x.getAllResponseHeaders().includes('x-mark: yes') ? 'yes' : 'no'"), "87: response headers are readable");

    xhrView.Evaluate("var j = new XMLHttpRequest(); j.responseType = 'json'; j.open('GET', '/data'); j.send(); window.__j = j;");
    Check(await Until("window.__j.readyState === 4 ? 'yes' : 'no'") && XB("window.__j.response.a === 1 ? 'yes' : 'no'"), "87: responseType json parses the body");
    Check(XProbe("window.__j.responseText") == "ERR:InvalidStateError", "87: responseText refuses a non-text responseType");

    xhrView.Evaluate("var p = new XMLHttpRequest(); p.open('POST', '/echo'); p.setRequestHeader('X-Test', 'v1'); p.send(new FormData()); window.__p = p;");
    Check(await Until("window.__p.readyState === 4 ? 'yes' : 'no'"), "87: a POST with an empty FormData completes");

    xhrFetcher.Requests.Clear();
    xhrView.Evaluate("var f = new FormData(); f.append('name', 'value'); f.append('file', new Blob(['abc'], { type: 'text/plain' }), 'a.txt'); var s = new XMLHttpRequest(); s.open('POST', '/echo'); s.send(f); window.__s = s;");
    Check(await Until("window.__s.readyState === 4 ? 'yes' : 'no'"), "87: a FormData POST completes");
    var formRequest = xhrFetcher.Requests.FirstOrDefault(r => r.Url.EndsWith("/echo"));
    Check(formRequest.ContentType?.StartsWith("multipart/form-data; boundary=") == true && formRequest.BodyText.Contains("name=\"name\"") && formRequest.BodyText.Contains("value") && formRequest.BodyText.Contains("filename=\"a.txt\"") && formRequest.BodyText.Contains("abc"), "87: the multipart body carries fields and the file part");

    xhrView.Evaluate("var fd = new FormData(); fd.append('a', '1'); fd.append('a', '2'); fd.append('b', 'x'); window.__fd = fd;");
    Check(XB("window.__fd.get('a') === '1' && window.__fd.getAll('a').length === 2 && window.__fd.has('b') && !window.__fd.has('c') ? 'yes' : 'no'"), "87: FormData get/getAll/has read the entries");
    xhrView.Evaluate("window.__fd.set('a', '9'); window.__fd.delete('b');");
    Check(XB("window.__fd.getAll('a').length === 1 && window.__fd.get('a') === '9' && !window.__fd.has('b') ? 'yes' : 'no'"), "87: FormData set replaces and delete removes");

    xhrView.Evaluate("window.__err = ''; var e = new XMLHttpRequest(); e.addEventListener('error', () => window.__err = 'error'); e.addEventListener('loadend', () => window.__err += '+loadend'); e.open('GET', '/boom'); e.send(); window.__e = e;");
    Check(await Until("window.__e.readyState === 4 ? 'yes' : 'no'") && XEv("window.__err") == "error+loadend" && XB("window.__e.status === 0 ? 'yes' : 'no'"), "87: a network failure fires error then loadend with status 0");

    xhrView.Evaluate("window.__ab = ''; var a = new XMLHttpRequest(); a.addEventListener('abort', () => window.__ab = 'abort'); a.open('GET', '/slow'); a.send(); a.abort(); window.__a = a;");
    Check(XB("window.__ab === 'abort' && window.__a.readyState === 4 && window.__a.status === 0 ? 'yes' : 'no'"), "87: abort() settles the request with an abort event");
    xhrView.Dispose();
}
else Console.WriteLine("87: skipped (no Lexbor/JSC)");
    }

    // ---- 97. Tier-2 fetch/XHR slice (was section 94 on the integration branch; renumbered in the integration reconciliation - main's 94/95/96 are Workstreams A/B/C): Headers/Request/Response, redirect
    internal static async Task Section097()
    {
// ---- 97. Tier-2 fetch/XHR slice (was section 94 on the integration branch; renumbered in the integration reconciliation - main's 94/95/96 are Workstreams A/B/C): Headers/Request/Response, redirect
// modes, body helpers beyond text(), and XHR events over the real
// checked transport against loopback origins. WPT tier-2 files are
// the behavior spec, not runnable gates (no testharness); each
// behavior below is pinned by a local deterministic check instead.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var t2 = new MiniHttpServer(path => path switch
    {
        "/data" => (200, "Content-Type: text/plain", "t2-data"),
        "/json" => (200, "Content-Type: application/json", "{\"v\":7}"),
        "/badjson" => (200, "Content-Type: text/plain", "not-json{{{"),
        "/form" => (200, "Content-Type: application/x-www-form-urlencoded", "a=1&b=two+words"),
        "/multi" => (200, "Content-Type: text/plain\r\nX-Multi: 1\r\nX-Multi: 2", "m"),
        "/redir-same" => (302, "Location: /data", ""),
        "/redir2" => (302, "Location: /redir-same", ""),
        "/gate" => MiniHttpServer.Gated,
        _ => (200, "Content-Type: text/html", "<title>t2</title><p>t2</p>"),
    });
    var t2Fetcher = new PageFetcher();
    using var t2View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), t2Fetcher), t2Fetcher, networkGrant);
    await t2View.NavigateAsync(new Uri($"http://127.0.0.1:{t2.Port}/"));
    async Task<string?> T2(string script)
    {
        t2View.Evaluate("window.__t2 = 'pending';" + script);
        for (int i = 0; i < 200; i++)
        {
            t2View.PumpScriptTasks();
            if (t2View.Evaluate("window.__t2") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }

    Check(await T2("(async () => { var h = new Headers(); h.append('X-A','1'); h.append('X-A','2'); h.set('Content-Type','text/plain'); window.__t2 = h.get('x-a') + '|' + h.get('CONTENT-TYPE') + '|' + h.has('x-a') + '|' + h.has('nope'); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "1, 2|text/plain|true|false", "97: Headers append/set/get/has combine duplicates and ignore case");
    Check(await T2("(async () => { var h1 = new Headers([['a','1'],['b','2']]); var h2 = new Headers({c:'3'}); var h3 = new Headers(h1); var out = h1.get('a') + h2.get('c') + h3.get('b'); try { new Headers([['bad name','x']]); out += 'NO-THROW'; } catch (e) { out += e.name; } try { new Headers(null); out += 'NO-THROW2'; } catch (e) { out += e.name; } try { new Headers('str'); out += 'NO-THROW3'; } catch (e) { out += e.name; } window.__t2 = out; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "132TypeErrorTypeErrorTypeError", "97: Headers inits (sequence, record, copy) and invalid inits throw");
    Check(await T2("(async () => { var h = new Headers({b:'2', a:'1'}); var keys = []; for (const k of h.keys()) keys.push(k); var vals = [...h.values()]; var pairs = []; h.forEach((v, k) => pairs.push(k + '=' + v)); var ent = h.entries().next(); var spread = [...h].map(p => p.join('=')); window.__t2 = keys.join(',') + '|' + vals.join(',') + '|' + pairs.join(';') + '|' + ent.value.join(':') + '|' + ent.done + '|' + spread.join(','); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "a,b|1,2|a=1;b=2|a:1|false|a=1,b=2", "97: Headers iteration is sorted across keys/values/entries/forEach/for-of");
    Check(await T2("(async () => { var h = new Headers({Cookie:'c=1'}); var r = new Response('x'); window.__t2 = h.get('cookie') + '|' + r.headers.getSetCookie().length; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "c=1|0", "97: standalone Headers carry no guard; getSetCookie reads set-cookie values");
    Check(await T2("(async () => { var r = new Request('/data', {method:'POST', headers:{'X-T':'1'}, body:'hi', mode:'same-origin', credentials:'omit', redirect:'manual', cache:'no-store'}); window.__t2 = r.method + '|' + r.url.endsWith('/data') + '|' + r.headers.get('x-t') + '|' + r.headers.get('content-type') + '|' + r.mode + '|' + r.credentials + '|' + r.redirect + '|' + r.cache + '|' + (r.headers === r.headers) + '|' + r.bodyUsed; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "POST|true|1|text/plain;charset=UTF-8|same-origin|omit|manual|no-store|true|false", "97: Request construction exposes members and defaults the body content type");
    Check(await T2("(async () => { var out = ''; try { new Request('/x', {method:'CONNECT'}); } catch (e) { out += e.name; } try { new Request('/x', {body:'b'}); } catch (e) { out += e.name; } try { new Request('http://'); } catch (e) { out += e.name; } try { new Request(); } catch (e) { out += e.name; } window.__t2 = out; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "TypeErrorTypeErrorTypeErrorTypeError", "97: Request rejects forbidden methods, GET/HEAD bodies, bad URLs and missing input");
    Check(await T2("(async () => { var r = new Request('/x', {method:'POST', headers:{'Cookie':'c=1', 'X-Ok':'1'}, body:'b'}); var c = r.clone(); window.__t2 = r.headers.get('cookie') + '|' + r.headers.get('x-ok') + '|' + c.headers.get('x-ok') + '|' + (c === r); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "null|1|1|false", "97: Request drops forbidden headers and clones independently");
    Check(await T2("(async () => { var t = await (await fetch(new Request('/data', {method:'POST', headers:{'X-T':'abc'}, body:'payload'}))).text(); window.__t2 = t; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "t2-data", "97: fetch(Request) sends its method, headers and body");
    {
        var post = t2.Requests.Where(r => r.Path == "/data" && r.Method == "POST").ToList();
        Check(post.Count == 1 && post[0].Headers.TryGetValue("X-T", out var xt) && xt == "abc"
            && System.Text.Encoding.UTF8.GetString(post[0].Body ?? []) == "payload",
            "97: the Request-driven POST carried the author header and the string body");
    }
    Check(await T2("(async () => { var base = new Request('/data', {method:'POST', body:'a'}); var r = await fetch(base, {method:'PUT', body:'b'}); window.__t2 = await r.text(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "t2-data", "97: fetch(Request, init) lets init override method and body");
    {
        var put = t2.Requests.Where(r => r.Path == "/data" && r.Method == "PUT").ToList();
        Check(put.Count == 1 && System.Text.Encoding.UTF8.GetString(put[0].Body ?? []) == "b",
            "97: the override PUT carried the replacement body");
    }
    Check(await T2("(async () => { var h = new Headers([['X-Z','9']]); var r = await fetch('/data', {headers: h}); window.__t2 = await r.text(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "t2-data", "97: fetch accepts a Headers instance as init headers");
    {
        var hz = t2.Requests.Where(r => r.Path == "/data" && r.Method == "GET" && r.Headers.TryGetValue("X-Z", out var v) && v == "9").ToList();
        Check(hz.Count == 1, "97: the Headers-instance author header reached the server");
    }
    Check(await T2("(async () => { var r = await fetch('/data'); window.__t2 = r.status + '|' + r.statusText + '|' + r.ok + '|' + r.url.endsWith('/data') + '|' + r.type + '|' + r.redirected + '|' + (r.headers === r.headers) + '|' + r.bodyUsed + '|' + r.headers.get('x-multi'); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "200|X|true|true|basic|false|true|false|null", "97: network Response exposes status, reason, ok, url, type and headers identity");
    Check(await T2("(async () => { var r = await fetch('/multi'); window.__t2 = r.headers.get('x-multi') + '|' + JSON.stringify(r.headers.getSetCookie()); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "1, 2|[]", "97: duplicate response headers combine; getSetCookie reads empty");
    Check(await T2("(async () => { var r = await fetch('/redir2'); window.__t2 = (await r.text()) + '|' + r.redirected + '|' + r.url.endsWith('/data'); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "t2-data|true|true", "97: redirect follow resolves the chain and marks redirected");
    Check(await T2("(async () => { var e1 = ''; try { await fetch('/redir-same', {redirect:'error'}); e1 = 'resolved'; } catch (e) { e1 = e.name; } var r = await fetch('/redir-same', {redirect:'manual'}); window.__t2 = e1 + '|' + r.status + '|' + r.type + '|' + r.redirected + '|' + r.headers.entries().next().done; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "TypeError|0|opaqueredirect|true|true", "97: redirect error rejects; manual answers opaqueredirect");
    Check(await T2("(async () => { var t = await (await fetch('/data')).arrayBuffer().then(b => b.byteLength); var b2 = await (await fetch('/data')).blob().then(b => b.size + '|' + b.type); var f = await (await fetch('/form')).formData(); var j = await (await fetch('/json')).json(); var bad = ''; try { await (await fetch('/badjson')).json(); } catch (e) { bad = e.name; } window.__t2 = t + '|' + b2 + '|' + f.get('b') + '|' + j.v + '|' + bad; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "7|7|text/plain|two words|7|SyntaxError", "97: arrayBuffer/blob/formData/json helpers decode the body");
    Check(await T2("(async () => { var r = await fetch('/data'); var c = r.clone(); var t1 = await r.text(); var t2b = await c.text(); var used = ''; try { await r.text(); } catch (e) { used = e.name; } window.__t2 = t1 + '|' + t2b + '|' + r.bodyUsed + '|' + used; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "t2-data|t2-data|true|TypeError", "97: clone reads independently; a consumed body rejects");
    Check(await T2("(async () => { var r = new Response('hi', {status: 201, statusText: 'Created', headers: {'X-R':'1'}}); var e = Response.error(); var rd = Response.redirect('http://127.0.0.1:9/x'); var out = r.status + '|' + r.statusText + '|' + r.ok + '|' + r.headers.get('x-r') + '|' + r.type + '|' + r.url + '|' + e.type + '|' + e.status + '|' + rd.status + '|' + rd.headers.get('Location'); try { e.headers.append('a','b'); } catch (er) { out += '|' + er.name; } try { new Response('x', {status: 204}); } catch (er) { out += '|' + er.name; } try { new Response('x', {status: 99}); } catch (er) { out += '|' + er.name; } window.__t2 = out + '|' + (await r.text()); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "201|Created|true|1|default||error|0|302|http://127.0.0.1:9/x|TypeError|TypeError|RangeError|hi", "97: Response construction, error/redirect statics and guards");
    Check(await T2("(async () => { var out = ''; var r = await fetch('/data', {mode:'no-cors'}); out += r.type + '|' + (await r.text()) + '|'; try { await fetch('/data', {integrity:'sha256-x'}); } catch (e) { out += e.name; } try { await fetch('/data', {method:'POST', body:'b', duplex:'full'}); } catch (e) { out += e.name; } window.__t2 = out; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "basic|t2-data|TypeErrorTypeError", "97: same-origin no-cors resolves basic (surface 3 corrects the fail-closed mode); integrity and duplex still fail closed");
    Check(await T2("(async () => { var x = new XMLHttpRequest(); var seq = []; x.onreadystatechange = () => seq.push('rs' + x.readyState); x.onloadstart = () => seq.push('loadstart'); x.onprogress = () => seq.push('progress'); x.onload = () => seq.push('load'); x.onloadend = () => { seq.push('loadend'); window.__t2 = seq.join(',') + '|' + x.status + '|' + x.statusText + '|' + x.responseText + '|' + x.responseURL.endsWith('/data') + '|' + x.getResponseHeader('Content-Type'); }; x.open('GET', '/data'); x.send(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "rs1,loadstart,rs2,rs3,progress,rs4,load,loadend|200|OK|t2-data|true|text/plain", "97: XHR async GET walks readyState and fires the event order");
    Check(await T2("(async () => { var x = new XMLHttpRequest(); var useq = []; x.upload.addEventListener('loadstart', () => useq.push('uls')); x.upload.addEventListener('progress', () => useq.push('up')); x.upload.onload = () => useq.push('ul'); x.upload.onloadend = () => useq.push('ule'); x.onloadend = () => { window.__t2 = useq.join(',') + '|' + x.status; }; x.open('POST', '/data'); x.setRequestHeader('X-Echo', 'yes'); x.setRequestHeader('Cookie', 'ignored=1'); x.send('payload!'); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "uls,up,ul,ule|200", "97: XHR POST fires upload events and ignores forbidden headers");
    {
        var xpost = t2.Requests.Where(r => r.Path == "/data" && r.Method == "POST" && r.Headers.TryGetValue("X-Echo", out var v) && v == "yes").ToList();
        Check(xpost.Count >= 1 && xpost.Any(r => System.Text.Encoding.UTF8.GetString(r.Body ?? []) == "payload!" && !r.Headers.ContainsKey("Cookie")),
            "97: the XHR POST carried the header and body without the forbidden Cookie header");
    }
    Check(await T2("(async () => { var x = new XMLHttpRequest(); x.responseType = 'json'; x.onload = () => { window.__t2 = 'v' + x.response.v + '|' + x.status; }; x.open('GET', '/json'); x.send(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "v7|200", "97: XHR json responseType parses");
    Check(await T2("(async () => { var a = new XMLHttpRequest(); a.responseType = 'arraybuffer'; a.onload = () => { var b = new XMLHttpRequest(); b.responseType = 'blob'; b.onload = () => { var c = new XMLHttpRequest(); c.open('GET', '/data'); c.overrideMimeType('text/plain; charset=bogus-charset-xyz'); c.onload = () => { window.__t2 = a.response.byteLength + '|' + b.response.size + '|' + b.response.type + '|' + c.responseText; }; c.send(); }; b.open('GET', '/data'); b.send(); }; a.open('GET', '/data'); a.send(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "7|7|text/plain|t2-data", "97: XHR arraybuffer/blob responseTypes and overrideMimeType fallback");
    Check(await T2("(async () => { var x = new XMLHttpRequest(); x.responseType = 'document'; x.onload = () => { window.__t2 = x.response + '|' + x.status; }; x.open('GET', '/data'); x.send(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "null|200", "97: XHR document responseType has no parser behind it and reads null");
    Check(await T2("(async () => { var x = new XMLHttpRequest(); var seq = []; x.onabort = () => seq.push('abort'); x.onload = () => seq.push('load'); x.onloadend = () => { seq.push('loadend'); window.__t2 = seq.join(',') + '|' + x.status + '|' + x.readyState; }; x.open('GET', '/gate'); x.send(); x.abort(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "abort,loadend|0|4", "97: XHR abort fires abort/loadend without load");
    Check(await T2("(async () => { var x = new XMLHttpRequest(); x.timeout = 60; var seq = []; x.ontimeout = () => seq.push('timeout'); x.onload = () => seq.push('load'); x.onloadend = () => { seq.push('loadend'); window.__t2 = seq.join(',') + '|' + x.status; }; x.open('GET', '/gate'); x.send(); })().catch(e => window.__t2 = 'err:' + e.name);")
        == "timeout,loadend|0", "97: XHR timeout fires timeout/loadend on a gated response");
    t2.ReleaseGate();
    for (int i = 0; i < 40; i++) { t2View.PumpScriptTasks(); await Task.Delay(25); }
    Check(await T2("(async () => { var out = ''; try { var x = new XMLHttpRequest(); x.open('GET', '/data', false); } catch (e) { out += e.name; } try { var y = new XMLHttpRequest(); y.open('TRACE', '/data'); } catch (e) { out += e.name; } window.__t2 = out; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "InvalidAccessErrorSecurityError", "97: XHR refuses sync open and forbidden methods");
    Console.WriteLine("Browser tier-2 fetch/XHR checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - tier-2 fetch/XHR checks not run");
    }

    // 290: Fetch Headers surface (checklist-fetch-headers.md, live
    internal static async Task Section290()
    {
// 290: Fetch Headers surface (checklist-fetch-headers.md, live
// fetch.spec.whatwg.org text 2026-12-09): the section 5.1 guard model and
// method semantics, the section 2.2.2 header-list tables, name/value
// normalisation, and sort-and-combine. Script probes pin the reachable
// guards (none via Headers, request via Request, response via
// Response, immutable via Response.error); the unreachable
// request-no-cors guard and every table are pinned at C# level against
// FetchHeaderRules, which shares the bridge's exact decision.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var m290 = new MiniHttpServer(path => path switch
    {
        "/multi" => (200, "Content-Type: text/plain\r\nX-Multi: 1\r\nX-Multi: 2", "m"),
        _ => (200, "Content-Type: text/html", "<title>290</title>"),
    });
    var fetch290 = new PageFetcher();
    using var view290 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch290), fetch290, networkGrant);
    await view290.NavigateAsync(new Uri($"http://127.0.0.1:{m290.Port}/"));
    string S290(string s) => view290.Evaluate(s) as string ?? "";
    async Task<string?> T290(string script)
    {
        view290.Evaluate("window.__x290 = 'pending';" + script);
        for (int i = 0; i < 200; i++)
        {
            view290.PumpScriptTasks();
            if (view290.Evaluate("window.__x290") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(S290("(function(){var o='';var h=new Headers();try{h.get('bad name');o+='N';}catch(e){o+=e.name;}try{h.has('bad name');o+='N';}catch(e){o+=e.name;}try{h.delete('bad name');o+='N';}catch(e){o+=e.name;}o+='|'+h.get('missing');o+='|'+h.has('missing');return o;})()")
        == "TypeErrorTypeErrorTypeError|null|false", "290: get/has/delete throw TypeError on an invalid name, null/false when absent");
    Check(S290("(function(){var h=new Headers();h.append('X-T','  v \\r\\n');var o=h.get('x-t');h.set('X-U','\\t a \\t');o+='|'+h.get('x-u');try{h.append('X-V','a\\nb');o+='|NO-THROW';}catch(e){o+='|'+e.name;}h.set('X-W','\\r\\n');o+='|'+h.get('x-w');return o;})()")
        == "v|a|TypeError|", "290: values normalize HTTP whitespace at both ends; interior newlines throw");
    Check(S290("(function(){var h=new Headers();h.append('set-cookie','a=1');h.append('set-cookie','b=2');h.append('x-a','1');var fe=[];h.forEach(function(v,k){fe.push(k+'='+v);});return [...h.entries()].length+'|'+h.get('set-cookie')+'|'+JSON.stringify(h.getSetCookie())+'|'+fe.join(',');})()")
        == "3|a=1, b=2|[\"a=1\",\"b=2\"]|set-cookie=a=1,set-cookie=b=2,x-a=1", "290: set-cookie stays one entry per value in iteration but combines in get");
    Check(S290("(function(){var names=['accept-charset','accept-encoding','access-control-request-headers','access-control-request-method','connection','content-length','cookie','cookie2','date','dnt','expect','host','keep-alive','origin','referer','set-cookie','te','trailer','transfer-encoding','upgrade','via','proxy-foo','sec-foo'];var r=new Request('http://127.0.0.1:9/x');var d=0;for(var i=0;i<names.length;i++){r.headers.append(names[i],'1');if(!r.headers.has(names[i]))d++;}var o=''+d;r.headers.append('x-http-method-override','TRACE');o+='|'+r.headers.has('x-http-method-override');r.headers.append('x-http-method-override','GET');o+='|'+r.headers.has('x-http-method-override');r.headers.set('cookie','x=1');o+='|'+r.headers.has('cookie');r.headers.append('x-ok','1');o+='|'+r.headers.has('x-ok');r.headers.delete('x-ok');o+='|'+r.headers.has('x-ok');r.headers.delete('cookie');o+='|no-throw';return o;})()")
        == "23|false|true|false|true|false|no-throw", "290: the request guard drops every forbidden name (TRACE-override included) and keeps the rest");
    Check(S290("(function(){var r=new Response('x',{headers:{'set-cookie':'a=1','set-cookie2':'b=2','x-k':'v'}});var o=r.headers.has('set-cookie')+'|'+r.headers.has('set-cookie2')+'|'+r.headers.get('x-k');r.headers.append('set-cookie','c=3');o+='|'+r.headers.has('set-cookie');r.headers.set('x-k','w');o+='|'+r.headers.get('x-k');r.headers.delete('x-k');o+='|'+r.headers.has('x-k');return o;})()")
        == "false|false|v|false|w|false", "290: the response guard drops set-cookie/set-cookie2 and mutates the rest");
    Check(S290("(function(){var e=Response.error();var o='';try{e.headers.append('a','b');o+='A';}catch(er){o+=er.name;}try{e.headers.delete('a');o+='D';}catch(er){o+=er.name;}try{e.headers.set('a','b');o+='S';}catch(er){o+=er.name;}return o;})()")
        == "TypeErrorTypeErrorTypeError", "290: the immutable guard throws on append/delete/set");
    Check(S290("(function(){var h=new Headers([['x-a','1'],['x-a','2'],['b','3']]);var c=new Headers(h);var o=c.get('x-a')+'|'+[...c.entries()].length+'|'+c.get('b');var q=new Request('http://127.0.0.1:9/x',{headers:new Headers({'cookie':'c=1','x-k':'v'})});o+='|'+q.headers.get('cookie')+'|'+q.headers.get('x-k');return o;})()")
        == "1, 2|2|3|null|v", "290: a Headers init fills through iteration (combined) and the request guard");
    Check(S290("(function(){var o='';try{new Headers([['a']]);o+='N1';}catch(e){o+=e.name;}try{new Headers([['a','b','c']]);o+='N2';}catch(e){o+=e.name;}try{new Headers([[ 'a','b' ]]);o+='|ok';}catch(e){o+='|'+e.name;}return o;})()")
        == "TypeErrorTypeError|ok", "290: sequence init items must be [name, value] pairs");
    Check(await T290("(function(){var x=new XMLHttpRequest();x.onload=function(){window.__x290=x.getAllResponseHeaders()+'::'+x.getResponseHeader('x-multi');};x.open('GET','/multi');x.send();})()")
        == "connection: close\r\ncontent-length: 1\r\ncontent-type: text/plain\r\nx-multi: 1, 2\r\n::1, 2", "290: XHR serializes the sort-and-combined list (duplicates combined)");
    string[] forbidden290 = ["accept-charset", "accept-encoding", "access-control-request-headers", "access-control-request-method", "connection", "content-length", "cookie", "cookie2", "date", "dnt", "expect", "host", "keep-alive", "origin", "referer", "set-cookie", "te", "trailer", "transfer-encoding", "upgrade", "via"];
    Check(forbidden290.All(n => FetchHeaderRules.IsForbiddenRequestHeader(n, "anything"))
        && FetchHeaderRules.IsForbiddenRequestHeader("proxy-foo", "1") && FetchHeaderRules.IsForbiddenRequestHeader("sec-foo", "1") && FetchHeaderRules.IsForbiddenRequestHeader("proxy-", "1")
        && !FetchHeaderRules.IsForbiddenRequestHeader("proxy", "1") && !FetchHeaderRules.IsForbiddenRequestHeader("x-proxy-foo", "1") && !FetchHeaderRules.IsForbiddenRequestHeader("accept", "1") && !FetchHeaderRules.IsForbiddenRequestHeader("x-ok", "1"),
        "290: the forbidden request-header table (21 names plus proxy-/sec- prefixes, near-misses kept)");
    Check(FetchHeaderRules.IsForbiddenRequestHeader("x-http-method-override", "TRACE")
        && FetchHeaderRules.IsForbiddenRequestHeader("x-http-method", "track")
        && FetchHeaderRules.IsForbiddenRequestHeader("x-method-override", "PUT, TRACE")
        && FetchHeaderRules.IsForbiddenRequestHeader("x-http-method-override", "\"a,b\", CONNECT")
        && !FetchHeaderRules.IsForbiddenRequestHeader("x-http-method-override", "GET")
        && !FetchHeaderRules.IsForbiddenRequestHeader("x-http-method-override", "")
        && !FetchHeaderRules.IsForbiddenRequestHeader("x-http-method-override", "\"TRACE\"")
        && FetchHeaderRules.SplitHeaderValue("\"a,b\", TRACE").SequenceEqual(["\"a,b\"", "TRACE"]),
        "290: the X-HTTP-Method-* family is forbidden only with a forbidden method value (quoted commas split correctly)");
    Check(new[] { "accept", "accept-language", "content-language", "content-type" }.All(FetchHeaderRules.IsNoCorsSafelistedRequestHeaderName)
        && !FetchHeaderRules.IsNoCorsSafelistedRequestHeaderName("range") && !FetchHeaderRules.IsNoCorsSafelistedRequestHeaderName("x-custom")
        && FetchHeaderRules.IsPrivilegedNoCorsRequestHeaderName("range") && !FetchHeaderRules.IsPrivilegedNoCorsRequestHeaderName("accept")
        && new[] { "cache-control", "content-language", "content-length", "content-type", "expires", "last-modified", "pragma" }.All(FetchHeaderRules.IsCorsSafelistedResponseHeaderName)
        && !FetchHeaderRules.IsCorsSafelistedResponseHeaderName("set-cookie") && !FetchHeaderRules.IsCorsSafelistedResponseHeaderName("x-custom"),
        "290: the no-CORS, privileged no-CORS, and CORS-safelisted response-header name tables");
    Check(FetchHeaderRules.IsCorsSafelistedRequestHeader("accept", "text/html")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("accept", "a\"b")
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("accept-language", "en-US")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("accept-language", "en/us")
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("content-language", "fr")
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", "text/plain")
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", "TEXT/PLAIN")
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", "text/plain;x=y")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", "application/json")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", "text/html")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("content-type", new string('a', 129))
        && FetchHeaderRules.IsCorsSafelistedRequestHeader("range", "bytes=0-100")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("range", "bytes=-500")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("range", "bytes=0-1,2-3")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("range", "items=0-1")
        && !FetchHeaderRules.IsCorsSafelistedRequestHeader("x-custom", "v"),
        "290: the CORS-safelisted request-header value conditions (length, unsafe bytes, language alphabet, MIME essence, single range)");
    Check(FetchHeaderRules.IsCorsUnsafeRequestHeaderByte('"') && FetchHeaderRules.IsCorsUnsafeRequestHeaderByte('(') && FetchHeaderRules.IsCorsUnsafeRequestHeaderByte(':') && FetchHeaderRules.IsCorsUnsafeRequestHeaderByte((char)0x1f) && FetchHeaderRules.IsCorsUnsafeRequestHeaderByte((char)0x7f)
        && !FetchHeaderRules.IsCorsUnsafeRequestHeaderByte(' ') && !FetchHeaderRules.IsCorsUnsafeRequestHeaderByte('a') && !FetchHeaderRules.IsCorsUnsafeRequestHeaderByte('\t'),
        "290: the CORS-unsafe request-header byte table (spot checks)");
    Check(FetchHeaderRules.SortAndCombine([new("b", "2"), new("a", "1"), new("b", "3"), new("set-cookie", "s1"), new("set-cookie", "s2")])
            .SequenceEqual([new KeyValuePair<string, string>("a", "1"), new("b", "2, 3"), new("set-cookie", "s1"), new("set-cookie", "s2")])
        && FetchHeaderRules.GetCombined([new KeyValuePair<string, string>("x-multi", "1"), new("X-Multi", "2")], "x-multi") == "1, 2"
        && FetchHeaderRules.GetCombined([new KeyValuePair<string, string>("a", "1")], "missing") is null,
        "290: sort-and-combine orders, combines (set-cookie excepted), and get-combines case-insensitively");
    List<KeyValuePair<string, string>> L290(params (string Name, string Value)[] items) =>
        items.Select(p => new KeyValuePair<string, string>(p.Name, p.Value)).ToList();
    var guard290 = L290(("cookie", "c=1"));
    Check(FetchHeaderRules.TryAppend("immutable", guard290, "a", "b") == FetchHeaderRules.HeaderMutation.Immutable
        && FetchHeaderRules.TryAppend("none", guard290, "bad name", "b") == FetchHeaderRules.HeaderMutation.InvalidName
        && FetchHeaderRules.TryAppend("none", guard290, "a", "x\ny") == FetchHeaderRules.HeaderMutation.InvalidValue
        && FetchHeaderRules.TryAppend("none", guard290, "a", "  v \r\n") == FetchHeaderRules.HeaderMutation.Applied && guard290.Last().Value == "v"
        && FetchHeaderRules.TryAppend("request", guard290, "cookie", "d=2") == FetchHeaderRules.HeaderMutation.Ignored && guard290.Count(h => h.Key == "cookie") == 1
        && FetchHeaderRules.TryAppend("request", guard290, "x-http-method-override", "TRACE") == FetchHeaderRules.HeaderMutation.Ignored
        && FetchHeaderRules.TryAppend("request", guard290, "x-http-method-override", "GET") == FetchHeaderRules.HeaderMutation.Applied
        && FetchHeaderRules.TryAppend("response", guard290, "set-cookie", "e=3") == FetchHeaderRules.HeaderMutation.Ignored && !guard290.Any(h => h.Key == "set-cookie")
        && FetchHeaderRules.TrySet("none", guard290, "a", "w") == FetchHeaderRules.HeaderMutation.Applied
        && FetchHeaderRules.TryDelete("request", guard290, "cookie") == FetchHeaderRules.HeaderMutation.Ignored && guard290.Any(h => h.Key == "cookie")
        && FetchHeaderRules.TryDelete("response", L290(("set-cookie", "s=1")), "set-cookie") == FetchHeaderRules.HeaderMutation.Ignored
        && FetchHeaderRules.TryDelete("none", guard290, "bad name") == FetchHeaderRules.HeaderMutation.InvalidName
        && FetchHeaderRules.TryDelete("immutable", guard290, "a") == FetchHeaderRules.HeaderMutation.Immutable
        && FetchHeaderRules.TrySet("immutable", guard290, "a", "b") == FetchHeaderRules.HeaderMutation.Immutable,
        "290: guard plumbing for none/immutable/request/response (validation order, silent ignores keep the list)");
    var nocors290 = L290(("accept", new string('a', 120)), ("range", "bytes=0-1"));
    Check(FetchHeaderRules.TryAppend("request-no-cors", nocors290, "accept", "b") == FetchHeaderRules.HeaderMutation.Applied
        && nocors290.Any(h => h.Key == "accept" && h.Value == new string('a', 120)) && nocors290.Any(h => h.Key == "accept" && h.Value == "b")
        && !nocors290.Any(h => h.Key == "range")
        && FetchHeaderRules.TryAppend("request-no-cors", nocors290, "x-custom", "v") == FetchHeaderRules.HeaderMutation.Ignored
        && FetchHeaderRules.TryAppend("request-no-cors", nocors290, "range", "bytes=2-3") == FetchHeaderRules.HeaderMutation.Ignored,
        "290: request-no-cors append combines into the temporary value and drops privileged names");
    var nocorsLen290 = L290(("accept", new string('a', 120)));
    Check(FetchHeaderRules.TryAppend("request-no-cors", nocorsLen290, "accept", new string('b', 20)) == FetchHeaderRules.HeaderMutation.Ignored && nocorsLen290.Count == 1
        && FetchHeaderRules.TryAppend("request-no-cors", nocorsLen290, "accept", "bbbbb") == FetchHeaderRules.HeaderMutation.Applied
        && FetchHeaderRules.TrySet("request-no-cors", L290(), "content-type", "text/plain") == FetchHeaderRules.HeaderMutation.Applied
        && FetchHeaderRules.TrySet("request-no-cors", L290(), "content-type", "application/json") == FetchHeaderRules.HeaderMutation.Ignored
        && FetchHeaderRules.TrySet("request-no-cors", L290(), "content-type", new string('c', 200)) == FetchHeaderRules.HeaderMutation.Ignored,
        "290: request-no-cors enforces the 128-char combined cap on append and the pair check on set");
    var nocorsDel290 = L290(("content-type", "text/plain"), ("x-custom", "v"), ("range", "bytes=0-1"));
    Check(FetchHeaderRules.TryDelete("request-no-cors", nocorsDel290, "content-type") == FetchHeaderRules.HeaderMutation.Applied && !nocorsDel290.Any(h => h.Key == "content-type")
        && FetchHeaderRules.TryDelete("request-no-cors", nocorsDel290, "x-custom") == FetchHeaderRules.HeaderMutation.Ignored && nocorsDel290.Any(h => h.Key == "x-custom")
        && FetchHeaderRules.TryDelete("request-no-cors", nocorsDel290, "range") == FetchHeaderRules.HeaderMutation.Applied && !nocorsDel290.Any(h => h.Key == "range"),
        "290: request-no-cors delete keeps unsafelisted names and removes privileged ones");
    Console.WriteLine("Browser fetch-headers checks passed");
}
else Console.WriteLine("290: skipped (no Lexbor/JSC)");
    }

    // 297: Fetch API surface (checklist-fetch-api.md, live
    internal static async Task Section297()
    {
// 297: Fetch API surface (checklist-fetch-api.md, live
// fetch.spec.whatwg.org text 2026-12-09): the §5.4 Request IDL and
// construction steps, §5.2 body extraction incl. Content-Type
// defaults, clone rules, §5.3 consumption (bytes(), null-body,
// live-headers blob type), §5.5 Response incl. Response.json() and
// guard semantics, §5.6 fetch() argument processing and rejection
// taxonomy, and the redirect-mode spine over the wire. The
// ReadableStream rows are stream-blocked (checklist §I) and pinned
// as absent, not silently skipped.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var m283 = new MiniHttpServer(path => path switch
    {
        "/data" => (200, "Content-Type: text/plain", "s2-data"),
        "/json" => (200, "Content-Type: application/json", "{\"v\":7}"),
        "/redir-same" => (302, "Location: /data", ""),
        "/redir2" => (302, "Location: /redir-same", ""),
        "/m" => (200, "Content-Type: text/plain", "m"),
        _ => (200, "Content-Type: text/html", "<title>283</title>"),
    });
    var fetch283 = new PageFetcher();
    using var view283 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch283), fetch283, networkGrant);
    await view283.NavigateAsync(new Uri($"http://127.0.0.1:{m283.Port}/"));
    string S283(string s) => view283.Evaluate(s) as string ?? "";
    async Task<string?> T283(string script)
    {
        view283.Evaluate("window.__x283 = 'pending';" + script);
        for (int i = 0; i < 200; i++)
        {
            view283.PumpScriptTasks();
            if (view283.Evaluate("window.__x283") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(S283("(function(){var o=[];o.push(new Request('http://127.0.0.1:9/x',{method:'patch'}).method);o.push(new Request('http://127.0.0.1:9/x',{method:'delete'}).method);o.push(new Request('http://127.0.0.1:9/x',{method:'CHICKEN'}).method);o.push(new Request('http://127.0.0.1:9/x',{method:'Egg'}).method);var t='';try{new Request('http://127.0.0.1:9/x',{method:'bad method'});}catch(e){t+=e.name;}try{new Request('http://127.0.0.1:9/x',{method:'Connect'});}catch(e){t+=e.name;}try{new Request('http://127.0.0.1:9/x',{method:''});}catch(e){t+=e.name;}return o.join(',')+'|'+t;})()")
        == "patch,DELETE,CHICKEN,Egg|TypeErrorTypeErrorTypeError", "297: PATCH keeps its case, the six normalise, the rest pass through; non-tokens and forbidden (any case) throw");
    Check(S283("(function(){var o='';try{new Request('http://u:p@127.0.0.1:9/x');}catch(e){o+=e.name;}o+='|';try{new Request('http://127.0.0.1:9/x');o+='ok';}catch(e){o+=e.name;}return o;})()")
        == "TypeError|ok", "297: a Request URL with credentials throws; without them constructs");
    Check(S283("(function(){var o='';try{new Request('/x283',{cache:'only-if-cached'});}catch(e){o+=e.name;}var r=new Request('/x283',{cache:'only-if-cached',mode:'same-origin'});return o+'|'+r.cache+','+r.mode;})()")
        == "TypeError|only-if-cached,same-origin", "297: only-if-cached requires same-origin mode");
    Check(S283("(function(){var same=new Request('/p283').url;var o=[];var d=new Request('http://127.0.0.1:9/x');o.push(d.referrer);o.push(d.referrerPolicy);o.push(new Request('http://127.0.0.1:9/x',{referrer:''}).referrer===''?'empty':'NONEMPTY');o.push(new Request('http://127.0.0.1:9/x',{referrer:same}).referrer===same?'same':'DIFFERENT');o.push(new Request('http://127.0.0.1:9/x',{referrer:'https://other.test/p'}).referrer);o.push(new Request('http://127.0.0.1:9/x',{referrer:'about:client'}).referrer);try{new Request('http://127.0.0.1:9/x',{referrer:'http://'});o.push('NO-THROW');}catch(e){o.push(e.name);}var b=new Request('http://127.0.0.1:9/x',{referrer:same,referrerPolicy:'no-referrer'});var r2=new Request(b,{method:'POST',body:'x'});o.push(r2.referrer==='about:client'&&r2.referrerPolicy===''?'reset':'KEPT');var r3=new Request(b);o.push(r3.referrer===same&&r3.referrerPolicy==='no-referrer'?'kept':'LOST');return o.join('|');})()")
        == "about:client||empty|same|about:client|about:client|TypeError|reset|kept", "297: referrer defaults, processing, getter mapping, and non-empty-init reset");
    Check(S283("(function(){var same=new Request('/p283').url;var b=new Request(same,{referrerPolicy:'origin'});var r=new Request(b,{referrer:same});return (r.referrer===same?'same':'DIFFERENT')+'|'+r.referrerPolicy;})()")
        == "same|", "297: init referrer alone still resets the copied referrer policy");
    Check(S283("(function(){var same=new Request('/p283').url;var b=new Request(same,{referrerPolicy:'origin'});var r=new Request(b,{referrer:same,referrerPolicy:'no-referrer'});return (r.referrer===same?'same':'DIFFERENT')+'|'+r.referrerPolicy;})()")
        == "same|no-referrer", "297: init referrer plus referrerPolicy override the reset together");
    Check(S283("(function(){var r=new Request('http://127.0.0.1:9/x',{referrerPolicy:'origin'});return [r.destination,r.isReloadNavigation,r.isHistoryNavigation,r.duplex,r.referrerPolicy].join('|');})()")
        == "|false|false|half|origin", "297: destination, reload/history flags, duplex and referrerPolicy read defaults");
    Check(await T283("(async () => { var r = Response.json({a:1}); var o = r.status+'|'+(await r.text())+'|'+r.headers.get('content-type'); var r2 = Response.json([1], {status:201, headers:{'Content-Type':'text/x'}}); o+='|'+r2.status+'|'+(await r2.text())+'|'+r2.headers.get('content-type')+'|'+r2.type; var e=''; try{Response.json('x',{status:204});}catch(er){e+=er.name;} try{var c={};c.self=c;Response.json(c);}catch(er){e+=er.name;} try{Response.json(undefined);}catch(er){e+=er.name;} try{Response.json('x',5);}catch(er){e+=er.name;} window.__x283 = o+'|'+e; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "200|{\"a\":1}|application/json|201|[1]|text/x|default|TypeErrorTypeErrorTypeErrorTypeError", "297: Response.json() serialises, defaults the content type, applies init, and validates");
    Check(S283("(function(){var rd=Response.redirect('/r283');var o=rd.status+'|'+rd.headers.get('location').endsWith('/r283');try{rd.headers.set('a','b');o+='|NO-THROW';}catch(e){o+='|'+e.name;}try{rd.headers.append('a','b');o+='|NO-THROW';}catch(e){o+='|'+e.name;}try{Response.redirect('/x',200);}catch(e){o+='|'+e.name;}return o;})()")
        == "302|true|TypeError|TypeError|RangeError", "297: redirect responses are immutable with a readable Location; bad status is a RangeError");
    Check(S283("(function(){var b=new Request('http://127.0.0.1:9/x',{method:'POST',body:'b',credentials:'include',mode:'same-origin',redirect:'manual',cache:'no-store',referrerPolicy:'origin',keepalive:true,duplex:'half'});var c=b.clone();var o=[c.method,c.credentials,c.mode,c.redirect,c.cache,c.duplex,c.keepalive,c.referrerPolicy,c.referrer].join('|');o+='|'+(c.headers===b.headers?'SAME':'diff')+'|'+c.url.endsWith('/x')+'|'+c.bodyUsed;var e=Response.error();try{e.clone().headers.set('a','b');o+='|NO-THROW';}catch(er){o+='|'+er.name;}return o;})()")
        == "POST|include|same-origin|manual|no-store|half|true|origin|about:client|diff|true|false|TypeError", "297: Request clones copy every field; error-response clones stay immutable");
    Check(S283("(function(){var o='';var r=new Response('x',{statusText:'caf\\u00e9'});o+=r.statusText.length+'|';try{new Response('x',{statusText:'a\\nb'});}catch(e){o+=e.name;}o+='|';try{new Response('x',{statusText:'a\\x7fb'});}catch(e){o+=e.name;}o+='|';try{new Response('x',{status:204});o+='NO-THROW';}catch(e){o+=e.name;}o+='|';try{new Response('x',{status:103});o+='NO-THROW';}catch(e){o+=e.name;}o+='|'+new Response(null,{status:204}).status;return o;})()")
        == "4|TypeError|TypeError|TypeError|RangeError|204", "297: statusText allows obs-text but not newlines/DEL; null-body statuses reject bodies (103 fails at init range)");
    Check(S283("(function(){var r=new Response('x');var o=(r.body===null)+'|'+(typeof r.textStream);var q=new Request('http://127.0.0.1:9/x');return o+'|'+(q.body===null)+'|'+(typeof q.textStream);})()")
        == "true|undefined|true|undefined", "297: without streams the body getter reads null and textStream() is absent");
    Check(await T283("(async () => { var r = await fetch('/data'); var o=''; try{r.headers.set('a','b');o+='A';}catch(e){o+=e.name;} try{r.headers.append('a','b');o+='D';}catch(e){o+=e.name;} try{r.headers.delete('content-type');o+='X';}catch(e){o+=e.name;} o+='|'+r.headers.get('content-type'); try{r.clone().headers.set('a','b');o+='|NO-THROW';}catch(e){o+='|'+e.name;} window.__x283 = o; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "TypeErrorTypeErrorTypeError|text/plain|TypeError", "297: fetch() network responses carry immutable headers, clone included");
    Check(await T283("(async () => { var r=new Request('http://127.0.0.1:9/x'); var t=await r.text(); var b=await r.bytes(); var bl=await r.blob(); var ab=await r.arrayBuffer(); var j=''; try{await r.clone().json();}catch(e){j=e.name;} var f=''; try{await r.clone().formData();}catch(e){f=e.name;} window.__x283 = t.length+'|'+b.length+'|'+bl.size+','+bl.type+'|'+ab.byteLength+'|'+j+'|'+f+'|'+r.bodyUsed; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "0|0|0,|0|SyntaxError|TypeError|false", "297: bodiless Request consumption resolves empty; bytes() gives a Uint8Array");
    Check(await T283("(async () => { var r=new Response('hi'); var u=await r.bytes(); var o=(u instanceof Uint8Array)+'|'+u.length+'|'+u[0]+'|'+r.bodyUsed; var r2=new Response('x',{headers:{'Content-Type':'TEXT/HTML; Charset=UTF-8'}}); var bl=await r2.blob(); o+='|'+bl.type+'|'+bl.size; var r3=new Response('y'); r3.headers.delete('content-type'); var bl3=await r3.blob(); window.__x283 = o+'|'+bl3.type; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "true|2|104|true|text/html; Charset=UTF-8|1|", "297: blob() types from the live headers, essence-lowercased; deleted reads empty");
    Check(await T283("(async () => { var o=''; try{await fetch();}catch(e){o+=e.name;} try{await fetch('http://u:p@127.0.0.1:" + m283.Port + "/data');}catch(e){o+='|'+e.name;} try{await fetch('/data',{method:'bad method'});}catch(e){o+='|'+e.name;} try{await fetch('/data',{cache:'only-if-cached'});}catch(e){o+='|'+e.name;} try{await fetch('http://');}catch(e){o+='|'+e.name;} try{new Request(new Request('/data',{method:'POST',body:'x'}),{method:'GET'});}catch(e){o+='|'+e.name;} window.__x283 = o; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "TypeError|TypeError|TypeError|TypeError|TypeError|TypeError", "297: fetch() runs Request construction; its failures reject the promise");
    Check(await T283("(async () => { var b=new Request('/m',{method:'POST',body:'a',credentials:'include'}); var r=await fetch(b,{method:'DELETE'}); window.__x283 = (await r.text())+'|'+r.type; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "m|basic", "297: fetch(Request, init) overrides the method and keeps the body");
    {
        // The transport writes Content-Type through
        // MediaTypeHeaderValue, which normalises spacing/casing
        // ("text/plain; charset=utf-8"); the pin compares meaning,
        // not .NET's serialisation.
        static string Norm283(string? s) => (s ?? "").Replace(" ", "").ToLowerInvariant();
        var del = m283.Requests.Where(r => r.Path == "/m" && r.Method == "DELETE").ToList();
        Check(del.Count == 1 && System.Text.Encoding.UTF8.GetString(del[0].Body ?? []) == "a"
            && Norm283(del[0].ContentType) == "text/plain;charset=utf-8",
            "297: the override DELETE carried the copied string body with its default content type");
    }
    Check(await T283("(async () => { await fetch('/m',{method:'POST',body:'s'}); await fetch('/m',{method:'POST',body:new URLSearchParams('a=1')}); await fetch('/m',{method:'POST',body:new Blob(['xy'],{type:'text/csv'})}); await fetch('/m',{method:'POST',body:new Blob(['z'])}); await fetch('/m',{method:'POST',headers:{'Content-Type':'text/xml'},body:'s2'}); window.__x283 = 'sent'; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "sent", "297: one POST per body kind reaches the server");
    {
        static string Norm283b(string? s) => (s ?? "").Replace(" ", "").ToLowerInvariant();
        var posts = m283.Requests.Where(r => r.Path == "/m" && r.Method == "POST").ToList();
        Check(posts.Count == 5
            && Norm283b(posts[0].ContentType) == "text/plain;charset=utf-8" && System.Text.Encoding.UTF8.GetString(posts[0].Body ?? []) == "s"
            && Norm283b(posts[1].ContentType) == "application/x-www-form-urlencoded;charset=utf-8" && System.Text.Encoding.UTF8.GetString(posts[1].Body ?? []) == "a=1"
            && Norm283b(posts[2].ContentType) == "text/csv" && System.Text.Encoding.UTF8.GetString(posts[2].Body ?? []) == "xy"
            && string.IsNullOrEmpty(posts[3].ContentType) && System.Text.Encoding.UTF8.GetString(posts[3].Body ?? []) == "z"
            && Norm283b(posts[4].ContentType) == "text/xml" && System.Text.Encoding.UTF8.GetString(posts[4].Body ?? []) == "s2",
            "297: the wire Content-Types are the per-kind defaults (none for a typeless Blob) with explicit winning");
    }
    // The patch arm of the old pin passed via the fixture's method
    // refusal, not product behaviour, so it is dropped here (the
    // Request-object 'patch' case-keeping stays pinned above); the
    // wire note lives on checklist row B8.
    var deleteWireBefore = m283.Requests.Count(r => r.Path == "/m" && r.Method == "DELETE");
    Check(await T283("(async () => { var r=await fetch('/m',{method:'delete'}); var o=await r.text(); try{await fetch('/data',{method:'Connect'});}catch(e){o+='|'+e.name;} window.__x283 = o; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "m|TypeError" && m283.Requests.Count(r => r.Path == "/m" && r.Method == "DELETE") == deleteWireBefore + 1,
        "297: delete resolves and arrives normalised as DELETE; a forbidden method rejects at construction");
    Check(await T283("(async () => { var r=await fetch('/redir2'); var o=(await r.text())+'|'+r.redirected+'|'+r.url.endsWith('/data'); var e=''; try{await fetch('/redir-same',{redirect:'error'});}catch(ex){e=ex.name;} var m=await fetch('/redir-same',{redirect:'manual'}); var d=await fetch('/data',{redirect:'manual'}); window.__x283 = o+'|'+e+'|'+m.status+'|'+m.type+'|'+d.status+'|'+d.type; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "s2-data|true|true|TypeError|0|opaqueredirect|200|basic", "297: follow resolves the chain, error rejects, manual answers opaqueredirect");
    Check(await T283("(async () => { var b=new Request('/data',{method:'POST',body:'x'}); await b.text(); var o=''; try{await fetch(b);}catch(e){o+=e.name;} try{new Request(b);}catch(e){o+='|'+e.name;} window.__x283 = o; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "TypeError|TypeError", "297: a consumed Request body rejects fetch() and re-construction");
    Check(await T283("(async () => { var b=new Request('/data',{credentials:'include',mode:'same-origin'}); var o=b.credentials+'|'+b.mode; var r=await fetch(b); o+='|'+(await r.text()); var b2=new Request(b,{credentials:'omit'}); window.__x283 = o+'|'+b2.credentials+'|'+b2.mode; })().catch(e => window.__x283 = 'UNCAUGHT:'+e.name)")
        == "include|same-origin|s2-data|omit|same-origin", "297: mode and credentials survive Request copies into fetch()");
    Console.WriteLine("Browser fetch-api checks passed");
}
else Console.WriteLine("297: skipped (no Lexbor/JSC)");
    }

    // ---- 298. The CORS protocol (checklist-fetch-cors.md, live
    internal static async Task Section298()
    {
// ---- 298. The CORS protocol (checklist-fetch-cors.md, live
// fetch.spec.whatwg.org text 2026-12-09): origin serialisation is
// PageOrigin (section 35); the Origin emission matrix,
// CORS-safelisted determination over surface-1 tables, the
// preflight trigger/cache/validation, the CORS check, the
// credentials x mode x hop matrix, redirect hop rules, tainting
// and header exposure, and the no-cors mode — over two loopback
// origins with the servers' request records as evidence.
Check(FetchHeaderRules.IsCorsSafelistedMethod("GET")
    && FetchHeaderRules.IsCorsSafelistedMethod("HEAD")
    && FetchHeaderRules.IsCorsSafelistedMethod("POST")
    && !FetchHeaderRules.IsCorsSafelistedMethod("get")
    && !FetchHeaderRules.IsCorsSafelistedMethod("DELETE")
    && !FetchHeaderRules.IsCorsSafelistedMethod("PATCH")
    && !FetchHeaderRules.IsCorsSafelistedMethod("CHICKEN"),
    "298: CORS-safelisted methods are exactly GET/HEAD/POST, case-sensitively");
Check(FetchHeaderRules.IsCorsNonWildcardRequestHeaderName("Authorization")
    && FetchHeaderRules.IsCorsNonWildcardRequestHeaderName("AUTHORIZATION")
    && !FetchHeaderRules.IsCorsNonWildcardRequestHeaderName("X-Custom"),
    "298: the CORS non-wildcard request-header name is Authorization");
Check(FetchHeaderRules.IsRequestBodyHeaderName("Content-Type")
    && FetchHeaderRules.IsRequestBodyHeaderName("content-encoding")
    && !FetchHeaderRules.IsRequestBodyHeaderName("X-Custom")
    && !FetchHeaderRules.IsRequestBodyHeaderName("Authorization"),
    "298: the request-body-header names stripped on a method rewrite");
Check(FetchHeaderRules.CorsUnsafeRequestHeaderNames(
        [new KeyValuePair<string, string>("X-Custom", "1"), new KeyValuePair<string, string>("Accept", "text/html")])
        .SequenceEqual(["x-custom"])
    && FetchHeaderRules.CorsUnsafeRequestHeaderNames(
        [new KeyValuePair<string, string>("Accept", "text/html"), new KeyValuePair<string, string>("Content-Type", "text/plain")]).Count == 0
    && FetchHeaderRules.CorsUnsafeRequestHeaderNames(
        [new KeyValuePair<string, string>("X-B", "1"), new KeyValuePair<string, string>("X-A", "1")])
        .SequenceEqual(["x-a", "x-b"])
    && FetchHeaderRules.CorsUnsafeRequestHeaderNames(
        [new KeyValuePair<string, string>("Accept", new string('a', 600)), new KeyValuePair<string, string>("Accept-Language", new string('b', 600))])
        .SequenceEqual(["accept", "accept-language"]),
    "298: CORS-unsafe names are the non-safelisted set, sorted lowercase, with the 1024 budget retiring the rest");
{
    var cover284 = new CorsPreflightCache();
    Check(!cover284.CoversMethod("http://a/", "http://a/x", false, "PUT")
        && !cover284.CoversHeader("http://a/", "http://a/x", false, "x-t"),
        "298: an empty preflight cache covers nothing");
    cover284.Store("http://a/", "http://a/x", false, ["PUT"], ["X-T"], 3600);
    Check(cover284.CoversMethod("http://a/", "http://a/x", false, "PUT")
        && !cover284.CoversMethod("http://a/", "http://a/x", false, "DELETE")
        && cover284.CoversHeader("http://a/", "http://a/x", false, "x-t")
        && cover284.CoversHeader("http://a/", "http://a/x", false, "X-T")
        && !cover284.CoversHeader("http://a/", "http://a/x", false, "x-u")
        && !cover284.CoversMethod("http://a/", "http://a/other", false, "PUT")
        && !cover284.CoversHeader("http://a/", "http://a/x", true, "x-t"),
        "298: stored method/header entries match per (origin, URL, credentials)");
    cover284.Store("http://a/", "http://a/y", false, ["*"], ["*"], 3600);
    Check(cover284.CoversMethod("http://a/", "http://a/y", false, "DELETE")
        && cover284.CoversHeader("http://a/", "http://a/y", false, "x-any")
        && !cover284.CoversHeader("http://a/", "http://a/y", false, "authorization"),
        "298: a star method entry matches all methods; a star header entry matches all but Authorization");
    cover284.Clear("http://a/", "http://a/x");
    Check(!cover284.CoversMethod("http://a/", "http://a/x", false, "PUT")
        && cover284.CoversMethod("http://a/", "http://a/y", false, "DELETE"),
        "298: clearing drops one (origin, URL) pair and keeps the rest");
    var exp284 = new CorsPreflightCache();
    exp284.Store("http://a/", "http://a/z", false, ["PUT"], [], 0);
    Check(!exp284.CoversMethod("http://a/", "http://a/z", false, "PUT"),
        "298: a zero max-age entry is already expired");
    Check(CorsPreflightCache.ParseMaxAge([]) == 5
        && CorsPreflightCache.ParseMaxAge([new KeyValuePair<string, string>("Access-Control-Max-Age", "60")]) == 60
        && CorsPreflightCache.ParseMaxAge([new KeyValuePair<string, string>("Access-Control-Max-Age", "xx")]) == 5
        && CorsPreflightCache.ImposedMaxAgeSeconds == 86400,
        "298: max-age defaults to 5 when absent or unparseable; the imposed limit is 86400");
}
Check(CorsPolicy.EvaluatePreflight(
        [new KeyValuePair<string, string>("Access-Control-Allow-Origin", "http://a/"),
         new KeyValuePair<string, string>("Access-Control-Allow-Methods", "PUT"),
         new KeyValuePair<string, string>("Access-Control-Allow-Headers", "X-Custom")],
        "http://a/", "POST", ["x-custom"], credentials: false).Ok,
    "298: a safelisted POST need not be listed in Allow-Methods on a header-triggered preflight");
Check(!CorsPolicy.EvaluatePreflight(
        [new KeyValuePair<string, string>("Access-Control-Allow-Origin", "http://a/"),
         new KeyValuePair<string, string>("Access-Control-Allow-Methods", "PUT")],
        "http://a/", "DELETE", [], credentials: false).Ok,
    "298: an unlisted non-safelisted method fails the preflight without a wildcard");
// __284_WIRE__
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // B's grant headers name A's origin, whose port exists only
    // once A is constructed; the responder closures read the
    // variables per request, by which time they are assigned (the
    // section-34 pattern).
    string aOrigin284 = "";
    var aPort284 = 0;
    var bPort284 = 0;
    using var fetchB284 = new MiniHttpServer(path => path switch
    {
        "/simple" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-simple"),
        "/echo" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-echo"),
        "/echo-cred" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Credentials: true", "b-cred"),
        "/echo-nocred" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-nocred"),
        "/wild" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-wild"),
        "/none" => (200, "Content-Type: text/plain", "b-none"),
        "/put" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-put"),
        "/put2" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-put2"),
        "/put-redir" => (302, $"Location: http://127.0.0.1:{bPort284}/put2", ""),
        "/pre-nomethod" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-nm"),
        "/star" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-star"),
        "/range" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-range-0123456789"),
        "/range-wide" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-rangewide"),
        "/max0" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-max0"),
        "/pre-fail" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "b-neversent"),
        "/redir-cross" => (302, $"Location: http://127.0.0.1:{aPort284}/data", ""),
        "/redir-grant" => (302, $"Location: http://127.0.0.1:{aPort284}/granted", ""),
        "/redir-cred" => (302, $"Location: http://127.0.0.1:{aPort284}/cred-echo", ""),
        "/redir-userinfo" => (302, $"Location: http://u:p@127.0.0.1:{aPort284}/seen", ""),
        "/auth" => (302, $"Location: http://127.0.0.1:{aPort284}/seen", ""),
        "/nc-redir" => (302, $"Location: http://127.0.0.1:{bPort284}/simple", ""),
        "/post303" => (303, $"Location: http://127.0.0.1:{bPort284}/sfter", ""),
        "/sfter" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-after"),
        _ => (200, "Content-Type: text/html", "<title>b284</title>"),
    });
    using var fetchA284 = new MiniHttpServer(path => path switch
    {
        "/data" => (200, "Content-Type: text/plain", "a-data"),
        "/granted" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "a-granted"),
        "/seen" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "a-seen"),
        "/set-same" => (200, "Content-Type: text/plain\r\nSet-Cookie: same=1; Path=/", "set"),
        "/cred-echo" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin284}", "a-cred"),
        _ => (200, "Content-Type: text/html", "<title>a284</title>"),
    });
    aPort284 = fetchA284.Port;
    bPort284 = fetchB284.Port;
    aOrigin284 = $"http://127.0.0.1:{fetchA284.Port}";
    fetchB284.MethodResponder = (path, method) => (path, method) switch
    {
        ("/put", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: PUT\r\nAccess-Control-Allow-Headers: X-Token\r\nAccess-Control-Max-Age: 3600", ""),
        ("/put-redir", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: PUT\r\nAccess-Control-Allow-Headers: X-Token", ""),
        ("/put2", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: PUT\r\nAccess-Control-Allow-Headers: X-Token", ""),
        ("/pre-nomethod", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: PUT\r\nAccess-Control-Allow-Headers: X-Custom", ""),
        ("/star", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: *\r\nAccess-Control-Allow-Headers: *", ""),
        ("/range-wide", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: GET\r\nAccess-Control-Allow-Headers: Range", ""),
        ("/max0", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: DELETE\r\nAccess-Control-Max-Age: 0", ""),
        ("/auth", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: GET\r\nAccess-Control-Allow-Headers: Authorization, X-Custom", ""),
        ("/post303", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Headers: Content-Type", ""),
        ("/pre-fail", "OPTIONS") => (403, "Content-Type: text/plain", "denied"),
        _ => null,
    };
    fetchA284.MethodResponder = (path, method) => (path, method) switch
    {
        ("/seen", "OPTIONS") => (200, $"Access-Control-Allow-Origin: {aOrigin284}\r\nAccess-Control-Allow-Methods: GET\r\nAccess-Control-Allow-Headers: X-Custom", ""),
        _ => null,
    };
    var fetchHtml284 = $$"""
        <html><head><title>cors protocol tests</title></head><body><script>
        window.__r284 = {};
        async function t284(key, fn) { try { window.__r284[key] = await fn(); } catch (e) { window.__r284[key] = 'err:' + (e && e.name); } }
        window.__run284 = (async () => {
          var B = 'http://127.0.0.1:{{fetchB284.Port}}';
          await t284('putOk', async () => { var r = await fetch(B + '/put', { method: 'PUT', headers: { 'X-Token': 'abc' }, body: 'payload' }); return 'ok:' + (await r.text()); });
          await t284('putAgain', async () => { var r = await fetch(B + '/put', { method: 'PUT', headers: { 'X-Token': 'abc' }, body: 'p2' }); return 'ok:' + (await r.text()); });
          await t284('max0a', async () => { var r = await fetch(B + '/max0', { method: 'DELETE' }); return 'ok:' + (await r.text()); });
          await t284('max0b', async () => { var r = await fetch(B + '/max0', { method: 'DELETE' }); return 'ok:' + (await r.text()); });
          await t284('nomethod', async () => { var r = await fetch(B + '/pre-nomethod', { method: 'POST', headers: { 'X-Custom': '1' }, body: 'x' }); return 'ok:' + (await r.text()); });
          await t284('star', async () => { var r = await fetch(B + '/star', { method: 'PUT', headers: { 'X-Custom': '1' } }); return 'ok:' + (await r.text()); });
          await t284('starAuth', async () => { var r = await fetch(B + '/star', { method: 'PUT', headers: { 'Authorization': 'Bearer x' } }); return 'resolved'; });
          await t284('range', async () => { var r = await fetch(B + '/range', { headers: { 'Range': 'bytes=0-100' } }); return 'ok:' + (await r.text()); });
          await t284('rangeWide', async () => { var r = await fetch(B + '/range-wide', { headers: { 'Range': 'bytes=0-1,2-3' } }); return 'ok:' + (await r.text()); });
          await t284('redirCross', async () => { var r = await fetch(B + '/redir-cross'); return 'resolved:' + (await r.text()); });
          await t284('redirGrant', async () => { var r = await fetch(B + '/redir-grant'); return 's' + r.status + 't' + r.type + ':' + (await r.text()); });
          await t284('putRedir', async () => { var r = await fetch(B + '/put-redir', { method: 'PUT', headers: { 'X-Token': 'abc' } }); return 'ok:' + (await r.text()); });
          await t284('authStrip', async () => { var r = await fetch(B + '/auth', { headers: { 'Authorization': 'Bearer x', 'X-Custom': '1' } }); return 'ok:' + (await r.text()); });
          await t284('post303', async () => { var r = await fetch(B + '/post303', { method: 'POST', headers: { 'Content-Type': 'text/xml' }, body: '<x/>' }); return 'ok:' + (await r.text()); });
          await t284('credWild', async () => { var r = await fetch(B + '/wild', { credentials: 'include' }); return 'resolved'; });
          await t284('credEcho', async () => { var r = await fetch(B + '/echo-cred', { credentials: 'include' }); return 'ok:' + (await r.text()); });
          await t284('credNoCred', async () => { var r = await fetch(B + '/echo-nocred', { credentials: 'include' }); return 'resolved'; });
          await t284('samePost', async () => { var r = await fetch('/data', { method: 'POST', body: 'x' }); return 'ok:' + (await r.text()); });
          await t284('samePut', async () => { var r = await fetch('/data', { method: 'PUT', body: 'x' }); return 'ok:' + (await r.text()); });
          await t284('noRefPost', async () => { var r = await fetch(B + '/simple', { method: 'POST', body: 'x', mode: 'no-cors', referrerPolicy: 'no-referrer' }); return 's' + r.status + 't' + r.type; });
          await t284('refSame', async () => { var r = await fetch(B + '/echo', { method: 'POST', body: 'x', mode: 'no-cors', referrerPolicy: 'same-origin' }); return 's' + r.status + 't' + r.type; });
          await t284('samePostSO', async () => { var r = await fetch('/data', { method: 'POST', body: 'x', mode: 'same-origin' }); return 'ok:' + (await r.text()); });
          await t284('chainSet', async () => { var r = await fetch('/set-same'); return 'ok:' + (await r.text()); });
          await t284('chainDirect', async () => { var r = await fetch('/cred-echo'); return 'ok:' + (await r.text()); });
          await t284('chainRedir', async () => { var r = await fetch(B + '/redir-cred'); return 's' + r.status + 't' + r.type + ':' + (await r.text()); });
          await t284('userinfo', async () => { var r = await fetch(B + '/redir-userinfo'); return 'resolved'; });
          await t284('ncSame', async () => { var r = await fetch('/data', { mode: 'no-cors' }); return 's' + r.status + 't' + r.type + ':' + (await r.text()); });
          await t284('ncCross', async () => { var r = await fetch(B + '/simple', { mode: 'no-cors' }); return 's' + r.status + 't' + r.type + 'u' + r.url + ':' + (await r.text()); });
          await t284('ncPut', async () => { try { new Request(B + '/simple', { method: 'PUT', mode: 'no-cors' }); } catch (e) { return 'err:' + e.name; } return 'resolved'; });
          await t284('ncHdr', async () => { var q = new Request(B + '/simple', { headers: { 'X-Custom': '1' }, mode: 'no-cors' }); var g = q.headers.get('x-custom'); var r = await fetch(q); return 'g' + g + ':s' + r.status + 't' + r.type; });
          await t284('ncRange', async () => { var q = new Request(B + '/simple', { headers: { 'Range': 'bytes=0-1' }, mode: 'no-cors' }); return 'range:' + q.headers.get('range'); });
          await t284('ncManual', async () => { var r = await fetch(B + '/nc-redir', { mode: 'no-cors', redirect: 'manual' }); return 'resolved:' + r.status; });
          await t284('ncFollow', async () => { var r = await fetch(B + '/nc-redir', { mode: 'no-cors' }); return 's' + r.status + 't' + r.type + ':' + (await r.text()); });
          await t284('ncCopy', async () => { var b = new Request(B + '/echo', { mode: 'no-cors' }); var c = new Request(b); c.headers.append('X-Custom', '1'); return c.mode + '|' + c.headers.has('x-custom'); });
          await t284('preFail', async () => { var r = await fetch(B + '/pre-fail', { method: 'PUT', headers: { 'X-Token': 'abc' } }); return 'resolved'; });
          window.__r284.xhr = 'pending';
          var x = new XMLHttpRequest();
          x.onload = function() { window.__r284.xhr = 'ok:' + x.status + ':' + x.responseText; };
          x.onerror = function() { window.__r284.xhr = 'err'; };
          x.open('PUT', B + '/put');
          x.setRequestHeader('X-Token', 'abc');
          x.send();
          window.__r284.done = 'yes';
        })();
        </script></body></html>
        """;
    fetchA284.SetRoot(fetchHtml284);
    var fetchFetcher284 = new PageFetcher();
    using var view284 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetchFetcher284), fetchFetcher284, networkGrant);
    await view284.NavigateAsync(new Uri($"http://127.0.0.1:{fetchA284.Port}/"));
    async Task<string?> T284(string key)
    {
        for (int i = 0; i < 400; i++)
        {
            view284.PumpScriptTasks();
            if (view284.Evaluate($"window.__r284 && window.__r284.{key}") is string s && s != "pending") return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check(await T284("done") == "yes", "298: the CORS protocol fixture ran to completion");
    Check(await T284("putOk") == "ok:b-put" && await T284("putAgain") == "ok:b-put",
        "298: an unsafe PUT resolves, and its repeat is served from the preflight cache");
    var putOptions284 = fetchB284.Requests.Where(r => r.Path == "/put" && r.Method == "OPTIONS").ToList();
    Check(putOptions284.Count == 1
        && putOptions284[0].Headers.TryGetValue("Access-Control-Request-Method", out var acrm284) && acrm284 == "PUT"
        && putOptions284[0].Headers.TryGetValue("Access-Control-Request-Headers", out var acrh284) && acrh284 == "x-token"
        && putOptions284[0].Headers.TryGetValue("Accept", out var acc284) && acc284 == "*/*"
        && putOptions284[0].Origin == aOrigin284,
        "298: the preflight carries Origin, Accept */*, the method, and the comma-joined unsafe names");
    Check(fetchB284.Requests.Where(r => r.Method == "OPTIONS").All(r => r.Origin == aOrigin284),
        "298: every preflight carries the serialised page origin");
    Check(await T284("max0a") == "ok:b-max0" && await T284("max0b") == "ok:b-max0"
        && fetchB284.Requests.Count(r => r.Path == "/max0" && r.Method == "OPTIONS") == 2,
        "298: a zero max-age entry expires at once — two fetches preflight twice");
    Check(await T284("nomethod") == "ok:b-nm",
        "298: a header-triggered preflight passes a safelisted POST absent from Allow-Methods");
    Check(await T284("star") == "ok:b-star",
        "298: a star allow-list grants an unsafe method and header without credentials");
    Check((await T284("starAuth"))?.StartsWith("err") == true,
        "298: Authorization is not covered by a star allow-list");
    var starOptions284 = fetchB284.Requests.Where(r => r.Path == "/star" && r.Method == "OPTIONS").ToList();
    Check(starOptions284.Count == 2 && starOptions284[1].Headers.TryGetValue("Access-Control-Request-Headers", out var acrhStar284) && acrhStar284 == "authorization",
        "298: the failed star preflight clears its entries — the retry preflights again");
    Check(await T284("range") == "ok:b-range-0123456789"
        && !fetchB284.Requests.Any(r => r.Path == "/range" && r.Method == "OPTIONS"),
        "298: a single-range Range header is safelisted — no preflight");
    Check(await T284("rangeWide") == "ok:b-rangewide"
        && fetchB284.Requests.Count(r => r.Path == "/range-wide" && r.Method == "OPTIONS") == 1,
        "298: a multi-range Range header preflights and resolves under its grant");
    Check((await T284("redirCross"))?.StartsWith("err") == true
        && fetchB284.Requests.Any(r => r.Path == "/redir-cross")
        && fetchA284.Requests.Any(r => r.Path == "/data" && r.Method == "GET" && r.Origin == aOrigin284),
        "298: a cross-origin chain that returns same-origin is followed, then fails the final CORS check — both hops sent, the tainted final hop carrying Origin");
    Check(await T284("redirGrant") == "s200tcors:a-granted",
        "298: a returned chain with a final grant resolves as a cors response");
    Check(await T284("putRedir") == "ok:b-put2"
        && fetchB284.Requests.Count(r => r.Method == "OPTIONS" && (r.Path == "/put-redir" || r.Path == "/put2")) == 2,
        "298: a redirected unsafe hop re-preflights its own URL");
    var seenGets284 = fetchA284.Requests.Where(r => r.Path == "/seen" && r.Method == "GET").ToList();
    Check(await T284("authStrip") == "ok:a-seen" && seenGets284.Count == 1
        && seenGets284[0].Headers.TryGetValue("X-Custom", out var xc284) && xc284 == "1"
        && !seenGets284[0].Headers.ContainsKey("Authorization"),
        "298: a cross-origin redirect strips Authorization and keeps the other author headers");
    Check(await T284("post303") == "ok:b-after"
        && fetchB284.Requests.Count(r => r.Path == "/post303" && r.Method == "POST") == 1
        && fetchB284.Requests.Where(r => r.Path == "/sfter").ToList() is [{ Method: "GET", ContentType: null }],
        "298: a 303 rewrites POST to a contentless GET");
    var postPut284 = fetchB284.Requests.Single(r => r.Path == "/post303" && r.Method == "POST");
    Check(postPut284.Origin == aOrigin284,
        "298: an unsafe cors-mode hop carries the full origin");
    Check((await T284("credWild"))?.StartsWith("err") == true
        && await T284("credEcho") == "ok:b-cred"
        && (await T284("credNoCred"))?.StartsWith("err") == true,
        "298: the credentials matrix — wildcard and missing Allow-Credentials fail under include, echo plus Allow-Credentials resolves");
    var postData284 = fetchA284.Requests.Where(r => r.Path == "/data" && r.Method == "POST").ToList();
    Check(await T284("samePost") == "ok:a-data" && await T284("samePostSO") == "ok:a-data"
        && postData284.Count == 2 && postData284.All(r => r.Origin == aOrigin284),
        "298: a same-origin POST carries the origin under every mode");
    Check(await T284("samePut") == "ok:a-data"
        && !fetchA284.Requests.Any(r => r.Path == "/data" && r.Method == "OPTIONS"),
        "298: a same-origin unsafe request sends no preflight");
    var noRefPost284 = fetchB284.Requests.Single(r => r.Path == "/simple" && r.Method == "POST");
    Check(await T284("noRefPost") == "s0topaque" && noRefPost284.Origin == "null",
        "298: the no-referrer policy degrades a non-cors Origin to null");
    Check(await T284("refSame") == "s0topaque"
        && fetchB284.Requests.Single(r => r.Path == "/echo" && r.Method == "POST").Origin == "null",
        "298: the same-origin policy degrades a cross-origin non-cors Origin to null");
    var authOptions284 = fetchB284.Requests.Where(r => r.Path == "/auth" && r.Method == "OPTIONS").ToList();
    Check(authOptions284.Count == 1
        && authOptions284[0].Headers.TryGetValue("Access-Control-Request-Headers", out var acrhAuth284) && acrhAuth284 == "authorization,x-custom",
        "298: the unsafe names join the preflight header in sorted lowercase order");
    Check(fetchB284.Requests.Count(r => r.Path == "/post303" && r.Method == "OPTIONS") == 1,
        "298: an unsafe Content-Type preflights the POST it rides on");
    var credEchos284 = fetchA284.Requests.Where(r => r.Path == "/cred-echo").ToList();
    Check(await T284("chainSet") == "ok:set" && await T284("chainDirect") == "ok:a-cred"
        && await T284("chainRedir") == "s200tcors:a-cred"
        && credEchos284.Count == 2 && credEchos284[0].Cookie?.Contains("same=1") == true && credEchos284[1].Cookie is null,
        "298: credentials follow the sticky tainting — the returned same-origin hop of a cors-tainted chain sends no cookie");
    Check((await T284("userinfo"))?.StartsWith("err") == true
        && fetchA284.Requests.Count(r => r.Path == "/seen" && r.Method == "GET") == 1,
        "298: a redirect to a credentials-bearing URL fails before the hop is sent");
    Check(await T284("ncSame") == "s200tbasic:a-data",
        "298: a same-origin no-cors fetch resolves basic");
    Check(await T284("ncCross") == "s0topaqueu:",
        "298: a cross-origin no-cors fetch resolves opaque — status 0, empty url and body");
    Check(await T284("ncPut") == "err:TypeError",
        "298: a non-safelisted method with no-cors throws at construction");
    Check(await T284("ncHdr") == "gnull:s0topaque",
        "298: init headers are sanitised through request-no-cors — X-Custom is dropped, the fetch resolves opaque");
    Check(await T284("ncRange") == "range:null",
        "298: the privileged Range header is removed from a no-cors list");
    Check((await T284("ncManual"))?.StartsWith("err") == true,
        "298: no-cors with redirect manual is a network error (nothing is sent — the ncFollow pin below counts the path exactly once)");
    Check(await T284("ncFollow") == "s0topaque:"
        && fetchB284.Requests.Count(r => r.Path == "/nc-redir") == 1
        && fetchB284.Requests.Count(r => r.Path == "/simple" && r.Method == "GET") == 3,
        "298: a followed no-cors chain still resolves opaque (the three simple GETs are ncHdr, ncCross and this chain's hop)");
    Check(await T284("ncCopy") == "no-cors|false",
        "298: a copied no-cors Request keeps its mode and its request-no-cors guard");
    Check((await T284("preFail"))?.StartsWith("err") == true
        && fetchB284.Requests.Count(r => r.Path == "/pre-fail") == 1
        && fetchB284.Requests.Single(r => r.Path == "/pre-fail").Method == "OPTIONS",
        "298: a failed preflight rejects and the actual request is never sent");
    Check(await T284("xhr") == "ok:200:b-put"
        && fetchB284.Requests.Count(r => r.Path == "/put" && r.Method == "OPTIONS") == 1,
        "298: XHR rides the one CORS path — its unsafe PUT resolves, sharing the page's preflight cache entry");
    Console.WriteLine("Browser CORS protocol checks passed");
}
else Console.WriteLine("298: skipped (no Lexbor/JSC)");
    }
}
