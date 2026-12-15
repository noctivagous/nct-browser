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

/// <summary>A one-request-per-connection loopback HTTP responder on
/// an ephemeral port, scripted by path. Records every request's path,
/// Cookie and Origin headers. The Gated response waits for ReleaseGate.</summary>
sealed class Section280Fetcher : PageFetcher
{
    private readonly List<string> hits = new();
    public string[] Hits { get { lock (hits) return hits.ToArray(); } }

    private static byte[] Png(int w, int h, SkiaSharp.SKColor color)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h));
        surface.Canvas.Clear(color);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = "<html><head><style>body{margin:0} img{display:block;width:100px;height:100px}</style></head><body>"
        + "<img id=\"st\" src=\"/red.png\"><div id=\"slot\"></div>"
        + "<script>"
        + "function put(id, src) { var im = document.createElement('img'); im.id = id; im.src = src; document.getElementById('slot').appendChild(im); }"
        + "document.addEventListener('DOMContentLoaded', function () { put('dc', '/cyan.png'); });"
        + "setTimeout(function () { put('t0', '/orange.png'); }, 0);"
        + "</script></body></html>";

    private FetchedPage Serve(Uri uri)
    {
        lock (hits) hits.Add(uri.AbsolutePath);
        if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html));
        if (uri.AbsolutePath == "/red.png") return new FetchedPage(uri, 200, "image/png", null, Png(100, 100, SkiaSharp.SKColors.Red));
        if (uri.AbsolutePath == "/cyan.png") return new FetchedPage(uri, 200, "image/png", null, Png(100, 100, new SkiaSharp.SKColor(0, 255, 255)));
        if (uri.AbsolutePath == "/orange.png") return new FetchedPage(uri, 200, "image/png", null, Png(100, 100, new SkiaSharp.SKColor(255, 165, 0)));
        return new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("nope"));
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Serves the section-54 page and its scripts: the classic
/// script and the slow async script sit behind gates so the test
/// controls completion order exactly.</summary>
sealed class ScriptOrderFetcher : PageFetcher
{
    private readonly TaskCompletionSource classicGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource slowAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource ClassicRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource SlowAsyncRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void ReleaseClassic() => classicGate.TrySetResult();
    public void ReleaseSlowAsync() => slowAsyncGate.TrySetResult();

    private const string Html = "<html><head></head><body>"
        + "<script>window.__order = ['start']</script>"
        + "<script async src=\"https://ord.test/fast-async.js\"></script>"
        + "<script src=\"https://ord.test/slow-classic.js\"></script>"
        + "<script>__order.push('inline-after')</script>"
        + "<script async src=\"https://ord.test/slow-async.js\"></script>"
        + "<script type=\"text/x-handlebars-template\">{{#each items}}<li>{{name}}</li>{{/each}}</script>"
        + "<script type=\"text/plain\">__order.push('plain-ran')</script>"
        + "<script defer src=\"https://ord.test/defer.js\"></script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        switch (uri.AbsolutePath)
        {
            case "/slow-classic.js":
                ClassicRequested.TrySetResult();
                await classicGate.Task;
                return new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("__order.push('slow-classic')"));
            case "/slow-async.js":
                SlowAsyncRequested.TrySetResult();
                await slowAsyncGate.Task;
                return new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("__order.push('slow-async')"));
            case "/fast-async.js":
                return new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("__order.push('fast-async')"));
            case "/defer.js":
                return new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("__order.push('defer')"));
            default:
                return new(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""));
        }
    }
}

/// <summary>Section 92's fetcher: modules whose top-level await
/// depends on the task queue turning during the script stage.</summary>
sealed class TlaFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<script type=\"module\" src=\"https://tla.test/timer-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://tla.test/dyn-entry.js\"></script>"
        + "</body></html>";

    private static FetchedPage Js(Uri uri, string source) =>
        new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(source));

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/timer-entry.js" => Js(uri, "await new Promise(r => setTimeout(r, 30)); window.__tlaTimer = 'settled';"),
            "/dyn-entry.js" => Js(uri, "try { await import('./undiscovered.js'); window.__dynTla = 'loaded'; } catch { window.__dynTla = 'rejected'; }"),
            _ => new FetchedPage(uri, 404, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default) =>
        FetchCheckedAsync(uri, check, cancellationToken);
}

sealed class RedirectModuleFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<script type=\"module\" src=\"https://rdir.test/app/main.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/cyc/a.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/x.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/chain/start.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/xo/entry.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/xo/entry2.js\"></script>"
        + "<script type=\"module\" src=\"https://rdir.test/fail/entry.js\"></script>"
        + "</body></html>";

    public List<Uri> Requests { get; } = [];

    private static FetchedPage Page(Uri final, string source, string mime = "text/javascript", bool cors = false) =>
        new(final, 200, mime, "utf-8", Encoding.UTF8.GetBytes(source))
        { Headers = cors ? [new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*")] : [] };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Serve(uri);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (Requests) Requests.Add(uri);
        return Serve(uri);
    }

    private static Task<FetchedPage> Serve(Uri uri)
    {
        const string aSrc = "window.__aEvals = (window.__aEvals || 0) + 1; import { bval, readA } from './b.js'; export let aval = 'unset'; aval = 'A-set'; window.__cyc = bval + '/' + readA();";
        const string sharedSrc = "window.__sharedEvals = (window.__sharedEvals || 0) + 1; export const token = { id: 7 };";
        FetchedPage result;
        if (uri.Host == "cdnok.test")
        {
            result = uri.AbsolutePath switch
            {
                "/go.js" => Page(new Uri("https://cdnok.test/lib/final.js"), "import { w } from './w.js'; export const v = w;", cors: true),
                "/lib/final.js" => Page(uri, "import { w } from './w.js'; export const v = w;", cors: true),
                "/lib/w.js" => Page(uri, "export const w = 'xo-ok';", cors: true),
                _ => Page(uri, "", cors: true),
            };
            return Task.FromResult(result);
        }
        if (uri.Host == "cdnno.test")
        {
            result = uri.AbsolutePath switch
            {
                "/go.js" => Page(new Uri("https://cdnno.test/final.js"), "window.__xoNoSide = true;"),
                _ => Page(uri, ""),
            };
            return Task.FromResult(result);
        }
        result = uri.AbsolutePath switch
        {
            "/app/main.js" => Page(new Uri("https://rdir.test/app/v2/main.js"), "import { h } from './helper.js'; import { l } from './lib.js'; import { m } from './meta.js'; window.__helper = h; window.__lib = l; window.__depMeta = m; window.__mainMeta = import.meta.url;"),
            "/app/v2/helper.js" => Page(uri, "export const h = 'right-dir';"),
            "/app/helper.js" => Page(uri, "export const h = 'wrong-dir';"),
            "/app/v2/lib.js" => Page(new Uri("https://rdir.test/app/v3/lib.js"), "import { u } from './util.js'; export const l = u;"),
            "/app/v3/util.js" => Page(uri, "export const u = 'v3-util';"),
            "/app/v2/util.js" => Page(uri, "export const u = 'v2-util';"),
            "/app/v2/meta.js" => Page(uri, "export const m = import.meta.url;"),
            "/cyc/a.js" => Page(new Uri("https://rdir.test/cyc/final/a.js"), aSrc),
            "/cyc/final/a.js" => Page(uri, aSrc),
            "/cyc/final/b.js" => Page(uri, "import { aval } from './a.js'; export const bval = 'B'; export function readA() { return aval; }"),
            "/x.js" => Page(uri, "import { token } from './alias-one.js'; import { token as token2 } from './alias-two.js'; window.__oneInstance = token === token2 ? 'yes' : 'no';"),
            "/alias-one.js" => Page(new Uri("https://rdir.test/shared/final.js"), sharedSrc),
            "/alias-two.js" => Page(new Uri("https://rdir.test/shared/final.js"), sharedSrc),
            "/shared/final.js" => Page(uri, sharedSrc),
            "/chain/start.js" => Page(new Uri("https://rdir.test/chain/deep/end.js"), "import { c } from './sib.js'; window.__chain = c + '|' + import.meta.url;"),
            "/chain/deep/sib.js" => Page(uri, "export const c = 'deep';"),
            "/xo/entry.js" => Page(uri, "import { v } from 'https://cdnok.test/go.js'; window.__xoOk = v;"),
            "/xo/entry2.js" => Page(uri, "import 'https://cdnno.test/go.js'; window.__xoNo = 'ran';"),
            "/fail/entry.js" => Page(uri, "import './gone.js'; window.__failRan = 'ran';"),
            "/fail/gone.js" => Page(new Uri("https://rdir.test/fail/gone.html"), "<html>nope</html>", "text/html"),
            _ => new FetchedPage(uri, 404, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("")),
        };
        return Task.FromResult(result);
    }
}

sealed class ModuleFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<script>window.__order = [];</script>"
        + "<script type=\"module\" src=\"https://mod.test/main.js\"></script>"
        + "<script type=\"module\">import * as ns from './dep.js'; window.__ns = ns.answer + ':' + ns.default;</script>"
        + "<script type=\"module\" src=\"https://mod.test/diamond.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/re-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/x.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/dyn-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/notjs.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/bare-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://cdn.test/lib.js\"></script>"
        + "<script type=\"module\" src=\"https://nocors.test/lib.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/live-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/tla-entry.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/meta.js\"></script>"
        + "<script type=\"module\" src=\"https://mod.test/ghost-entry.js\"></script>"
        + "</body></html>";

    private static FetchedPage Js(Uri uri, string source) =>
        new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(source));

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/dep.js" => Js(uri, "window.__order.push('dep'); export const answer = 42; export default 'dep-default'; export function greet() { return 'hi'; }"),
            "/main.js" => Js(uri, "import def, { answer, greet } from './dep.js'; window.__order.push('main'); window.__main = def + ':' + answer + ':' + greet();"),
            "/shared.js" => Js(uri, "window.__sharedCount = (window.__sharedCount || 0) + 1; export const s = 's';"),
            "/a.js" => Js(uri, "import { s } from './shared.js'; export const a = s;"),
            "/b.js" => Js(uri, "import { s } from './shared.js'; export const b = s;"),
            "/diamond.js" => Js(uri, "import { a } from './a.js'; import { b } from './b.js'; window.__diamond = a + b;"),
            "/other.js" => Js(uri, "export const other = 'o';"),
            "/re.js" => Js(uri, "export { answer } from './dep.js'; export * from './other.js';"),
            "/re-entry.js" => Js(uri, "import { answer, other } from './re.js'; window.__re = answer + ':' + other;"),
            "/x.js" => Js(uri, "import { y } from './y.js'; window.__x = y; export const x = 'x';"),
            "/y.js" => Js(uri, "import { x } from './x.js'; export const y = 'y';"),
            "/dyn.js" => Js(uri, "export const p = import('./dep.js'); window.__dyn = true;"),
            "/dyn-entry.js" => Js(uri, "import { p } from './dyn.js'; p.then(ns => { window.__dynNs = ns.answer; }); window.__dynEntry = true;"),
            "/live.js" => Js(uri, "export let n = 0; export function inc() { n++; }"),
            "/live-entry.js" => Js(uri, "import { n, inc } from './live.js'; var before = n; inc(); window.__live = before + ',' + n;"),
            "/tla-entry.js" => Js(uri, "const v = await Promise.resolve('tl'); window.__tla = v;"),
            "/meta.js" => Js(uri, "window.__meta = import.meta.url;"),
            "/ghost-entry.js" => Js(uri, "import('./ghost-target.js').then(() => { window.__ghost = 'loaded'; }, () => { window.__ghost = 'rejected'; }); window.__ghostEntry = true;"),
            "/notjs.js" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("window.__notjs = true;")),
            "/bare-entry.js" => Js(uri, "import x from 'lodash'; window.__bare = true;"),
            _ => new FetchedPage(uri, 404, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        if (!isCrossOrigin(uri)) return FetchCheckedAsync(uri, check, cancellationToken);
        if (uri.Host == "cdn.test")
            return Task.FromResult(new FetchedPage(uri, 200, "text/javascript", "utf-8",
                Encoding.UTF8.GetBytes("window.__cors = 'cdn-lib'; export const v = 1;"))
            { Headers = [new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*")] });
        // nocors.test: a valid module body but no CORS grant — the
        // caller must refuse it before the source is used.
        return Task.FromResult(Js(uri, "window.__nocors = true; export const v = 1;"));
    }
}

/// <summary>Section 110's fetcher: a page whose classic script
/// dynamically imports modules the navigation-time graph never
/// discovers (plus one module entry for the identity case), a slow
/// module for the navigation-during-import case, and a second
/// page. Fetch counts are recorded per path.</summary>
sealed class DynImportFetcher : PageFetcher
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> counts = new(StringComparer.Ordinal);
    public volatile bool SlowStarted;
    public int Count(string path) => counts.TryGetValue(path, out var n) ? n : 0;

    private const string PageA = "<html><body><button id=\"btn\">b</button>"
        + "<script type=\"module\" src=\"https://dyn.test/entry.js\"></script>"
        + "<script>"
        + "window.__results = {}; window.__ord = []; window.__conc = [];"
        + "setTimeout(() => { window.__ord.push('t0'); Promise.resolve().then(() => window.__ord.push('micro')); setTimeout(() => window.__ord.push('timer'), 0); }, 20);"
        + "setTimeout(() => { import('./late.js').then(ns => { window.__results.late = ns.value; }, () => { window.__results.late = 'rejected'; }); }, 30);"
        + "setTimeout(() => { import('./conc.js').then(() => { window.__conc.push('a'); if (window.__conc.length === 2) window.__concDone = true; }); import('./conc.js').then(() => { window.__conc.push('b'); if (window.__conc.length === 2) window.__concDone = true; }); }, 40);"
        + "setTimeout(() => { import('./tla-late.js').then(ns => { window.__results.tla = ns.value; }, () => { window.__results.tla = 'rejected'; }); }, 50);"
        + "setTimeout(() => { import('./missing.js').then(() => { window.__results.missing = 'loaded'; }, () => { window.__results.missing = 'rejected'; }); }, 60);"
        + "setTimeout(() => { import('./throws.js').then(() => { window.__results.throws = 'loaded'; }, () => { window.__results.throws = 'rejected'; }); }, 70);"
        + "setTimeout(() => { import('./parse-error.js').then(() => { window.__results.parse = 'loaded'; }, () => { window.__results.parse = 'rejected'; }); }, 80);"
        + "setTimeout(() => { import('./shared.js').then(ns => { window.__results.identity = (ns === window.__sharedNs); }, () => { window.__results.identity = 'rejected'; }); }, 90);"
        + "document.getElementById('btn').addEventListener('click', () => { import('./clicked.js').then(ns => { window.__results.clicked = ns.value; }, () => { window.__results.clicked = 'rejected'; }); });"
        + "</script></body></html>";

    private const string PageSlow = "<html><body><script>"
        + "setTimeout(() => { import('./slow.js').then(ns => { window.__slowDone = ns.value; }, () => { window.__slowDone = 'rejected'; }); }, 30);"
        + "</script></body></html>";

    private const string PageB = "<html><body><script>"
        + "window.__b = 'B'; setTimeout(() => { window.__bTimer = 'bt'; }, 50);"
        + "</script><p>page B</p></body></html>";

    private static FetchedPage Js(Uri uri, string source) =>
        new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(source));

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(uri.AbsolutePath switch { "/page-b" => PageB, "/page-slow" => PageSlow, _ => PageA })));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        counts.AddOrUpdate(uri.AbsolutePath, 1, (_, n) => n + 1);
        if (uri.AbsolutePath == "/slow.js")
        {
            SlowStarted = true;
            await Task.Delay(900, cancellationToken);
        }
        return uri.AbsolutePath switch
        {
            "/entry.js" => Js(uri, "import * as ns from './shared.js'; window.__sharedNs = ns;"),
            "/shared.js" => Js(uri, "window.__sharedEvals = (window.__sharedEvals || 0) + 1; export const tag = 'shared';"),
            "/late.js" => Js(uri, "import { deep } from './deep.js'; export const value = 'late:' + deep;"),
            "/deep.js" => Js(uri, "export const deep = 'deep';"),
            "/clicked.js" => Js(uri, "export const value = 'clicked';"),
            "/conc.js" => Js(uri, "window.__concEvals = (window.__concEvals || 0) + 1; export const value = 'conc';"),
            "/tla-late.js" => Js(uri, "export const value = await new Promise(r => setTimeout(() => r('tla-done'), 80));"),
            "/throws.js" => Js(uri, "throw new Error('eval boom');"),
            "/parse-error.js" => Js(uri, "export const x = ;"),
            "/slow.js" => Js(uri, "export const value = 'slow-done';"),
            _ => new FetchedPage(uri, 404, "text/javascript", "utf-8", Array.Empty<byte>()),
        };
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        if (!isCrossOrigin(uri)) return FetchCheckedAsync(uri, check, cancellationToken);
        return Task.FromResult(new FetchedPage(uri, 404, "text/javascript", "utf-8", Array.Empty<byte>()));
    }
}

sealed class DS146Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"></div>"
        + "<template id=\"tpl\"><script>window.__tplRan = (window.__tplRan || 0) + 1;</script></template>"
        + "<script id=\"self\">window.__cs1ok = document.currentScript === document.getElementById('self');</script>"
        + "<script>window.__order = []; window.__order.push('parser2');</script>"
        + "<script id=\"pasync\" src=\"https://ds146.test/parser-async.js\" async></script>"
        + "</body></html>";

    public readonly List<string> Requested = new();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        lock (Requested) Requested.Add(uri.AbsoluteUri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }

    // Subresources travel the checked path (the stub-transport
    // pattern of the ordering sections): the policy check runs,
    // the request is recorded, and only the parser async script
    // exists. A dynamic-script fetch in DS1 would land here and
    // be caught by the section's never-requested assertion.
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (Requested) Requested.Add(uri.AbsoluteUri);
        if (uri.AbsolutePath == "/parser-async.js")
            return Task.FromResult(new FetchedPage(uri, 200, "text/javascript", "utf-8",
                Encoding.UTF8.GetBytes("window.__order = window.__order || []; window.__order.push('parserAsync'); window.__csAsync = document.currentScript ? document.currentScript.getAttribute('src') : 'none';")));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")));
    }
}

/// <summary>Serves the section-147 fixture: two pages (the
/// second is the navigation-during-fetch target) and a table of
/// script responses with deterministic delays and outcomes.
/// Subresources travel the checked path (the DS146 pattern):
/// the policy check runs and every request is recorded. The
/// gated script's fetch completes only when the section
/// releases the gate.</summary>
sealed class DS148Fetcher : PageFetcher
{
    private const string Html = "<html><head>"
        + "<script id=\"p-noasync\">window.__p0 = 1;</script>"
        + "<script id=\"p-async\" async>window.__p1 = 1;</script>"
        + "<script id=\"p-async2\" async>window.__p2 = 1;</script>"
        + "<script id=\"outer\">"
        + "window.__cs = [];"
        + "var s = document.createElement('script');"
        + "window.__csTarget = s;"
        + "s.textContent = \"window.__cs.push('body:' + (document.currentScript === window.__csTarget ? 'target' : (document.currentScript ? (document.currentScript.id || 'other') : 'null')));\""
        + " + \"Promise.resolve().then(function(){ window.__cs.push('promise:' + (document.currentScript === null ? 'null' : document.currentScript === window.__csTarget ? 'target' : (document.currentScript.id || 'other'))); });\""
        + " + \"queueMicrotask(function(){ window.__cs.push('micro:' + (document.currentScript === null ? 'null' : document.currentScript === window.__csTarget ? 'target' : (document.currentScript.id || 'other'))); });\""
        + " + \"window.__cs.push('body-end');\";"
        + "document.head.appendChild(s);"
        + "window.__cs.push('after-insert');"
        + "</script>"
        + "</head><body></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Serves the section-149 fixture: two pages (the
/// second is the navigation-during-preparation target) and a
/// module table with deterministic delays, a redirect, CORS
/// variants and a gated fetch. Module requests travel
/// FetchForScriptAsync (the module transport the pass's
/// discovery and the DS3 bridge both use); every module
/// request is recorded in ModuleRequests.</summary>
sealed class DS150Fetcher : PageFetcher
{
    public readonly List<string> ClassicRequests = new();
    public readonly List<string> ModuleRequests = new();
    public readonly List<string> LegacyRequests = new();
    public readonly List<(string Path, string Credentials)> ScriptRequests = new();

    private const string SriOkBody = "window.__sriLog.push('ok');";
    private const string SriBadBody = "window.__sriLog.push('bad');";
    private const string SriStrongBody = "window.__sriLog.push('strong');";
    private const string SriWeakBody = "window.__sriLog.push('weak');";
    private const string SriBadPropBody = "window.__sriLog.push('badprop');";
    private static string Sri(string body, bool sha512) =>
        (sha512 ? "sha512-" : "sha256-") + Convert.ToBase64String(sha512
            ? SHA512.HashData(Encoding.UTF8.GetBytes(body))
            : SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    private const string MainHtml = @"<!DOCTYPE html><html><body><script>
window.__log = []; window.__stamps = {}; window.__counts = { dcl: 0, winload: 0 };
document.addEventListener('DOMContentLoaded', function(){ window.__counts.dcl++; window.__stamps.dcl = Date.now(); var s = document.createElement('script'); s.src = '/ds150/dcl.js'; document.body.appendChild(s); });
window.addEventListener('load', function(){ window.__counts.winload++; window.__stamps.winload = Date.now(); window.__log.push('winload'); });
var s = document.createElement('script'); s.src = '/ds150/slow.js'; document.body.appendChild(s);
</script></body></html>";

    private const string ModHtml = @"<!DOCTYPE html><html><body><script>
window.__counts = { winload: 0 }; window.__modBeforeLoad = false;
window.addEventListener('load', function(){ window.__counts.winload++; window.__modBeforeLoad = typeof window.__modExec === 'number'; });
var s = document.createElement('script'); s.type = 'module'; s.src = '/ds150/mod.js'; document.body.appendChild(s);
</script></body></html>";

    private const string OrderedHtml = @"<!DOCTYPE html><html><body><script>
window.__log = []; window.__stamps = {}; window.__counts = { winload: 0 };
window.addEventListener('load', function(){ window.__counts.winload++; window.__stamps.winload = Date.now(); window.__log.push('winload'); });
function ins(src){ var s = document.createElement('script'); s.async = false; s.src = src; document.body.appendChild(s); }
ins('/ds150/ord-a.js'); ins('/ds150/ord-b.js');
</script></body></html>";

    private const string OrdModHtml = @"<!DOCTYPE html><html><body><script>
window.__log = []; window.__stamps = {}; window.__counts = { winload: 0 };
window.addEventListener('load', function(){ window.__counts.winload++; window.__stamps.winload = Date.now(); window.__log.push('winload'); });
var c = document.createElement('script'); c.async = false; c.src = '/ds150/ordslow.js'; document.body.appendChild(c);
function insm(src){ var s = document.createElement('script'); s.async = false; s.type = 'module'; s.src = src; document.body.appendChild(s); }
insm('/ds150/om1.js'); insm('/ds150/om2.js');
</script></body></html>";

    private const string OrdMod2Html = @"<!DOCTYPE html><html><body><script>
window.__log = []; window.__counts = { winload: 0 };
window.addEventListener('load', function(){ window.__counts.winload++; window.__log.push('winload'); });
var m = document.createElement('script'); m.async = false; m.type = 'module'; m.src = '/ds150/modslow.js'; document.body.appendChild(m);
var c = document.createElement('script'); c.async = false; c.src = '/ds150/fastclassic.js'; document.body.appendChild(c);
</script></body></html>";

    private const string FailHtml = @"<!DOCTYPE html><html><body><script>
window.__counts = { winload: 0 }; window.__err = 0;
window.addEventListener('load', function(){ window.__counts.winload++; });
var s = document.createElement('script'); s.src = '/ds150/missing.js'; s.addEventListener('error', function(){ window.__err++; }); document.body.appendChild(s);
</script></body></html>";

    private const string NavAHtml = @"<!DOCTYPE html><html><body><script>
var s1 = document.createElement('script'); s1.src = '/ds150/navslow.js'; document.body.appendChild(s1);
var o1 = document.createElement('script'); o1.async = false; o1.src = '/ds150/navord1.js'; document.body.appendChild(o1);
var o2 = document.createElement('script'); o2.async = false; o2.src = '/ds150/navord2.js'; document.body.appendChild(o2);
var m = document.createElement('script'); m.type = 'module'; m.src = '/ds150/navmod.js'; document.body.appendChild(m);
</script></body></html>";

    private const string NavBHtml = @"<!DOCTYPE html><html><body><script>
window.__counts = { dcl: 0, winload: 0 };
document.addEventListener('DOMContentLoaded', function(){ window.__counts.dcl++; });
window.addEventListener('load', function(){ window.__counts.winload++; });
</script></body></html>";

    private const string CorsHtml = @"<!DOCTYPE html><html><body><script>
window.__corsLog = []; window.__corsEvt = {};
function ins(src, co, key){ var s = document.createElement('script'); if (co !== null) s.crossOrigin = co; s.src = src; s.addEventListener('load', function(){ window.__corsEvt[key] = 'load'; }); s.addEventListener('error', function(){ window.__corsEvt[key] = 'error'; }); document.body.appendChild(s); }
ins('/ds150/plain.js', null, 'plain');
ins('https://cdn.other/ds150/anon-ok.js', 'anonymous', 'anonOk');
ins('https://cdn.other/ds150/anon-none.js', 'anonymous', 'anonNone');
ins('https://cdn.other/ds150/cred-ok.js', 'use-credentials', 'credOk');
ins('https://cdn.other/ds150/cred-star.js', 'use-credentials', 'credStar');
</script></body></html>";

    private const string MetaHtml = @"<!DOCTYPE html><html><body><script>
var s = document.createElement('script'); s.type = 'module';
s.textContent = 'window.__metaUrl = import.meta.url; window.__metaDone = (window.__metaDone || 0) + 1;';
document.body.appendChild(s);
var t = document.createElement('script'); t.type = 'module';
t.textContent = 'import { relToken } from \'./rel-dep.js\'; window.__relToken = relToken; window.__metaDone = (window.__metaDone || 0) + 1;';
document.body.appendChild(t);
</script></body></html>";

    private const string TlaHtml = @"<!DOCTYPE html><html><body><script>
window.__tlaImm = []; window.__tlaTimer = []; window.__tlaAtLoad = {};
function insm(src, key, arr){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__tlaAtLoad[key] = arr.join(','); }); document.body.appendChild(s); }
insm('/ds150/tla-imm.js', 'imm', window.__tlaImm);
insm('/ds150/tla-timer.js', 'timer', window.__tlaTimer);
</script></body></html>";

