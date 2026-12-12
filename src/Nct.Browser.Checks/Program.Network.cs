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

    // ---- 33. Private-network gate (docs/private-network-access-plan.md).
    internal static async Task Section033()
    {
// ---- 33. Private-network gate (docs/private-network-access-plan.md).
// The classifier and the rule are pure (resolver injected); the
// integration arm runs the real checked transport with the gate in
// scope, proving a denied hop is never sent and a permitted
// loopback hop connects through the pinned address set.
{
    Check(AddressClassifier.Classify(IPAddress.Parse("127.0.0.1")) == NetworkAddressClass.Loopback
        && AddressClassifier.Classify(IPAddress.Parse("127.53.0.1")) == NetworkAddressClass.Loopback,
        "private gate: 127/8 is loopback");
    Check(AddressClassifier.Classify(IPAddress.Parse("10.0.0.5")) == NetworkAddressClass.Private
        && AddressClassifier.Classify(IPAddress.Parse("172.16.0.1")) == NetworkAddressClass.Private
        && AddressClassifier.Classify(IPAddress.Parse("172.31.255.255")) == NetworkAddressClass.Private
        && AddressClassifier.Classify(IPAddress.Parse("192.168.1.1")) == NetworkAddressClass.Private,
        "private gate: RFC 1918 ranges are private");
    Check(AddressClassifier.Classify(IPAddress.Parse("172.15.0.1")) == NetworkAddressClass.Public
        && AddressClassifier.Classify(IPAddress.Parse("172.32.0.1")) == NetworkAddressClass.Public,
        "private gate: 172.16/12 boundaries are exact");
    Check(AddressClassifier.Classify(IPAddress.Parse("169.254.169.254")) == NetworkAddressClass.LinkLocal,
        "private gate: link-local includes the cloud metadata address");
    Check(AddressClassifier.Classify(IPAddress.Parse("0.0.0.0")) == NetworkAddressClass.ThisNetwork
        && AddressClassifier.Classify(IPAddress.Parse("8.8.8.8")) == NetworkAddressClass.Public
        && AddressClassifier.Classify(IPAddress.Parse("93.184.216.34")) == NetworkAddressClass.Public,
        "private gate: this-network and public classify");
    Check(AddressClassifier.Classify(IPAddress.Parse("::1")) == NetworkAddressClass.Loopback
        && AddressClassifier.Classify(IPAddress.Parse("fe80::1")) == NetworkAddressClass.LinkLocal
        && AddressClassifier.Classify(IPAddress.Parse("fd00::1")) == NetworkAddressClass.Private
        && AddressClassifier.Classify(IPAddress.Parse("::ffff:127.0.0.1")) == NetworkAddressClass.Loopback,
        "private gate: IPv6 classes, and IPv4-mapped IPv6 classifies as the mapped address");
    Check(AddressClassifier.ClassifySet([IPAddress.Parse("8.8.8.8"), IPAddress.Parse("192.168.0.1")]) == NetworkAddressClass.Private,
        "private gate: a mixed answer set classifies by its most private address (fail closed)");

    // The rule, with an injected resolver: names map to fixed sets.
    var table = new Dictionary<string, IPAddress[]>
    {
        ["pub.test"] = [IPAddress.Parse("93.184.216.34")],
        ["lan.test"] = [IPAddress.Parse("192.168.1.20")],
        ["meta.test"] = [IPAddress.Parse("169.254.169.254")],
    };
    Task<IPAddress[]> FakeResolve(string host, CancellationToken ct) =>
        Task.FromResult(IPAddress.TryParse(host, out var literal) ? [literal]
            : table.TryGetValue(host, out var set) ? set : [IPAddress.Parse("93.184.216.34")]);
    var publicGate = PrivateNetworkGate.ForPage(new Uri("http://pub.test/"), FakeResolve, allowPrivateOverride: false);
    Check(await ThrowsAsync<UnauthorizedAccessException>(publicGate(new Uri("http://lan.test/"), default)),
        "private gate: a public page may not request a private target");
    Check(await ThrowsAsync<UnauthorizedAccessException>(publicGate(new Uri("http://meta.test/"), default)),
        "private gate: a public page may not request a link-local target");
    Check((await publicGate(new Uri("http://pub.test/"), default)).Length == 1,
        "private gate: a public page may request a public target (and the vetted set is returned for pinning)");
    var loopbackGate = PrivateNetworkGate.ForPage(new Uri("http://127.0.0.1:9000/"), FakeResolve, allowPrivateOverride: false);
    Check((await loopbackGate(new Uri("http://lan.test/"), default)).Length == 1,
        "private gate: a loopback page may request a private target (home-lab use)");
    var overrideGate = PrivateNetworkGate.ForPage(new Uri("http://pub.test/"), FakeResolve, allowPrivateOverride: true);
    Check((await overrideGate(new Uri("http://lan.test/"), default)).Length == 1,
        "private gate: the explicit override disables the denial (pinning still applies)");

    // Integration: the real transport, gate in scope.
    using var pServer = new MiniHttpServer(path => path switch
    {
        "/data" => (200, "Content-Type: text/plain", "p-data"),
        _ => (200, "Content-Type: text/html", "<title>p</title>"),
    });
    var gateTransport = new PageFetcher();
    var deniedGate = PrivateNetworkGate.ForPage(new Uri("http://pub.test/"), FakeResolve, allowPrivateOverride: false);
    using (PageFetcher.BeginAddressGate(deniedGate))
    {
        Check(await ThrowsAsync<UnauthorizedAccessException>(gateTransport.FetchCheckedAsync(new Uri($"http://127.0.0.1:{pServer.Port}/data"), _ => { })),
            "private gate: a public page's loopback request is denied by the composed gate");
    }
    Check(pServer.Requests.Count == 0, "private gate: the denied request was never sent");
    var localGate = PrivateNetworkGate.ForPage(new Uri($"http://127.0.0.1:{pServer.Port}/"), allowPrivateOverride: false);
    using (PageFetcher.BeginAddressGate(localGate))
    {
        var okPage = await gateTransport.FetchCheckedAsync(new Uri($"http://127.0.0.1:{pServer.Port}/data"), _ => { });
        Check(okPage.StatusCode == 200 && Encoding.UTF8.GetString(okPage.Bytes) == "p-data",
            "private gate: a loopback page's loopback request connects through the pinned set");
        var byName = await gateTransport.FetchCheckedAsync(new Uri($"http://localhost:{pServer.Port}/data"), _ => { });
        Check(byName.StatusCode == 200, "private gate: a name target (localhost) resolves once, is vetted, and connects pinned");
    }
    Console.WriteLine("Browser private-network gate checks passed");
}
    }

    // ---- 34. CORS for script fetch (docs/cors-design.md). The policy
    internal static async Task Section034()
    {
// ---- 34. CORS for script fetch (docs/cors-design.md). The policy
// is pure; the integration arm runs two loopback servers (distinct
// ports = distinct origins) through the real transport and the
// real binding. The defining inversion from the old same-origin
// subset: a cross-origin request IS sent — CORS protects reading,
// not sending — and a response without a grant is discarded by
// the bridge, never exposed to script.
{
    static IReadOnlyList<KeyValuePair<string, string>> H(params (string, string)[] pairs) =>
        pairs.Select(p => new KeyValuePair<string, string>(p.Item1, p.Item2)).ToList();
    Check(CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://a.test")), "http://a.test", credentials: false),
        "cors: an exact origin echo allows");
    Check(CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "*")), "http://a.test", credentials: false),
        "cors: the wildcard allows without credentials");
    Check(!CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "*")), "http://a.test", credentials: true),
        "cors: the wildcard is invalid with credentials");
    Check(!CorsPolicy.Allows(H(), "http://a.test", credentials: false),
        "cors: a missing grant blocks");
    Check(!CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://a.test"), ("Access-Control-Allow-Origin", "http://b.test")), "http://a.test", credentials: false),
        "cors: conflicting grant values block (no first-wins)");
    Check(CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://a.test"), ("Access-Control-Allow-Origin", "http://a.test")), "http://a.test", credentials: false),
        "cors: a duplicated identical grant is one value");
    Check(!CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://other.test")), "http://a.test", credentials: false),
        "cors: a grant for another origin blocks");
    Check(CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://a.test"), ("Access-Control-Allow-Credentials", "true")), "http://a.test", credentials: true),
        "cors: credentials pass with an echo and Allow-Credentials");
    Check(!CorsPolicy.Allows(H(("Access-Control-Allow-Origin", "http://a.test")), "http://a.test", credentials: true),
        "cors: credentials without Allow-Credentials block");
    var filtered = CorsPolicy.ExposedHeaders(H(("Content-Type", "text/plain"), ("X-Secret", "yes"), ("X-Other", "no")), credentials: false);
    Check(filtered.Any(h => h.Key == "Content-Type") && !filtered.Any(h => h.Key == "X-Secret"),
        "cors: without an expose list only safelisted response headers are visible");
    var exposed = CorsPolicy.ExposedHeaders(H(("X-Secret", "yes"), ("Access-Control-Expose-Headers", "X-Secret")), credentials: false);
    Check(exposed.Any(h => h.Key == "X-Secret"), "cors: an exposed header becomes visible");
    Check(CorsPolicy.ExposedHeaders(H(("X-Any", "1"), ("Access-Control-Expose-Headers", "*")), credentials: false).Any(h => h.Key == "X-Any")
        && !CorsPolicy.ExposedHeaders(H(("X-Any", "1"), ("Access-Control-Expose-Headers", "*")), credentials: true).Any(h => h.Key == "X-Any"),
        "cors: expose-* applies only without credentials");

    if (JavaScriptCoreEngine.IsAvailable)
    {
        var aPort = 0;
        var aOrigin = "";
        using var corsB = new MiniHttpServer(path => path switch
        {
            "/star" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "b-star"),
            "/echo" => (200, $"Content-Type: text/plain\r\nAccess-Control-Allow-Origin: {aOrigin}\r\nAccess-Control-Expose-Headers: X-Secret\r\nX-Secret: yes\r\nX-Hidden: no", "b-echo"),
            "/none" => (200, "Content-Type: text/plain", "b-none"),
            "/wrong" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: http://wrong.test", "b-wrong"),
            "/set-cross" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *\r\nSet-Cookie: cross=1; Path=/", "set"),
            "/redir-to-a" => (302, $"Location: http://127.0.0.1:{aPort}/data", ""),
            _ => (200, "Content-Type: text/html", "<title>b</title><p>page b</p>"),
        });
        using var corsA = new MiniHttpServer(path => path switch
        {
            "/data" => (200, "Content-Type: text/plain", "a-data"),
            _ => (200, "Content-Type: text/html", "<title>a</title><p>page a</p>"),
        });
        aPort = corsA.Port;
        aOrigin = $"http://127.0.0.1:{corsA.Port}";
        var corsHtml = $$"""
            <html><head><title>cors tests</title></head><body><script>
            window.__r = {};
            async function t(name, url) {
              try { var resp = await fetch(url); window.__r[name] = 'ok:' + resp.status + ':' + (await resp.text()); window.__r[name + 'Secret'] = resp.headers.get('x-secret'); window.__r[name + 'Hidden'] = resp.headers.get('x-hidden'); }
              catch (e) { window.__r[name] = 'err'; }
            }
            window.__run = (async () => {
              await t('star', 'http://127.0.0.1:{{corsB.Port}}/star');
              await t('echo', 'http://127.0.0.1:{{corsB.Port}}/echo');
              await t('none', 'http://127.0.0.1:{{corsB.Port}}/none');
              await t('wrong', 'http://127.0.0.1:{{corsB.Port}}/wrong');
              await t('redirToA', 'http://127.0.0.1:{{corsB.Port}}/redir-to-a');
              await t('crossSet', 'http://127.0.0.1:{{corsB.Port}}/set-cross');
              await t('starAgain', 'http://127.0.0.1:{{corsB.Port}}/star');
              await t('sameData', '/data');
              try { await fetch('/data', { method: 'POST' }); window.__r.post = 'resolved'; } catch (e) { window.__r.post = 'err:' + e.name; }
              try { await fetch('/data', { headers: { 'X-A': '1' } }); window.__r.hdr = 'resolved'; } catch (e) { window.__r.hdr = 'err:' + e.name; }
            })();
            </script></body></html>
            """;
        corsA.SetRoot(corsHtml);
        var corsFetcher = new PageFetcher();
        using var corsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), corsFetcher), corsFetcher, networkGrant);
        await corsView.NavigateAsync(new Uri($"http://127.0.0.1:{corsA.Port}/"));
        async Task<string?> CResult(string key)
        {
            for (int i = 0; i < 200; i++)
            {
                corsView.PumpScriptTasks();
                if (corsView.Evaluate($"window.__r && window.__r.{key}") is string s) return s;
                await Task.Delay(25);
            }
            return null;
        }
        Check(await CResult("star") == "ok:200:b-star", "cors: a wildcard grant exposes the body");
        Check(await CResult("echo") == "ok:200:b-echo", "cors: an echoed-origin grant exposes the body");
        Check(await CResult("echoSecret") == "yes", "cors: an exposed response header is readable");
        Check(await CResult("sameData") == "ok:200:a-data" && corsView.Evaluate("window.__r.echoHidden") is null,
            "cors: an unexposed response header is filtered out");
        Check(await CResult("none") == "err", "cors: no grant rejects");
        Check(corsB.Requests.Any(r => r.Path == "/none"), "cors: the ungranted request WAS sent — CORS protects reading, not sending");
        Check(await CResult("wrong") == "err", "cors: a grant for a different origin rejects");
        Check(await CResult("redirToA") == "err"
            && corsB.Requests.Any(r => r.Path == "/redir-to-a")
            && corsA.Requests.Any(r => r.Path == "/data" && r.Method == "GET" && r.Origin == aOrigin),
            "cors: a cross-origin chain that returns same-origin is followed (de635ea corrected, surface 3) and then fails the final CORS check without a grant — both hops were sent, and the tainted final hop still carries Origin");
        Check(await CResult("crossSet") == "ok:200:set" && await CResult("starAgain") == "ok:200:b-star", "cors: the cross-origin cookie-setting fetch itself resolves under its grant");
        var starRequests = corsB.Requests.Where(r => r.Path == "/star").ToList();
        Check(starRequests.Count == 2 && starRequests.All(r => r.Cookie is null),
            "cors: cross-origin requests never carry cookies — the cross-origin Set-Cookie was not stored either");
        Check(starRequests.All(r => r.Origin == aOrigin), "cors: cross-origin requests carry the serialized Origin header");
        Check(corsA.Requests.Any(r => r.Path == "/data" && r.Origin is null), "cors: same-origin requests carry no Origin header in this slice");
        Check(await CResult("post") == "resolved", "cors: a same-origin POST fetch now executes (P3 — the earlier fail-closed rejection is superseded)");
        Check(await CResult("hdr") == "resolved", "cors: a same-origin fetch with author headers now executes (P3)");
        Console.WriteLine("Browser CORS checks passed");
    }
    else Console.WriteLine("Browser CORS integration skipped (JavaScriptCore unavailable)");
}
    }

    // ---- 299. CORS for subresource loading (checklist-fetch-subresource.md,
    internal static async Task Section299()
    {
// ---- 299. CORS for subresource loading (checklist-fetch-subresource.md,
// live Fetch + HTML spec texts 2026-12-09): per-destination fetch parameters
// (classic/module script, stylesheet, image, font), the crossorigin mapping,
// the response-side rule per mode, and the correction rows. Pure-C# pins
// first, then the two-origin wire block.
Check(SubresourceCorsMode.FromCrossoriginAttribute(null) == PageScriptCorsMode.None
    && SubresourceCorsMode.FromCrossoriginAttribute("anonymous") == PageScriptCorsMode.Anonymous
    && SubresourceCorsMode.FromCrossoriginAttribute("") == PageScriptCorsMode.Anonymous
    && SubresourceCorsMode.FromCrossoriginAttribute("USE-CREDENTIALS") == PageScriptCorsMode.UseCredentials
    && SubresourceCorsMode.FromCrossoriginAttribute("use-credentials") == PageScriptCorsMode.UseCredentials
    && SubresourceCorsMode.FromCrossoriginAttribute("bogus") == PageScriptCorsMode.Anonymous,
    "299: the crossorigin mapping is missing→None, use-credentials (any case)→UseCredentials, everything else present→Anonymous");
// __285_WIRE__
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    void C285(bool c, string name) => Check(c, name);
    string aOrigin285 = "";
    var aPort285 = 0;
    var bPort285 = 0;
    const string svg285 = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\" fill=\"red\"/></svg>";
    using var fetchB285 = new MiniHttpServer(path => path switch
    {
        "/js-nocors.js" => (200, "Content-Type: text/javascript", "window.__f285.jsNoCors='yes';"),
        "/js-anon.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: {aOrigin285}", "window.__f285.jsAnon='yes';"),
        "/js-anon-deny.js" => (200, "Content-Type: text/javascript", "window.__f285.jsAnonDeny='yes';"),
        "/js-cred.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: {aOrigin285}\r\nAccess-Control-Allow-Credentials: true", "window.__f285.jsCred='yes';"),
        "/js-credwild.js" => (200, "Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: *", "window.__f285.jsCredWild='yes';"),
        "/js-anonwild.js" => (200, "Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: *", "window.__f285.jsAnonWild='yes';"),
        "/js-redir.js" => (302, $"Location: http://127.0.0.1:{aPort285}/cookie-echo.js", ""),
        "/js-dyn.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: {aOrigin285}", "window.__f285.dynOk='yes';"),
        "/m-ok.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: {aOrigin285}", "window.__f285.mOk='yes';"),
        "/m-deny.js" => (200, "Content-Type: text/javascript", "window.__f285.mDeny='yes';"),
        "/m-cred.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: {aOrigin285}\r\nAccess-Control-Allow-Credentials: true", "window.__f285.mCred='yes';"),
        "/m-credwild.js" => (200, "Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: *", "window.__f285.mCredWild='yes';"),
        "/st-anon.css" => (200, $"Content-Type: text/css\r\nAccess-Control-Allow-Origin: {aOrigin285}", "#probe{color:rgb(10,20,30);}"),
        "/st-deny.css" => (200, "Content-Type: text/css", "#denyProbe{color:rgb(40,50,60);}"),
        "/st-plain.css" => (200, "Content-Type: text/css", "#plainProbe{color:rgb(70,80,90);}"),
        "/st-redir.css" => (302, $"Location: http://127.0.0.1:{aPort285}/cookie-echo.css", ""),
        "/img-ok.svg" => (200, "Content-Type: image/svg+xml", svg285),
        "/img-anon.svg" => (200, $"Content-Type: image/svg+xml\r\nAccess-Control-Allow-Origin: {aOrigin285}", svg285),
        "/img-deny.svg" => (200, "Content-Type: image/svg+xml", svg285),
        "/img-redir.svg" => (302, $"Location: http://127.0.0.1:{aPort285}/cookie-echo.svg", ""),
        "/f-deny.woff2" => (200, "Content-Type: font/woff2", "NOT-A-FONT-DENY"),
        "/f-grant.woff2" => (200, $"Content-Type: font/woff2\r\nAccess-Control-Allow-Origin: {aOrigin285}", "NOT-A-FONT-GRANT"),
        "/f-redir.woff2" => (302, $"Location: http://127.0.0.1:{aPort285}/cookie-echo-bin", ""),
        "/imp.css" => (200, "Content-Type: text/css", "#impProbe{color:rgb(41,51,61);}"),
        _ => (200, "Content-Type: text/html", "<title>b285</title>"),
    });
    using var fetchA285 = new MiniHttpServer(path => path switch
    {
        "/seed" => (200, "Content-Type: text/html", "<html><head><script src=\"/set-a.js\"></script></head><body>seed</body></html>"),
        "/set-a.js" => (200, "Content-Type: text/javascript\r\nSet-Cookie: acookie=1; Path=/", "window.__seeded='yes';"),
        "/local.js" => (200, "Content-Type: text/javascript", "window.__f285.localJs='yes';"),
        "/local.css" => (200, "Content-Type: text/css", "#localProbe{color:rgb(11,22,33);}"),
        "/cookie-echo.js" => (200, "Content-Type: text/javascript", "window.__f285.jsRedir='yes';"),
        "/cookie-echo.css" => (200, "Content-Type: text/css", "#redirProbe{color:rgb(21,32,43);}"),
        "/cookie-echo.svg" => (200, "Content-Type: image/svg+xml", svg285),
        "/cookie-echo-bin" => (200, "Content-Type: font/woff2", "NOT-A-FONT-REDIR"),
        "/f-local.woff2" => (200, "Content-Type: font/woff2", "NOT-A-FONT-LOCAL"),
        "/img-local.svg" => (200, "Content-Type: image/svg+xml", svg285),
        "/main-import.css" => (200, "Content-Type: text/css", "@import url(\"http://127.0.0.1:" + bPort285 + "/imp.css\");\n#importProbe{color:rgb(31,41,51);}"),
        _ => (200, "Content-Type: text/html", "<title>a285</title>"),
    });
    aPort285 = fetchA285.Port;
    bPort285 = fetchB285.Port;
    aOrigin285 = $"http://127.0.0.1:{fetchA285.Port}";
    var bBase285 = $"http://127.0.0.1:{fetchB285.Port}";
    var fetchHtml285 = $$"""
        <html><head><title>subresource cors tests</title>
        <link rel="stylesheet" href="/local.css">
        <link rel="stylesheet" href="{{bBase285}}/st-anon.css" crossorigin="anonymous">
        <link rel="stylesheet" href="{{bBase285}}/st-deny.css" crossorigin="anonymous">
        <link rel="stylesheet" href="{{bBase285}}/st-plain.css">
        <link rel="stylesheet" href="{{bBase285}}/st-redir.css" crossorigin="anonymous">
        <link rel="stylesheet" href="/main-import.css">
        <style>
        @font-face { font-family: 'DenyFont'; src: url('{{bBase285}}/f-deny.woff2') format('woff2'); }
        @font-face { font-family: 'GrantFont'; src: url('{{bBase285}}/f-grant.woff2') format('woff2'); }
        @font-face { font-family: 'RedirFont'; src: url('{{bBase285}}/f-redir.woff2') format('woff2'); }
        @font-face { font-family: 'LocalFont'; src: url('/f-local.woff2') format('woff2'); }
        </style>
        <script>window.__f285 = {};</script>
        <script src="/local.js"></script>
        <script src="{{bBase285}}/js-nocors.js"></script>
        <script src="{{bBase285}}/js-anon.js" crossorigin="anonymous"></script>
        <script src="{{bBase285}}/js-anon-deny.js" crossorigin="anonymous"></script>
        <script src="{{bBase285}}/js-cred.js" crossorigin="use-credentials"></script>
        <script src="{{bBase285}}/js-credwild.js" crossorigin="use-credentials"></script>
        <script src="{{bBase285}}/js-anonwild.js" crossorigin="anonymous"></script>
        <script src="{{bBase285}}/js-redir.js"></script>
        <script type="module" src="{{bBase285}}/m-ok.js"></script>
        <script type="module" src="{{bBase285}}/m-deny.js"></script>
        <script type="module" src="{{bBase285}}/m-cred.js" crossorigin="use-credentials"></script>
        <script type="module" src="{{bBase285}}/m-credwild.js" crossorigin="use-credentials"></script>
        </head><body>
        <div id="probe">p</div><div id="plainProbe">p</div><div id="denyProbe">d</div><div id="localProbe">l</div><div id="redirProbe">r</div><div id="importProbe">i</div><div id="impProbe">m</div>
        <img id="imgOk" src="{{bBase285}}/img-ok.svg">
        <img id="imgAnon" src="{{bBase285}}/img-anon.svg" crossorigin="anonymous">
        <img id="imgDeny" src="{{bBase285}}/img-deny.svg" crossorigin="anonymous">
        <img id="imgRedir" src="{{bBase285}}/img-redir.svg" crossorigin="anonymous">
        <img id="imgLocal" src="/img-local.svg">
        <script>
        var s285 = document.createElement('script');
        s285.crossOrigin = 'anonymous';
        s285.src = '{{bBase285}}/js-dyn.js';
        document.head.appendChild(s285);
        </script>
        </body></html>
        """;
    fetchA285.SetRoot(fetchHtml285);
    var fetchFetcher285 = new PageFetcher();
    using var view285 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetchFetcher285), fetchFetcher285, networkGrant);
    await view285.NavigateAsync(new Uri($"http://127.0.0.1:{fetchA285.Port}/seed"));
    await view285.NavigateAsync(new Uri($"http://127.0.0.1:{fetchA285.Port}/"));
    async Task<string?> E285(string expr)
    {
        for (int i = 0; i < 400; i++)
        {
            view285.PumpScriptTasks();
            if (view285.Evaluate($"window.__f285 && window.__f285.{expr}") is string s) return s;
            await Task.Delay(25);
        }
        return null;
    }
    string? Css285(string id) => view285.Evaluate($"(function(){{ try {{ var el = document.getElementById('{id}'); if (!el) return 'NOEL'; var cs = getComputedStyle(el); if (!cs) return 'NOCS'; return String(cs.color); }} catch (e) {{ return 'ERR:' + (e && e.name); }} }})()") as string;
    for (int i = 0; i < 400 && !(view285.ImageDiagnostics.Any(d => d.Contains("img-deny")) || view285.ImageCount >= 5); i++)
    {
        view285.PumpScriptTasks();
        await Task.Delay(25);
    }
    for (int i = 0; i < 800 && (view285.ResourcesPending || new[] { "DenyFont", "GrantFont", "LocalFont", "RedirFont" }.Any(f => !view285.StyleDiagnostics.Any(d => d.Contains(f)))); i++)
    {
        view285.PumpScriptTasks();
        await Task.Delay(25);
    }
    // __285_PINS__ (gate mode: C285 throws on the first failure)
    C285(await E285("localJs") == "yes",
        "299: a same-origin classic script executes");
    C285(await E285("jsNoCors") == "yes",
        "299: a cross-origin classic script without crossorigin executes with no grant (no-cors used-but-opaque)");
    C285(fetchB285.Requests.Any(r => r.Path == "/js-nocors.js" && r.Origin is null),
        "299: a no-cors classic GET sends no Origin");
    var jsAnon285 = fetchB285.Requests.Where(r => r.Path == "/js-anon.js").ToList();
    C285(await E285("jsAnon") == "yes" && jsAnon285.Count == 1 && jsAnon285[0].Origin == aOrigin285,
        "299: a crossorigin=anonymous script with a grant executes and carries the page origin");
    C285(await E285("jsAnonDeny") is null
        && view285.ScriptDiagnostics.Any(d => d.Contains("js-anon-deny") && d.Contains("CORS")),
        "299: a crossorigin script without a grant fails as a resource error and never executes");
    C285(await E285("jsCred") == "yes",
        "299: a crossorigin=use-credentials script with a grant plus Allow-Credentials executes");
    C285(await E285("jsCredWild") is null
        && view285.ScriptDiagnostics.Any(d => d.Contains("js-credwild")),
        "299: a credentialed script against a wildcard grant fails (no * under credentials)");
    C285(await E285("jsAnonWild") == "yes",
        "299: an anonymous script against a wildcard grant executes");
    var jsRedirA285 = fetchA285.Requests.Where(r => r.Path == "/cookie-echo.js").ToList();
    C285(await E285("jsRedir") == "yes" && jsRedirA285.Count == 1 && jsRedirA285[0].Cookie?.Contains("acookie=1") == true,
        "299: a no-cors redirect chain back home stays credentialed (the A hop carries the cookie)");
    C285(fetchA285.Requests.Any(r => r.Path == "/local.css" && r.Cookie?.Contains("acookie=1") == true),
        "299: the seeded A cookie rides same-origin subresource loads (control)");
    var cssRedirA285 = fetchA285.Requests.Where(r => r.Path == "/cookie-echo.css").ToList();
    C285(Css285("redirProbe") == "rgb(21,32,43)" && cssRedirA285.Count == 1 && cssRedirA285[0].Cookie is null,
        "299: an anonymous stylesheet chain that returns home applies, with the home hop uncredentialed (sticky same-origin)");
    C285(await E285("dynOk") == "yes",
        "299: a dynamic crossorigin=anonymous script with a grant executes");
    C285(await E285("mOk") == "yes",
        "299: a module script with a grant evaluates");
    C285(await E285("mDeny") is null
        && view285.ScriptDiagnostics.Any(d => d.Contains("m-deny")),
        "299: a module script without a grant fails and never evaluates");
    var mCred285 = fetchB285.Requests.Where(r => r.Path == "/m-cred.js").ToList();
    C285(await E285("mCred") == "yes" && mCred285.Count == 1 && mCred285[0].Origin == aOrigin285,
        "299: a crossorigin=use-credentials module carries the page origin and evaluates under the credentialed grant");
    C285(await E285("mCredWild") is null
        && view285.ScriptDiagnostics.Any(d => d.Contains("m-credwild")),
        "299: a credentialed module against a wildcard grant fails (no * under credentials)");
    C285(Css285("probe") == "rgb(10,20,30)",
        "299: a crossorigin=anonymous stylesheet with a grant applies");
    C285(Css285("denyProbe") != "rgb(40,50,60)"
        && view285.StyleDiagnostics.Any(d => d.Contains("st-deny")),
        "299: a crossorigin stylesheet without a grant is not applied and is diagnosed");
    C285(Css285("plainProbe") == "rgb(70,80,90)",
        "299: a cross-origin stylesheet without crossorigin applies with no grant (no-cors used-but-opaque)");
    C285(Css285("importProbe") == "rgb(31,41,51)" && Css285("impProbe") == "rgb(41,51,61)",
        "299: a cross-origin @import without a grant is still imported and applied (no CORS protocol)");
    C285(Css285("localProbe") == "rgb(11,22,33)",
        "299: a same-origin stylesheet applies");
    C285(view285.ImageCount == 4
        && view285.ImageDiagnostics.Any(d => d.Contains("img-deny") && d.Contains("image fetch failed")),
        "299: granted and plain cross-origin images load, a crossorigin image without a grant breaks (4 decoded, 1 diagnosed)");
    var imgAnon285 = fetchB285.Requests.Where(r => r.Path == "/img-anon.svg").ToList();
    C285(imgAnon285.Count == 1 && imgAnon285[0].Origin == aOrigin285,
        "299: a crossorigin=anonymous image carries the page origin");
    var imgRedirA285 = fetchA285.Requests.Where(r => r.Path == "/cookie-echo.svg").ToList();
    C285(imgRedirA285.Count == 1 && imgRedirA285[0].Cookie is null,
        "299: an anonymous image chain that returns home loads, with the home hop uncredentialed");
    C285(view285.StyleDiagnostics.Any(d => d.Contains("DenyFont") && d.Contains("CORS")),
        "299: a cross-origin font without a grant fails before decoding");
    C285(view285.StyleDiagnostics.Any(d => d.Contains("GrantFont") && d.Contains("did not decode")),
        "299: a cross-origin font with a grant reaches the decoder");
    C285(view285.StyleDiagnostics.Any(d => d.Contains("LocalFont") && d.Contains("did not decode")),
        "299: a same-origin font is attempted with no grant involved");
    var fontBinA285 = fetchA285.Requests.Where(r => r.Path == "/cookie-echo-bin").ToList();
    var fGrantB285 = fetchB285.Requests.Where(r => r.Path == "/f-grant.woff2").ToList();
    C285(view285.StyleDiagnostics.Any(d => d.Contains("RedirFont") && d.Contains("did not decode"))
        && fontBinA285.Count == 1 && fontBinA285[0].Cookie is null
        && fGrantB285.Count == 1 && fGrantB285[0].Origin == aOrigin285,
        "299: fonts are same-origin-credentialed (the returned hop carries no cookie) and always cors (the cross-origin hop carries the origin)");
    C285(!fetchB285.Requests.Any(r => r.Method == "OPTIONS"),
        "299: simple subresource GETs never preflight");
    Console.WriteLine("Browser subresource CORS checks passed");
}
else Console.WriteLine("299: skipped (no Lexbor/JSC)");
    }
}
