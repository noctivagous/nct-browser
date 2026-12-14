using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

internal partial class Program
{
    // ---- 321. per-boundary script execution (Stage 4 Step 4) ----
    // Scripts execute at their parser frontier: they observe the
    // synchronised frontier DOM and styles, later input is absent,
    // and document.write runs through the production stream-stack.
    // Blocking scripts settle the frontier (scripted prefixes may
    // present); async/defer/module stay queued and fall back.
    static async Task Section321()
    {
        if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
        {
            await ScriptedPrefix321();
            await BoundaryOrder321();
            await DocumentWrite321();
            await ExternalDelayed321();
            await ExternalCancelled321();
            await AsyncDeferOrder321();
            await ScriptError321();
            await Lifecycle321();
            await FirstPaintTiming321();
            await AsyncFallback321();
        }
        else Console.WriteLine("skipped section 321 (needs production Lexbor plus JavaScriptCore)");
    }

    static async Task ScriptedPrefix321()
    {
        // A blocking script mutates and reads at its boundary: later
        // input is absent, the mutation sticks, the fenced read sees
        // the frontier layout, and the settled prefix presents.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<style>body{margin:0}</style><div id='a' style='height:30px'>a</div>"
            + "<script>window.__seen = document.querySelectorAll('div').length;"
            + "document.getElementById('a').textContent = 'A!';"
            + "window.__w = document.getElementById('a').offsetWidth;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(Convert.ToDouble(view.Evaluate("window.__seen")) == 1,
            "321: boundary script observes only its frontier input");
        Check((string?)view.Evaluate("document.getElementById('a').textContent") == "A!",
            "321: boundary script mutation is in the final tree");
        Check(Convert.ToDouble(view.Evaluate("window.__w")) == 400,
            "321: boundary geometry read fences to the frontier layout");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: executed blocking script presents one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "321: boundary execution still invalidates as later bytes arrive");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "321: scripted final pixels equal the one-shot reference");
    }

    static async Task BoundaryOrder321()
    {
        // Interleaved scripts run in document order, each seeing only
        // the content before it (plus earlier scripts' effects).
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<div id='d1'></div>"
            + "<script>window.__o = '1:' + document.querySelectorAll('div').length + ';';</script>"
            + "<div id='d2'></div>"
            + "<script>window.__o += '2:' + document.querySelectorAll('div').length + ';';</script>"
            + "<div id='d3'></div>"
            + "<script>window.__o += '3:' + document.querySelectorAll('div').length + ';';</script>"
            + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check((string?)view.Evaluate("window.__o") == "1:1;2:2;3:3;",
            "321: boundaries execute in document order over their frontiers");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: ordered boundaries settle one prefix");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: ordered boundaries publish the final page");
    }

    static async Task DocumentWrite321()
    {
        // document.write inserts at the frontier synchronously: the
        // written markup (with its own nested script and write)
        // parses and runs before the writing call returns.
        var html = "<div id='before'>0</div>"
            + "<script>document.write(\"<div id='w1'>one</div><script>window.__nested = 1;<\\/script>\");"
            + "document.write(\"<div id='w2'>two</div>\");"
            + "window.__afterWrite = document.getElementById('w2') !== null;</script>"
            + "<div id='after'>1</div>";
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(Convert.ToBoolean(view.Evaluate("window.__afterWrite")),
            "321: written markup is present before the writing call returns");
        Check(Convert.ToDouble(view.Evaluate("window.__nested")) == 1,
            "321: nested written script executes");
        Check((string?)view.Evaluate("document.getElementById('w1').textContent") == "one",
            "321: first written node lands in the tree");
        Check((string?)view.Evaluate("document.getElementById('w2').textContent") == "two",
            "321: second write lands in the tree");
        Check(Convert.ToDouble(view.Evaluate("document.querySelectorAll('div').length")) == 4,
            "321: written nodes join the frontier document exactly once");
    }

    sealed class DelayedScriptFetcher : PageFetcher
    {
        public readonly TaskCompletionSource Requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly string pageHtml;
        readonly string scriptJs;
        public DelayedScriptFetcher(string pageHtml, string scriptJs) { this.pageHtml = pageHtml; this.scriptJs = scriptJs; }
        public override async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath.EndsWith(".js", StringComparison.Ordinal))
            {
                Requested.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(scriptJs));
            }
            return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(pageHtml));
        }
        // The script fetch arrives on the script transport, not
        // FetchAsync: route it (and the checked page fetch) to the
        // same gated web, or the gated request never fires.
        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
        public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }

    static async Task ExternalDelayed321()
    {
        // A delayed blocking external stalls the frontier (no later
        // input executes first) and settles it once arrived.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<style>body{margin:0}</style><div>top</div>"
            + "<script src='https://x.test/slow.js'></script>"
            + "<script>window.__log.push('inline');</script>" + filler;
        var fetcher = new DelayedScriptFetcher(pageHtml,
            "window.__log = window.__log || []; window.__log.push('slow');");
        // The inline script assumes the array exists, so an
        // unblocked inline running first would throw instead of
        // recording: only parser order yields "slow,inline".
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        var navigation = view.NavigateAsync(new Uri("https://x.test/page"));
        await fetcher.Requested.Task.WaitAsync(TimeSpan.FromSeconds(30));
        fetcher.Release.TrySetResult();
        await navigation;
        Check((string?)view.Evaluate("window.__log.join(',')") == "slow,inline",
            "321: delayed blocking external preserves parser order");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: settled external still presents one prefix");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: delayed external publishes its final page");
        Check(Convert.ToDouble(view.Evaluate("document.querySelectorAll('div').length")) > 3000,
            "321: delayed external keeps the full final tree");
    }

    static async Task ExternalCancelled321()
    {
        // Cancelling mid-fetch aborts the generation: nothing
        // publishes, the session and mirror are disposed, and no
        // lifecycle fires on the dead context.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<div>top</div><script src='https://x.test/never.js'></script>" + filler;
        var fetcher = new DelayedScriptFetcher(pageHtml, "window.__never = 1;");
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        var beforeSessions = LexborStreamingParser.LiveSessions();
        var beforeDocuments = LexborStreamingParser.LiveDocuments();
        using var cancel = new CancellationTokenSource();
        var navigation = view.NavigateAsync(new Uri("https://x.test/page"), cancel.Token);
        await fetcher.Requested.Task.WaitAsync(TimeSpan.FromSeconds(30));
        cancel.Cancel();
        bool threw = false;
        try { await navigation; }
        catch (OperationCanceledException) { threw = true; }
        Check(threw, "321: cancelled import aborts the navigation");
        Check(LexborStreamingParser.LiveSessions() == beforeSessions && LexborStreamingParser.LiveDocuments() == beforeDocuments,
            "321: cancelled import disposes its session and mirror");
        Check(!view.HasProvisionalLayout && view.Layout is null, "321: cancelled import publishes nothing");
    }

    sealed class CheckedPageFetcher : PageFetcher
    {
        readonly string pageHtml;
        readonly Dictionary<string, string> scripts;
        public CheckedPageFetcher(string pageHtml, Dictionary<string, string> scripts) { this.pageHtml = pageHtml; this.scripts = scripts; }
        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (scripts.TryGetValue(uri.AbsolutePath, out var js))
                return Task.FromResult(new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(js)));
            return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(pageHtml)));
        }
        // Script and checked transports ride the same canned web:
        // without this, script fetches fall through to the real
        // HTTP loop and the fixture hangs (ExternalDelayed321's
        // 30-second wait caught exactly that).
        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
        public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }

    static async Task AsyncDeferOrder321()
    {
        // Async runs when ready (here: at the next checkpoint, still
        // loading); defer and modules wait for EOF and run in order
        // before DOMContentLoaded.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<script>window.__log = ['b1:' + document.readyState];</script>"
            + "<script async src='https://x.test/a.js'></script>"
            + "<script defer src='https://x.test/d.js'></script>"
            + "<script>window.__log.push('b2:' + document.readyState);"
            + "document.addEventListener('DOMContentLoaded', () => window.__log.push('dcl:' + document.readyState));</script>"
            + filler;
        var fetcher = new CheckedPageFetcher(pageHtml, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/a.js"] = "window.__log.push('a1:' + document.readyState);",
            ["/d.js"] = "window.__log.push('d1:' + document.readyState);",
        });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        await view.NavigateAsync(new Uri("https://x.test/page"));
        Check((string?)view.Evaluate("window.__log.join(',')") == "b1:loading,a1:loading,b2:loading,d1:interactive,dcl:interactive",
            "321: async/defer run in contract order around the blocking pass");
        Check(view.Evaluate("document.readyState") as string == "complete",
            "321: deferred pass completes the lifecycle");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: async/defer ordering publishes its final page");
    }

    static async Task ScriptError321()
    {
        // A throwing script records a diagnostic and the pipeline
        // continues: later scripts run, the page publishes, and the
        // lifecycle still fires.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<script>document.addEventListener('DOMContentLoaded', () => window.__dcl = 1);</script>"
            + "<script>throw new Error('kablam');</script>"
            + "<script>window.__afterError = 1;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.ScriptDiagnostics.Any(d => d.Contains("kablam")),
            "321: throwing boundary script records its diagnostic");
        Check(Convert.ToDouble(view.Evaluate("window.__afterError")) == 1,
            "321: pipeline continues after a throwing script");
        Check(Convert.ToDouble(view.Evaluate("window.__dcl")) == 1,
            "321: lifecycle still fires after a throwing script");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: throwing script still publishes its final page");
    }

    static async Task Lifecycle321()
    {
        // The lifecycle fires once, in order, after the deferred
        // phase: interactive before DOMContentLoaded, complete
        // before window load. The boundary script observes loading.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<script>window.__lc = [document.readyState];"
            + "document.addEventListener('DOMContentLoaded', () => window.__lc.push('dcl:' + document.readyState));"
            + "window.addEventListener('load', () => window.__lc.push('load:' + document.readyState));</script>"
            + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check((string?)view.Evaluate("window.__lc.join(',')") == "loading,dcl:interactive,load:complete",
            "321: lifecycle fires once in contract order");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: lifecycle ordering publishes its final page");
    }

    static async Task FirstPaintTiming321()
    {
        // Timestamps: the settled prefix paints before EOF, and the
        // import end follows it.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<style>body{margin:0}</style><script>globalThis.step4ran = 1;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: timed import presents one prefix");
        Check(view.LastStreamingFirstPresentationMsForChecks >= 0
            && view.LastStreamingFirstPresentationMsForChecks <= view.LastStreamingImportEndMsForChecks,
            "321: first presentation precedes import end");
        Check(Convert.ToDouble(view.Evaluate("globalThis.step4ran")) == 1,
            "321: timed import executes its boundary script");
    }

    static async Task AsyncFallback321()
    {
        // Queued async never settles the frontier: full-import
        // fallback (no prefix), exactly like an unsettled sheet.
        // The async script still runs and the page publishes.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<style>body{margin:0}</style><div>top</div>"
            + "<script async src='https://x.test/a.js'></script>" + filler;
        var fetcher = new CheckedPageFetcher(pageHtml, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/a.js"] = "window.__asyncRan = 1;",
        });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        await view.NavigateAsync(new Uri("https://x.test/page"));
        Check(view.LastStreamingPresentationsForChecks.Count == 0, "321: queued async falls back to no prefix");
        Check(Convert.ToDouble(view.Evaluate("window.__asyncRan")) == 1,
            "321: queued async still executes");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: queued async publishes its final page");
    }
}