    private static string SriPageHtml()
    {
        var wrong256 = Sri("unrelated bytes", false);
        var wrong512 = Sri("unrelated bytes", true);
        return "<!DOCTYPE html><html><body><script>"
            + "window.__sriLog = []; window.__sriEvt = {};"
            + "function ins(src, integrity, key, byProp) { var s = document.createElement('script');"
            + " if (byProp) s.integrity = integrity; else s.setAttribute('integrity', integrity);"
            + " s.src = src;"
            + " s.addEventListener('load', function(){ window.__sriEvt[key] = 'load'; });"
            + " s.addEventListener('error', function(){ window.__sriEvt[key] = 'error'; });"
            + " document.body.appendChild(s); }"
            + $"ins('/ds150/sri-ok.js', '{Sri(SriOkBody, false)}', 'ok', true);"
            + $"ins('/ds150/sri-bad.js', '{wrong256}', 'bad', false);"
            + $"ins('/ds150/sri-strong.js', '{wrong256} {Sri(SriStrongBody, true)}', 'strong', false);"
            + $"ins('/ds150/sri-weak.js', '{wrong512} {Sri(SriWeakBody, false)}', 'weak', false);"
            + $"ins('/ds150/sri-badprop.js', '{wrong256}', 'badprop', true);"
            + "</script></body></html>";
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = uri.AbsolutePath switch
        {
            "/ds150/main" => MainHtml,
            "/ds150/modpage" => ModHtml,
            "/ds150/ordered" => OrderedHtml,
            "/ds150/ordmod" => OrdModHtml,
            "/ds150/ordmod2" => OrdMod2Html,
            "/ds150/failpage" => FailHtml,
            "/ds150/nav-a" => NavAHtml,
            "/ds150/nav-b" => NavBHtml,
            "/ds150/corspage" => CorsHtml,
            "/ds150/sripage" => SriPageHtml(),
            "/ds150/metapage" => MetaHtml,
            "/ds150/tlapage" => TlaHtml,
            _ => null,
        };
        return Task.FromResult(html is null
            ? new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""))
            : new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html)));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (ClassicRequests) ClassicRequests.Add(uri.AbsolutePath);
        FetchedPage Page(int status, string body) => new(uri, status, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body));
        switch (uri.AbsolutePath)
        {
            case "/ds150/slow.js": await Task.Delay(500, cancellationToken); return Page(200, "window.__log.push('dyn-exec'); window.__stamps.dynExec = Date.now();");
            case "/ds150/dcl.js": await Task.Delay(100, cancellationToken); return Page(200, "window.__log.push('dcldyn-exec');");
            case "/ds150/late.js": return Page(200, "window.__lateExec = (window.__lateExec || 0) + 1;");
            case "/ds150/ord-a.js": await Task.Delay(500, cancellationToken); return Page(200, "window.__log.push('ord-a'); window.__stamps.orda = Date.now();");
            case "/ds150/ord-b.js": return Page(200, "window.__log.push('ord-b'); window.__stamps.ordb = Date.now();");
            case "/ds150/ordslow.js": await Task.Delay(600, cancellationToken); return Page(200, "window.__log.push('ordslow'); window.__stamps.ordslow = Date.now();");
            case "/ds150/missing.js": await Task.Delay(50, cancellationToken); return Page(404, "");
            case "/ds150/navslow.js": await Task.Delay(2000, cancellationToken); return Page(200, "window.__aExec = true;");
            case "/ds150/navord1.js": await Task.Delay(2000, cancellationToken); return Page(200, "window.__aOrd = 1;");
            case "/ds150/navord2.js": return Page(200, "window.__aOrd = 2;");
            case "/ds150/plain.js": return Page(200, "window.__corsLog.push('plain');");
            case "/ds150/fastclassic.js": return Page(200, "window.__log.push('fastclassic');");
            case "/ds150/sri-ok.js": return Page(200, SriOkBody);
            case "/ds150/sri-bad.js": return Page(200, SriBadBody);
            case "/ds150/sri-strong.js": return Page(200, SriStrongBody);
            case "/ds150/sri-weak.js": return Page(200, SriWeakBody);
            case "/ds150/sri-badprop.js": return Page(200, SriBadPropBody);
            default: return Page(404, "");
        }
    }

    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (ModuleRequests) ModuleRequests.Add(uri.AbsolutePath);
        lock (LegacyRequests) LegacyRequests.Add(uri.AbsolutePath);
        FetchedPage Mod(string source) => new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(source));
        switch (uri.AbsolutePath)
        {
            case "/ds150/mod.js": await Task.Delay(300, cancellationToken); return Mod("window.__modExec = Date.now();");
            case "/ds150/om1.js": return Mod("window.__log.push('om1'); window.__stamps.om1 = Date.now();");
            case "/ds150/om2.js": return Mod("window.__log.push('om2'); window.__stamps.om2 = Date.now();");
            case "/ds150/navmod.js": await Task.Delay(2000, cancellationToken); return Mod("import './navdep.js'; window.__aMod = true;");
            case "/ds150/navdep.js": await Task.Delay(2000, cancellationToken); return Mod("export const nd = 1;");
            case "/ds150/rel-dep.js": return Mod("export const relToken = 'rel-ok';");
            case "/ds150/tla-imm.js": return Mod("window.__tlaImm.push('prefix'); await Promise.resolve(); window.__tlaImm.push('continuation');");
            case "/ds150/modslow.js": await Task.Delay(600, cancellationToken); return Mod("window.__log.push('modslow');");
            case "/ds150/tla-timer.js": return Mod("window.__tlaTimer.push('prefix'); await new Promise(function(r) { setTimeout(r, 60); }); window.__tlaTimer.push('continuation');");
            case "/ds150/anon-ok.js": return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("window.__corsLog.push('anon-ok');")) { Headers = new[] { new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*") } };
            case "/ds150/anon-none.js": return Mod("window.__corsLog.push('anon-none');");
            default: return new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""));
        }
    }

    public override Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest scriptRequest, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(scriptRequest.Uri);
        lock (ScriptRequests) ScriptRequests.Add((scriptRequest.Uri.AbsolutePath, scriptRequest.Credentials.ToString()));
        FetchedPage Res(string body, params KeyValuePair<string, string>[] headers) =>
            new(scriptRequest.Uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body)) { Headers = headers };
        return Task.FromResult(scriptRequest.Uri.AbsolutePath switch
        {
            "/ds150/anon-ok.js" => Res("window.__corsLog.push('anon-ok');", new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*")),
            "/ds150/anon-none.js" => Res("window.__corsLog.push('anon-none');"),
            "/ds150/cred-ok.js" => Res("window.__corsLog.push('cred-ok');",
                new KeyValuePair<string, string>("Access-Control-Allow-Origin", "https://example.com"),
                new KeyValuePair<string, string>("Access-Control-Allow-Credentials", "true")),
            "/ds150/cred-star.js" => Res("window.__corsLog.push('cred-star');",
                new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*"),
                new KeyValuePair<string, string>("Access-Control-Allow-Credentials", "true")),
            _ => new FetchedPage(scriptRequest.Uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>Serves the section-164 fixtures (the DS follow-ups):
/// the SRI eligibility/whitespace matrix (164B) and the mixed
/// parser/dynamic module registration page (164C). SRI bodies
/// are per-case markers; the page's integrity metadata is
/// computed over the exact bytes served. Module fetches carry
/// deterministic delays and are counted per path in
/// LegacyRequests -- every module fetch (pass discovery, the
/// DS3 bridge, the on-demand provider) funnels through the
/// legacy script entry, as does a same-origin anonymous classic
/// under the same-origin credentials rule.</summary>
sealed class DS164Fetcher : PageFetcher
{
    public readonly List<string> LegacyRequests = new();
    public readonly List<(string Path, string Credentials)> ScriptRequests = new();

    private static string SriBody(string key) => $"window.__exec.push('{key}');";
    private static string Sri(string body, bool sha512) =>
        (sha512 ? "sha512-" : "sha256-") + Convert.ToBase64String(sha512
            ? SHA512.HashData(Encoding.UTF8.GetBytes(body))
            : SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    // (path, key, integrity template, crossorigin) for the
    // 164B cases served through the CHECKED transport
    // (same-origin classics and cross-origin no-cors classics).
    private static readonly (string Path, string Key, string? Integrity, string? Cross)[] CheckedCases =
    [
        ("/ds164/so-match.js", "soMatch", "{good256}", null),
        ("/ds164/so-bad.js", "soBad", "{bad256}", null),
        ("/ds164/tab-strong-bad.js", "tabStrongBad", "{good256}\t{bad512}", null),
        ("/ds164/tab-second-good.js", "tabSecondGood", "{bad256}\t{good256}", null),
        ("/ds164/nl-second-good.js", "nlSecondGood", "{bad256}\n{good256}", null),
        ("/ds164/multi-space.js", "multiSpace", "{bad256}   {good256}", null),
        ("/ds164/opt-suffix.js", "optSuffix", "{good256}?foo=bar", null),
        ("/ds164/xo-nocors-match.js", "xoNoCorsMatch", "{good256}", null),
        ("/ds164/xo-nocors-bad.js", "xoNoCorsBad", "{bad256}", null),
        ("/ds164/xo-nocors-none.js", "xoNoCorsNone", null, null),
        ("/ds164/xo-nocors-unknown.js", "xoNoCorsUnknown", "md5-1B2M2Y8AsgTpgAmY7PhCfg==", null),
    ];

    // Same-origin anonymous classics: under the same-origin
    // credentials rule they travel the legacy script entry
    // (the module transport's specialization); before the
    // follow-up fix they travelled the request entry with the
    // omit rule. The stub serves them on BOTH entries so the
    // fixture measures the SRI outcome, not the path taken.
    private static readonly (string Path, string Key, string? Integrity, string? Cross)[] SoAnonCases =
    [
        ("/ds164/so-anon-match.js", "soAnonMatch", "{good256}", "anonymous"),
        ("/ds164/so-anon-bad.js", "soAnonBad", "{bad256}", "anonymous"),
    ];

    // Cross-origin CORS-mode classics (the request entry):
    // (path, key, integrity, crossorigin, grant) where grant is
    // "star", "exact" (exact origin + credentials) or "none".
    private static readonly (string Path, string Key, string? Integrity, string? Cross, string Grant)[] CorsCases =
    [
        ("/ds164/xo-anon-match.js", "xoAnonMatch", "{good256}", "anonymous", "star"),
        ("/ds164/xo-anon-bad.js", "xoAnonBad", "{bad256}", "anonymous", "star"),
        ("/ds164/xo-anon-nogrant.js", "xoAnonNoGrant", "{good256}", "anonymous", "none"),
        ("/ds164/xo-cred-match.js", "xoCredMatch", "{good256}", "use-credentials", "exact"),
    ];

    private static string ResolveIntegrity(string template, string key)
    {
        var body = SriBody(key);
        return template
            .Replace("{good256}", Sri(body, false))
            .Replace("{bad256}", Sri("unrelated " + key, false))
            .Replace("{good512}", Sri(body, true))
            .Replace("{bad512}", Sri("unrelated " + key, true));
    }

    private static string SriPageHtml()
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><body><script>");
        sb.Append("window.__exec = []; window.__sriEvt = {}; window.__pending = 0;");
        sb.Append("function ins(src, integ, co, key){ window.__pending++; var s = document.createElement('script'); if (integ !== null) s.setAttribute('integrity', integ); if (co !== null) s.crossOrigin = co; s.src = src; s.addEventListener('load', function(){ window.__sriEvt[key] = 'load'; if (--window.__pending === 0) window.__sriDone = 1; }); s.addEventListener('error', function(){ window.__sriEvt[key] = 'error'; if (--window.__pending === 0) window.__sriDone = 1; }); document.body.appendChild(s); }");
        void Add(string url, string key, string? integrity, string? cross)
        {
            var integ = integrity is null ? "null" : System.Text.Json.JsonSerializer.Serialize(ResolveIntegrity(integrity, key));
            var co = cross is null ? "null" : System.Text.Json.JsonSerializer.Serialize(cross);
            sb.Append($"ins('{url}', {integ}, {co}, '{key}');");
        }
        foreach (var (path, key, integrity, cross) in CheckedCases)
            Add(path.StartsWith("/ds164/xo-") ? "https://cdn.other" + path : path, key, integrity, cross);
        foreach (var (path, key, integrity, cross) in SoAnonCases)
            Add(path, key, integrity, cross);
        foreach (var (path, key, integrity, cross, _) in CorsCases)
            Add("https://cdn.other" + path, key, integrity, cross);
        sb.Append("setTimeout(function(){ window.__sriDone = 1; }, 8000);");
        sb.Append("</script></body></html>");
        return sb.ToString();
    }

    private const string MixedHtml = """
        <!DOCTYPE html><html><body><script>
        window.__counts = { winload: 0 };
        window.addEventListener('load', function(){ window.__counts.winload++; });
        window.__dEvals = 0; window.__d2Evals = 0; window.__dynEvt = {};
        function insmod(src, key){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__dynEvt[key] = 'load'; }); s.addEventListener('error', function(){ window.__dynEvt[key] = 'error'; }); document.body.appendChild(s); }
        window.__insmod = insmod;
        insmod('/ds164/dyn.js', 'd1');
        insmod('/ds164/redir.js', 'd2');
        </script>
        <script type="module" src="/ds164/p1.js"></script>
        <script type="module" src="/ds164/p2.js"></script>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = uri.AbsolutePath switch
        {
            "/ds164/sri" => SriPageHtml(),
            "/ds164/mixed" => MixedHtml,
            _ => null,
        };
        return Task.FromResult(html is null
            ? new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""))
            : new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html)));
    }

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        foreach (var (path, key, _, _) in CheckedCases)
            if (uri.AbsolutePath == path)
                return Task.FromResult(new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(SriBody(key))));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")));
    }

    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (LegacyRequests) LegacyRequests.Add(uri.AbsolutePath);
        FetchedPage Page(string body) => new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body));
        switch (uri.AbsolutePath)
        {
            case "/ds164/so-anon-match.js": return Page(SriBody("soAnonMatch"));
            case "/ds164/so-anon-bad.js": return Page(SriBody("soAnonBad"));
            case "/ds164/xo-anon-match.js": return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(SriBody("xoAnonMatch"))) { Headers = new[] { new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*") } };
            case "/ds164/xo-anon-bad.js": return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(SriBody("xoAnonBad"))) { Headers = new[] { new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*") } };
            case "/ds164/xo-anon-nogrant.js": return Page(SriBody("xoAnonNoGrant"));
            case "/ds164/xo-cred-match.js": return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(SriBody("xoCredMatch"))) { Headers = new[] { new KeyValuePair<string, string>("Access-Control-Allow-Origin", "https://example.com"), new KeyValuePair<string, string>("Access-Control-Allow-Credentials", "true") } };
            case "/ds164/dyn.js":
                await Task.Delay(300, cancellationToken);
                return Page("window.__dEvals = (window.__dEvals || 0) + 1; export const dynToken = 'dyn-ok';");
            case "/ds164/redir.js":
                await Task.Delay(300, cancellationToken);
                return new FetchedPage(new Uri("https://example.com/ds164/final.js"), 200, "text/javascript", "utf-8",
                    Encoding.UTF8.GetBytes("window.__d2Evals = (window.__d2Evals || 0) + 1; export const finToken = 'fin-ok';"));
            case "/ds164/final.js":
                return Page("window.__d2Evals = (window.__d2Evals || 0) + 1; export const finToken = 'fin-ok';");
            case "/ds164/p1.js":
                return Page("import './depslow.js'; window.__p1 = true; await new Promise(function(r){ setTimeout(r, 50); }); window.__p1Done = true; export const p1 = 1;");
            case "/ds164/depslow.js":
                await Task.Delay(900, cancellationToken);
                return Page("export const slow = 1;");
            case "/ds164/p2.js":
                return Page("window.__p2 = true; export const p2 = 1;");
            default: return new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""));
        }
    }

    public override Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest scriptRequest, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(scriptRequest.Uri);
        lock (ScriptRequests) ScriptRequests.Add((scriptRequest.Uri.AbsolutePath, scriptRequest.Credentials.ToString()));
        FetchedPage Res(string body, params KeyValuePair<string, string>[] headers) =>
            new(scriptRequest.Uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body)) { Headers = headers };
        foreach (var (path, key, _, _, grant) in CorsCases)
        {
            if (scriptRequest.Uri.AbsolutePath != path) continue;
            return Task.FromResult(grant switch
            {
                "star" => Res(SriBody(key), new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*")),
                "exact" => Res(SriBody(key),
                    new KeyValuePair<string, string>("Access-Control-Allow-Origin", "https://example.com"),
                    new KeyValuePair<string, string>("Access-Control-Allow-Credentials", "true")),
                _ => Res(SriBody(key)),
            });
        }
        foreach (var (path, key, _, _) in SoAnonCases)
            if (scriptRequest.Uri.AbsolutePath == path)
                return Task.FromResult(Res(SriBody(key)));
        return Task.FromResult(new FetchedPage(scriptRequest.Uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")));
    }
}

/// <summary>Serves the section-194 fixtures (DS item (C)
/// diagnostics): mixed parser/dynamic pages whose module
/// transport changes its answer on the SECOND fetch of a URL --
/// the fetch the bulk-replacement demotion used to make
/// necessary before the section-194 fix made bulk registration
/// additive (a regression that reintroduced the refetch would
/// be measured by these fixtures, not masked).
/// dyn-a.js answers 404 from its second fetch on; dyn-b.js
/// answers with a different source (a new token, its own
/// counter, an import of dep2.js that v1 never had);
/// shared-c.js delays its first (dynamic) fetch 1500ms and its
/// second (the pass's own discovery fetch) 100ms, so a bulk
/// registration lands while the dynamic fetch is outstanding.
/// Every module fetch funnels through the legacy script entry
/// and is counted per path in LegacyRequests.</summary>
sealed class DS194Fetcher : PageFetcher
{
    public readonly List<string> LegacyRequests = new();
    public bool Dep2Fails;

    private int Nth(string path)
    {
        lock (LegacyRequests)
        {
            var n = 0;
            foreach (var p in LegacyRequests) if (p == path) n++;
            return n;
        }
    }

    private const string PageA = """
        <!DOCTYPE html><html><body><script>
        window.__counts = { winload: 0 };
        window.addEventListener('load', function(){ window.__counts.winload++; });
        window.__aEvals = 0; window.__keepEvals = 0; window.__evt = {};
        function insmod(src, key){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__evt[key] = 'load'; }); s.addEventListener('error', function(){ window.__evt[key] = 'error'; }); document.body.appendChild(s); }
        window.__insmod = insmod;
        insmod('/ds194/dyn-a.js', 'a1');
        insmod('/ds194/keep-a.js', 'k1');
        </script>
        <script type="module" src="/ds194/p1.js"></script>
        <script type="module" src="/ds194/p2.js"></script>
        </body></html>
        """;

    private const string PageB = """
        <!DOCTYPE html><html><body><script>
        window.__counts = { winload: 0 };
        window.addEventListener('load', function(){ window.__counts.winload++; });
        window.__bEvals = 0; window.__b2Evals = 0; window.__dep2Evals = 0; window.__evt = {};
        function insmod(src, key){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__evt[key] = 'load'; }); s.addEventListener('error', function(){ window.__evt[key] = 'error'; }); document.body.appendChild(s); }
        window.__insmod = insmod;
        insmod('/ds194/dyn-b.js', 'b1');
        </script>
        <script type="module" src="/ds194/p1.js"></script>
        <script type="module" src="/ds194/p2.js"></script>
        </body></html>
        """;

    private const string PageC1 = """
        <!DOCTYPE html><html><body><script>
        window.__counts = { winload: 0 };
        window.addEventListener('load', function(){ window.__counts.winload++; });
        window.__slowEvals = 0; window.__evt = {};
        function insmod(src, key){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__evt[key] = 'load'; }); s.addEventListener('error', function(){ window.__evt[key] = 'error'; }); document.body.appendChild(s); }
        window.__insmod = insmod;
        insmod('/ds194/slow-c.js', 's1');
        insmod('/ds194/slow-c.js', 's2');
        </script>
        <script type="module" src="/ds194/p-c1.js"></script>
        </body></html>
        """;

    private const string PageC2 = """
        <!DOCTYPE html><html><body><script>
        window.__counts = { winload: 0 };
        window.addEventListener('load', function(){ window.__counts.winload++; });
        window.__sharedEvals = 0; window.__evt = {};
        function insmod(src, key){ var s = document.createElement('script'); s.type = 'module'; s.src = src; s.addEventListener('load', function(){ window.__evt[key] = 'load'; }); s.addEventListener('error', function(){ window.__evt[key] = 'error'; }); document.body.appendChild(s); }
        window.__insmod = insmod;
        insmod('/ds194/shared-c.js', 'sh1');
        </script>
        <script type="module" src="/ds194/p-c2.js"></script>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = uri.AbsolutePath switch
        {
            "/ds194/a" => PageA,
            "/ds194/b" => PageB,
            "/ds194/c1" => PageC1,
            "/ds194/c2" => PageC2,
            _ => null,
        };
        return Task.FromResult(html is null
            ? new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""))
            : new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html)));
    }

    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (LegacyRequests) LegacyRequests.Add(uri.AbsolutePath);
        FetchedPage Page(string body) => new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body));
        FetchedPage NotFound() => new(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""));
        switch (uri.AbsolutePath)
        {
            case "/ds194/dyn-a.js":
                await Task.Delay(300, cancellationToken);
                return Nth("/ds194/dyn-a.js") >= 2
                    ? NotFound()
                    : Page("window.__aEvals = (window.__aEvals || 0) + 1; export const token = 'a-v1';");
            case "/ds194/keep-a.js":
                await Task.Delay(300, cancellationToken);
                return Page("window.__keepEvals = (window.__keepEvals || 0) + 1; export const token = 'keep';");
            case "/ds194/dyn-b.js":
                await Task.Delay(300, cancellationToken);
                return Nth("/ds194/dyn-b.js") >= 2
                    ? Page("import './dep2.js'; window.__b2Evals = (window.__b2Evals || 0) + 1; export const token = 'b-v2';")
                    : Page("window.__bEvals = (window.__bEvals || 0) + 1; export const token = 'b-v1';");
            case "/ds194/dep2.js":
                await Task.Delay(50, cancellationToken);
                return Dep2Fails
                    ? NotFound()
                    : Page("window.__dep2Evals = (window.__dep2Evals || 0) + 1; export const dep = 1;");
            case "/ds194/slow-c.js":
                await Task.Delay(1500, cancellationToken);
                return Page("window.__slowEvals = (window.__slowEvals || 0) + 1; export const slowc = 1;");
            case "/ds194/shared-c.js":
                await Task.Delay(Nth("/ds194/shared-c.js") >= 2 ? 100 : 1500, cancellationToken);
                return Page("window.__sharedEvals = (window.__sharedEvals || 0) + 1; export const shared = 1;");
            case "/ds194/p-c2.js":
                return Page("import './shared-c.js'; window.__pc2 = true; export const pc2 = 1;");
            case "/ds194/p-c1.js":
                return Page("window.__pc1 = true; export const pc1 = 1;");
            case "/ds194/p1.js":
                return Page("import './depslow.js'; window.__p1 = true; await new Promise(function(r){ setTimeout(r, 50); }); window.__p1Done = true; export const p1 = 1;");
            case "/ds194/depslow.js":
                await Task.Delay(900, cancellationToken);
                return Page("export const slow = 1;");
            case "/ds194/p2.js":
                return Page("window.__p2 = true; export const p2 = 1;");
            default: return NotFound();
        }
    }
}

sealed class DS149Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<script>window.__dcl = 0; window.__winload = 0;"
        + "document.addEventListener('DOMContentLoaded', function(){ window.__dcl++; });"
        + "window.addEventListener('load', function(){ window.__winload++; });</script>"
        + "</body></html>";
    private const string Html2 = "<html><head></head><body>"
        + "<script>window.__page2 = true;</script>"
        + "</body></html>";

    public readonly List<string> ModuleRequests = new();
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void ReleaseGate() => gate.TrySetResult();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(uri.AbsolutePath == "/page2" ? Html2 : Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    private static FetchedPage Mod(Uri final, string source, bool cors = false) =>
        new(final, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(source))
        { Headers = cors ? [new KeyValuePair<string, string>("Access-Control-Allow-Origin", "*")] : [] };

    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (ModuleRequests) ModuleRequests.Add(uri.AbsoluteUri);
        if (uri.Host == "xo149.test")
        {
            return uri.AbsolutePath switch
            {
                "/xo.js" => Mod(uri, "window.__xoRan = true;", cors: true),
                "/xo-nocors.js" => Mod(uri, "window.__xoNoRan = true;"),
                _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
            };
        }
        switch (uri.AbsolutePath)
        {
            case "/gated-mod.js":
                await gate.Task;
                return Mod(uri, "localStorage.setItem('__gatedMod', 'ran'); window.__gatedModRan = true;");
            case "/dep-slow-shared.js":
                await Task.Delay(600);
                return Mod(uri, "window.__slowDepEvals = (window.__slowDepEvals || 0) + 1; export const slow = 1;");
            case "/dep-ord-slow.js":
                await Task.Delay(600);
                return Mod(uri, "export const x = 1;");
            case "/dep-async-slow.js":
                await Task.Delay(600);
                return Mod(uri, "export const y = 1;");
            case "/dep-shared.js":
                await Task.Delay(80);
                return Mod(uri, "window.__depEvals = (window.__depEvals || 0) + 1; export const token = { id: 42 };");
            case "/dep-ord-fast.js":
                await Task.Delay(50);
                return Mod(uri, "export const x = 2;");
            case "/dep-async-fast.js":
                await Task.Delay(50);
                return Mod(uri, "export const y = 2;");
        }
        return uri.AbsolutePath switch
        {
            "/mod-ext.js" => Mod(uri, "window.__extMod = (window.__extMod || 0) + 1; window.__extCS = document.currentScript;"),
            "/uses-a.js" => Mod(uri, "import { token } from './dep-shared.js'; window.__usesA = token.id;"),
            "/uses-b.js" => Mod(uri, "import { token } from './dep-shared.js'; window.__usesB = token.id;"),
            "/ov-a.js" => Mod(uri, "import './dep-slow-shared.js'; window.__ovOrder = window.__ovOrder || []; window.__ovOrder.push('OVA');"),
            "/ov-b.js" => Mod(uri, "import './dep-slow-shared.js'; window.__ovOrder = window.__ovOrder || []; window.__ovOrder.push('OVB');"),
            "/cyc/a.js" => Mod(uri, "import { bval, readA } from './b.js'; export let aval = 'unset'; aval = 'A-set'; window.__cyc = bval + '/' + readA();"),
            "/cyc/b.js" => Mod(uri, "import { aval } from './a.js'; export const bval = 'B'; export function readA() { return aval; }"),
            "/one.js" => Mod(uri, "window.__oneEvals = (window.__oneEvals || 0) + 1;"),
            "/dual.js" => Mod(uri, "window.__dualEvals = (window.__dualEvals || 0) + 1; export const tag = 'dual';"),
            "/dual2.js" => Mod(uri, "window.__dual2Evals = (window.__dual2Evals || 0) + 1; export const tag = 'dual2';"),
            "/redir.js" => Mod(new Uri("https://ds149.test/lib/final.js"), "import { s } from './sib.js'; window.__redirMeta = import.meta.url; window.__redirSib = s;"),
            "/lib/final.js" => Mod(uri, "import { s } from './sib.js'; window.__redirMeta = import.meta.url; window.__redirSib = s;"),
            "/lib/sib.js" => Mod(uri, "export const s = 'sib-ok';"),
            "/fail-entry.js" => Mod(uri, "import './missing-dep.js'; window.__failEntryRan = true;"),
            "/also-fails.js" => Mod(uri, "import './missing-dep.js'; window.__alsoFailsRan = true;"),
            "/throw.js" => Mod(uri, "window.__throwModRan = true; throw new Error('mod boom');"),
            "/tla.js" => Mod(uri, "window.__tla = window.__tla || []; window.__tla.push('start'); await new Promise(function(r) { setTimeout(r, 300); }); window.__tla.push('after');"),
            "/ord-mod-a.js" => Mod(uri, "import './dep-ord-slow.js'; window.__ordMods = window.__ordMods || []; window.__ordMods.push('OA');"),
            "/ord-mod-b.js" => Mod(uri, "import './dep-ord-fast.js'; window.__ordMods = window.__ordMods || []; window.__ordMods.push('OB');"),
            "/ord-async-a.js" => Mod(uri, "import './dep-async-slow.js'; window.__ordAsync = window.__ordAsync || []; window.__ordAsync.push('OA2');"),
            "/ord-async-b.js" => Mod(uri, "import './dep-async-fast.js'; window.__ordAsync = window.__ordAsync || []; window.__ordAsync.push('OB2');"),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        };
    }
}

sealed class DS147Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<script>window.__dcl = 0; window.__winload = 0;"
        + "document.addEventListener('DOMContentLoaded', function(){ window.__dcl++; });"
        + "window.addEventListener('load', function(){ window.__winload++; });</script>"
        + "</body></html>";
    private const string Html2 = "<html><head></head><body>"
        + "<script>window.__page2 = true;</script>"
        + "</body></html>";

    public readonly List<string> Requested = new();
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void ReleaseGate() => gate.TrySetResult();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(uri.AbsolutePath == "/page2" ? Html2 : Html)));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (Requested) Requested.Add(uri.AbsoluteUri);
        FetchedPage Page(int status, string body) => new(uri, status, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body));
        switch (uri.AbsolutePath)
        {
            case "/slow-a.js": await Task.Delay(800); return Page(200, "window.__asyncExec.push('A');");
            case "/fast-b.js": await Task.Delay(200); return Page(200, "window.__asyncExec.push('B');");
            case "/imm.js": return Page(200, "window.__immExec.push('IMM');");
            case "/ord-a.js": await Task.Delay(800); return Page(200, "window.__ordExec.push('OA');");
            case "/ord-b.js": await Task.Delay(200); return Page(200, "window.__ordExec.push('OB');");
            case "/fast-c.js": await Task.Delay(150); return Page(200, "window.__ordExec.push('FAST');");
            case "/fail404.js": await Task.Delay(50); return Page(404, "window.__fail404Ran = true;");
            case "/ord-c.js": await Task.Delay(100); return Page(200, "window.__ord2Exec.push('OC');");
            case "/load.js": await Task.Delay(50); return Page(200, "window.__loadExec = 'ran';");
            case "/throw.js": await Task.Delay(50); return Page(200, "window.__throwRan = true; throw new Error('boom');");
            case "/cs.js": await Task.Delay(50); return Page(200, "window.__csOk = document.currentScript === window.__csEl;");
            case "/pa.js": await Task.Delay(120); return Page(200, "window.__paRan = true;");
            case "/pb.js": await Task.Delay(60); return Page(200, "window.__pbRan = true;");
            case "/inserter.js": await Task.Delay(50); return Page(200, "window.__nestExec.push('INS'); var s = document.createElement('script'); s.src = '/nested.js'; document.body.appendChild(s);");
            case "/nested.js": await Task.Delay(50); return Page(200, "window.__nestExec.push('NESTED');");
            case "/late.js": await Task.Delay(50); return Page(200, "window.__lateRan = true;");
            case "/rem.js": await Task.Delay(300); return Page(200, "window.__remRan = true;");
            case "/gated.js": await gate.Task; return Page(200, "localStorage.setItem('__gated', 'ran'); window.__gatedRan = true;");
            case "/failnet.js": await Task.Delay(50); throw new System.Net.Http.HttpRequestException("simulated network failure");
            default: return Page(404, "");
        }
    }
}

/// <summary>Serves the section-250 fixtures (module deferral):
/// five pages over one recorder prelude -- (a) the Tom's shape,
/// an inline module ahead of the inline classic that defines the
/// global it reads; (b) the interleaved deferred set (external
/// module, defer classic, inline module) ahead of two
/// parser-blocking classics; (c) a module graph whose dependency
/// fetch is delayed 400ms; (d) a throwing module ahead of a good
/// module and a defer classic; (e) a slow async classic (600ms)
/// beside an inline module and an inline classic. Classic
/// externals are served on the checked transport and the legacy
/// script entry alike (the DS164 stub pattern); module fetches
/// travel the legacy entry.</summary>
sealed class Mod250Fetcher : PageFetcher
{
    private const string Prelude = """
        <script>
        window.__log = [];
        window.__push = function(s){ window.__log.push(s); };
        document.addEventListener('DOMContentLoaded', function(){ window.__push('dcl:' + document.readyState); });
        window.addEventListener('load', function(){ window.__push('load:' + document.readyState); });
        </script>
        """;

    private const string PageA = """
        <!DOCTYPE html><html><head><meta charset="utf-8">
        """ + Prelude + """
        <script type="module">
        window.__push('modA:' + (typeof window.__lateGlobal) + ':' + document.readyState);
        </script>
        <script>
        window.__lateGlobal = {};
        window.__push('classic:' + document.readyState);
        </script>
        </head><body></body></html>
        """;

    private const string PageB = """
        <!DOCTYPE html><html><head><meta charset="utf-8">
        """ + Prelude + """
        <script type="module" src="/m1.js"></script>
        <script defer src="/d.js"></script>
        <script type="module">window.__push('M2:' + document.readyState);</script>
        <script src="/b.js"></script>
        <script>window.__push('E:' + document.readyState);</script>
        </head><body></body></html>
        """;

    private const string PageC = """
        <!DOCTYPE html><html><head><meta charset="utf-8">
        """ + Prelude + """
        <script type="module" src="/imp.js"></script>
        <script>window.__push('classicC:' + document.readyState);</script>
        </head><body></body></html>
        """;

    private const string PageD = """
        <!DOCTYPE html><html><head><meta charset="utf-8">
        """ + Prelude + """
        <script type="module">window.__push('T1:' + document.readyState); throw new Error('boom-d');</script>
        <script type="module">window.__push('T2:' + document.readyState);</script>
        <script defer src="/d2.js"></script>
        </head><body></body></html>
        """;

    private const string PageE = """
        <!DOCTYPE html><html><head><meta charset="utf-8">
        """ + Prelude + """
        <script async src="/async-slow.js"></script>
        <script type="module">window.__push('ME:' + document.readyState);</script>
        <script>window.__push('classicE:' + document.readyState);</script>
        </head><body></body></html>
        """;

    private static FetchedPage Html(Uri uri, string body) =>
        new(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(body));

    private static FetchedPage Js(Uri uri, string body) =>
        new(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(body));

    private static async Task<FetchedPage> ServeScript(Uri uri, CancellationToken cancellationToken)
    {
        switch (uri.AbsolutePath)
        {
            case "/m1.js": return Js(uri, "window.__push('M1:' + document.readyState);");
            case "/d.js": return Js(uri, "window.__push('D:' + document.readyState);");
            case "/b.js": return Js(uri, "window.__push('B:' + document.readyState);");
            case "/d2.js": return Js(uri, "window.__push('D2:' + document.readyState);");
            case "/imp.js": return Js(uri, "import './dep.js'; window.__push('importer:' + document.readyState);");
            case "/dep.js":
                await Task.Delay(400, cancellationToken);
                return Js(uri, "window.__push('dep:' + document.readyState);");
            case "/async-slow.js":
                await Task.Delay(600, cancellationToken);
                return Js(uri, "window.__push('ASYNC:' + document.readyState);");
            default: return new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""));
        }
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath switch
        {
            "/a" => Html(uri, PageA),
            "/b" => Html(uri, PageB),
            "/c" => Html(uri, PageC),
            "/d" => Html(uri, PageD),
            "/e" => Html(uri, PageE),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return await ServeScript(uri, cancellationToken);
    }

    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return await ServeScript(uri, cancellationToken);
    }
}

internal partial class Program
{

    // ---- 31. Script fetch: origins and the transport. PageOrigin is
    internal static async Task Section031()
    {
// ---- 31. Script fetch: origins and the transport. PageOrigin is
// pure; the integration arm runs the real transport, the real
// cookie jar and the real JavaScript binding against two loopback
// servers whose only difference is the port — which makes them
// different origins. Cross-origin behaviour itself (CORS grants,
// the request now being SENT and the response filtered) is
// section 34; here the cross-origin fetches reject because the
// second server grants nothing.
{
    Check(PageOrigin.Of(new Uri("http://EXAMPLE.com./path")) == PageOrigin.Of(new Uri("http://example.com:80/")), "origin: case, trailing dot and the explicit default port normalize away");
    Check(PageOrigin.Of(new Uri("https://a.test/")) == PageOrigin.Of(new Uri("https://a.test:443/x")), "origin: https default port is 443");
    Check(!PageOrigin.SameOrigin(new Uri("http://a.test/"), new Uri("http://a.test:8080/")), "origin: a distinct port is a distinct origin");
    Check(!PageOrigin.SameOrigin(new Uri("http://a.test/"), new Uri("https://a.test/")), "origin: a scheme difference is a distinct origin");
    Check(!PageOrigin.SameOrigin(new Uri("http://a.test/"), new Uri("http://sub.a.test/")), "origin: a subdomain is a distinct origin");
    Check(PageOrigin.SameOrigin(new Uri("http://[::1]:8080/"), new Uri("http://[::1]:8080/x")), "origin: IPv6 literals compare by address and port");
    Check(PageOrigin.Of(new Uri("data:text/html,hi")) is null && PageOrigin.Of(new Uri("about:blank")) is null && PageOrigin.Of(new Uri("file:///tmp/x")) is null && PageOrigin.Of(null) is null,
        "origin: opaque and unavailable origins establish nothing (policies fail closed)");
    Check(PageOrigin.Of(new Uri("about:blank")) is null, "origin: an opaque page origin establishes nothing (the bridge fails closed for it)");
    Check(!PageOrigin.SameOrigin(new Uri("http://a.test/"), new Uri("http://b.test/")), "origin: different hosts are not same-origin");
    Check(PageOrigin.Serialize(new Uri("http://EXAMPLE.com.:80/x")) == "http://example.com" && PageOrigin.Serialize(new Uri("https://a.test:8443/")) == "https://a.test:8443" && PageOrigin.Serialize(new Uri("http://[::1]:8080/")) == "http://[::1]:8080",
        "origin: serialization omits default ports, keeps non-default ones, and brackets IPv6");

    if (JavaScriptCoreEngine.IsAvailable)
    {
        using var serverB = new MiniHttpServer(path => path switch
        {
            "/data" => (200, "Content-Type: text/plain", "b-data"),
            _ => (200, "Content-Type: text/html", "<title>b</title><script>window.__which='b';</script><p>page b</p>"),
        });
        using var serverA = new MiniHttpServer(path => path switch
        {
            "/data" => (200, "Content-Type: text/plain", "a-data"),
            "/set" => (200, "Content-Type: text/plain\r\nSet-Cookie: sid=abc; Path=/", "set"),
            "/redir-same" => (302, $"Location: /data", ""),
            "/redir-cross" => (302, $"Location: http://127.0.0.1:{serverB.Port}/data", ""),
            "/gate" => MiniHttpServer.Gated,
            _ => (200, "Content-Type: text/html", "<title>a</title><p>page a</p>"),
        });
        var pageHtml = $$"""
            <html><head><title>origin tests</title></head><body><script>
            window.__r = {};
            async function t(name, url, read) {
              try { var resp = await fetch(url); window.__r[name] = 'ok:' + resp.status + (read ? ':' + (await resp.text()) : ''); }
              catch (e) { window.__r[name] = 'err'; }
            }
            window.__run = (async () => {
              await t('same', '/data', true);
              await t('crossPort', 'http://127.0.0.1:{{serverB.Port}}/data', false);
              await t('redirCross', '/redir-cross', false);
              await t('setCookie', '/set', false);
              await t('redirSame', '/redir-same', true);
              await t('scheme', 'https://127.0.0.1:{{serverA.Port}}/data', false);
            })();
            </script></body></html>
            """;
        serverA.SetRoot(pageHtml);
        var realFetcher = new PageFetcher();
        using var oView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), realFetcher), realFetcher, networkGrant);
        await oView.NavigateAsync(new Uri($"http://127.0.0.1:{serverA.Port}/"));
        async Task<string?> Result(string key)
        {
            for (int i = 0; i < 200; i++)
            {
                oView.PumpScriptTasks();
                if (oView.Evaluate($"window.__r && window.__r.{key}") is string s) return s;
                await Task.Delay(25);
            }
            return null;
        }
        Check(await Result("same") == "ok:200:a-data", "fetch subset: a same-origin fetch resolves with the body");
        Check(await Result("crossPort") == "err", "fetch subset: a cross-origin fetch (distinct port) rejects without a CORS grant");
        Check(serverB.Requests.Any(r => r.Path == "/data" && r.Cookie is null), "fetch subset: the cross-origin request WAS sent (CORS protects reading) but carried no cookies");
        Check(await Result("redirCross") == "err", "fetch subset: a cross-origin redirect target without a grant rejects");
        Check(serverA.Requests.Any(r => r.Path == "/redir-cross"), "fetch subset: the redirect's first hop was sent (surface 3 follows cross-origin chains; the de635ea pre-send denial is corrected)");
        Check(await Result("setCookie") == "ok:200", "fetch subset: the cookie-setting fetch succeeds");
        Check(await Result("redirSame") == "ok:200:a-data", "fetch subset: a same-origin redirect resolves");
        Check(serverA.Requests.Any(r => r.Path == "/data" && r.Cookie is not null && r.Cookie.Contains("sid=abc")),
            "fetch subset: the session cookie rides the same-origin redirect's second request");
        Check(await Result("scheme") == "err", "fetch subset: an https URL on an http origin rejects (scheme is part of the origin)");
        Check(serverB.Requests.Count(r => r.Path == "/data") == 2 && serverB.Requests.All(r => r.Cookie is null),
            "fetch subset: both cross-origin hops were sent (the direct fetch and the redirected chain's hop, surface 3) and carried no cookies");

        // Cancellation at the transport: a gated request with an
        // already-cancelled token unwinds as cancelled.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var pageA = new Uri($"http://127.0.0.1:{serverA.Port}/");
        Check(await ThrowsAsync<OperationCanceledException>(realFetcher.FetchCheckedAsync(new Uri($"http://127.0.0.1:{serverA.Port}/data"),
            uri => { if (!PageOrigin.SameOrigin(pageA, uri)) throw new UnauthorizedAccessException(); }, cancelled.Token)),
            "fetch subset: a cancelled token unwinds the checked fetch");

        // Navigation replacement: a fetch in flight on page A must
        // never deliver after the view navigates to page B.
        serverA.SetRoot("<html><head><title>a2</title></head><body><script>window.__late='pending'; fetch('/gate').then(() => window.__late='resolved', () => window.__late='rejected');</script><p>a2</p></body></html>");
        await oView.NavigateAsync(new Uri($"http://127.0.0.1:{serverA.Port}/"));
        for (int i = 0; i < 100 && !serverA.Requests.Any(r => r.Path == "/gate"); i++) await Task.Delay(25);
        Check(serverA.Requests.Any(r => r.Path == "/gate"), "fetch subset: the gated fetch is in flight");
        await oView.NavigateAsync(new Uri($"http://127.0.0.1:{serverB.Port}/"));
        serverA.ReleaseGate();
        for (int i = 0; i < 20; i++) { oView.PumpScriptTasks(); await Task.Delay(25); }
        Check((string?)oView.Evaluate("window.__which") == "b" && (string?)oView.Evaluate("typeof window.__late") == "undefined",
            "fetch subset: the replaced page's late fetch result is never delivered; the new page stands");
        Console.WriteLine("Browser fetch-origin checks passed");
    }
    else Console.WriteLine("Browser fetch-origin integration skipped (JavaScriptCore unavailable)");
}
    }

    // ---- 54. Script eligibility + async/defer (Slashdot task): non-JS
    internal static async Task Section054()
    {
// ---- 54. Script eligibility + async/defer (Slashdot task): non-JS
// script types are data and never execute (Slashdot's handlebars
// templates produced phantom private-name syntax errors); module
// scripts wait for the module slice; async scripts execute when
// their fetch completes — ahead of a slow in-order script — while
// defer scripts keep document order in the post-parse pass.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ordFetch = new ScriptOrderFetcher();
    using var o54View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ordFetch), ordFetch, networkGrant);
    var nav54 = o54View.NavigateAsync(new Uri("https://ord.test/"));
    await ordFetch.ClassicRequested.Task;
    ordFetch.ReleaseClassic();
    await ordFetch.SlowAsyncRequested.Task;
    ordFetch.ReleaseSlowAsync();
    await nav54;
    Check(o54View.Evaluate("__order.join(',')") as string == "start,fast-async,slow-classic,inline-after,defer,slow-async",
        $"script-order: async beats the gated classic, defer keeps order, slow async lands last (got {o54View.Evaluate("__order.join(',')")})");
    Check(o54View.ScriptDiagnostics.Count == 0, $"script-order: no script on the page is diagnosed (templates and text/plain never execute) — {string.Join(" | ", o54View.ScriptDiagnostics)}");
    Console.WriteLine("Browser script-order checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - script-order checks not run");
    }

    // ---- 70. Module scripts (native, custom JSC build): the graph
    internal static async Task Section070()
    {
// ---- 70. Module scripts (native, custom JSC build): the graph
// is discovered by scanning static specifiers, fetched in CORS
// mode through the checked transport, registered with the engine,
// and executed by the engine's own module loader — cycles, live
// bindings, top-level await and import.meta are native semantics.
// A runtime dynamic import resolves when its target is in the
// discovered graph or fetchable on demand through the checked
// transport (Report 6, WS1); it rejects when the fetch fails.
// Non-JS MIME types,
// ungranted cross-origin responses and bare specifiers fail closed
// with diagnostics; nothing executes as a classic script.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && JavaScriptCoreEngine.ModulesAvailable)
{
    using var modView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new ModuleFetcher()), pageCapabilities: networkGrant);
    await modView.NavigateAsync(new Uri("https://mod.test/"));
    var modDiagnostics = await modView.RunScriptsAsync();
    Check((string?)modView.Evaluate("__order.join(',')") == "dep,main",
        "modules: a dependency evaluates before its importer");
    Check((string?)modView.Evaluate("__main") == "dep-default:42:hi",
        "modules: default, named and function exports bind");
    Check((string?)modView.Evaluate("__ns") == "42:dep-default",
        "modules: a namespace import reads the dependency's exports object");
    Check((double?)modView.Evaluate("__sharedCount") == 1,
        "modules: a diamond dependency evaluates exactly once");
    Check((string?)modView.Evaluate("__re") == "42:o",
        "modules: named and star re-exports forward the dependency's values");
    Check((string?)modView.Evaluate("__cors") == "cdn-lib",
        "modules: a cross-origin module with a CORS grant executes");
    Check((string?)modView.Evaluate("__x") == "y",
        "modules: a cyclic graph executes with the engine's linking (the back-edge binding is not read during the cycle)");
    Check((string?)modView.Evaluate("__live") == "0,1",
        "modules: bindings are live — an importer reads the export's current value, not a snapshot");
    Check((string?)modView.Evaluate("__tla") == "tl",
        "modules: top-level await completes before the entry settles");
    Check((string?)modView.Evaluate("__meta") == "https://mod.test/meta.js",
        "modules: import.meta.url is the module's resolved key");
    Check((double?)modView.Evaluate("__dynNs") == 42,
        "modules: a dynamic import of a module in the discovered graph resolves to its namespace");
    Check((string?)modView.Evaluate("__ghost") == "rejected" && (bool?)modView.Evaluate("__ghostEntry === true") == true,
        "modules: a dynamic import whose on-demand fetch fails (404) rejects");
    Check((bool?)modView.Evaluate("window.__notjs === undefined && window.__nocors === undefined && window.__bare === undefined") == true,
        "modules: wrong-MIME, ungranted-CORS and bare-specifier modules never execute");
    Check(modDiagnostics.Any(d => d.Contains("bare specifier")),
        "modules: a bare specifier without an import map is rejected with a diagnostic");
    Check(!modDiagnostics.Any(d => d.Contains("cyclic")),
        "modules: no diagnostic claims cyclic imports are unsupported (they are native now)");
    Check(modDiagnostics.Any(d => d.Contains("not a JavaScript MIME type")),
        "modules: a non-JavaScript MIME type is refused with a diagnostic");
    Check(modDiagnostics.Any(d => d.Contains("CORS")),
        "modules: a cross-origin module without a CORS grant is refused with a diagnostic");
    Check((bool?)modView.Evaluate("typeof __nctModules === 'undefined'") == true,
        "modules: no transform registry exists on the global (modules are the engine's own)");
    Console.WriteLine("Browser module-script checks passed");
}
else if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    Console.WriteLine("skip: the loaded JavaScriptCore has no module shim - module script checks not run");
else Console.WriteLine("skip: lexbor or JSC unavailable - module script checks not run");
    }

    // 80. Module redirects: a module's identity is its final
    internal static async Task Section080()
    {
// 80. Module redirects: a module's identity is its final
// response URL. Discovery registers sources under
// FetchedPage.FinalUri, resolves dependencies against it, and
// records requested -> final aliases; the engine's resolve step
// canonicalizes through them, so relative imports,
// import.meta.url, caching, cycles and repeated imports all key
// on the final URL. The fake transport models a redirect by
// returning a FetchedPage whose FinalUri differs from the
// request (a chain collapses to its final URL, which is all a
// transport reports). Requires the shim's resolve callback.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.ModuleAliasesAvailable)
{
    var redirFetcher = new RedirectModuleFetcher();
    using var redirView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), redirFetcher), redirFetcher, pageCapabilities: networkGrant);
    await redirView.NavigateAsync(new Uri("https://rdir.test/"));
    string Eval(string script) => redirView.Evaluate(script) as string ?? "";
    Check(Eval("window.__helper") == "right-dir", "80: a redirected entry's relative import resolves against the final URL's directory");
    Check(Eval("window.__lib") == "v3-util", "80: a dependency redirecting to another directory resolves its own imports there");
    Check(Eval("window.__mainMeta") == "https://rdir.test/app/v2/main.js", "80: import.meta.url reports the final URL");
    Check(Eval("window.__depMeta") == "https://rdir.test/app/v2/meta.js", "80: an unredirected module's import.meta.url is its request URL");
    Check(Eval("window.__cyc") == "B/A-set", "80: a cycle through a redirect shares one module instance (live binding reads the final value)");
    Check((redirView.Evaluate("window.__aEvals") as double?) == 1, "80: the cycle's entry module evaluated once");
    Check(Eval("window.__oneInstance") == "yes", "80: two requested URLs redirecting to one final URL are one module instance");
    Check((redirView.Evaluate("window.__sharedEvals") as double?) == 1, "80: the shared final module evaluated once across both spellings");
    Check(Eval("window.__chain") == "deep|https://rdir.test/chain/deep/end.js", "80: a redirect chain keys the module at the chain's final URL");
    Check(Eval("window.__xoOk") == "xo-ok", "80: a cross-origin redirect with a CORS grant on the final response executes, resolving against the final URL");
    Check(Eval("window.__xoNo") == "", "80: a cross-origin redirect without a grant on the final response does not execute");
    Check(Eval("window.__failRan") == "", "80: a module whose dependency redirects to a non-JavaScript response does not execute");
    Check(redirView.ScriptDiagnostics.Any(d => d.Contains("cdnno.test")), "80: the refused cross-origin redirect leaves a diagnostic");
    Check(redirView.ScriptDiagnostics.Any(d => d.Contains("gone")), "80: the failed dependency redirect leaves a diagnostic");
    Check(!redirFetcher.Requests.Any(u => u.AbsolutePath is "/app/helper.js" or "/app/v2/util.js"), "80: the wrong-directory poison modules were never fetched");
}
else Console.WriteLine("80: skipped (native module aliases unavailable)");
    }

    // 92: module top-level await settles during the script stage
    internal static async Task Section092()
    {
// 92: module top-level await settles during the script stage
// (live-site responsiveness/compatibility programme): a module
// whose TLA waits on a timer task must settle because the stage
// pumps the task queue while it waits — at cd1803a nothing pumped
// during the wait, so the fwcdn module on Tom's Hardware could
// only exit through the 15-second limit. A dynamic import outside
// the discovered graph at TLA must reject, not hang. Module
// execution needs the custom-build shim (the section-80 family of
// gates): a stock JavaScriptCore never runs the modules, so the
// assertions cannot run there either.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.ModulesAvailable)
{
    var tlaFetcher = new TlaFetcher();
    var tlaView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tlaFetcher), tlaFetcher, pageCapabilities: networkGrant);
    await tlaView.NavigateAsync(new Uri("https://tla.test/"));
    string TEv(string script) => tlaView.Evaluate(script) as string ?? "";
    Check(TEv("window.__tlaTimer || ''") == "settled", "92: a module whose top-level await waits on a timer settles during the script stage");
    Check(TEv("window.__dynTla || ''") == "rejected", "92: a top-level dynamic import outside the discovered graph rejects instead of hanging");
    Check(!tlaView.ScriptDiagnostics.Any(d => d.Contains("did not settle")), "92: no module hit the settle limit");
    tlaView.Dispose();
}
else if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    Console.WriteLine("92: skipped (the loaded JavaScriptCore has no module shim - module TLA checks not run)");
else Console.WriteLine("92: skipped (no Lexbor/JSC)");
    }

    // ---- 110. Settled dynamic import (scrolling programme, Report 6,
    internal static async Task Section110()
    {
// ---- 110. Settled dynamic import (scrolling programme, Report 6,
// WS1): before this fix a settled page's import() of a module
// outside the navigation-time discovered graph always rejected -
// classic scripts were evaluated anonymously, so the loader kept
// the raw relative specifier as the module key, and the engine's
// source map was closed (populated only by graph discovery). The
// fix evaluates classic scripts with their source URL and serves
// graph misses on demand through the same checked module
// transport, on the evaluating thread (the document owner in
// owner mode, the settled pump otherwise). Proven in BOTH
// configurations below, plus an engine-level referrer check and a
// navigation-during-import check.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && JavaScriptCoreEngine.ModulesAvailable)
{
    // Engine level: the provider is asked for the canonical
    // absolute key (the classic script's source URL is the
    // referrer), once; a graph hit never consults it.
    var eng110 = new JavaScriptCoreEngine();
    var doc110 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:dyn import"), null).Document;
    eng110.BindDocument(doc110);
    var providerKeys110 = new List<string>();
    eng110.ModuleSourceProvider = key =>
    {
        lock (providerKeys110) providerKeys110.Add(key);
        return key == "https://eng.test/dir/rel.js"
            ? new JavaScriptCoreEngine.ModuleFetchResult("export const v = 'rel-ok';", key)
            : null;
    };
    eng110.Evaluate("globalThis.__eng = 'unset'; import('./rel.js').then(ns => { globalThis.__eng = ns.v; }, () => { globalThis.__eng = 'rejected'; });", "https://eng.test/dir/page.html");
    for (var i = 0; i < 100 && (string?)eng110.Evaluate("__eng") == "unset"; i++) { eng110.RunTasks(); await Task.Delay(5); }
    Check((string?)eng110.Evaluate("__eng") == "rel-ok",
        "110: engine-level dynamic import resolves through the on-demand provider");
    Check(providerKeys110.Count == 1 && providerKeys110[0] == "https://eng.test/dir/rel.js",
        "110: the provider is asked for the canonical absolute key, exactly once (source URL as referrer)");
    eng110.SetModuleSources(new Dictionary<string, string> { ["https://eng.test/dir/graph.js"] = "export const v = 'graph-ok';" });
    eng110.Evaluate("import('./graph.js').then(ns => { globalThis.__engg = ns.v; }, () => { globalThis.__engg = 'rejected'; });", "https://eng.test/dir/page.html");
    for (var i = 0; i < 100 && (string?)eng110.Evaluate("__engg") is null; i++) { eng110.RunTasks(); await Task.Delay(5); }
    Check((string?)eng110.Evaluate("__engg") == "graph-ok" && providerKeys110.Count == 1,
        "110: a module in the registered graph resolves without consulting the provider");
    eng110.Dispose();

    async Task RunDynScenario110(bool ownerOn)
    {
        var tag110 = ownerOn ? "110-on" : "110-off";
        var fetcher110 = new DynImportFetcher();
        var savedOwner110 = BrowserPageView.OwnerPumpEnabled;
        BrowserPageView.OwnerPumpEnabled = ownerOn;
        try
        {
            using var view110 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher110), pageCapabilities: networkGrant);
            await view110.NavigateAsync(new Uri("https://dyn.test/"));
            await view110.RunScriptsAsync();
            async Task<bool> Until110(string expr, int timeoutMs = 15000)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (!ownerOn) view110.PumpScriptTasks();
                    bool ok110;
                    try { ok110 = (bool?)view110.Evaluate(expr) == true; } catch { ok110 = false; }
                    if (ok110) return true;
                    await Task.Delay(10);
                }
                return false;
            }
            Check(await Until110("window.__results.late === 'late:deep'"),
                $"{tag110}: a settled page's timer-initiated import of an undiscovered module settles; its transitive dependency evaluates (late:deep)");
            Check(await Until110("window.__results.identity === true") && (double?)view110.Evaluate("window.__sharedEvals") == 1 && fetcher110.Count("/shared.js") == 1,
                $"{tag110}: an already-loaded module keeps its identity - same namespace, evaluated once, never refetched");
            Check(await Until110("window.__concDone === true") && (double?)view110.Evaluate("window.__concEvals") == 1 && fetcher110.Count("/conc.js") == 1,
                $"{tag110}: concurrent imports of the same undiscovered module share one fetch and one evaluation");
            Check(await Until110("window.__results.tla === 'tla-done'"),
                $"{tag110}: a dynamically imported module's top-level await progresses on the settled execution path");
            Check(await Until110("window.__results.missing === 'rejected' && window.__results.throws === 'rejected' && window.__results.parse === 'rejected'"),
                $"{tag110}: fetch failure (404), evaluation failure and parse failure each reject the import");
            Check((string?)view110.Evaluate("window.__ord.join(',')") == "t0,micro,timer",
                $"{tag110}: microtask checkpoint order around the importing task is undisturbed (t0,micro,timer)");
            Check(fetcher110.Count("/late.js") == 1 && fetcher110.Count("/deep.js") == 1,
                $"{tag110}: each undiscovered module is fetched on demand exactly once");
            view110.Evaluate("document.getElementById('btn').dispatchEvent(new Event('click'))");
            Check(await Until110("window.__results.clicked === 'clicked'"),
                $"{tag110}: an import initiated from an input (click) handler settles");
        }
        finally { BrowserPageView.OwnerPumpEnabled = savedOwner110; }
    }
    await RunDynScenario110(false);
    await RunDynScenario110(true);

    // Navigation while an on-demand import fetch is in flight: the
    // old page's owner is blocked inside the fetch; navigation must
    // still complete and the new page must be fully alive.
    foreach (var ownerOn110 in new[] { true, false })
    {
        var tagH110 = ownerOn110 ? "110h-on" : "110h-off";
        var fetcherH110 = new DynImportFetcher();
        var savedOwner110h = BrowserPageView.OwnerPumpEnabled;
        BrowserPageView.OwnerPumpEnabled = ownerOn110;
        try
        {
            using var viewH110 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcherH110), pageCapabilities: networkGrant);
            await viewH110.NavigateAsync(new Uri("https://dyn.test/page-slow"));
            await viewH110.RunScriptsAsync();
            var waitSw110 = System.Diagnostics.Stopwatch.StartNew();
            while (!fetcherH110.SlowStarted && waitSw110.ElapsedMilliseconds < 10000)
            {
                if (!ownerOn110) viewH110.PumpScriptTasks();
                await Task.Delay(10);
            }
            Check(fetcherH110.SlowStarted, $"{tagH110}: the slow on-demand import fetch is in flight before navigation");
            var navSw110 = System.Diagnostics.Stopwatch.StartNew();
            var navH110 = viewH110.NavigateAsync(new Uri("https://dyn.test/page-b"));
            Check(await Task.WhenAny(navH110, Task.Delay(15000)) == navH110,
                $"{tagH110}: navigation during an in-flight on-demand import completes ({navSw110.ElapsedMilliseconds}ms)");
            await viewH110.RunScriptsAsync();
            var bSw110 = System.Diagnostics.Stopwatch.StartNew();
            var bAlive110 = false;
            while (bSw110.ElapsedMilliseconds < 10000 && !bAlive110)
            {
                if (!ownerOn110) viewH110.PumpScriptTasks();
                try { bAlive110 = (string?)viewH110.Evaluate("window.__bTimer") == "bt"; } catch { }
                if (!bAlive110) await Task.Delay(10);
            }
            Check(bAlive110, $"{tagH110}: the new page is fully alive after the interrupted import (its own timer fires)");
            Check((string?)viewH110.Evaluate("window.__slowDone ?? 'absent'") == "absent",
                $"{tagH110}: no retired-document import continuation lands on the new page");
        }
        finally { BrowserPageView.OwnerPumpEnabled = savedOwner110h; }
    }
    Console.WriteLine("Settled dynamic-import checks passed");
}
else Console.WriteLine("110: skipped (no Lexbor/JSC or no module shim)");

CheckSwitchIsolation("before section 111");
    }

    // ---- 146. Dynamic scripts DS1: script-element state, the
    internal static async Task Section146()
    {
// ---- 146. Dynamic scripts DS1: script-element state, the
// genuine HTMLScriptElement interface, preparation triggers,
// synchronous inline execution, document.currentScript.
// (Design + step-0 evidence: tasks-lists/
// youtube-capability-programme.md, DS1.) DS1 prepares external
// scripts but does NOT fetch them: the fetcher records every
// request, and the section asserts the dynamic external URLs
// are never requested, while the parser async script (the
// navigation pass's own fetch) demonstrably is.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ds146Fetch = new DS146Fetcher();
    using var view146 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ds146Fetch), ds146Fetch, networkGrant);
    await view146.NavigateAsync(new Uri("https://ds146.test/"));
    await view146.RunScriptsAsync();
    string S146(string s) => view146.Evaluate(s) as string ?? "";
    bool B146(string s) => S146(s) == "yes";
    Check(B146("window.__cs1ok === true ? 'yes' : 'no'"),
        "146: a parser script sees document.currentScript === itself during the navigation pass");
    Check(S146("window.__order.join(',')") == "parser2,parserAsync",
        "146: the pass runs the inline and async parser scripts (async fetched by the pass, in-order otherwise)");
    Check(S146("window.__csAsync") == "https://ds146.test/parser-async.js",
        "146: an async parser script also executes with currentScript set to its element");
    Check(B146("document.currentScript === null ? 'yes' : 'no'"),
        "146: document.currentScript is null outside script execution");
    view146.Evaluate("window.__timerCs = 'unset'; setTimeout(function(){ window.__timerCs = document.currentScript === null ? 'null' : 'set'; }, 0);");
    view146.PumpScriptTasks();
    var timerCs146 = "";
    for (var i = 0; i < 300 && timerCs146 != "null"; i++) { timerCs146 = S146("window.__timerCs"); if (timerCs146 != "null") await Task.Delay(10); }
    Check(timerCs146 == "null",
        "146: document.currentScript is null inside a timer callback (no stale association)");
    Check(B146("(function(){ var s = document.createElement('script'); s.textContent = 'window.__unconnected = 1;'; return typeof window.__unconnected === 'undefined' ? 'yes' : 'no'; })()"),
        "146: a created-but-unconnected inline script does not execute");
    Check(B146("(function(){ window.__log = []; window.__sDyn = null; var s = document.createElement('script'); window.__sDyn = s; s.textContent = \"window.__log.push('script'); window.__csDyn = document.currentScript === window.__sDyn;\"; window.__log.push('before'); document.body.appendChild(s); window.__log.push('after'); return (window.__log.join(',') === 'before,script,after' && window.__csDyn === true && document.currentScript === null) ? 'yes' : 'no'; })()"),
        "146: a connected inline script executes SYNCHRONOUSLY at insertion (before/script/after), with currentScript === itself, restored to null afterwards");
    Check(B146("(function(){ var s = document.createElement('script'); document.body.appendChild(s); var before = typeof window.__textTrig; s.textContent = 'window.__textTrig = 1;'; return (before === 'undefined' && window.__textTrig === 1) ? 'yes' : 'no'; })()"),
        "146: an empty connected script is reconsidered when its child text changes (textContent)");
    Check(B146("(function(){ var s = document.createElement('script'); document.body.appendChild(s); s.text = 'window.__textTrig2 = 2;'; return (window.__textTrig2 === 2 && s.text === 'window.__textTrig2 = 2;') ? 'yes' : 'no'; })()"),
        "146: script.text sets the child text (and reads it back), and the change triggers execution");
    Check(B146("(function(){ var s = document.createElement('script'); document.body.appendChild(s); s.src = 'https://ds146.test/dynamic-ext.js'; return s.getAttribute('src') === 'https://ds146.test/dynamic-ext.js' ? 'yes' : 'no'; })()"),
        "146: create -> append -> set src (the base loader's property path) prepares the element: the attribute lands");
    Check(B146("(function(){ var s = document.createElement('script'); s.src = 'https://ds146.test/dynamic-ext2.js'; document.body.appendChild(s); return s.src === 'https://ds146.test/dynamic-ext2.js' ? 'yes' : 'no'; })()"),
        "146: src set before insertion also prepares (and the getter resolves it absolutely)");
    Check(B146("(function(){ var list = document.scripts; for (var i = 0; i < list.length; i++) if (list[i].src === 'https://ds146.test/dynamic-ext.js') return 'yes'; return 'no'; })()"),
        "146: document.scripts includes the dynamically inserted external script");
    Check(B146("(function(){ var d = document.createElement('div'); var s = document.createElement('script'); s.textContent = 'window.__subtree = 1;'; d.appendChild(s); var detached = typeof window.__subtree; document.body.appendChild(d); return (detached === 'undefined' && window.__subtree === 1) ? 'yes' : 'no'; })()"),
        "146: inserting a connected subtree executes its descendant inline scripts (and not before, while detached)");
    Check(B146("(function(){ var h = document.getElementById('host'); h.innerHTML = '<script>window.__ihRan = 1;</' + 'script>'; var sc = h.querySelector('script'); document.body.appendChild(sc); return typeof window.__ihRan === 'undefined' ? 'yes' : 'no'; })()"),
        "146: an innerHTML-created script never executes -- not at insertion, and not when the same element is later moved into the body (fragment provenance, not a blanket rule)");
    Check(B146("(function(){ window.__dupCount = 0; var s = document.createElement('script'); s.textContent = 'window.__dupCount++;'; document.body.appendChild(s); s.remove(); document.body.appendChild(s); return window.__dupCount === 1 ? 'yes' : 'no'; })()"),
        "146: remove + reinsert of a started script does not execute it again (removal does not clear started state)");
    Check(B146("(function(){ window.__cloneSrc = 0; var s = document.createElement('script'); s.textContent = 'window.__cloneSrc++;'; document.body.appendChild(s); var c = s.cloneNode(true); document.body.appendChild(c); var afterStartedClone = window.__cloneSrc; var s2 = document.createElement('script'); s2.textContent = 'window.__cloneSrc += 10;'; var c2 = s2.cloneNode(true); document.body.appendChild(c2); return (afterStartedClone === 1 && window.__cloneSrc === 11) ? 'yes' : 'no'; })()"),
        "146: cloning carries already-started (a started script's clone does not execute; an unstarted script's clone does)");
    Check(B146("(function(){ var s = document.createElement('script'); s.type = 'text/plain'; s.textContent = 'window.__plainRan = 1;'; document.body.appendChild(s); return typeof window.__plainRan === 'undefined' ? 'yes' : 'no'; })()"),
        "146: a non-JavaScript type is not evaluated");
    Check(B146("(function(){ var s = document.createElement('script'); s.type = 'module'; s.textContent = 'window.__modRan = 1;'; document.body.appendChild(s); return typeof window.__modRan === 'undefined' ? 'yes' : 'no'; })()"),
        "146: a dynamic module script is classified at preparation and does NOT execute synchronously at insertion (modules are deferred by nature; DS3 owns module preparation -- the graph walk runs and the kick is posted as a task)");
    Check(B146("typeof window.__tplRan === 'undefined' ? 'yes' : 'no'"),
        "146: a template content script stays inert (never prepared while in the template)");
    Check(B146("(function(){ var tpl = document.getElementById('tpl'); document.body.appendChild(tpl.content.cloneNode(true)); return window.__tplRan === 1 ? 'yes' : 'no'; })()"),
        "146: a stamped clone of template content DOES execute on insertion (inertness is connectedness, not the started flag)");
    Check(B146("(function(){ window.__nest = []; var a = document.createElement('script'); window.__nestA = a; a.textContent = \"window.__nest.push(document.currentScript === window.__nestA ? 1 : -1); var b = document.createElement('script'); window.__nestB = b; b.textContent = 'window.__nest.push(document.currentScript === window.__nestB ? 2 : -2)'; document.body.appendChild(b); window.__nest.push(document.currentScript === window.__nestA ? 3 : -3);\"; document.body.appendChild(a); window.__nest.push(document.currentScript === null ? 4 : -4); return window.__nest.join(',') === '1,2,3,4' ? 'yes' : 'no'; })()"),
        "146: the currentScript stack nests (an inline script inserting another inline script: inner sees itself, outer's association is restored, top level is null)");
    Check(B146("(function(){ var names = ['src','async','type','text','defer','crossOrigin','referrerPolicy','integrity','noModule','onload','onerror']; for (var i = 0; i < names.length; i++) { var d = Object.getOwnPropertyDescriptor(HTMLScriptElement.prototype, names[i]); if (!d || typeof d.get !== 'function' || typeof d.set !== 'function') return 'no'; } return 'yes'; })()"),
        "146: HTMLScriptElement.prototype carries own accessor descriptors for all eleven DS1 members");
    Check(B146("(function(){ var s = document.createElement('script'); return (HTMLScriptElement.prototype.isPrototypeOf(s) && s instanceof HTMLScriptElement && Object.prototype.toString.call(s) === '[object HTMLScriptElement]') ? 'yes' : 'no'; })()"),
        "146: the interface prototype is genuinely in a script element's chain (isPrototypeOf, instanceof, @@toStringTag)");
    Check(B146("(function(){ var created = document.createElement('script'); var out = []; out.push(created.async === true); created.async = false; out.push(created.async === false); out.push(created.getAttribute('async') === null); var withAttr = document.createElement('script'); withAttr.setAttribute('async', ''); out.push(withAttr.async === true); out.push(document.getElementById('self').async === false); out.push(document.getElementById('pasync').async === true); return out.every(function(x){ return x; }) ? 'yes' : 'no'; })()"),
        "146: async semantics -- created scripts start force-async, the setter mutates state only (no attribute), the attribute alone reads true, a parser script without the attribute reads false");
    Check(B146("(function(){ var s = document.createElement('script'); s.type = 'text/plain'; var t1 = s.getAttribute('type') === 'text/plain' && s.type === 'text/plain'; s.defer = true; var d1 = s.getAttribute('defer') === '' && s.defer === true; s.defer = false; var d2 = s.getAttribute('defer') === null && s.defer === false; s.noModule = true; var n1 = s.hasAttribute('nomodule') && s.noModule === true; s.crossOrigin = 'use-credentials'; var c1 = s.getAttribute('crossorigin') === 'use-credentials' && s.crossOrigin === 'use-credentials'; s.crossOrigin = 'bogus'; var c2 = s.crossOrigin === 'anonymous'; s.crossOrigin = null; var c3 = s.crossOrigin === null && s.getAttribute('crossorigin') === null; s.referrerPolicy = 'no-referrer'; var r1 = s.getAttribute('referrerpolicy') === 'no-referrer' && s.referrerPolicy === 'no-referrer'; s.integrity = 'sha384-x'; var i1 = s.getAttribute('integrity') === 'sha384-x' && s.integrity === 'sha384-x'; return (t1 && d1 && d2 && n1 && c1 && c2 && c3 && r1 && i1) ? 'yes' : 'no'; })()"),
        "146: reflection round-trips -- type, defer, noModule, crossOrigin (CORS sanitization), referrerPolicy, integrity");
    Check(B146("(function(){ var s = document.createElement('script'); if (s.onload !== null || s.onerror !== null) return 'no'; var f = function(){}; s.onload = f; var a = s.onload === f; s.onload = null; var b = s.onload === null; var g = function(){}; s.onerror = g; var c = s.onerror === g; return (a && b && c) ? 'yes' : 'no'; })()"),
        "146: onload / onerror are working event-handler attributes (round-trip, null clears; delivery is DS2's)");
    Check(B146("(function(){ var s = document.createElement('script'); var empty = s.src === ''; s.src = '/rel.js'; return (empty && s.src === 'https://ds146.test/rel.js' && s.getAttribute('src') === '/rel.js') ? 'yes' : 'no'; })()"),
        "146: src reflection -- empty reads '', the getter resolves against the document URL, the setter writes the attribute verbatim");
    Check(ds146Fetch.Requested.Exists(u => u.Contains("parser-async")),
        "146: fetcher sanity -- the navigation pass DID fetch the parser async script");
    Check(ds146Fetch.Requested.Exists(u => u.Contains("dynamic-ext")),
        "146: dynamic external scripts ARE fetched (DS1 recorded preparation only; DS2 owns the fetch -- this check supersedes DS1's not-fetched assertion)");
    Console.WriteLine("Dynamic scripts DS1 checks passed");
}
else Console.WriteLine("146: skipped (no Lexbor/JSC)");
    }

    // ---- 147. Dynamic scripts DS2: external classic scripts --
    internal static async Task Section147()
    {
// ---- 147. Dynamic scripts DS2: external classic scripts --
// the checked fetch, the async (completion-order) and ordered
// (async = false) queues, load/error delivery over the
// non-bubbling dispatch, and the retirement invariants.
// (Design + DS1 inheritance: tasks-lists/
// youtube-capability-programme.md, DS2.) The fetcher is the
// section's deterministic server: per-path delays and outcomes,
// every request recorded. Where DS1 asserted dynamic external
// URLs are NEVER requested, DS2 asserts they are fetched,
// executed and evented in the standard's order.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ds147Fetch = new DS147Fetcher();
    using var view147 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ds147Fetch), ds147Fetch, networkGrant);
    await view147.NavigateAsync(new Uri("https://ds147.test/"));
    await view147.RunScriptsAsync();
    string S147(string s) => view147.Evaluate(s) as string ?? "";
    bool B147(string s) => S147(s) == "yes";
    async Task<bool> Wait147(string expr, int timeoutMs = 9000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            view147.PumpScriptTasks();
            if (S147(expr) == "yes") return true;
            await Task.Delay(15);
        }
        return S147(expr) == "yes";
    }
    async Task PumpFor147(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            view147.PumpScriptTasks();
            await Task.Delay(15);
        }
    }

    Check(B147("window.__dcl === 1 && window.__winload === 1 ? 'yes' : 'no'"),
        "147: lifecycle baseline -- the pass fired DOMContentLoaded and load exactly once each");

    // Async queue: execution in fetch-completion order.
    view147.Evaluate("window.__asyncExec = [];"
        + "var a = document.createElement('script'); a.src = '/slow-a.js'; document.body.appendChild(a);"
        + "var b = document.createElement('script'); b.src = '/fast-b.js'; document.body.appendChild(b);");
    Check(await Wait147("window.__asyncExec.length === 2 ? 'yes' : 'no'"),
        "147: two default (async) dynamic scripts both execute");
    Check(S147("window.__asyncExec.join(',')") == "B,A",
        "147: the async queue executes in completion order (fast B at 200ms before slow A at 800ms, though A was inserted and requested first)");
    Check(ds147Fetch.Requested.FindIndex(u => u.Contains("slow-a")) >= 0
        && ds147Fetch.Requested.FindIndex(u => u.Contains("slow-a")) < ds147Fetch.Requested.FindIndex(u => u.Contains("fast-b")),
        "147: DS2 fetches dynamic external scripts through the checked path, in insertion order (the section-146 contrast)");

    // An instantly-available response still never executes
    // synchronously at insertion.
    view147.Evaluate("window.__immExec = [];"
        + "var s = document.createElement('script'); s.src = '/imm.js'; document.body.appendChild(s);"
        + "window.__immSync = window.__immExec.length;");
    Check(B147("window.__immSync === 0 ? 'yes' : 'no'"),
        "147: an external classic script never executes synchronously at insertion, even with an immediate response");
    Check(await Wait147("window.__immExec.length === 1 ? 'yes' : 'no'"),
        "147: the immediate-response script executes from the task queue");

    // Ordered queue: async = false executes in insertion order;
    // an async script interleaved between them keeps its own
    // completion-order delivery.
    view147.Evaluate("window.__ordExec = [];"
        + "function ord(src) { var s = document.createElement('script'); s.async = false; s.src = src; document.body.appendChild(s); }"
        + "ord('/ord-a.js');"
        + "var f = document.createElement('script'); f.src = '/fast-c.js'; document.body.appendChild(f);"
        + "ord('/ord-b.js');");
    await PumpFor147(450);
    Check(S147("window.__ordExec.join(',')") == "FAST",
        "147: at 450ms the async script (150ms) has executed, the first ordered script (800ms) has not, and the second ordered script (fetched at 200ms) is held behind it");
    Check(await Wait147("window.__ordExec.length === 3 ? 'yes' : 'no'"),
        "147: both ordered scripts eventually execute");
    Check(S147("window.__ordExec.join(',')") == "FAST,OA,OB",
        "147: the ordered queue executes in insertion order, not fetch-completion order");

    // Ordered failure: the error event is the failed entry's
    // delivery, it releases the position, and the next ordered
    // script proceeds.
    view147.Evaluate("window.__ord2Exec = []; window.__err = {};"
        + "var a = document.createElement('script'); a.async = false; a.src = '/fail404.js'; window.__errEl = a;"
        + "a.addEventListener('error', function(e) { window.__err.listener = (e.target === a) ? 'target-ok' : 'target-bad'; window.__ord2Exec.push('ERR-A'); });"
        + "a.onerror = function() { window.__err.prop = 'fired'; };"
        + "document.addEventListener('error', function(e) { if (e.target === a) window.__err.docCapture = 'seen'; }, true);"
        + "document.addEventListener('error', function(e) { if (e.target === a) window.__err.docBubble = 'seen'; }, false);"
        + "document.body.appendChild(a);"
        + "var b = document.createElement('script'); b.async = false; b.src = '/ord-c.js'; document.body.appendChild(b);");
    Check(await Wait147("window.__ord2Exec.length === 2 ? 'yes' : 'no'"),
        "147: a failed ordered script delivers its error and the next ordered script still executes");
    Check(S147("window.__ord2Exec.join(',')") == "ERR-A,OC",
        "147: the failed entry's error delivery precedes the successor's execution (the position is released in order)");
    Check(B147("window.__err.listener === 'target-ok' && window.__err.prop === 'fired' ? 'yes' : 'no'"),
        "147: the error event reaches the element's listener (target === the element) and its onerror handler property");
    Check(B147("window.__err.docCapture === 'seen' && typeof window.__err.docBubble === 'undefined' ? 'yes' : 'no'"),
        "147: the error event reaches document CAPTURE listeners and has NO bubble phase (a document bubble listener never sees it)");
    Check(B147("typeof window.__fail404Ran === 'undefined' ? 'yes' : 'no'"),
        "147: a 404 response body never executes (a non-ok status is a resource failure)");

    // Load event shape: after execution, target the element,
    // handler property and listeners, document capture reached,
    // no bubble phase (the RMb watchdog's shape).
    view147.Evaluate("window.__loadInfo = {};"
        + "var s = document.createElement('script'); s.src = '/load.js'; window.__loadEl = s;"
        + "s.addEventListener('load', function(e) { window.__loadInfo.listener = (e.target === s && window.__loadExec === 'ran') ? 'after-exec' : 'bad'; });"
        + "s.onload = function() { window.__loadInfo.prop = 'fired'; };"
        + "document.addEventListener('load', function(e) { if (e.target === s) window.__loadInfo.docCapture = 'seen'; }, true);"
        + "document.addEventListener('load', function(e) { if (e.target === s) window.__loadInfo.docBubble = 'seen'; }, false);"
        + "document.body.appendChild(s);");
    Check(await Wait147("window.__loadInfo.listener ? 'yes' : 'no'"),
        "147: the load event fires for a fetched dynamic script");
    Check(B147("window.__loadInfo.listener === 'after-exec' && window.__loadInfo.prop === 'fired' ? 'yes' : 'no'"),
        "147: load fires AFTER execution, at the element, to both the listener and the onload handler property");
    Check(B147("window.__loadInfo.docCapture === 'seen' && typeof window.__loadInfo.docBubble === 'undefined' ? 'yes' : 'no'"),
        "147: the load event reaches document capture listeners with the element as target and does not bubble (the RMb shape)");

    // A fetched script that throws: the throw is an uncaught
    // page error -- load still fires, the error event does not.
    view147.Evaluate("window.__throwInfo = {};"
        + "var s = document.createElement('script'); s.src = '/throw.js';"
        + "s.addEventListener('load', function() { window.__throwInfo.load = 'fired'; });"
        + "s.addEventListener('error', function() { window.__throwInfo.error = 'fired'; });"
        + "document.body.appendChild(s);");
    Check(await Wait147("window.__throwInfo.load ? 'yes' : 'no'"),
        "147: a fetched script that throws still fires load (its execution completed)");
    Check(B147("window.__throwRan === true && typeof window.__throwInfo.error === 'undefined' ? 'yes' : 'no'"),
        "147: a throwing fetched script produces NO element error event (execution errors are not resource failures)");

    // A network-level failure (the transport throws): the error
    // event fires, nothing executes.
    view147.Evaluate("window.__netErr = {};"
        + "var s = document.createElement('script'); s.src = '/failnet.js';"
        + "s.addEventListener('error', function() { window.__netErr.fired = 'yes'; });"
        + "document.body.appendChild(s);");
    Check(await Wait147("window.__netErr.fired ? 'yes' : 'no'"),
        "147: a network failure delivers the error event");

    // currentScript inside a dynamic external execution.
    view147.Evaluate("var s = document.createElement('script'); window.__csEl = s; s.src = '/cs.js'; document.body.appendChild(s);");
    Check(await Wait147("typeof window.__csOk !== 'undefined' ? 'yes' : 'no'"),
        "147: a dynamic external script executes");
    Check(B147("window.__csOk === true && document.currentScript === null ? 'yes' : 'no'"),
        "147: document.currentScript is the element during a dynamic external execution and null again afterwards");

    // Promise.all over two load events settles.
    view147.Evaluate("window.__allState = 'pending';"
        + "function lp(src) { return new Promise(function(res) { var s = document.createElement('script'); s.src = src; s.addEventListener('load', function() { res(1); }); document.body.appendChild(s); }); }"
        + "Promise.all([lp('/pa.js'), lp('/pb.js')]).then(function(v) { window.__allState = 'done:' + v.length; });");
    Check(await Wait147("window.__allState === 'done:2' ? 'yes' : 'no'"),
        "147: Promise.all over two dynamic scripts' load promises settles");

    // A script inserting another script: nested scheduling.
    view147.Evaluate("window.__nestExec = [];"
        + "var s = document.createElement('script'); s.src = '/inserter.js'; document.body.appendChild(s);");
    Check(await Wait147("window.__nestExec.length === 2 ? 'yes' : 'no'"),
        "147: a dynamic script that inserts another dynamic script sees it execute (nested scheduling)");
    Check(S147("window.__nestExec.join(',')") == "INS,NESTED",
        "147: the nested script executes after its inserter");

    // Removal after preparation does not cancel the fetch or
    // the execution.
    view147.Evaluate("var s = document.createElement('script'); window.__remEl = s; s.src = '/rem.js'; document.body.appendChild(s); s.remove();");
    Check(await Wait147("window.__remRan === true ? 'yes' : 'no'"),
        "147: removing the element after preparation does not cancel its execution");

    // DS2's delivery on the DS1 path: an inline script's load
    // event, synchronous with its execution.
    // DS3 correction, on Chrome measurement (the ds3-chrome
    // probe): a dynamically inserted INLINE classic script
    // fires NEITHER load nor error, in every insertion form
    // measured. DS2's synchronous load dispatch was removed
    // from the product on that evidence; this fixture now
    // asserts the absence, including after the queue drains.
    view147.Evaluate("window.__inlEvents = [];"
        + "var s = document.createElement('script');"
        + "s.onload = function() { window.__inlEvents.push('load-prop'); };"
        + "s.onerror = function() { window.__inlEvents.push('error-prop'); };"
        + "s.addEventListener('load', function() { window.__inlEvents.push('load'); });"
        + "s.addEventListener('error', function() { window.__inlEvents.push('error'); });"
        + "s.textContent = 'window.__inlEvents.push(\"exec\");';"
        + "document.body.appendChild(s);");
    Check(B147("window.__inlEvents.join(',') === 'exec' ? 'yes' : 'no'"),
        "147: a dynamic inline script executes synchronously and fires no completion event in the inserting operation (DS3 Chrome-measurement correction)");
    await PumpFor147(400);
    Check(B147("window.__inlEvents.join(',') === 'exec' ? 'yes' : 'no'"),
        "147: a dynamic inline script fires NEITHER load nor error even after the queue drains (Chrome fires no completion events for dynamic inline classics)");

    // Insertion after document completion: executes, and the
    // lifecycle events do not re-fire.
    view147.Evaluate("var s = document.createElement('script'); s.src = '/late.js'; document.body.appendChild(s);");
    Check(await Wait147("window.__lateRan === true ? 'yes' : 'no'"),
        "147: a script inserted after document completion still fetches and executes");
    Check(B147("window.__dcl === 1 && window.__winload === 1 ? 'yes' : 'no'"),
        "147: dynamic completions never re-fire DOMContentLoaded or load");

    // Navigation during a fetch: the completion is retired
    // with its context -- no evaluation in the replacement
    // realm. The gated body writes through localStorage (the
    // fetcher's store is shared across the navigation), so a
    // stale execution would be visible from the new page.
    view147.Evaluate("var s = document.createElement('script'); s.src = '/gated.js'; document.body.appendChild(s);");
    for (var i = 0; i < 300 && !ds147Fetch.Requested.Exists(u => u.Contains("gated")); i++) await Task.Delay(10);
    Check(ds147Fetch.Requested.Exists(u => u.Contains("gated")),
        "147: the gated fetch started before navigation");
    await view147.NavigateAsync(new Uri("https://ds147.test/page2"));
    await view147.RunScriptsAsync();
    ds147Fetch.ReleaseGate();
    await PumpFor147(800);
    Check(B147("window.__page2 === true && typeof window.__gatedRan === 'undefined' ? 'yes' : 'no'"),
        "147: after navigation the new page is live and the retired fetch never executed in it");
    Check(B147("localStorage.getItem('__gated') === null ? 'yes' : 'no'"),
        "147: navigation during a fetch retires the completion (no stale execution against the replacement realm)");
    Console.WriteLine("Dynamic scripts DS2 checks passed");
}
else Console.WriteLine("147: skipped (no Lexbor/JSC)");
    }

    // ---- 148. Base-boot verification (advisor items): the
    internal static async Task Section148()
    {
// ---- 148. Base-boot verification (advisor items): the
// currentScript microtask boundary and the script async
// setter matrix, both Chrome-measured on the identical
// fixtures (bb-verify / bb-chrome probes). currentScript:
// an inline script inserted by a parser script records the
// target in its body and the OUTER (inserting) script in
// its Promise and queueMicrotask callbacks -- Chrome does
// NOT read null there; the microtask checkpoint falls
// between the nested script's pop and the outer script's
// pop, and NCT's coordinator stack matches exactly. async:
// Chrome's setter clears the force-async state and reflects
// into the content attribute, and any async attribute
// change through any path also clears the state; DS1's
// state-only setter diverged on three matrix cells, fixed
// with this section as the fixture.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ds148Fetch = new DS148Fetcher();
    using var view148 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ds148Fetch), ds148Fetch, networkGrant);
    await view148.NavigateAsync(new Uri("https://ds148.test/"));
    await view148.RunScriptsAsync();
    string S148(string s) => view148.Evaluate(s) as string ?? "";
    async Task<bool> Wait148(string expr, int timeoutMs = 9000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            view148.PumpScriptTasks();
            if (S148(expr) == "yes") return true;
            await Task.Delay(15);
        }
        return S148(expr) == "yes";
    }

    Check(await Wait148("window.__cs && window.__cs.length >= 5 ? 'yes' : 'no'"),
        "148: the inserted script's body and both microtask callbacks ran");
    Check(S148("JSON.stringify(window.__cs)") == "[\"body:target\",\"body-end\",\"after-insert\",\"promise:outer\",\"micro:outer\"]",
        "148: currentScript is the inserted script in its body and the outer script in its Promise/microtask callbacks (Chrome's exact sequence)");

    var matrix148 = S148("(function(){"
        + " var R = {};"
        + " var pair = function(el){ return { prop: el.async, attr: el.hasAttribute('async') }; };"
        + " var c = document.createElement('script');"
        + " R.createdDefault = pair(c);"
        + " c.async = false; R.createdSetFalse = pair(c);"
        + " c.async = true; R.createdSetTrue = pair(c);"
        + " var c2 = document.createElement('script');"
        + " c2.setAttribute('async', ''); R.createdAttrOnly = pair(c2);"
        + " var c3 = document.createElement('script');"
        + " c3.async = false; c3.setAttribute('async', ''); var before = pair(c3);"
        + " c3.removeAttribute('async'); R.createdPropThenAttrRemoved = { before: before, after: pair(c3) };"
        + " var c4 = document.createElement('script');"
        + " c4.setAttribute('async', ''); c4.removeAttribute('async'); R.createdAttrThenRemovedNoSetter = pair(c4);"
        + " R.parserNoAttr = pair(document.getElementById('p-noasync'));"
        + " var p1 = document.getElementById('p-async');"
        + " R.parserAttr = pair(p1);"
        + " p1.async = false; R.parserAttrSetFalse = pair(p1);"
        + " R.parserAttrRemovedNoSetter = pair(document.getElementById('p-async2'));"
        + " document.getElementById('p-async2').removeAttribute('async');"
        + " R.parserAttrRemovedNoSetterAfter = pair(document.getElementById('p-async2'));"
        + " return JSON.stringify(R);"
        + " })()");
    using var matrixDoc = System.Text.Json.JsonDocument.Parse(matrix148);
    var m148 = matrixDoc.RootElement;
    (string Path, bool Prop, bool Attr)[] expected148 =
    [
        ("createdDefault", true, false),
        ("createdSetFalse", false, false),
        ("createdSetTrue", true, true),
        ("createdAttrOnly", true, true),
        ("createdPropThenAttrRemoved.before", true, true),
        ("createdPropThenAttrRemoved.after", false, false),
        ("createdAttrThenRemovedNoSetter", false, false),
        ("parserNoAttr", false, false),
        ("parserAttr", true, true),
        ("parserAttrSetFalse", false, false),
        ("parserAttrRemovedNoSetter", true, true),
        ("parserAttrRemovedNoSetterAfter", false, false),
    ];
    foreach (var (path, prop, attr) in expected148)
    {
        var el = m148;
        foreach (var part in path.Split('.')) el = el.GetProperty(part);
        Check(el.GetProperty("prop").GetBoolean() == prop && el.GetProperty("attr").GetBoolean() == attr,
            $"148: async matrix {path} is prop={prop} attr={attr} (Chrome-measured)");
    }
    Console.WriteLine("Base-boot verification checks passed");
}
else Console.WriteLine("148: skipped (no Lexbor/JSC)");
    }

    // ---- 149. Dynamic scripts DS3: dynamic module scripts --
    internal static async Task Section149()
    {
// ---- 149. Dynamic scripts DS3: dynamic module scripts --
// the persistent realm-owned module registry, per-element
// graph walks over the checked CORS-mode module transport,
// native-loader evaluation with per-element completion, and
// the registry's sharing with runtime imports. (Design +
// DS1/DS2 inheritance: tasks-lists/
// youtube-capability-programme.md, DS3.) Chrome-measured
// semantics pinned here: a module element's load fires at
// evaluation initiation (a throwing module still fires load;
// a top-level await does not hold the event), a fetch or
// graph failure fires error on every waiting element, and
// two elements naming one module share one evaluation while
// keeping distinct completions.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ds149Fetch = new DS149Fetcher();
    using var view149 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ds149Fetch), ds149Fetch, networkGrant);
    await view149.NavigateAsync(new Uri("https://ds149.test/"));
    await view149.RunScriptsAsync();
    string S149(string s) => view149.Evaluate(s) as string ?? "";
    bool B149(string s) => S149(s) == "yes";
    async Task<bool> Wait149(string expr, int timeoutMs = 9000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            view149.PumpScriptTasks();
            if (S149(expr) == "yes") return true;
            await Task.Delay(15);
        }
        return S149(expr) == "yes";
    }
    async Task PumpFor149(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            view149.PumpScriptTasks();
            await Task.Delay(15);
        }
    }
    int ModCount149(string path) { lock (ds149Fetch.ModuleRequests) return ds149Fetch.ModuleRequests.FindAll(u => u.Contains(path)).Count; }

    Check(B149("window.__dcl === 1 && window.__winload === 1 ? 'yes' : 'no'"),
        "149: lifecycle baseline -- the pass fired DOMContentLoaded and load exactly once each");

    // Dynamic external module: evaluates through the native
    // loader, load at initiation, currentScript null inside.
    view149.Evaluate("window.__extLoad = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/mod-ext.js';"
        + "s.addEventListener('load', function() { window.__extLoad++; });"
        + "document.body.appendChild(s);"
        + "window.__extSync = typeof window.__extMod;");
    Check(B149("window.__extSync === 'undefined' ? 'yes' : 'no'"),
        "149: a dynamic external module does NOT execute synchronously at insertion (modules are deferred by nature)");
    Check(await Wait149("window.__extLoad === 1 ? 'yes' : 'no'"),
        "149: a dynamic external module fires its load event");
    Check(B149("window.__extMod === 1 && window.__extCS === null ? 'yes' : 'no'"),
        "149: the external module evaluated once, and document.currentScript inside a module is null");

    // Dynamic inline module: registered locally, kicked as a
    // task, evaluates and loads.
    view149.Evaluate("window.__inlLoad = 0;"
        + "var s = document.createElement('script'); s.type = 'module';"
        + "s.textContent = 'window.__inlMod = (window.__inlMod || 0) + 1;';"
        + "s.addEventListener('load', function() { window.__inlLoad++; });"
        + "document.body.appendChild(s);"
        + "window.__inlSync = typeof window.__inlMod;");
    Check(B149("window.__inlSync === 'undefined' ? 'yes' : 'no'"),
        "149: a dynamic inline module does NOT execute synchronously at insertion");
    Check(await Wait149("window.__inlLoad === 1 && window.__inlMod === 1 ? 'yes' : 'no'"),
        "149: a dynamic inline module evaluates and fires its load event");

    // Two DISTINCT inline modules inserted back to back: each
    // has its own per-element entry key, so neither overwrites
    // the other's registered source -- both evaluate, each
    // fires its own load.
    view149.Evaluate("window.__inlLoads2 = 0;"
        + "function mkInl(txt) { var s = document.createElement('script'); s.type = 'module'; s.textContent = txt;"
        + " s.addEventListener('load', function() { window.__inlLoads2++; }); document.body.appendChild(s); }"
        + "mkInl('window.__inlA = 11;'); mkInl('window.__inlB = 22;');");
    Check(await Wait149("window.__inlA === 11 && window.__inlB === 22 && window.__inlLoads2 === 2 ? 'yes' : 'no'"),
        "149: two DISTINCT inline modules in one document both evaluate and each fires load (per-element module identity)");

    // Shared dependency identity: two modules importing one
    // dependency -- one fetch, one evaluation, one token.
    view149.Evaluate("window.__sharedLoads = 0;"
        + "function uses(src) { var s = document.createElement('script'); s.type = 'module'; s.src = src;"
        + " s.addEventListener('load', function() { window.__sharedLoads++; }); document.body.appendChild(s); }"
        + "uses('/uses-a.js'); uses('/uses-b.js');");
    Check(await Wait149("window.__sharedLoads === 2 ? 'yes' : 'no'"),
        "149: two modules sharing a dependency both complete");
    Check(ModCount149("/dep-shared.js") == 1,
        "149: the shared dependency was fetched exactly once (the registry shares the fetch)");
    Check(B149("window.__depEvals === 1 && window.__usesA === 42 && window.__usesB === 42 ? 'yes' : 'no'"),
        "149: the shared dependency evaluated once and both importers saw the same module (token identity)");

    // Concurrent overlapping graphs: two walks racing on one
    // slow shared dependency -- no duplicate fetch, no lost
    // sources, both complete.
    view149.Evaluate("window.__ovLoads = 0;"
        + "function ov(src) { var s = document.createElement('script'); s.type = 'module'; s.src = src;"
        + " s.addEventListener('load', function() { window.__ovLoads++; }); document.body.appendChild(s); }"
        + "ov('/ov-a.js'); ov('/ov-b.js');");
    Check(await Wait149("window.__ovLoads === 2 ? 'yes' : 'no'"),
        "149: two concurrently prepared overlapping graphs both complete (no deadlock, no lost sources)");
    Check(ModCount149("/dep-slow-shared.js") == 1 && B149("window.__slowDepEvals === 1 && (window.__ovOrder || []).length === 2 ? 'yes' : 'no'"),
        "149: the overlapping graphs shared the slow dependency's single fetch and evaluation");

    // Cyclic graph: a <-> b with a live binding read across
    // the cycle -- the native loader's semantics, no managed
    // deadlock.
    view149.Evaluate("window.__cycLoad = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/cyc/a.js';"
        + "s.addEventListener('load', function() { window.__cycLoad++; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__cycLoad === 1 ? 'yes' : 'no'"),
        "149: a cyclic module graph completes (no managed deadlock)");
    Check(B149("window.__cyc === 'B/A-set' ? 'yes' : 'no'"),
        "149: the cycle's live bindings read correctly (b reads a's assigned export)");

    // Two elements, one module: one evaluation identity,
    // distinct completion obligations.
    view149.Evaluate("window.__oneLoads = 0;"
        + "function oneEl() { var s = document.createElement('script'); s.type = 'module'; s.src = '/one.js';"
        + " s.addEventListener('load', function() { window.__oneLoads++; }); document.body.appendChild(s); }"
        + "oneEl(); oneEl();");
    Check(await Wait149("window.__oneLoads === 2 ? 'yes' : 'no'"),
        "149: two elements naming one module EACH fire their own load event");
    Check(B149("window.__oneEvals === 1 ? 'yes' : 'no'"),
        "149: the shared module still evaluated exactly once (resource identity is not element completion)");

    // Runtime import AFTER a module element: the element's
    // registration serves the import; no second evaluation.
    view149.Evaluate("window.__dualLoad = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/dual.js';"
        + "s.addEventListener('load', function() { window.__dualLoad++; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__dualLoad === 1 ? 'yes' : 'no'"),
        "149: the dual-path module element completes");
    view149.Evaluate("import('https://ds149.test/dual.js').then(function(m) { window.__dualTag = m.tag; }, function(e) { window.__dualTag = 'ERR'; });");
    Check(await Wait149("typeof window.__dualTag !== 'undefined' ? 'yes' : 'no'") && B149("window.__dualTag === 'dual' && window.__dualEvals === 1 ? 'yes' : 'no'"),
        "149: a runtime import after the element resolves the SAME module (no second evaluation)");

    // Module element AFTER a runtime import: the on-demand
    // registration serves the element; no second evaluation
    // identity.
    view149.Evaluate("import('https://ds149.test/dual2.js').then(function(m) { window.__dual2Tag = m.tag; }, function(e) { window.__dual2Tag = 'ERR'; });");
    Check(await Wait149("window.__dual2Tag === 'dual2' ? 'yes' : 'no'"),
        "149: a runtime import of an unregistered module resolves (the on-demand path)");
    view149.Evaluate("window.__dual2Load = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/dual2.js';"
        + "s.addEventListener('load', function() { window.__dual2Load++; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__dual2Load === 1 ? 'yes' : 'no'") && B149("window.__dual2Evals === 1 ? 'yes' : 'no'"),
        "149: an element naming a runtime-imported module fires its load and does NOT re-evaluate it");

    // Redirected module: identity is the final URL; the alias
    // serves later imports of either form.
    view149.Evaluate("window.__redirLoad = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/redir.js';"
        + "s.addEventListener('load', function() { window.__redirLoad++; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__redirLoad === 1 ? 'yes' : 'no'")
        && B149("window.__redirMeta === 'https://ds149.test/lib/final.js' && window.__redirSib === 'sib-ok' ? 'yes' : 'no'"),
        "149: a redirected module evaluates under its final URL (import.meta.url) and resolves its siblings against it");
    view149.Evaluate("import('https://ds149.test/lib/final.js').then(function() { window.__finalImport = 'ok'; }, function() { window.__finalImport = 'ERR'; });"
        + "import('https://ds149.test/redir.js').then(function() { window.__redirImport = 'ok'; }, function() { window.__redirImport = 'ERR'; });");
    Check(await Wait149("window.__finalImport === 'ok' && window.__redirImport === 'ok' ? 'yes' : 'no'")
        && ModCount149("/redir.js") == 1 && ModCount149("/lib/final.js") == 0,
        "149: later imports of the final URL and of the requested (aliased) URL both resolve from the registry -- the final URL was never fetched directly");

    // Failed dependency propagation: two elements whose graphs
    // share one failing dependency each complete with error;
    // the failing module is fetched once and never retried.
    view149.Evaluate("window.__failErrs = 0;"
        + "function fails(src) { var s = document.createElement('script'); s.type = 'module'; s.src = src;"
        + " s.addEventListener('error', function() { window.__failErrs++; }); document.body.appendChild(s); }"
        + "fails('/fail-entry.js'); fails('/also-fails.js');");
    Check(await Wait149("window.__failErrs === 2 ? 'yes' : 'no'"),
        "149: a failed dependency completes EVERY waiting element with an error event");
    Check(B149("typeof window.__failEntryRan === 'undefined' && typeof window.__alsoFailsRan === 'undefined' ? 'yes' : 'no'")
        && ModCount149("/missing-dep.js") == 1,
        "149: neither dependent module evaluated, and the failing dependency was fetched exactly once (failure is a recorded state, not a retry)");

    // Entry fetch failure: the error event, nothing evaluates.
    view149.Evaluate("window.__goneErr = 0;"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/gone.js';"
        + "s.addEventListener('error', function() { window.__goneErr++; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__goneErr === 1 ? 'yes' : 'no'"),
        "149: a module whose entry fetch fails (404) fires its error event");

    // Evaluation throw: load, not error (the throw is the
    // page's uncaught error -- Chrome-measured taxonomy).
    view149.Evaluate("window.__throwEvt = {};"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/throw.js';"
        + "s.addEventListener('load', function() { window.__throwEvt.load = 'fired'; });"
        + "s.addEventListener('error', function() { window.__throwEvt.error = 'fired'; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__throwEvt.load ? 'yes' : 'no'")
        && B149("window.__throwModRan === true && typeof window.__throwEvt.error === 'undefined' ? 'yes' : 'no'"),
        "149: a module whose evaluation throws fires LOAD, not error (its body ran; the throw is an uncaught page error)");

    // Top-level await: the load event fires at initiation --
    // only the module's synchronous prefix has run -- and the
    // await's continuation lands afterwards.
    view149.Evaluate("window.__tlaAtLoad = 'unset';"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = '/tla.js';"
        + "s.addEventListener('load', function() { window.__tlaAtLoad = (window.__tla || []).join(','); });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__tlaAtLoad !== 'unset' ? 'yes' : 'no'") && B149("window.__tlaAtLoad === 'start' ? 'yes' : 'no'"),
        "149: a top-level-await module's load fires at evaluation initiation, with only its synchronous prefix run (Chrome-measured)");
    await PumpFor149(700);
    Check(B149("(window.__tla || []).join(',') === 'start,after' ? 'yes' : 'no'"),
        "149: the top-level await's continuation lands after the load event (the module still settles)");

    // Ordered dynamic modules (async = false): initiation in
    // insertion order despite the second's graph arriving
    // first. Default (async) modules: completion order.
    view149.Evaluate("window.__ordLoads = 0;"
        + "function ord(src) { var s = document.createElement('script'); s.async = false; s.type = 'module'; s.src = src;"
        + " s.addEventListener('load', function() { window.__ordLoads++; }); document.body.appendChild(s); }"
        + "ord('/ord-mod-a.js'); ord('/ord-mod-b.js');");
    Check(await Wait149("window.__ordLoads === 2 ? 'yes' : 'no'") && B149("(window.__ordMods || []).join(',') === 'OA,OB' ? 'yes' : 'no'"),
        "149: ordered (async = false) dynamic modules initiate in insertion order, not graph-completion order");
    view149.Evaluate("window.__ordAsyncLoads = 0;"
        + "function orda(src) { var s = document.createElement('script'); s.type = 'module'; s.src = src;"
        + " s.addEventListener('load', function() { window.__ordAsyncLoads++; }); document.body.appendChild(s); }"
        + "orda('/ord-async-a.js'); orda('/ord-async-b.js');");
    Check(await Wait149("window.__ordAsyncLoads === 2 ? 'yes' : 'no'") && B149("(window.__ordAsync || []).join(',') === 'OB2,OA2' ? 'yes' : 'no'"),
        "149: default (async) dynamic modules initiate in graph-completion order (the contrast)");

    // Cross-origin modules: the CORS grant decides (modules
    // are CORS-gated, through the checked module transport).
    view149.Evaluate("window.__xoEvt = {};"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = 'https://xo149.test/xo.js';"
        + "s.addEventListener('load', function() { window.__xoEvt.load = 'fired'; });"
        + "s.addEventListener('error', function() { window.__xoEvt.error = 'fired'; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__xoEvt.load ? 'yes' : 'no'") && B149("window.__xoRan === true ? 'yes' : 'no'"),
        "149: a cross-origin module WITH a CORS grant loads and evaluates");
    view149.Evaluate("window.__xoNoEvt = {};"
        + "var s = document.createElement('script'); s.type = 'module'; s.src = 'https://xo149.test/xo-nocors.js';"
        + "s.addEventListener('load', function() { window.__xoNoEvt.load = 'fired'; });"
        + "s.addEventListener('error', function() { window.__xoNoEvt.error = 'fired'; });"
        + "document.body.appendChild(s);");
    Check(await Wait149("window.__xoNoEvt.error ? 'yes' : 'no'") && B149("typeof window.__xoNoRan === 'undefined' && typeof window.__xoNoEvt.load === 'undefined' ? 'yes' : 'no'"),
        "149: a cross-origin module WITHOUT a CORS grant is a resource failure (error event, source never used)");

    // Lifecycle: no dynamic module completion re-fires the
    // document lifecycle events.
    Check(B149("window.__dcl === 1 && window.__winload === 1 ? 'yes' : 'no'"),
        "149: dynamic module completions never re-fire DOMContentLoaded or load");

    // Navigation during preparation: the gated fetch's
    // completion is retired with its context -- no evaluation
    // in the replacement realm (the localStorage store is
    // shared across the navigation, so a stale execution
    // would be visible from the new page).
    view149.Evaluate("var s = document.createElement('script'); s.type = 'module'; s.src = '/gated-mod.js'; document.body.appendChild(s);");
    for (var i = 0; i < 300 && ModCount149("/gated-mod.js") == 0; i++) await Task.Delay(10);
    Check(ModCount149("/gated-mod.js") == 1,
        "149: the gated module fetch started before navigation");
    await view149.NavigateAsync(new Uri("https://ds149.test/page2"));
    await view149.RunScriptsAsync();
    ds149Fetch.ReleaseGate();
    await PumpFor149(800);
    Check(B149("window.__page2 === true && typeof window.__gatedModRan === 'undefined' ? 'yes' : 'no'"),
        "149: after navigation the new page is live and the retired module never evaluated in it");
    Check(B149("localStorage.getItem('__gatedMod') === null ? 'yes' : 'no'"),
        "149: navigation during module preparation retires the walk (no stale evaluation against the replacement realm)");
    Console.WriteLine("Dynamic scripts DS3 checks passed");
}
else Console.WriteLine("149: skipped (no Lexbor/JSC)");
    }

    // ==== 150: DS4 -- load-delay integration, shared request
    internal static async Task Section150()
    {
// ==== 150: DS4 -- load-delay integration, shared request
// configuration (crossorigin + SRI), retirement, and the
// advisor's pre-closing verifications (import.meta.url, TLA
// load-delivery timing, the ordered-module boundary) ====
// The fixture pages insert their dynamic scripts from parser
// scripts, so the insertions land inside the navigation pass
// itself: the pass's single lifecycle firing point must wait
// for the coordinator's obligations (DS4's load-delay
// consultation) -- execution and event disposition, not mere
// downloads.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher150 = new DS150Fetcher();
    using var view150 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher150), fetcher150, networkGrant);
    string S150(string expr) => view150.Evaluate(expr)?.ToString() ?? "";
    bool B150(string expr) => S150(expr) == "yes";
    async Task<bool> Wait150(string expr, int timeoutMs = 15000)
    {
        var sw150 = System.Diagnostics.Stopwatch.StartNew();
        while (sw150.ElapsedMilliseconds < timeoutMs)
        {
            view150.PumpScriptTasks();
            if (B150(expr)) return true;
            await Task.Delay(15);
        }
        return B150(expr);
    }
    async Task PumpFor150(int ms)
    {
        var sw150 = System.Diagnostics.Stopwatch.StartNew();
        while (sw150.ElapsedMilliseconds < ms) { view150.PumpScriptTasks(); await Task.Delay(15); }
    }
    int ClassicCount150(string path)
    {
        lock (fetcher150.ClassicRequests)
        {
            var n = 0;
            foreach (var p in fetcher150.ClassicRequests) if (p == path) n++;
            return n;
        }
    }
    async Task Load150(string url)
    {
        await view150.NavigateAsync(new Uri(url));
        await view150.RunScriptsAsync();
    }
    bool Legacy150(string path)
    {
        lock (fetcher150.LegacyRequests) return fetcher150.LegacyRequests.Contains(path);
    }
    string CredOf150(string path)
    {
        lock (fetcher150.ScriptRequests)
        {
            foreach (var r in fetcher150.ScriptRequests) if (r.Path == path) return r.Credentials;
            return "";
        }
    }

    // -- Load delay: a dynamic classic inserted during initial
    // execution delays window load until it has EXECUTED; a
    // script inserted by the DOMContentLoaded handler (after
    // DCL, before load) also lands before load; the lifecycle
    // events fire exactly once each.
    await Load150("https://example.com/ds150/main");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: the main page's window load fires (the pass waited out the dynamic obligations)");
    Check(B150("window.__log.indexOf('dyn-exec') >= 0 && window.__log.indexOf('dyn-exec') < window.__log.indexOf('winload') ? 'yes' : 'no'"),
        "150: a dynamic classic inserted during initial execution EXECUTES before window load (load-delay covers execution, not just the download)");
    Check(B150("window.__log.indexOf('dcldyn-exec') >= 0 && window.__log.indexOf('dcldyn-exec') < window.__log.indexOf('winload') ? 'yes' : 'no'"),
        "150: a dynamic classic inserted by a DOMContentLoaded handler also executes before window load");
    Check(B150("window.__counts.dcl === 1 && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: DOMContentLoaded and load each fire exactly once");
    // Insertion after completion: executes, but restarts nothing.
    view150.Evaluate("var s = document.createElement('script'); s.src = '/ds150/late.js'; document.body.appendChild(s);");
    Check(await Wait150("window.__lateExec === 1 ? 'yes' : 'no'"),
        "150: a dynamic classic inserted after load still executes");
    await PumpFor150(400);
    Check(B150("window.__counts.dcl === 1 && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: insertion after completion does not re-fire or restart the lifecycle");

    // -- A dynamic module inserted before load delays load
    // end to end (graph fetch + evaluation).
    await Load150("https://example.com/ds150/modpage");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: the module page's window load fires");
    Check(B150("window.__modBeforeLoad === true ? 'yes' : 'no'"),
        "150: a dynamic module inserted before load EVALUATES before the load event (load-delay covers module preparation)");

    // -- Ordered pair: the second script downloads instantly
    // but waits behind the slow head; load waits for BOTH
    // executions.
    await Load150("https://example.com/ds150/ordered");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: the ordered page's window load fires");
    Check(B150("window.__log.join(',') === 'ord-a,ord-b,winload' ? 'yes' : 'no'"),
        "150: an ordered pair executes in insertion order and load waits for the SECOND execution too (the fetched-but-queued obligation)");

    // -- The ordered-MODULE boundary (the advisor's audit
    // priority): two ordered modules whose graphs arrive
    // instantly still carry their obligation behind a slow
    // ordered classic predecessor; load waits for the last
    // module's disposition.
    await Load150("https://example.com/ds150/ordmod");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: the ordered-module page's window load fires");
    Check(B150("window.__log.join(',') === 'ordslow,om1,om2,winload' ? 'yes' : 'no'"),
        "150: ordered modules kicked behind a slow ordered predecessor keep their obligation until they complete (load is last)");

    // -- The reverse boundary: an ordered classic whose fetch
    // completes instantly still waits behind a slow ordered
    // module inserted before it (the one ordered list, both
    // directions).
    await Load150("https://example.com/ds150/ordmod2");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
        "150: the reverse ordered-boundary page's window load fires");
    Check(B150("window.__log.join(',') === 'modslow,fastclassic,winload' ? 'yes' : 'no'"),
        "150: an ordered classic does not execute ahead of a slow ordered module inserted before it (the cross-queue gate, both directions)");

    // -- Failure releases: a failed dynamic script delivers
    // its error and does not hold load.
    await Load150("https://example.com/ds150/failpage");
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'", 8000),
        "150: a failed dynamic script does not hold window load");
    Check(B150("window.__err === 1 ? 'yes' : 'no'"),
        "150: the failed script's error event was delivered");

    // -- Retirement: navigation with a pending classic fetch,
    // an ordered queue mid-drain and a module walk in flight.
    // The replacement page's lifecycle fires cleanly and on
    // time; nothing stale executes into it.
    await view150.NavigateAsync(new Uri("https://example.com/ds150/nav-a"));
    var passA150 = view150.RunScriptsAsync();
    await PumpFor150(500);
    Check(ClassicCount150("/ds150/navslow.js") == 1 && ClassicCount150("/ds150/navord1.js") == 1,
        "150: page A's dynamic fetches are in flight before the navigation");
    await view150.NavigateAsync(new Uri("https://example.com/ds150/nav-b"));
    var passB150 = view150.RunScriptsAsync();
    Check(await Wait150("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'", 1400),
        "150: the replacement page's load fires on time (not held by the retired page's obligations)");
    Check(B150("window.__counts.dcl === 1 && typeof window.__aExec === 'undefined' && typeof window.__aOrd === 'undefined' && typeof window.__aMod === 'undefined' ? 'yes' : 'no'"),
        "150: the replacement lifecycle is clean and no retired script executed into it");
    try { await passB150; } catch { }
    try { await passA150; } catch { }

    // -- Shared request configuration: the crossorigin matrix.
    // The no-attribute classic rides the checked transport;
    // the CORS modes ride the script transport with the
    // recorded credentials rule, and the grant decides.
    await Load150("https://example.com/ds150/corspage");
    Check(await Wait150("window.__corsEvt && window.__corsEvt.credStar ? 'yes' : 'no'"),
        "150: the crossorigin matrix settles (every insertion reaches a terminal event)");
    Check(B150("window.__corsEvt.plain === 'load' && window.__corsEvt.anonOk === 'load' && window.__corsEvt.credOk === 'load' ? 'yes' : 'no'"),
        "150: no-attribute, anonymous-with-grant and use-credentials-with-grant classics all load");
    Check(B150("window.__corsEvt.anonNone === 'error' && window.__corsEvt.credStar === 'error' ? 'yes' : 'no'"),
        "150: anonymous without a grant and use-credentials with a wildcard grant are resource failures (error events)");
    Check(B150("window.__corsLog.slice().sort().join(',') === 'anon-ok,cred-ok,plain' ? 'yes' : 'no'"),
        "150: only the granted responses executed (the ungranted sources were never used)");
    Check(Legacy150("/ds150/anon-ok.js") && Legacy150("/ds150/anon-none.js")
        && CredOf150("/ds150/cred-ok.js") == "Include" && CredOf150("/ds150/cred-star.js") == "Include"
        && ClassicCount150("/ds150/plain.js") == 1,
        "150: the request configurations are the module transport's own (same-origin for anonymous -- the legacy specialization, per the DS follow-up (A) correction; include for use-credentials, the checked transport for no attribute)");

    // -- SRI over the fetched bytes (strongest-algorithm rule).
    await Load150("https://example.com/ds150/sripage");
    Check(await Wait150("window.__sriEvt && window.__sriEvt.weak && window.__sriEvt.badprop ? 'yes' : 'no'"),
        "150: the SRI matrix settles");
    Check(B150("window.__sriEvt.ok === 'load' && window.__sriEvt.strong === 'load' ? 'yes' : 'no'"),
        "150: SRI match executes (property-set metadata; and sha512 decides over a wrong sha256)");
    Check(B150("window.__sriEvt.bad === 'error' && window.__sriEvt.weak === 'error' && window.__sriEvt.badprop === 'error' ? 'yes' : 'no'"),
        "150: SRI mismatch is a resource failure (attribute- and property-set alike; a wrong sha512 defeats a right sha256 -- the strongest algorithm decides)");
    Check(B150("window.__sriLog.slice().sort().join(',') === 'ok,strong' ? 'yes' : 'no'"),
        "150: mismatched sources never executed");

    // -- import.meta.url for dynamic inline modules (the
    // advisor's pre-closing verification): NCT's synthetic key
    // is recorded as a CONFORMANCE RISK against Chrome's
    // document URL; relative resolution is behaviourally
    // Chrome's.
    await Load150("https://example.com/ds150/metapage");
    Check(await Wait150("window.__metaDone === 2 ? 'yes' : 'no'"),
        "150: both dynamic inline modules evaluate");
    Check(B150("typeof window.__metaUrl === 'string' && window.__metaUrl.split('#')[0] === 'https://example.com/ds150/metapage' && window.__metaUrl.indexOf('#module-dyn-') > 0 ? 'yes' : 'no'"),
        "150: a dynamic inline module's import.meta.url is the document URL plus the synthetic per-element fragment (Chrome: the bare document URL -- the recorded conformance risk)");
    Check(B150("window.__relToken === 'rel-ok' ? 'yes' : 'no'"),
        "150: a dynamic inline module's RELATIVE specifier resolves against the document URL and evaluates (Chrome's behaviour)");

    // -- TLA load-delivery timing (Chrome-measured orders):
    // immediate TLA -- continuation before load; timer TLA --
    // load before continuation. NCT's posted-at-kick delivery
    // must land in the same positions.
    await Load150("https://example.com/ds150/tlapage");
    Check(await Wait150("window.__tlaAtLoad && window.__tlaAtLoad.timer ? 'yes' : 'no'"),
        "150: both TLA modules deliver their load events");
    Check(B150("window.__tlaAtLoad.imm === 'prefix,continuation' ? 'yes' : 'no'"),
        "150: immediate TLA -- the continuation runs BEFORE the load event (Chrome-measured order)");
    Check(B150("window.__tlaAtLoad.timer === 'prefix' ? 'yes' : 'no'"),
        "150: timer TLA -- the load event fires BEFORE the continuation (Chrome-measured order)");
    await PumpFor150(300);
    Check(B150("window.__tlaTimer.join(',') === 'prefix,continuation' && window.__tlaImm.join(',') === 'prefix,continuation' ? 'yes' : 'no'"),
        "150: both TLA continuations land after their load events");
    Console.WriteLine("Dynamic scripts DS4 checks passed");
}
else Console.WriteLine("150: skipped (no Lexbor/JSC)");
    }

    // ---- 164. DS follow-ups (advisor, recorded at DS closure
    internal static async Task Section164()
    {
// ---- 164. DS follow-ups (advisor, recorded at DS closure
// 2026-12-05; tasks-lists/youtube-capability-programme.md):
// (A) the CORS anonymous credentials mapping, verified on the
// wire; (B) SRI response eligibility + the whitespace-split
// fixture set; (C) the mixed parser/dynamic module registration
// fixture (the registry bulk-replacement seam, measured) and
// the owed transport fixture: author content headers retained
// through a redirect. The Chrome contract for (A) and (B) was
// measured first with Chrome for Testing 158 against a
// dual-origin fixture server (C:\dev\dsfu): anonymous +
// same-origin SENDS the origin's cookies; cross-origin
// no-CORS + a matching integrity hash is REFUSED (an opaque
// response is not eligible); tab- and newline-separated
// integrity metadata parses (the strongest algorithm decides).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // ---------- 164A: anonymous = same-origin credentials, on
    // the wire (two loopback origins, the real transport). The
    // page primes the cross origin's cookie with an ordinary
    // no-cors script load, then inserts the credentials matrix
    // as dynamic classics; the servers' request logs are the
    // evidence.
    {
        var portA164 = 0;
        var portB164 = 0;
        using var serverA164 = new MiniHttpServer(path =>
        {
            var htmlA = """
                <!DOCTYPE html><html><body><script>
                window.__a164 = { done: false, ev: {}, exec: [] };
                window.__exec = window.__a164.exec;
                var A = 'http://127.0.0.1:__PA__', B = 'http://127.0.0.1:__PB__';
                var pending = 0, primed = false;
                function settle(key, val) { window.__a164.ev[key] = val; if (primed && --pending <= 0) window.__a164.done = true; }
                function ins(src, co, key) { pending++; var s = document.createElement('script'); if (co !== null) s.crossOrigin = co; s.src = src; s.addEventListener('load', function(){ settle(key, 'load'); }); s.addEventListener('error', function(){ settle(key, 'error'); }); document.body.appendChild(s); }
                var p = document.createElement('script');
                p.src = B + '/b/setb.js';
                p.addEventListener('load', function(){ primed = true;
                  ins(A + '/a/echo-anon.js', 'anonymous', 'anonSame');
                  ins(A + '/a/echo-cred.js', 'use-credentials', 'credSame');
                  ins(B + '/b/echo-star.js', 'anonymous', 'anonCross');
                  ins(B + '/b/echo-exact.js', 'use-credentials', 'credCross');
                  ins(B + '/b/echo-plain.js', null, 'nocorsCross');
                });
                p.addEventListener('error', function(){ window.__a164.ev.prime = 'error'; window.__a164.done = true; });
                document.body.appendChild(p);
                setTimeout(function(){ window.__a164.done = true; }, 6000);
                </script></body></html>
                """.Replace("__PA__", portA164.ToString()).Replace("__PB__", portB164.ToString());
            return path switch
            {
                "/" => (200, "Content-Type: text/html\r\nSet-Cookie: ca=alpha; Path=/", htmlA),
                "/a/echo-anon.js" => (200, "Content-Type: text/javascript", "window.__exec.push('a-anon');"),
                "/a/echo-cred.js" => (200, "Content-Type: text/javascript", "window.__exec.push('a-cred');"),
                _ => (404, "Content-Type: text/plain", "nope"),
            };
        });
        portA164 = serverA164.Port;
        using var serverB164 = new MiniHttpServer(path => path switch
        {
            "/b/setb.js" => (200, "Content-Type: text/javascript\r\nSet-Cookie: cb=bravo; Path=/", "window.__exec.push('setb');"),
            "/b/echo-star.js" => (200, "Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: *", "window.__exec.push('b-star');"),
            "/b/echo-exact.js" => (200, $"Content-Type: text/javascript\r\nAccess-Control-Allow-Origin: http://127.0.0.1:{serverA164.Port}\r\nAccess-Control-Allow-Credentials: true", "window.__exec.push('b-exact');"),
            "/b/echo-plain.js" => (200, "Content-Type: text/javascript", "window.__exec.push('b-plain');"),
            _ => (404, "Content-Type: text/plain", "nope"),
        });
        portB164 = serverB164.Port;
        var fetcher164a = new PageFetcher();
        using var view164a = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher164a), fetcher164a, networkGrant);
        await view164a.NavigateAsync(new Uri($"http://127.0.0.1:{serverA164.Port}/"));
        await view164a.RunScriptsAsync();
        async Task<bool> WaitA164(int timeoutMs = 15000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                view164a.PumpScriptTasks();
                if (view164a.Evaluate("window.__a164 && window.__a164.done ? 'yes' : 'no'") as string == "yes") return true;
                await Task.Delay(15);
            }
            return false;
        }
        Check(await WaitA164(), "164A: the credentials matrix settles (every insertion reaches a terminal event)");
        Check(view164a.Evaluate("['anonSame','credSame','anonCross','credCross','nocorsCross'].map(function(k){ return window.__a164.ev[k] || '?'; }).join(',')") as string == "load,load,load,load,load",
            "164A: anonymous, use-credentials and no-cors classics all load (same- and cross-origin)");
        var aAnon = serverA164.Requests.Where(r => r.Path == "/a/echo-anon.js").ToList();
        Check(aAnon.Count == 1 && aAnon[0].Cookie is { } caAnon && caAnon.Contains("ca=alpha"),
            "164A: an anonymous CORS-mode classic fetch to the SAME origin sends the origin's cookies (anonymous = same-origin credentials semantics; Chrome-measured)");
        var aCred = serverA164.Requests.Where(r => r.Path == "/a/echo-cred.js").ToList();
        Check(aCred.Count == 1 && aCred[0].Cookie is { } caCred && caCred.Contains("ca=alpha"),
            "164A: a use-credentials classic fetch to the same origin sends cookies");
        var bStar = serverB164.Requests.Where(r => r.Path == "/b/echo-star.js").ToList();
        Check(bStar.Count == 1 && bStar[0].Cookie is null,
            "164A: an anonymous CORS-mode classic fetch CROSS-origin sends no cookies (the same-origin rule strips cross-origin hops)");
        var bExact = serverB164.Requests.Where(r => r.Path == "/b/echo-exact.js").ToList();
        Check(bExact.Count == 1 && bExact[0].Cookie is { } cbExact && cbExact.Contains("cb=bravo"),
            "164A: a use-credentials classic fetch cross-origin sends cookies (with the credentialed grant)");
        var bPlain = serverB164.Requests.Where(r => r.Path == "/b/echo-plain.js").ToList();
        Check(bPlain.Count == 1 && bPlain[0].Cookie is { } cbPlain && cbPlain.Contains("cb=bravo"),
            "164A: a no-cors classic fetch cross-origin sends the target's cookies (subresource cookies; the control case)");
        var bPrime = serverB164.Requests.Where(r => r.Path == "/b/setb.js").ToList();
        Check(bPrime.Count == 1 && bPrime[0].Cookie is { } cbPrime && cbPrime.Contains("ca=alpha"),
            "164A: the priming no-cors load carried the page origin's cookie to the cross origin (the host-scoped jar, as in Chrome)");
    }

    // ---------- 164B: SRI eligibility + whitespace metadata
    // (stub transport, the DS150 shape). Every case is a
    // dynamic classic; the page reports load/error and the
    // execution log.
    {
        var fetcher164b = new DS164Fetcher();
        using var view164b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher164b), fetcher164b, networkGrant);
        string S164(string expr) => view164b.Evaluate(expr)?.ToString() ?? "";
        async Task<bool> WaitB164(string expr, int timeoutMs = 15000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                view164b.PumpScriptTasks();
                if (S164(expr) == "yes") return true;
                await Task.Delay(15);
            }
            return S164(expr) == "yes";
        }
        await view164b.NavigateAsync(new Uri("https://example.com/ds164/sri"));
        await view164b.RunScriptsAsync();
        Check(await WaitB164("window.__sriDone === 1 ? 'yes' : 'no'"),
            "164B: the SRI eligibility matrix settles (every insertion reaches a terminal event)");
        Check(S164("['soMatch','soAnonMatch','xoNoCorsNone','xoNoCorsUnknown','xoAnonMatch','xoCredMatch','tabSecondGood','nlSecondGood','multiSpace','optSuffix'].map(function(k){ return window.__sriEvt[k] || '?'; }).join(',')")
            == "load,load,load,load,load,load,load,load,load,load",
            "164B: eligible matches execute (same-origin plain and anonymous, granted cross-origin CORS, no-metadata and unrecognized-only metadata, whitespace-separated and option-suffixed metadata)");
        Check(S164("['soBad','soAnonBad','xoNoCorsMatch','xoNoCorsBad','xoAnonBad','xoAnonNoGrant','tabStrongBad'].map(function(k){ return window.__sriEvt[k] || '?'; }).join(',')")
            == "error,error,error,error,error,error,error",
            "164B: mismatches, ungranted responses and INELIGIBLE responses are resource failures (a matching hash does not authorize an opaque cross-origin response; the tab-separated strongest algorithm decides)");
        Check(S164("window.__exec.slice().sort().join(',')")
            == "multiSpace,nlSecondGood,optSuffix,soAnonMatch,soMatch,tabSecondGood,xoAnonMatch,xoCredMatch,xoNoCorsNone,xoNoCorsUnknown",
            "164B: exactly the eligible matching sources executed (the refused sources were never used)");
    }

    // ---------- 164C: mixed parser/dynamic module
    // registration -- the bulk-registration seam, measured.
    // A parser classic inserts two dynamic modules (one via a
    // redirect alias); two parser module elements follow. As
    // landed in DS4, the pass's per-element bulk registration
    // replaced the source table wholesale and demoted the
    // dynamically registered sources, so a later insertion
    // refetched them (the seam's then-measured cost) yet
    // evaluated exactly once. Section 194 amended the rule:
    // bulk registration is additive, so the sources survive
    // and re-insertion fetches nothing -- the expectations
    // below pin the amended behaviour.
    {
        var fetcher164c = new DS164Fetcher();
        using var view164c = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher164c), fetcher164c, networkGrant);
        string S164c(string expr) => view164c.Evaluate(expr)?.ToString() ?? "";
        async Task<bool> WaitC164(string expr, int timeoutMs = 20000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                view164c.PumpScriptTasks();
                if (S164c(expr) == "yes") return true;
                await Task.Delay(15);
            }
            return S164c(expr) == "yes";
        }
        int LegacyCount164(string path)
        {
            lock (fetcher164c.LegacyRequests)
            {
                var n = 0;
                foreach (var p in fetcher164c.LegacyRequests) if (p == path) n++;
                return n;
            }
        }
        await view164c.NavigateAsync(new Uri("https://example.com/ds164/mixed"));
        await view164c.RunScriptsAsync();
        Check(await WaitC164("window.__counts && window.__counts.winload === 1 ? 'yes' : 'no'"),
            "164C: the mixed page's window load fires");
        Check(S164c("window.__dynEvt.d1 === 'load' && window.__dynEvt.d2 === 'load' ? 'yes' : 'no'") == "yes",
            "164C: both dynamic modules (direct and redirect-aliased) complete with load events");
        Check(S164c("window.__p1Done === true && window.__p2 === true ? 'yes' : 'no'") == "yes",
            "164C: both parser module elements evaluated (the second element's bulk registration lands after the dynamic registrations)");
        Check(S164c("window.__dEvals === 1 && window.__d2Evals === 1 ? 'yes' : 'no'") == "yes",
            "164C: each dynamic module evaluated exactly once in the mixed pass");
        view164c.Evaluate("window.__insmod('/ds164/dyn.js', 'd1b'); window.__insmod('/ds164/redir.js', 'd2b');");
        Check(await WaitC164("window.__dynEvt.d1b === 'load' && window.__dynEvt.d2b === 'load' ? 'yes' : 'no'"),
            "164C: re-inserted dynamic modules complete again after the pass");
        Check(LegacyCount164("/ds164/dyn.js") == 1 && LegacyCount164("/ds164/redir.js") == 1,
            "164C: re-inserted modules are NOT refetched (bulk registration is additive since section 194; as landed in DS4 the bulk replacement demoted them and each was refetched once -- the seam's then-measured cost)");
        Check(S164c("window.__dEvals === 1 && window.__d2Evals === 1 ? 'yes' : 'no'") == "yes",
            "164C: the re-inserted modules are NOT re-evaluated (one evaluation identity per module across entry points)");
    }

    // ---------- 164D: author content headers through a
    // redirect (the transport fixture owed since section
    // 153's tranche). A fetch() POST with an author
    // Content-Encoding header follows a same-origin 307: the
    // second hop must carry the header, the ordinary headers
    // and the exact body. The cross-origin redirect control
    // pins the corrected platform behaviour (surface 3 builds
    // redirected preflights): the chain IS followed, the
    // redirected unsafe hop preflights its own URL, and the
    // promise rejects on the missing grant — the preflight
    // reaches the target while the actual request never does.
    {
        var portB164d = 0;
        using var serverA164d = new MiniHttpServer(path => path switch
        {
            "/" => (200, "Content-Type: text/html", """
                <!DOCTYPE html><html><body><script>
                window.__d164 = {};
                (async () => {
                  try { var r = await fetch('/jump307', { method: 'POST', headers: { 'Content-Encoding': 'gzip', 'X-Probe': 'yes' }, body: 'probe-body' }); window.__d164.same = r.status; } catch (e) { window.__d164.same = -1; }
                  try { var r2 = await fetch('/jump307x', { method: 'POST', headers: { 'Content-Encoding': 'gzip', 'X-Probe': 'yes' }, body: 'probe-body' }); window.__d164.cross = r2.status; } catch (e) { window.__d164.cross = -1; }
                  window.__d164.done = 1;
                })();
                </script></body></html>
                """),
            "/jump307" => (307, "Location: /landing", ""),
            "/landing" => (200, "Content-Type: text/plain", "landed"),
            "/jump307x" => (307, $"Location: http://127.0.0.1:{portB164d}/landingx", ""),
            _ => (404, "Content-Type: text/plain", "nope"),
        });
        using var serverB164d = new MiniHttpServer(path => path switch
        {
            "/landingx" => (200, "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *", "landed-x"),
            _ => (404, "Content-Type: text/plain", "nope"),
        });
        portB164d = serverB164d.Port;
        var fetcher164d = new PageFetcher();
        using var view164d = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher164d), fetcher164d, networkGrant);
        await view164d.NavigateAsync(new Uri($"http://127.0.0.1:{serverA164d.Port}/"));
        await view164d.RunScriptsAsync();
        for (int i = 0; i < 200 && view164d.Evaluate("window.__d164 && window.__d164.done") is not double; i++)
        { view164d.PumpScriptTasks(); await Task.Delay(25); }
        Check(view164d.Evaluate("window.__d164 && window.__d164.same") is double sd164 && sd164 == 200,
            "164D: the redirected fetch POST resolves");
        var land164 = serverA164d.Requests.Where(r => r.Path == "/landing").ToList();
        Check(land164.Count == 1 && land164[0].Method == "POST"
            && land164[0].Headers.TryGetValue("Content-Encoding", out var ce164) && ce164 == "gzip",
            "164D: the author Content-Encoding header is RETAINED through the same-origin redirect (applied per hop, as the guide-400 fix composed it)");
        Check(land164.Count == 1 && land164[0].Headers.TryGetValue("X-Probe", out var xp164) && xp164 == "yes"
            && System.Text.Encoding.UTF8.GetString(land164[0].Body ?? []) == "probe-body",
            "164D: ordinary author headers and the exact body also survive the redirect hop");
        Check(view164d.Evaluate("window.__d164 && window.__d164.cross") is double cd164 && cd164 == -1,
            "164D: a fetch POST redirected CROSS-origin rejects (the redirected hop's preflight finds no grant)");
        var landx164 = serverB164d.Requests.Where(r => r.Path == "/landingx").ToList();
        Check(landx164.Count == 1 && landx164[0].Method == "OPTIONS"
            && landx164[0].Headers.TryGetValue("Access-Control-Request-Method", out var acrm164) && acrm164 == "POST",
            "164D: the redirected unsafe hop preflights its own URL — the OPTIONS reaches the target");
        Check(!serverB164d.Requests.Any(r => r.Path == "/landingx" && r.Method != "OPTIONS"),
            "164D: the ungranted actual request is never sent");
    }

    Console.WriteLine("DS follow-up checks passed");
}
else Console.WriteLine("164: skipped (no Lexbor/JSC)");
    }

    // ---- 194. DS item (C) diagnostic fixtures + the bounded
    internal static async Task Section194()
    {
// ---- 194. DS item (C) diagnostic fixtures + the bounded
// correctness fix (advisor ruling at the DS (C) review: DEFER
// the epoch-scoped redesign; the registry bulk-replacement
// seam is measured architectural debt with a potential
// correctness exposure, and three diagnostic fixtures decide
// whether it promotes). The fixtures, run against the
// pre-fix tree, measured:
// (a) REFETCH-AFTER-DEMOTION 404: a dynamic module evaluated
//     once, demoted by the parser elements' bulk registrations,
//     then re-inserted with the transport answering 404 -- the
//     element fired ERROR and a third insertion errored again
//     with no further fetch (the failed refetch parked the key
//     Failed), while a runtime import() of the same URL still
//     resolved with the evaluated module's exports: a
//     successfully evaluated module had become unavailable to
//     the element path because a redundant refetch failed.
//     PAGE-VISIBLE -- the promotion trigger.
// (b) REFETCH WITH DIFFERENT SOURCE: the refetched source was
//     registered and its graph walked (a dependency the
//     evaluated module never had was fetched), while the
//     native loader kept the evaluated module (no second
//     evaluation; import() still served v1): the managed
//     registry and the native loader held different modules
//     under one identity. With the replacement source's
//     dependency answering 404, the re-inserted element fired
//     ERROR on a phantom dependency of a module that was
//     never evaluated. PAGE-VISIBLE in that form.
// (c) BULK REGISTRATION OVERLAPPING AN OUTSTANDING FETCH:
//     claims and waiters settled correctly in every
//     interleaving (one fetch, one evaluation, no hang),
//     whether the bulk set excluded or included the fetching
//     module; the engine-level probes pin the waiter semantics
//     (a waiter is released with the settling call's state --
//     the coordinator's walks re-read the derived state, which
//     is why the pairing is not page-visible).
// THE FIX (the advisor's simpler candidate): the navigation
// pass already supplies its ACCUMULATED sources before each
// parser-module evaluation, so the engine's bulk registration
// (SetModuleSources / SetModuleAliases) is now ADDITIVE --
// first-registration-wins, never removing an entry -- instead
// of wholesale replacement. The pass's own registrations are
// unaffected (each final URL is discovered once per pass);
// dynamically registered sources and aliases now survive
// later bulk calls, so the demotion and its refetch -- and
// both exposures above -- no longer occur. The realm is
// per-navigation (one engine per page context), so the
// retention is page-scoped. The epoch-scoped redesign stays
// deferred; DS4 seam rule 1 is amended in ModuleRegistry.cs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && JavaScriptCoreEngine.ModulesAvailable)
{
    string S194(BrowserPageView v, string expr) => v.Evaluate(expr)?.ToString() ?? "";
    async Task<bool> Wait194(BrowserPageView v, string expr, int timeoutMs = 25000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            v.PumpScriptTasks();
            if (S194(v, expr) == "yes") return true;
            await Task.Delay(15);
        }
        return S194(v, expr) == "yes";
    }
    int Count194(DS194Fetcher f, string path)
    {
        lock (f.LegacyRequests)
        {
            var n = 0;
            foreach (var p in f.LegacyRequests) if (p == path) n++;
            return n;
        }
    }

    // (a) 194A: refetch-after-demotion returns 404. dyn-a.js
    // is evaluated once inside the pass; its second fetch (the
    // one the demotion used to force) answers 404. keep-a.js
    // is the control: its second fetch still succeeds.
    {
        var f = new DS194Fetcher();
        using var view194 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), f), f, networkGrant);
        await view194.NavigateAsync(new Uri("https://example.com/ds194/a"));
        await view194.RunScriptsAsync();
        Check(await Wait194(view194, "window.__counts && window.__counts.winload === 1 && window.__evt.a1 === 'load' && window.__evt.k1 === 'load' ? 'yes' : 'no'"),
            "194A: the mixed page settles (window load; both dynamic modules load inside the pass)");
        Check(S194(view194, "String(window.__aEvals)") == "1" && S194(view194, "String(window.__keepEvals)") == "1"
            && Count194(f, "/ds194/dyn-a.js") == 1 && Count194(f, "/ds194/keep-a.js") == 1,
            "194A: phase 1 evaluates each dynamic module exactly once, each fetched once");
        view194.Evaluate("window.__insmod('/ds194/dyn-a.js', 'a2'); window.__insmod('/ds194/keep-a.js', 'k2'); import('https://example.com/ds194/dyn-a.js').then(function(ns){ window.__aImport = ns.token; }, function(){ window.__aImport = 'rejected'; });");
        Check(await Wait194(view194, "window.__evt.a2 && window.__evt.k2 && window.__aImport ? 'yes' : 'no'")
            && S194(view194, "window.__evt.a2") == "load" && S194(view194, "window.__evt.k2") == "load",
            "194A: re-insertion completes with load events even though a refetch would now answer 404 (an already-evaluated module does not become unavailable)");
        Check(Count194(f, "/ds194/dyn-a.js") == 1 && Count194(f, "/ds194/keep-a.js") == 1,
            "194A: the re-inserted modules are NOT refetched (bulk registration is additive: a dynamically registered source survives the pass's bulk registrations)");
        Check(S194(view194, "String(window.__aEvals)") == "1" && S194(view194, "String(window.__keepEvals)") == "1",
            "194A: the re-inserted modules are NOT re-evaluated (one evaluation identity per module)");
        Check(S194(view194, "window.__aImport") == "a-v1",
            "194A: a runtime import() of the same module resolves with the evaluated module's exports (managed and native availability agree)");
        view194.Evaluate("window.__insmod('/ds194/dyn-a.js', 'a3');");
        Check(await Wait194(view194, "window.__evt.a3 ? 'yes' : 'no'") && S194(view194, "window.__evt.a3") == "load"
            && Count194(f, "/ds194/dyn-a.js") == 1,
            "194A: a third insertion also loads, still without a fetch (no failed-refetch poisoning of the key)");
    }

    // (b) 194B: refetch-after-demotion returns DIFFERENT
    // source. The second fetch of dyn-b.js serves a v2 body
    // (a new token, its own counter, an import of dep2.js
    // that v1 never had). Both dep2 variants (served / 404)
    // must be inert: the replacement source is never fetched.
    foreach (var dep2Fails in new[] { false, true })
    {
        var btag = dep2Fails ? "194B (dep2 404)" : "194B (dep2 served)";
        var f = new DS194Fetcher { Dep2Fails = dep2Fails };
        using var view194 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), f), f, networkGrant);
        await view194.NavigateAsync(new Uri("https://example.com/ds194/b"));
        await view194.RunScriptsAsync();
        Check(await Wait194(view194, "window.__counts && window.__counts.winload === 1 && window.__evt.b1 === 'load' ? 'yes' : 'no'")
            && S194(view194, "String(window.__bEvals)") == "1" && Count194(f, "/ds194/dyn-b.js") == 1,
            $"{btag}: the dynamic module evaluates exactly once inside the pass, fetched once");
        view194.Evaluate("window.__insmod('/ds194/dyn-b.js', 'b2'); import('https://example.com/ds194/dyn-b.js').then(function(ns){ window.__bImport = ns.token; }, function(){ window.__bImport = 'rejected'; });");
        Check(await Wait194(view194, "window.__evt.b2 && window.__bImport ? 'yes' : 'no'") && S194(view194, "window.__evt.b2") == "load",
            $"{btag}: re-insertion loads (the replacement source is never consulted)");
        Check(Count194(f, "/ds194/dyn-b.js") == 1 && Count194(f, "/ds194/dep2.js") == 0,
            $"{btag}: no refetch -- the replacement source and its phantom dependency are never fetched, so the managed graph cannot diverge from the evaluated graph");
        Check(S194(view194, "String(window.__bEvals)") == "1" && S194(view194, "String(window.__b2Evals)") == "0" && S194(view194, "String(window.__dep2Evals)") == "0",
            $"{btag}: the replacement source is never evaluated; the evaluated graph is unchanged");
        Check(S194(view194, "window.__bImport") == "b-v1",
            $"{btag}: a runtime import() resolves with the originally evaluated module's exports (one module identity, managed and native)");
    }

    // (c1) 194C: a bulk registration lands while a dynamic
    // fetch is outstanding, the bulk set EXCLUDING the
    // fetching module; a second element for the same module
    // parks on the claim.
    {
        var f = new DS194Fetcher();
        using var view194 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), f), f, networkGrant);
        await view194.NavigateAsync(new Uri("https://example.com/ds194/c1"));
        await view194.RunScriptsAsync();
        Check(await Wait194(view194, "window.__counts && window.__counts.winload === 1 && window.__evt.s1 === 'load' && window.__evt.s2 === 'load' ? 'yes' : 'no'", 30000),
            "194C: both elements for one in-flight module complete with load and window load fires (the parked waiter settles; no hang)");
        Check(Count194(f, "/ds194/slow-c.js") == 1 && S194(view194, "String(window.__slowEvals)") == "1",
            "194C: the parked walk shares the claim across the mid-flight bulk registration -- one fetch, one evaluation");
    }

    // (c2) 194D: a bulk registration lands while a dynamic
    // fetch is outstanding, the bulk set INCLUDING the
    // fetching module (a parser element imports the same URL;
    // the pass fetches its own copy, fast, while the dynamic
    // fetch is slow).
    {
        var f = new DS194Fetcher();
        using var view194 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), f), f, networkGrant);
        await view194.NavigateAsync(new Uri("https://example.com/ds194/c2"));
        await view194.RunScriptsAsync();
        Check(await Wait194(view194, "window.__counts && window.__counts.winload === 1 && window.__evt.sh1 === 'load' ? 'yes' : 'no'", 30000)
            && S194(view194, "String(window.__pc2 === true)") == "true",
            "194D: the dynamic element completes after its outstanding fetch settles across an including bulk registration; the parser element evaluated; window load fires");
        Check(Count194(f, "/ds194/shared-c.js") == 2 && S194(view194, "String(window.__sharedEvals)") == "1",
            "194D: the pass fetched its own copy (discovery does not join the registry claim) yet the module evaluated exactly once");
    }

    // (c3) 194E: engine-level claim/waiter probes -- the
    // interleavings a page produces only indirectly, pinned
    // at the registry API the coordinator consumes.
    {
        var engP = new JavaScriptCoreEngine();
        var docP = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:ds194 probes"), null).Document;
        engP.BindDocument(docP);
        async Task<bool> PumpP(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++) { engP.RunTasks(); await Task.Delay(5); }
            return done();
        }
        // P1: an additively registered module, then a bulk
        // registration that does not name it.
        var kP1 = new ModuleRegistryKey("https://probe.test/one.js");
        engP.RegisterModuleSource(kP1, "export const v = 1;");
        Check(engP.GetModuleState(kP1) == ModuleRegistryState.Available,
            "194E-P1: an additively registered module reads Available");
        engP.SetModuleSources(new Dictionary<string, string> { ["https://probe.test/other.js"] = "export const o = 1;" });
        Check(engP.GetModuleState(kP1) == ModuleRegistryState.Available
            && engP.TryGetModuleSource(kP1, out var p1Src, out _) && p1Src == "export const v = 1;",
            "194E-P1: a bulk registration that does not name it no longer demotes it (the additive rule; pre-fix this read NotRequested with no source)");
        // P2: a claimed fetch, a bulk registration INCLUDING
        // the key, then the outstanding fetch fails.
        var kP2 = new ModuleRegistryKey("https://probe.test/two.js");
        Check(engP.TryBeginModuleFetch(kP2),
            "194E-P2: a fetch claim is granted for a not-requested module");
        ModuleRegistryState? p2Waiter = null;
        engP.WhenModuleSettled(kP2, s => p2Waiter = s);
        engP.SetModuleSources(new Dictionary<string, string> { ["https://probe.test/two.js"] = "export const v = 'bulk';" });
        engP.FailModuleFetch(kP2, "probe failure");
        Check(await PumpP(() => p2Waiter is not null) && p2Waiter == ModuleRegistryState.Failed,
            "194E-P2: a parked waiter is released with the SETTLING call's state (Failed) when the outstanding fetch fails -- the pinned waiter semantics");
        Check(engP.GetModuleState(kP2) == ModuleRegistryState.Available
            && engP.TryGetModuleSource(kP2, out var p2Src, out _) && p2Src == "export const v = 'bulk';",
            "194E-P2: yet the state read derives Available from the bulk-registered source (the pairing the coordinator's re-read relies on; the released state alone is not the module's state)");
        // P3: a claimed fetch, a bulk registration EXCLUDING
        // the key, then the fetch completes.
        var kP3 = new ModuleRegistryKey("https://probe.test/three.js");
        var p3Claim = engP.TryBeginModuleFetch(kP3);
        ModuleRegistryState? p3Waiter = null;
        engP.WhenModuleSettled(kP3, s => p3Waiter = s);
        engP.SetModuleSources(new Dictionary<string, string> { ["https://probe.test/other3.js"] = "export const o = 1;" });
        engP.CompleteModuleFetch(kP3, "export const v = 'fetched';", "https://probe.test/three.js");
        Check(p3Claim && await PumpP(() => p3Waiter is not null) && p3Waiter == ModuleRegistryState.Available
            && engP.GetModuleState(kP3) == ModuleRegistryState.Available
            && engP.TryGetModuleSource(kP3, out var p3Src, out _) && p3Src == "export const v = 'fetched';",
            "194E-P3: a claim outstanding across an excluding bulk registration settles Available with its fetched source");
        // P4: a claimed fetch, a bulk registration INCLUDING
        // the key, then the fetch completes with a different
        // source.
        var kP4 = new ModuleRegistryKey("https://probe.test/four.js");
        var p4Claim = engP.TryBeginModuleFetch(kP4);
        engP.SetModuleSources(new Dictionary<string, string> { ["https://probe.test/four.js"] = "export const v = 'bulk';" });
        engP.CompleteModuleFetch(kP4, "export const v = 'fetched';", "https://probe.test/four.js");
        Check(p4Claim && engP.GetModuleState(kP4) == ModuleRegistryState.Available
            && engP.TryGetModuleSource(kP4, out var p4Src, out _) && p4Src == "export const v = 'bulk';",
            "194E-P4: when a bulk registration and a completing fetch name the same module, the first registration wins (module identity is stable)");
        engP.Dispose();
    }
    Console.WriteLine("DS item (C) diagnostic + additive bulk registration checks passed");
}
else Console.WriteLine("194: skipped (no Lexbor/JSC/modules)");
    }

    // 250: module scripts are DEFERRED (the Tom's Hardware diagnosis,
    internal static async Task Section250()
    {
// 250: module scripts are DEFERRED (the Tom's Hardware diagnosis,
// investigation (k) item 4 -- the sentinel's two module failures).
// Chrome 158, measured on probe pages against a delay-controlled
// local server: a module element that precedes the inline classic
// script defining window.__lateGlobal still reads the global as
// defined, and evaluates at readyState "interactive" -- HTML
// defers module evaluation until parsing completes, where the
// deferred set (module scripts and classic defer scripts) runs
// in document order among themselves, after every parser-blocking
// classic (which ran at "loading"), before DOMContentLoaded. A
// module's dependencies evaluate before the module itself; a
// throwing module does not stop the deferred set, and
// DOMContentLoaded still fires. NCT's pass executed each module
// when its element was reached in document order -- on Tom's, the
// LocaleSelector (position 18) and RegionRedirectBanner (23)
// modules read window.reliableDOMContentLoaded at top level
// before the inline classic at position 35 defined it, and threw.
// The pass now queues module elements and classic defer scripts
// into one deferred queue as the walk reaches them (a module's
// graph discovery -- its fetches -- begins at reach, chained in
// document order so registration order is unchanged), executes
// the parser-blocking classics in the walk as before, and
// evaluates the deferred queue in document order once the walk
// completes, at readyState "interactive", ahead of the
// DOMContentLoaded firing; the pass's async drain moves after
// the deferred queue (section 54's pin is untouched: its gated
// slow async still lands after the defer script). One measured
// divergence stays with the standing async model, not this
// section: Chrome fires DOMContentLoaded ahead of a slow async
// script (probe (e): classicE, ME, DCL, ASYNC, LOAD), while the
// pass's end-of-pass async drain has always preceded the firing
// point here -- the async script's own execution point relative
// to the classic and the module is what this section pins.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher250 = new Mod250Fetcher();
    using var view250 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher250), fetcher250, networkGrant);
    string S250(string expr) => view250.Evaluate(expr)?.ToString() ?? "";
    async Task<string> Log250(string path)
    {
        await view250.NavigateAsync(new Uri("https://mod250.test" + path));
        await view250.RunScriptsAsync();
        for (int i = 0; i < 100; i++) { view250.PumpScriptTasks(); await Task.Delay(10); }
        return S250("window.__log ? window.__log.join(',') : '<none>'");
    }
    var logA250 = await Log250("/a");
    Check(logA250 == "classic:loading,modA:object:interactive,dcl:interactive,load:complete",
        $"250a: a module ahead of the classic that defines its global still reads it defined, at readyState interactive (the Tom's shape; got {logA250})");
    var logB250 = await Log250("/b");
    Check(logB250 == "B:loading,E:loading,M1:interactive,D:interactive,M2:interactive,dcl:interactive,load:complete",
        $"250b: the deferred set (module, defer classic, module) evaluates in document order among themselves, after the parser-blocking classics, at readyState interactive (got {logB250})");
    var logC250 = await Log250("/c");
    Check(logC250 == "classicC:loading,dep:interactive,importer:interactive,dcl:interactive,load:complete",
        $"250c: a module's dependency evaluates before the module in the deferred phase, both after the classic that follows the module element (got {logC250})");
    var logD250 = await Log250("/d");
    Check(logD250 == "T1:interactive,T2:interactive,D2:interactive,dcl:interactive,load:complete",
        $"250d: a throwing module does not stop the deferred set, and DOMContentLoaded still fires (got {logD250})");
    Check(view250.ScriptDiagnostics.Any(d => d.Contains("boom-d")),
        $"250d: the throwing module's error reaches the diagnostics (got {string.Join(" | ", view250.ScriptDiagnostics)})");
    var logE250 = await Log250("/e");
    Check(logE250 == "classicE:loading,ME:interactive,ASYNC:interactive,dcl:interactive,load:complete",
        $"250e: a slow async classic keeps its end-of-pass execution point -- after the deferred module, its fetch still outstanding when the module evaluated (got {logE250})");
    Console.WriteLine("module deferral checks passed");
}
else Console.WriteLine("250: skipped (no Lexbor/JSC)");
// ---------------------------------------------------------------------
    }

    // 280: script-host surface for the corpus's script-state divergence
    internal static async Task Section280()
    {
// 280: script-host surface for the corpus's script-state divergence
// (rendering push step 5; investigations (l) and (m); Group 5).
// Each item was measured against Chrome for Testing 158 first:
// classList.toggle(force) per the DOM Standard's toggle steps;
// document.defaultView identity; navigator.platform; the
// CSSStyleDeclaration and DOMParser interface globals (the first
// two named property failures in Tom's Hardware's integrity
// checklist); the window/screen geometry family; the CSSOM View
// root client size; and post-script image discovery (S1), whose
// pin exercises the settle pump the capture path now runs before
// recording. The DDG boot gate and the rest of the Tom's
// checklist are investigated in the block record, not pinned here.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view280 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view280.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<!DOCTYPE html><html><head><title>Section 280</title></head><body><div id=\"t\"></div><p id=\"q\">x</p></body></html>"));
    await view280.RunScriptsAsync();
    string S280(string s) => view280.Evaluate(s) as string ?? "";
    bool B280(string s) => S280(s) == "yes";
    view280.Relayout(1280, 800);
    string Toggle280(string initial, string args) => S280("(function(){var e=document.getElementById('t'); e.className='" + initial + "'; var r=e.classList.toggle(" + args + "); return r + '|' + e.className;})()");
    Check(Toggle280("", "'a'") == "true|a",
        "280: classList.toggle with force omitted adds an absent token and returns true (DOM Standard toggle steps; Chrome)");
    Check(Toggle280("", "'a', false") == "false|",
        "280: classList.toggle with force=false leaves an absent token absent and returns false (the (l) fixture defect: NCT added the class, 333 against Chrome's 111)");
    Check(Toggle280("", "'a', true") == "true|a",
        "280: classList.toggle with force=true adds an absent token and returns true (Chrome)");
    Check(Toggle280("a", "'a'") == "false|",
        "280: classList.toggle with force omitted removes a present token and returns false (Chrome)");
    Check(Toggle280("a", "'a', undefined") == "false|",
        "280: an undefined force is 'not given': a present token is removed (Chrome; WebIDL optional-argument rule)");
    Check(Toggle280("a", "'a', true") == "true|a",
        "280: classList.toggle with force=true keeps a present token and returns true (Chrome)");
    Check(Toggle280("a", "'a', false") == "false|",
        "280: classList.toggle with force=false removes a present token and returns false (Chrome)");
    Check(Toggle280("", "'a', null") == "false|",
        "280: a null force converts to false: an absent token stays absent (Chrome)");
    Check(Toggle280("", "'a', 'yes'") == "true|a",
        "280: a truthy force converts to true: an absent token is added (Chrome)");
    Check(Toggle280("", "123, true") == "true|123",
        "280: the token argument converts to a string (123 becomes the class '123'; Chrome)");
    Check(B280("(function(){try{document.getElementById('t').classList.toggle(''); return 'no';}catch(e){return (e.name==='SyntaxError' && e.code===12 && e instanceof DOMException)?'yes':'no';}})()"),
        "280: toggling an empty token throws a SyntaxError DOMException, code 12 (DOM Standard validation; Chrome)");
    Check(B280("(function(){try{document.getElementById('t').classList.toggle('a b', true); return 'no';}catch(e){return (e.name==='InvalidCharacterError' && e.code===5 && e instanceof DOMException)?'yes':'no';}})()"),
        "280: a token containing ASCII whitespace throws InvalidCharacterError, code 5, and validation precedes force handling (Chrome)");
    Check(B280("(function(){return (document.defaultView===window && document.defaultView===self && document.defaultView===globalThis && document.defaultView===parent && document.defaultView===top && document.defaultView.document===document)?'yes':'no';})()"),
        "280: document.defaultView is the realm's window (identical to window, self, globalThis, parent and top; Chrome)");
    Check(B280("(function(){var d=Object.getOwnPropertyDescriptor(Document.prototype, 'defaultView'); return (!document.hasOwnProperty('defaultView') && d && typeof d.get==='function' && d.set===undefined && d.enumerable && d.configurable)?'yes':'no';})()"),
        "280: defaultView is a get-only enumerable configurable accessor on Document.prototype, not an own property (Chrome)");
    Check(B280("(function(){return document.implementation.createHTMLDocument('x').defaultView===null?'yes':'no';})()"),
        "280: a detached document's defaultView is null (DOM Standard; Chrome)");
    Check(S280("navigator.platform") == "Win32" && B280("(function(){return typeof navigator.platform==='string'?'yes':'no';})()"),
        "280: navigator.platform is 'Win32', the value Chrome 158 reports for this platform and UA family");
    Check(S280("typeof CSSStyleDeclaration") == "function",
        "280: the CSSStyleDeclaration interface global exists (it was undefined; Tom's integrity checklist reads its prototype)");
    Check(S280("Object.getOwnPropertyNames(CSSStyleDeclaration.prototype).sort().join(',')") == "constructor,cssFloat,cssText,getPropertyPriority,getPropertyValue,item,length,parentRule,removeProperty,setProperty",
        "280: CSSStyleDeclaration.prototype carries Chrome's own-name set (five methods, cssText/length/parentRule/cssFloat, constructor)");
    Check(B280("(function(){var p=CSSStyleDeclaration.prototype; function acc(n,s){var d=Object.getOwnPropertyDescriptor(p,n); return d && typeof d.get==='function' && (s ? typeof d.set==='function' : d.set===undefined);} return (acc('cssText',true) && acc('cssFloat',true) && acc('length',false) && acc('parentRule',false))?'yes':'no';})()"),
        "280: cssText and cssFloat are get+set accessors on the prototype; length and parentRule are get-only (Chrome)");
    Check(B280("(function(){var e=document.getElementById('t'); e.style.setProperty('color','rgb(1, 2, 3)'); return (e.style instanceof CSSStyleDeclaration && CSSStyleDeclaration.prototype.getPropertyValue===e.style.getPropertyValue && e.style.getPropertyValue('color')==='rgb(1, 2, 3)' && getComputedStyle(e) instanceof CSSStyleDeclaration)?'yes':'no';})()"),
        "280: style objects are CSSStyleDeclaration instances, the prototype serves the same method objects the instance reads, and computed styles are instances too (Chrome)");
    Check(S280("typeof DOMParser") == "function" && B280("(function(){return DOMParser.prototype.parseFromString.length===2?'yes':'no';})()"),
        "280: the DOMParser interface global exists and parseFromString takes two arguments (it was absent; the Tom's checklist's second named failure)");
    Check(B280("(function(){var d=new DOMParser().parseFromString('<html><head><title>T</title></head><body><p id=\"q\">hi</p></body></html>','text/html'); return (d.documentElement.tagName==='HTML' && d.getElementById('q').textContent==='hi' && d.defaultView===null && d.title==='T')?'yes':'no';})()"),
        "280: DOMParser parses text/html into a detached document (island surface: getElementById, title, defaultView null; Chrome values, island table per section 169 X5)");
    Check(B280("(function(){var d=new DOMParser().parseFromString('<svg xmlns=\"http://www.w3.org/2000/svg\"><rect/></svg>','image/svg+xml'); return (d.documentElement.tagName==='svg' && d.documentElement.namespaceURI==='http://www.w3.org/2000/svg' && d.documentElement.firstChild.tagName==='rect')?'yes':'no';})()"),
        "280: DOMParser parses image/svg+xml with namespaces intact (Chrome)");
    Check(B280("(function(){var d=new DOMParser().parseFromString('<a><b>1</b></a>','text/xml'); return (d.documentElement.children.length===1 && d.documentElement.children[0].textContent==='1')?'yes':'no';})()"),
        "280: DOMParser parses well-formed XML into an element tree (Chrome)");
    Check(B280("(function(){var d=new DOMParser().parseFromString('<a><b></a>','text/xml'); return (d.documentElement.tagName.toLowerCase()==='parsererror')?'yes':'no';})()"),
        "280: malformed XML yields a parsererror document, not a throw (Chrome's shape; NCT's parser is strict where Chrome's recovers -- recorded)");
    Check(B280("(function(){try{new DOMParser().parseFromString('<a/>','text/plain'); return 'no';}catch(e){return (e instanceof TypeError)?'yes':'no';}})()"),
        "280: an unsupported MIME type throws a TypeError (WebIDL enum conversion; Chrome)");
    Check(B280("(function(){return (window.outerWidth===window.innerWidth && window.outerHeight===window.innerHeight && window.devicePixelRatio===1)?'yes':'no';})()"),
        "280: window.outerWidth/outerHeight and devicePixelRatio exist and read the window's size at scale 1 (all three were undefined)");
    Check(B280("(function(){return (screen.width===window.innerWidth && screen.height===window.innerHeight && screen.availWidth===screen.width && screen.availHeight===screen.height && screen.colorDepth===24 && screen.pixelDepth===24 && screen.isExtended===false)?'yes':'no';})()"),
        "280: window.screen exists with the viewport as its size, full availability, 24-bit depth and one display (screen.width was undefined)");
    Check(B280("(function(){return (typeof Screen==='function' && screen instanceof Screen && screen.orientation.type==='landscape-primary' && screen.orientation.angle===0)?'yes':'no';})()"),
        "280: the Screen interface global exists, screen is an instance, and orientation reports the landscape form at 1280x800 (Chrome's values)");
    Check(B280("(function(){return (document.documentElement.clientWidth===window.innerWidth && document.documentElement.clientHeight===window.innerHeight)?'yes':'no';})()"),
        "280: the root element's clientWidth/clientHeight are the viewport's (CSSOM View; NCT read the content height, 41 on a near-empty page, against Chrome's viewport height)");
    var s1Fetch = new Section280Fetcher();
    using var s1View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s1Fetch), s1Fetch, networkGrant);
    await s1View.NavigateAsync(new Uri("https://s1-280.test/"));
    for (var i = 0; i < 300 && s1View.ImageCount < 3; i++) { s1View.PumpScriptTasks(); await Task.Delay(10); }
    Check(s1Fetch.Hits.Contains("/red.png") && s1Fetch.Hits.Contains("/cyan.png") && s1Fetch.Hits.Contains("/orange.png"),
        "280: images inserted by script after the initial pass are discovered and fetched (the DOMContentLoaded and timer-0 insertions, not only the parsed static image; S1)");
    Check(s1View.ImageCount >= 3,
        "280: all three images reach the image store after the settle pump (S1)");
    s1View.Relayout(1280, 800);
    var s1Png = s1View.RenderPng(1280);
    using var s1Bmp = SkiaSharp.SKBitmap.Decode(s1Png);
    Check(s1Bmp.GetPixel(50, 50) == new SkiaSharp.SKColor(255, 0, 0) && s1Bmp.GetPixel(50, 150) == new SkiaSharp.SKColor(0, 255, 255) && s1Bmp.GetPixel(50, 250) == new SkiaSharp.SKColor(255, 165, 0),
        "280: the script-inserted images paint (red static, cyan DOMContentLoaded, orange timer-0 bands; S1's paint proof)");
    Console.WriteLine("Browser script-host checks passed");
}
else Console.WriteLine("280: skipped (native engines unavailable)");
    }

    internal static async Task Section283()
    {
// ---- 283. CSSStyleDeclaration prototype-receiver brand check (T1:
// census bcomplete-diagnosis: value-reading cssText/length off
// CSSStyleDeclaration.prototype killed the browser process - the
// native getter dereferenced a peer-less receiver, uncaught. The
// prototype accessors now follow the section-163 brand discipline:
// a peer-less receiver throws a catchable TypeError instead).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view283 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view283.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<!DOCTYPE html><html><head><title>Section 283</title></head><body><div id=\"t\" style=\"color: red; margin: 0;\"></div></body></html>"));
    await view283.RunScriptsAsync();
    string S283(string s) => view283.Evaluate(s) as string ?? "";
    bool B283(string s) => S283(s) == "yes";
    view283.Relayout(1280, 800);
    Check(B283("(function(){try{CSSStyleDeclaration.prototype.cssText;return 'no';}catch(e){return (e instanceof TypeError && e.message==='Illegal invocation')?'yes':'no';}})()"),
        "283: value-reading cssText off CSSStyleDeclaration.prototype throws a catchable Illegal-invocation TypeError (bcomplete-diagnosis; the process survives)");
    Check(B283("(function(){try{CSSStyleDeclaration.prototype.length;return 'no';}catch(e){return (e instanceof TypeError && e.message==='Illegal invocation')?'yes':'no';}})()"),
        "283: value-reading length off CSSStyleDeclaration.prototype throws a catchable Illegal-invocation TypeError (bcomplete-diagnosis)");
    Check(B283("(function(){var e=document.getElementById('t'); return (e.style.cssText.indexOf('color')>=0 && e.style.length===2)?'yes':'no';})()"),
        "283: the brand check keeps instance service: style cssText round-trips and length counts the two declarations");
    Check(B283("(function(){var e=document.getElementById('t'); e.style.cssText='padding: 1px'; return (e.style.length===1 && e.style.getPropertyValue('padding')==='1px')?'yes':'no';})()"),
        "283: cssText assignment still writes through: one declaration remains and reads back");
    Check(B283("(function(){var e=document.getElementById('t'); var c=getComputedStyle(e); return (typeof c.cssText==='string' && typeof c.length==='number')?'yes':'no';})()"),
        "283: computed styles expose cssText/length as instance service (no prototype read involved)");
    Console.WriteLine("Browser CSSStyleDeclaration brand checks passed");
}
else Console.WriteLine("283: skipped (native engines unavailable)");
    }
}
