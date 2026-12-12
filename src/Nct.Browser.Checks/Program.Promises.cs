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

/// <summary>Section 94's fetcher: serves the microtask fixtures from
/// tools/fixtures/microtask (located by walking up from the test
/// binary and the working directory) so the Checks pin the same files
/// the investigation used.</summary>
sealed class MicrotaskFixtureFetcher : PageFetcher
{
    private static string FixtureText(string name)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "tools", "fixtures", "microtask", name);
                if (File.Exists(candidate)) return File.ReadAllText(candidate);
            }
        }
        throw new FileNotFoundException("microtask fixture not found: " + name);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(uri.AbsolutePath switch
        {
            "/a" => FixtureText("reduction.html"),
            "/b" => FixtureText("fixture-b.html"),
            "/c" => FixtureText("fixture-c.html"),
            "/pred" => FixtureText("pred.html"),
            _ => throw new HttpRequestException("no mt94 fixture for " + uri.AbsolutePath),
        })));
}

/// <summary>Section 96's fetcher: a text endpoint, a JSON endpoint
/// and a failing endpoint for the fetch/Response host-promise
/// battery.</summary>
sealed class HostPromiseFetcher96 : PageFetcher
{
    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return uri.AbsolutePath switch
        {
            "/json" => Task.FromResult(new FetchedPage(uri, 200, "application/json", "utf-8", Encoding.UTF8.GetBytes("{\"a\":96}"))),
            "/boom" => throw new HttpRequestException("boom96"),
            _ => Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("hello fetch"))),
        };
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body><h1>c96</h1></body></html>")));
}

internal partial class Program
{

    // 94: native microtask enqueue (Workstream A) — queueMicrotask and
    internal static async Task Section094()
    {
// 94: native microtask enqueue (Workstream A) — queueMicrotask and
// MutationObserver delivery ride the VM's own microtask queue through
// the shim's dispatcher tasks (NCTJSCEnqueueMicrotask), so no
// page-replaceable Promise — global or prototype — is consulted.
// Covers the advisor's acceptance tracker for A: fixtures A, B and
// the combined control; FIFO against native promise jobs; nesting;
// enqueue from inside a reaction; the checkpoint boundary at nested
// host calls (A4); strict this/arguments (A1); synchronous TypeError
// for non-callables; exception forwarding with the original value
// (A3); GC pressure while queued; disposal and cross-engine
// isolation (A2). The termination-exception item is structural: NCT
// installs no script watchdog, and the dispatcher follows
// runMicrotask's clearExceptionExceptTermination pattern, so a
// termination exception still stops the checkpoint. The Discard
// branch of the liveness flag is defense-in-depth: on the serialized
// engine thread every drain precedes any Dispose, so no Checks case
// can leave a job queued across a disposal; the flag covers the
// BindDocument-replacement path, and the disposal cases below pin
// the observable safety properties.
// Requires the shimmed JavaScriptCore (NCTJSCEnqueueMicrotask): the
// fixtures pin native-dispatcher ordering, which the stock engine
// cannot produce. Skipped (not failed) where the export is absent,
// like the module-shim gates.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && DomBindings.NativeMicrotaskAvailable)
{
    // Fixture pages through the full view pipeline.
    var mt94Fetcher = new MicrotaskFixtureFetcher();
    async Task<string> Mt94Log(string path)
    {
        using var v = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt94Fetcher), mt94Fetcher, pageCapabilities: networkGrant);
        await v.NavigateAsync(new Uri("https://mt94.test" + path));
        v.PumpScriptTasks();
        return v.Evaluate("(window.__log || []).join(',')") as string ?? "";
    }
    async Task<string> Mt94Errs(string path)
    {
        using var v = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt94Fetcher), mt94Fetcher, pageCapabilities: networkGrant);
        await v.NavigateAsync(new Uri("https://mt94.test" + path));
        v.PumpScriptTasks();
        return v.Evaluate("(window.__errs || []).join(',')") as string ?? "";
    }

    var mt94LogA = await Mt94Log("/a");
    Check(mt94LogA == "sync1-done,native-pre-ctor:a1,native-pre-then:a2,native-after-throw,replaced,sync3-done,mp-reaction:b1,native-post-ctor:a3,native-post-then:a4,qm-ran,qm-after-throw,mo-ran,async-ran,mp-caught:mp-boom",
        "94: fixture A (global Promise replacement) delivers the full Chrome reference log (saw: " + mt94LogA + ")");
    Check(await Mt94Errs("/a") == "", "94: fixture A records no synchronous errors");

    var mt94LogB = await Mt94Log("/b");
    Check(mt94LogB == "sync1-done,native-pre-ctor,native-pre-then,patched,sync3-done,direct-then:c2,qm:c3,qm-after-throw:c4,mo:c5,async-inside:c6,patched-then:c1,patched-caught:c7:then-boom,patched-chain:c8:5,async-result:c6",
        "94: fixture B (prototype then patch only) delivers the full Chrome reference log (saw: " + mt94LogB + ")");
    Check(await Mt94Errs("/b") == "", "94: fixture B records no synchronous errors");

    var mt94LogC = await Mt94Log("/c");
    var mt94CEntries = mt94LogC.Split(',', StringSplitOptions.RemoveEmptyEntries);
    foreach (var expected in new[] { "native-pre-ctor", "native-pre-then", "patched-then:c1", "direct-then:c2", "qm:c3", "qm-after-throw:c4", "mo:c5", "replaced:c6", "async-inside:c7", "async-result:c7", "replaced-chain:c8:9", "replaced-caught:c8:rp-boom" })
        Check(mt94CEntries.Count(e => e == expected) == 1, "94: combined fixture delivers channel " + expected + " exactly once (saw: " + mt94LogC + ")");
    Check(mt94CEntries.Length >= 3 && mt94CEntries[0] == "sync1-done"
        && Array.IndexOf(mt94CEntries, "both-installed") > 0
        && Array.IndexOf(mt94CEntries, "both-installed") < Array.IndexOf(mt94CEntries, "sync3-done"),
        "94: combined fixture keeps its sync markers in order (saw: " + mt94LogC + ")");
    Check(Array.IndexOf(mt94CEntries, "qm:c3") < Array.IndexOf(mt94CEntries, "qm-after-throw:c4"),
        "94: combined fixture keeps queueMicrotask FIFO (throwing callback before its successor)");
    Check(mt94LogC == "sync1-done,native-pre-ctor,native-pre-then,both-installed,sync3-done,direct-then:c2,qm:c3,qm-after-throw:c4,mo:c5,replaced:c6,async-inside:c7,patched-then:c1,async-result:c7,replaced-chain:c8:9,replaced-caught:c8:rp-boom",
        "94: combined fixture delivers the exact pinned order (Chrome reference trace obtained 2026-12-03: identical, entry for entry)");
    Check(await Mt94Errs("/c") == "", "94: combined fixture records no synchronous errors");

    // MutationObserver batching through the view: two mutations, one
    // delivery carrying both records.
    var mt94MoFetcher = new ApiFetcher();
    var mt94MoView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt94MoFetcher), mt94MoFetcher, pageCapabilities: networkGrant);
    await mt94MoView.NavigateAsync(new Uri("https://api.test/"));
    mt94MoView.Evaluate("window.__mo94 = []; new MutationObserver(function (recs) { window.__mo94.push(recs.length); }).observe(document.body, { childList: true }); document.body.appendChild(document.createElement('i')); document.body.appendChild(document.createElement('b'));");
    Check((mt94MoView.Evaluate("window.__mo94.join(',')") as string ?? "") == "2", "94: MutationObserver delivery batches two mutations into one callback with two records");
    mt94MoView.Dispose();

    // Engine-level semantics.
    var mt94Engine = new JavaScriptCoreEngine();
    var mt94Doc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt94"), null).Document;
    mt94Engine.BindDocument(mt94Doc);
    string Mt94Ev(string script) => mt94Engine.Evaluate(script) as string ?? "";
    Check(JavaScriptCoreEngine.UncaughtReportingAvailable, "94: the shim's uncaught-exception registration is available");
    Check(Mt94Ev("typeof queueMicrotask") == "function", "94: queueMicrotask is installed as a function");

    // A1: strict receiver and argument count.
    mt94Engine.Evaluate("globalThis.__qmThis = 'unset'; globalThis.__qmArgc = -1; queueMicrotask(function () { 'use strict'; globalThis.__qmThis = this === undefined ? 'undefined' : 'other'; globalThis.__qmArgc = arguments.length; });");
    Check(Mt94Ev("__qmThis") == "undefined" && (double?)mt94Engine.Evaluate("__qmArgc") == 0, "94: the callback runs with this === undefined and zero arguments (A1)");

    // FIFO against native promise jobs, nesting, reaction enqueue.
    mt94Engine.Evaluate("globalThis.__fifo = []; Promise.resolve().then(() => __fifo.push('p1')); queueMicrotask(() => __fifo.push('q1')); Promise.resolve().then(() => __fifo.push('p2')); queueMicrotask(() => __fifo.push('q2'));");
    Check(Mt94Ev("__fifo.join(',')") == "p1,q1,p2,q2", "94: queueMicrotask interleaves with native promise jobs in FIFO order");
    mt94Engine.Evaluate("globalThis.__nest = []; queueMicrotask(() => { __nest.push('q1'); queueMicrotask(() => __nest.push('q1-inner')); }); queueMicrotask(() => __nest.push('q2'));");
    Check(Mt94Ev("__nest.join(',')") == "q1,q2,q1-inner", "94: a nested queueMicrotask runs after already-queued jobs");
    mt94Engine.Evaluate("globalThis.__rx = []; Promise.resolve().then(() => { __rx.push('r1'); queueMicrotask(() => __rx.push('qm-in-r')); }); Promise.resolve().then(() => __rx.push('r2'));");
    Check(Mt94Ev("__rx.join(',')") == "r1,r2,qm-in-r", "94: queueMicrotask from inside a promise reaction queues behind pending reactions");

    // Non-callable arguments throw a synchronous TypeError.
    foreach (var bad in new[] { "queueMicrotask(42)", "queueMicrotask()", "queueMicrotask('x')" })
    {
        var mt94Threw = false;
        try { mt94Engine.Evaluate(bad); }
        catch (JavaScriptException ex) { mt94Threw = ex.Message.Contains("TypeError"); }
        Check(mt94Threw, "94: " + bad + " throws a synchronous TypeError");
    }

    // A3: exception forwarding — original value, successor runs,
    // exactly one report, no spurious rejection reporting.
    var mt94ErrBefore = mt94Engine.DispatchErrors.Count;
    mt94Engine.Evaluate("queueMicrotask(() => { throw new Error('qm-boom-94'); }); queueMicrotask(() => { globalThis.__afterThrow = 'ran'; });");
    Check(Mt94Ev("__afterThrow") == "ran", "94: the successor microtask executes after a throwing callback");
    Check(mt94Engine.DispatchErrors.Count == mt94ErrBefore + 1 && mt94Engine.DispatchErrors[mt94ErrBefore].Contains("qm-boom-94"),
        "94: a throwing callback reports its original Error exactly once (saw: " + string.Join(" | ", mt94Engine.DispatchErrors.Skip(mt94ErrBefore)) + ")");
    mt94ErrBefore = mt94Engine.DispatchErrors.Count;
    mt94Engine.Evaluate("queueMicrotask(() => { throw 'plain-string-94'; });");
    Check(mt94Engine.DispatchErrors.Count == mt94ErrBefore + 1 && mt94Engine.DispatchErrors[mt94ErrBefore] == "plain-string-94",
        "94: a thrown non-Error string is forwarded as the original value");
    mt94ErrBefore = mt94Engine.DispatchErrors.Count;
    mt94Engine.Evaluate("queueMicrotask(() => { throw 42; });");
    Check(mt94Engine.DispatchErrors.Count == mt94ErrBefore + 1 && mt94Engine.DispatchErrors[mt94ErrBefore] == "42",
        "94: a thrown number is forwarded as the original value");
    mt94ErrBefore = mt94Engine.DispatchErrors.Count;
    mt94Engine.Evaluate("Promise.reject(new Error('unhandled-94')); Promise.resolve().then(() => { throw new Error('reaction-boom-94'); });");
    Check(mt94Engine.DispatchErrors.Count == mt94ErrBefore,
        "94: promise rejections (unhandled or from a throwing reaction) are NOT reported as uncaught exceptions — rejection reporting is Workstream B, and A adds no spurious report");

    // A4: the checkpoint boundary — a microtask enqueued inside a
    // nested host call (window.dispatchEvent delivering to a
    // listener) must not run before the enclosing script finishes.
    mt94Engine.Evaluate("globalThis.__a4 = []; window.addEventListener('nct-a4', function () { __a4.push('listener'); queueMicrotask(function () { __a4.push('qm'); }); __a4.push('listener-after'); }); window.dispatchEvent(new Event('nct-a4')); __a4.push('after-dispatch');");
    Check(Mt94Ev("__a4.join(',')") == "listener,listener-after,after-dispatch,qm",
        "94: no premature microtask execution inside a nested host call (A4) (saw: " + Mt94Ev("__a4.join(',')") + ")");
    // A4 second half: a host-to-JS callback (a timer) that itself
    // calls queueMicrotask — the microtask drains before the next task.
    mt94Engine.Evaluate("globalThis.__tc = []; setTimeout(function () { __tc.push('timer'); queueMicrotask(function () { __tc.push('qm-from-timer'); }); }, 0); setTimeout(function () { __tc.push('timer2'); }, 0);");
    for (var i = 0; i < 200 && Mt94Ev("__tc.join(',')") != "timer,qm-from-timer,timer2"; i++) { mt94Engine.RunTasks(10); await Task.Delay(5); }
    Check(Mt94Ev("__tc.join(',')") == "timer,qm-from-timer,timer2",
        "94: a timer callback's queueMicrotask drains before the next task (A4) (saw: " + Mt94Ev("__tc.join(',')") + ")");

    // GC pressure while queued: a callback referenced only by the
    // queue must survive churn that forces collections mid-checkpoint.
    mt94Engine.Evaluate("globalThis.__gc = []; (function () { var f = function () { __gc.push('lonely'); }; queueMicrotask(f); })(); for (var i = 0; i < 40; i++) queueMicrotask(function () { var junk = []; for (var j = 0; j < 20000; j++) junk.push({ a: j, s: 'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx' }); __gc.push('churn'); }); queueMicrotask(function () { __gc.push('tail'); });");
    Check(Mt94Ev("__gc[0] + ',' + __gc[__gc.length - 1] + ',' + __gc.length") == "lonely,tail,42",
        "94: queued callbacks survive GC pressure mid-checkpoint (queue rooting)");

    // A2: cross-engine isolation and disposal safety.
    var mt94Iso = new JavaScriptCoreEngine();
    var mt94IsoDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt94-iso"), null).Document;
    mt94Iso.BindDocument(mt94IsoDoc);
    mt94Engine.Evaluate("globalThis.__iso = []; queueMicrotask(() => __iso.push('e1'));");
    mt94Iso.Evaluate("globalThis.__iso = []; queueMicrotask(() => __iso.push('e2'));");
    Check(Mt94Ev("__iso.join(',')") == "e1" && (mt94Iso.Evaluate("__iso.join(',')") as string) == "e2",
        "94: two engines' microtask queues are isolated");
    mt94Engine.Dispose();
    Check(mt94Engine.RunTasks() == 0, "94: a disposed engine pumps nothing");
    mt94Iso.Evaluate("queueMicrotask(() => { globalThis.__iso.push('e2-after'); });");
    Check((mt94Iso.Evaluate("__iso.join(',')") as string) == "e2,e2-after",
        "94: disposing one engine leaves the other's queue working (shared-state isolation)");
    mt94Iso.Dispose();

    // Navigation replacement at view level: the old page's queued
    // callbacks belong to its own (now disposed) context; the new
    // page starts clean.
    var mt94NavFetcher = new ApiFetcher();
    var mt94NavView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt94NavFetcher), mt94NavFetcher, pageCapabilities: networkGrant);
    await mt94NavView.NavigateAsync(new Uri("https://api.test/"));
    mt94NavView.Evaluate("window.__navMark = []; queueMicrotask(() => window.__navMark.push('a-qm'));");
    Check((mt94NavView.Evaluate("window.__navMark.join(',')") as string ?? "") == "a-qm", "94: a page's own microtask runs in its own page");
    await mt94NavView.NavigateAsync(new Uri("https://api.test/"));
    Check((mt94NavView.Evaluate("typeof window.__navMark") as string ?? "") == "undefined", "94: after navigation the successor page has none of the old page's microtask state");
    mt94NavView.Dispose();
    Console.WriteLine("Browser native-microtask (Workstream A) checks passed");
}
else Console.WriteLine("94: skipped (no Lexbor/JSC/shimmed-JSC)");
    }

    // 95: promise rejection reporting (Workstream B) — PromiseRejectionEvent,
    internal static async Task Section095()
    {
// 95: promise rejection reporting (Workstream B) — PromiseRejectionEvent,
// unhandledrejection and rejectionhandled with the advisor's amended
// design: the VM's realm callback (installed through the shim) does NOT
// dispatch inside the microtask checkpoint; it posts a notification
// task to the page scheduler, which rechecks handled state natively
// (NCTJSCPromiseIsHandled — page-visible Promise methods are never
// consulted) before dispatching. Already-reported promises are
// tracked weakly (no JSValueProtect), so a reported
// promise the page drops can still be collected; identity is a
// bare-pointer candidate filter backed by an authoritative intrinsic
// WeakSet (B corrections — a recycled address cannot match). A later
// Handle for one schedules rejectionhandled as a subsequent task with
// the tracker's own live promise/reason — except a handle attached
// synchronously DURING the unhandledrejection dispatch, which under
// the current HTML algorithm never registers the promise as
// outstanding and produces no rejectionhandled (B corrections,
// reversing the original pin). preventDefault suppresses the
// default report without marking the promise handled. NCT's error
// reporting has no cross-origin muting path (every realm here is a
// page's own; script errors are reported through DispatchErrors
// unmuted), so the muted-restrictions item has no separate surface
// to preserve — notifications route through the same DispatchErrors
// sink as every other page error.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // PAGE-PIPELINE case first, on purpose (B corrections): this case
    // drives rejectionhandled through BrowserPageView — the real
    // navigation/script/pump path — and it must run BEFORE anything
    // in this process evaluates JavaScriptCoreEngine's
    // RejectionReportingAvailable property. That property's Lazy is
    // what registers the shim's process-global tracker callback;
    // evaluating it here (as the bare-engine battery below used to do
    // first) primes the registration and makes the pipeline case
    // unable to detect that the engine itself never registered it —
    // the exact defect this case now pins (real pages saw
    // unhandledrejection but never rejectionhandled, because the
    // Handle forward was never registered in a page process).
    {
        using var mt95View = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
        await mt95View.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "script:window.__pipe95 = []; window.addEventListener('unhandledrejection', function (e) { __pipe95.push('unhandled:' + e.reason.message); }); window.addEventListener('rejectionhandled', function (e) { __pipe95.push('handled:' + e.reason.message); }); window.__p95pipe = Promise.reject(new Error('pipe95')); setTimeout(function () { window.__p95pipe.catch(function () {}); __pipe95.push('attached'); }, 300);"));
        await mt95View.RunScriptsAsync();
        for (var i = 0; i < 60 && !((string?)mt95View.Evaluate("__pipe95.join(',')") ?? "").Split(',').Contains("handled:pipe95"); i++)
        {
            mt95View.PumpScriptTasks();
            await Task.Delay(50);
        }
        Check(((string?)mt95View.Evaluate("__pipe95.join(',')") ?? "") == "unhandled:pipe95,attached,handled:pipe95",
            "95: the full page pipeline delivers rejectionhandled after a timer-callback attach (saw: " + ((string?)mt95View.Evaluate("__pipe95.join(',')") ?? "") + ")");
    }

    var mt95Engine = new JavaScriptCoreEngine();
    var mt95Doc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt95"), null).Document;
    mt95Engine.BindDocument(mt95Doc);
    string Mt95Ev(string script) => mt95Engine.Evaluate(script) as string ?? "";
    void Mt95Pump() { for (var i = 0; i < 60; i++) if (mt95Engine.RunTasks(50) == 0) break; }

    Check(JavaScriptCoreEngine.RejectionReportingAvailable, "95: the shim's promise-rejection registration is available");
    Check(Mt95Ev("typeof PromiseRejectionEvent") == "function", "95: PromiseRejectionEvent is installed as a constructor function");
    Check(Mt95Ev("typeof window.onunhandledrejection") == "object" && (mt95Engine.Evaluate("window.onunhandledrejection === null") as bool? ?? false),
        "95: window.onunhandledrejection exists and starts null");

    // Event interface: constructor, Event inheritance, init dict.
    mt95Engine.Evaluate("window.__r95 = { tag: 'R95' }; window.__p95ctor = Promise.resolve(1); window.__ev95 = new PromiseRejectionEvent('unhandledrejection', { promise: window.__p95ctor, reason: window.__r95 });");
    Check(Mt95Ev("__ev95.type") == "unhandledrejection", "95: a constructed event carries its type");
    Check((mt95Engine.Evaluate("__ev95.promise === __p95ctor && __ev95.reason === __r95") as bool? ?? false),
        "95: a constructed event preserves the exact promise and reason identity");
    Check((mt95Engine.Evaluate("__ev95 instanceof PromiseRejectionEvent && __ev95 instanceof Event") as bool? ?? false),
        "95: PromiseRejectionEvent instances are Events (prototype chain + instanceof)");
    Check((mt95Engine.Evaluate("__ev95.bubbles === false && __ev95.cancelable === false") as bool? ?? false),
        "95: a constructed event defaults bubbles/cancelable from the init dict");
    mt95Engine.Evaluate("window.__ev95b = new PromiseRejectionEvent('x', { promise: window.__r95, reason: undefined, bubbles: true, cancelable: true });");
    Check((mt95Engine.Evaluate("__ev95b.bubbles === true && __ev95b.cancelable === true && __ev95b.promise === __r95") as bool? ?? false),
        "95: the promise member accepts any object — a non-Promise object is accepted and preserved by identity");
    mt95Engine.Evaluate("window.__ev95c = new PromiseRejectionEvent('x', { promise: function () {}, reason: 1 });");
    Check((mt95Engine.Evaluate("typeof __ev95c.promise === 'function'") as bool? ?? false),
        "95: the promise member accepts a callable object");
    foreach (var bad95 in new[] { "new PromiseRejectionEvent('x')", "new PromiseRejectionEvent('x', {})", "new PromiseRejectionEvent('x', { promise: Promise.resolve() })", "new PromiseRejectionEvent('x', { reason: 1 })", "new PromiseRejectionEvent('x', { promise: 0, reason: 1 })", "new PromiseRejectionEvent('x', { promise: 'p', reason: 1 })", "new PromiseRejectionEvent('x', { promise: true, reason: 1 })", "new PromiseRejectionEvent('x', { promise: null, reason: 1 })", "new PromiseRejectionEvent('x', { promise: undefined, reason: 1 })" })
    {
        var mt95Threw = false;
        try { mt95Engine.Evaluate(bad95); }
        catch (JavaScriptException ex) { mt95Threw = ex.Message.Contains("TypeError"); }
        Check(mt95Threw, "95: " + bad95 + " throws a TypeError (required init members)");
    }

    // Global recording listeners for the timing/tracking battery.
    mt95Engine.Evaluate("window.__all95 = []; window.__rh95 = []; window.addEventListener('unhandledrejection', function (e) { __all95.push(e.reason && e.reason.message ? e.reason.message : String(e.reason)); }); window.addEventListener('rejectionhandled', function (e) { __rh95.push(e.reason && e.reason.message ? e.reason.message : String(e.reason)); });");
    string Mt95All() => Mt95Ev("__all95.join(',')");
    string Mt95Rh() => Mt95Ev("__rh95.join(',')");
    int Mt95Count(string hay, string needle) => hay.Split(',', StringSplitOptions.RemoveEmptyEntries).Count(e => e == needle);

    // Unhandled dispatches exactly once, from the scheduler task —
    // never inside the checkpoint that settled the rejection.
    var mt95ErrBefore = mt95Engine.DispatchErrors.Count;
    mt95Engine.Evaluate("window.__p95 = Promise.reject(new Error('boom95')); window.__got95 = null; window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'boom95') window.__got95 = e; });");
    Check(Mt95Count(Mt95All(), "boom95") == 0, "95: no unhandledrejection fires before the notification task runs (not inside the checkpoint)");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "boom95") == 1, "95: an unhandled rejection dispatches unhandledrejection exactly once (saw: " + Mt95All() + ")");
    Check((mt95Engine.Evaluate("__got95 !== null && __got95.promise === __p95 && __got95.reason.message === 'boom95' && __got95.type === 'unhandledrejection' && __got95.cancelable === true") as bool? ?? false),
        "95: the dispatched event carries the original promise and reason identity");
    Check(mt95Engine.DispatchErrors.Count == mt95ErrBefore + 1 && mt95Engine.DispatchErrors[mt95ErrBefore].Contains("boom95"),
        "95: an unprevented event produces exactly one default report");
    Mt95Pump();
    mt95Engine.Evaluate("void 0;");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "boom95") == 1, "95: further checkpoints and pumps do not re-dispatch the same rejection");

    // preventDefault suppresses the default report only.
    mt95Engine.Evaluate("window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'pd95') e.preventDefault(); });");
    mt95ErrBefore = mt95Engine.DispatchErrors.Count;
    mt95Engine.Evaluate("Promise.reject(new Error('pd95'));");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "pd95") == 1 && mt95Engine.DispatchErrors.Count == mt95ErrBefore,
        "95: preventDefault suppresses the default report while the event still dispatches");

    // Synchronous handling and same-checkpoint handling stay silent.
    mt95Engine.Evaluate("Promise.reject(new Error('sync95')).catch(function () {}); var __scp95 = Promise.reject(new Error('cp95')); Promise.resolve().then(function () { __scp95.catch(function () {}); });");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "sync95") == 0 && Mt95Count(Mt95All(), "cp95") == 0,
        "95: handling synchronously or within the same checkpoint suppresses the event entirely");

    // Handling between the checkpoint and the notification task
    // suppresses: the task rechecks handled state natively.
    mt95Engine.Evaluate("window.__bt95 = Promise.reject(new Error('bt95'));");
    mt95Engine.Evaluate("__bt95.catch(function () {});");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "bt95") == 0, "95: handling before the notification task runs suppresses the event (task-time native recheck)");

    // Late handling of a reported promise schedules rejectionhandled.
    mt95Engine.Evaluate("window.__lh95 = Promise.reject(new Error('lh95')); window.__lhEv95 = null; window.addEventListener('rejectionhandled', function (e) { if (e.reason && e.reason.message === 'lh95') window.__lhEv95 = e; });");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "lh95") == 1 && Mt95Count(Mt95Rh(), "lh95") == 0, "95: the reported rejection has no rejectionhandled before it is handled");
    mt95Engine.Evaluate("__lh95.catch(function () {});");
    Check(Mt95Count(Mt95Rh(), "lh95") == 0, "95: rejectionhandled is a subsequent task, not synchronous at the attach");
    Mt95Pump();
    Check(Mt95Count(Mt95Rh(), "lh95") == 1 && (mt95Engine.Evaluate("__lhEv95 !== null && __lhEv95.promise === __lh95 && __lhEv95.reason.message === 'lh95'") as bool? ?? false),
        "95: late handling dispatches rejectionhandled once, with the same promise and reason identity");

    // Handling DURING the unhandledrejection dispatch produces NO
    // rejectionhandled: under the current HTML algorithm the promise
    // is never inserted into the outstanding list in that case
    // (advisor timing correction, reversing the original B pin; of
    // the four attach timings — before the checkpoint, before the
    // notification task, during dispatch, after outstanding
    // registration — only the last produces rejectionhandled).
    mt95Engine.Evaluate("window.__hd95 = Promise.reject(new Error('hd95')); window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'hd95') window.__hd95.catch(function () {}); });");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "hd95") == 1 && Mt95Count(Mt95Rh(), "hd95") == 0,
        "95: handling during the unhandledrejection dispatch produces no rejectionhandled (saw all: " + Mt95All() + ", rh: " + Mt95Rh() + ")");
    Mt95Pump();
    Check(Mt95Count(Mt95Rh(), "hd95") == 0,
        "95: the during-dispatch handling stays silent on later pumps too (never registered outstanding)");

    // Multiple handlers (two listeners + the handler property) each
    // see the event exactly once; the property reads back and clears.
    mt95Engine.Evaluate("window.__mh95 = [0, 0, 0]; window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'mh95') __mh95[0]++; }); window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'mh95') __mh95[1]++; }); window.onunhandledrejection = function (e) { if (e.reason && e.reason.message === 'mh95') __mh95[2]++; };");
    Check((mt95Engine.Evaluate("typeof window.onunhandledrejection") as string ?? "") == "function", "95: the handler property reads back the assigned function");
    mt95Engine.Evaluate("Promise.reject(new Error('mh95'));");
    Mt95Pump();
    Check(Mt95Ev("__mh95.join(',')") == "1,1,1", "95: two listeners and the handler property each receive the event exactly once (saw: " + Mt95Ev("__mh95.join(',')") + ")");
    mt95Engine.Evaluate("window.onunhandledrejection = null;");
    Check((mt95Engine.Evaluate("window.onunhandledrejection === null") as bool? ?? false), "95: clearing the handler property restores null");

    // A rejection created inside a rejection listener is itself
    // reported, exactly once.
    mt95Engine.Evaluate("window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'first95') Promise.reject(new Error('second95')); }); Promise.reject(new Error('first95'));");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "first95") == 1 && Mt95Count(Mt95All(), "second95") == 1,
        "95: a rejection created inside a rejection listener is reported exactly once (saw: " + Mt95All() + ")");

    // Non-Error and object reasons keep their identity.
    mt95Engine.Evaluate("window.__obj95 = { code: 95 }; window.__objEv95 = null; window.addEventListener('unhandledrejection', function (e) { if (e.reason === window.__obj95) window.__objEv95 = e; }); Promise.reject('str95'); Promise.reject(window.__obj95);");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "str95") == 1, "95: a string reason is reported");
    Check((mt95Engine.Evaluate("__objEv95 !== null && __objEv95.reason === __obj95") as bool? ?? false),
        "95: an object reason is delivered by identity, unconverted");

    // Async-function and host-created promise rejections.
    mt95Engine.Evaluate("async function af95() { throw new Error('af95'); } af95();");
    mt95Engine.Evaluate("crypto.subtle.digest('bogus-alg-95', new Uint8Array(1));");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "af95") == 1, "95: an async function's rejection is reported (saw: " + Mt95All() + ")");
    Check(mt95Engine.DispatchErrors.Any(e => e.Contains("Unhandled promise rejection") && e.Contains("bogus-alg-95")),
        "95: a host-created promise's rejection (crypto.subtle.digest) is reported with its reason");

    // Module promises are ordinary realm promises: a module that
    // leaves a rejection unhandled is reported the same way.
    if (JavaScriptCoreEngine.ModulesAvailable)
    {
        mt95Engine.SetModuleSources(new Dictionary<string, string> { ["https://mt95.test/m.js"] = "Promise.reject(new Error('mod95'));" });
        await mt95Engine.EvaluateModuleEntryAsync("https://mt95.test/m.js", "https://mt95.test/");
        Mt95Pump();
        Check(Mt95Count(Mt95All(), "mod95") == 1, "95: a module-created unhandled rejection is reported (saw: " + Mt95All() + ")");
    }

    // Throwing listeners are recorded and stop nothing.
    mt95Engine.Evaluate("window.__th95 = 0; window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'th95') throw new Error('listener-boom-95'); }); window.addEventListener('unhandledrejection', function (e) { if (e.reason && e.reason.message === 'th95') window.__th95++; });");
    mt95ErrBefore = mt95Engine.DispatchErrors.Count;
    mt95Engine.Evaluate("Promise.reject(new Error('th95'));");
    Mt95Pump();
    Check((double?)mt95Engine.Evaluate("__th95") == 1, "95: a throwing listener does not stop the remaining listeners");
    Check(mt95Engine.DispatchErrors.Skip(mt95ErrBefore).Any(e => e.Contains("listener-boom-95")),
        "95: a throwing listener's exception is recorded as a page error");
    mt95Engine.Evaluate("Promise.reject(new Error('th95b')); queueMicrotask(function () { window.__thQm95 = 'ran'; });");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "th95b") == 1 && Mt95Ev("__thQm95") == "ran",
        "95: reporting continues after a throwing listener and the microtask queue is unharmed");

    // queueMicrotask exceptions stay ordinary exceptions (Workstream
    // A's path), never rejection reports.
    var mt95AllBefore = Mt95All();
    mt95ErrBefore = mt95Engine.DispatchErrors.Count;
    mt95Engine.Evaluate("queueMicrotask(function () { throw 'qm95'; });");
    Mt95Pump();
    Check(Mt95All() == mt95AllBefore && mt95Engine.DispatchErrors.Skip(mt95ErrBefore).Any(e => e == "qm95"),
        "95: a queueMicrotask exception is an ordinary uncaught exception, not an unhandledrejection");

    // GC pressure while a notification is pending: the temporarily
    // rooted promise/reason survive churn and still dispatch.
    mt95Engine.Evaluate("Promise.reject(new Error('gc95')); for (var i = 0; i < 30; i++) { var junk = []; for (var j = 0; j < 20000; j++) junk.push({ a: j, s: 'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx' }); }");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "gc95") == 1, "95: a pending notification survives GC pressure and dispatches exactly once");

    // Weak outstanding tracking: many reported promises are dropped
    // by the page; the engine neither retains them indefinitely (the
    // outstanding set holds no protected refs — structural) nor
    // breaks: a kept promise still gets rejectionhandled afterwards
    // and fresh rejections still report.
    mt95Engine.Evaluate("window.__bulk95 = 0; window.addEventListener('unhandledrejection', function (e) { if (e.reason && typeof e.reason.message === 'string' && e.reason.message.indexOf('bulk95-') === 0) window.__bulk95++; }); for (var i = 0; i < 200; i++) Promise.reject(new Error('bulk95-' + i));");
    Mt95Pump();
    Check((double?)mt95Engine.Evaluate("__bulk95") == 200, "95: 200 dropped-after-report promises each dispatch exactly once (saw: " + Mt95Ev("__bulk95") + ")");
    mt95Engine.Evaluate("for (var i = 0; i < 30; i++) { var junk = []; for (var j = 0; j < 20000; j++) junk.push({ a: j, s: 'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx' }); } window.__keep95 = Promise.reject(new Error('keep95'));");
    Mt95Pump();
    mt95Engine.Evaluate("__keep95.catch(function () {});");
    Mt95Pump();
    Check(Mt95Count(Mt95Rh(), "keep95") == 1, "95: after bulk reports and GC churn, a kept promise's late handling still dispatches rejectionhandled");

    // Identity isolation under address recycling (B corrections):
    // a reported promise is dropped and collected under churn; many
    // fresh promises are then created and handled BEFORE their own
    // notification (never reported). If any of them lands on the
    // dropped promise's recycled address, the bare-pointer candidate
    // filter alone would claim a match — the authoritative WeakSet
    // identity must suppress every spurious rejectionhandled. The
    // assertion is deterministic: no rejectionhandled may ever carry
    // the dropped promise's reason, whatever the allocator does.
    mt95Engine.Evaluate("window.__addr95 = Promise.reject(new Error('addr95'));");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "addr95") == 1, "95: the soon-to-be-dropped promise is reported first");
    mt95Engine.Evaluate("window.__addr95 = null; for (var r = 0; r < 40; r++) { var junk = []; for (var j = 0; j < 20000; j++) junk.push({ a: j, s: 'yyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyy' }); } for (var i = 0; i < 2000; i++) { Promise.reject(new Error('never-reported-95')).catch(function () {}); }");
    Mt95Pump();
    Check(Mt95Count(Mt95Rh(), "addr95") == 0 && Mt95Count(Mt95Rh(), "never-reported-95") == 0,
        "95: no spurious rejectionhandled from recycled addresses or never-reported promises (rh: " + Mt95Rh() + ")");

    // Cross-engine isolation: a rejection reports only in its realm.
    var mt95Iso = new JavaScriptCoreEngine();
    var mt95IsoDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt95-iso"), null).Document;
    mt95Iso.BindDocument(mt95IsoDoc);
    mt95Iso.Evaluate("window.__all95 = []; window.addEventListener('unhandledrejection', function (e) { __all95.push(String(e.reason && e.reason.message || e.reason)); });");
    mt95Engine.Evaluate("Promise.reject(new Error('iso95'));");
    Mt95Pump();
    for (var i = 0; i < 10; i++) mt95Iso.RunTasks(20);
    Check(Mt95Count(Mt95All(), "iso95") == 1 && (mt95Iso.Evaluate("__all95.join(',')") as string ?? "") == "",
        "95: a rejection reports in its own realm only (cross-engine isolation)");
    mt95Iso.Dispose();

    // Disposal with a pending notification: nothing fires afterwards
    // and a fresh engine is unaffected.
    var mt95Dead = new JavaScriptCoreEngine();
    var mt95DeadDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt95-dead"), null).Document;
    mt95Dead.BindDocument(mt95DeadDoc);
    mt95Dead.Evaluate("Promise.reject(new Error('dead95'));");
    mt95Dead.Dispose();
    Check(mt95Dead.RunTasks() == 0, "95: a disposed engine delivers no pending rejection notification");
    mt95Engine.Evaluate("Promise.reject(new Error('alive95'));");
    Mt95Pump();
    Check(Mt95Count(Mt95All(), "alive95") == 1, "95: disposing an engine with a pending notification leaves other engines working");
    mt95Engine.Dispose();

    // View level: the core-js detection predicate now passes, so a
    // page running core-js's own guard keeps the native Promise.
    var mt95PredFetcher = new MicrotaskFixtureFetcher();
    var mt95PredView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt95PredFetcher), mt95PredFetcher, pageCapabilities: networkGrant);
    await mt95PredView.NavigateAsync(new Uri("https://mt95.test/pred"));
    mt95PredView.PumpScriptTasks();
    string Mt95PEv(string script) => mt95PredView.Evaluate(script) as string ?? "";
    Check(Mt95PEv("typeof PromiseRejectionEvent") == "function", "95: pred page — PromiseRejectionEvent is present in a real page realm");
    mt95PredView.Evaluate("window.__np95 = Promise; if (typeof PromiseRejectionEvent === 'undefined') { window.Promise = function () {}; } window.__kept95 = Promise === window.__np95;");
    Check((mt95PredView.Evaluate("__kept95") as bool? ?? false),
        "95: the core-js forcing clause (replace Promise when PromiseRejectionEvent is missing) no longer fires — the native Promise is retained");
    mt95PredView.Dispose();

    // View level: rejection reporting across navigation — each page
    // reports its own rejections; the successor page starts clean
    // and fully working.
    var mt95NavFetcher = new ApiFetcher();
    var mt95NavView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mt95NavFetcher), mt95NavFetcher, pageCapabilities: networkGrant);
    await mt95NavView.NavigateAsync(new Uri("https://api.test/"));
    mt95NavView.Evaluate("window.__nv95 = []; window.addEventListener('unhandledrejection', function (e) { window.__nv95.push(String(e.reason && e.reason.message || e.reason)); }); Promise.reject(new Error('nav-a95'));");
    mt95NavView.PumpScriptTasks();
    // Regime-aware (Gate D completion, fix pass): in the claimed
    // regime the pump only signals and the owner delivers the
    // report asynchronously, so the outcome is awaited (bounded)
    // rather than asserted off one synchronous pump. The contract
    // is unchanged: the page reports its own rejection, exactly
    // "nav-a95", within the bound or the check fails.
    var nv95a = false;
    for (var i = 0; i < 300 && !nv95a; i++) { nv95a = ((mt95NavView.Evaluate("window.__nv95.join(',')") as string) ?? "") == "nav-a95"; if (!nv95a) await Task.Delay(10); }
    Check(nv95a, "95: a page reports its own unhandled rejection");
    await mt95NavView.NavigateAsync(new Uri("https://api.test/"));
    Check((mt95NavView.Evaluate("typeof PromiseRejectionEvent") as string ?? "") == "function", "95: the successor page has PromiseRejectionEvent installed");
    mt95NavView.Evaluate("window.__nv95 = []; window.addEventListener('unhandledrejection', function (e) { window.__nv95.push(String(e.reason && e.reason.message || e.reason)); }); Promise.reject(new Error('nav-b95'));");
    mt95NavView.PumpScriptTasks();
    // Same regime-aware correction as the nav-a95 site above.
    var nv95b = false;
    for (var i = 0; i < 300 && !nv95b; i++) { nv95b = ((mt95NavView.Evaluate("window.__nv95.join(',')") as string) ?? "") == "nav-b95"; if (!nv95b) await Task.Delay(10); }
    Check(nv95b, "95: the successor page reports its own rejections after navigation");
    mt95NavView.Dispose();
    Console.WriteLine("Browser promise-rejection (Workstream B) checks passed");
}
else Console.WriteLine("95: skipped (no Lexbor/JSC)");
    }

    // 96: intrinsic host promises (Workstream C) — every promise the
    internal static async Task Section096()
    {
// 96: intrinsic host promises (Workstream C) — every promise the
// host constructs (fetch, Response.json/text, crypto.subtle.digest,
// Blob.text/arrayBuffer via the ResolvedPromise helper) is a native
// deferred promise (JSObjectMakeDeferredPromise), the realm's
// intrinsic %Promise% by construction. No host path reads the
// current global Promise, its statics or its prototype, so page
// modifications cannot reach host promises. The battery sabotages
// the realm four ways — (1) global Promise replacement, (2) a
// replacement constructor that throws, (3) patched
// Promise.resolve/Promise.reject, (4) patched native
// Promise.prototype.then — and for EACH affected API verifies
// fulfillment and rejection still deliver, observed through the
// ORIGINAL prototype's then captured before the sabotage (so a page
// prototype change cannot be mistaken for a host failure), plus
// instanceof against the captured original constructor.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    string[] sabotage96 =
    [
        "window.Promise = function Replacement96() {};",
        "window.Promise = function Throwing96() { throw new Error('ctor-boom-96'); };",
        "Promise.resolve = function () { throw new Error('resolve-boom-96'); }; Promise.reject = function () { throw new Error('reject-boom-96'); };",
        "Promise.prototype.then = function () { throw new Error('then-boom-96'); };",
    ];
    string[] sabotageNames96 = ["global Promise replacement", "a throwing replacement constructor", "patched Promise.resolve/reject", "patched Promise.prototype.then"];
    const string capture96 = "window.__N96 = Promise; window.__then96 = Promise.prototype.then; window.__log96 = []; window.__cap96 = function (p, tag, fmt) { __log96.push(tag + ':native:' + (p instanceof __N96)); __then96.call(p, function (v) { __log96.push(tag + ':ok:' + fmt(v)); }, function (e) { __log96.push(tag + ':err:' + (e && e.name || String(e))); }); };";

    // Engine level: crypto.subtle.digest (fulfill + reject) and
    // Blob.text (the ResolvedPromise helper), under each sabotage.
    for (var s96 = 0; s96 < sabotage96.Length; s96++)
    {
        var mt96Engine = new JavaScriptCoreEngine();
        var mt96Doc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt96"), null).Document;
        mt96Engine.BindDocument(mt96Doc);
        string Mt96Ev(string script) => mt96Engine.Evaluate(script) as string ?? "";
        mt96Engine.Evaluate(capture96);
        mt96Engine.Evaluate(sabotage96[s96]);
        mt96Engine.Evaluate("__cap96(crypto.subtle.digest('SHA-256', new Uint8Array([97, 98, 99])), 'digest', function (v) { return v.byteLength; }); __cap96(crypto.subtle.digest('SHA-999', new Uint8Array(1)), 'digestbad', function (v) { return 'fulfilled'; }); __cap96(new Blob(['hello96']).text(), 'blob', function (v) { return v; });");
        for (var i = 0; i < 60; i++) if (mt96Engine.RunTasks(50) == 0) break;
        Check(Mt96Ev("__log96.join(',')") == "digest:native:true,digestbad:native:true,blob:native:true,digest:ok:32,digestbad:err:NotSupportedError,blob:ok:hello96",
            $"96: digest fulfillment, digest rejection and Blob.text deliver as native promises under {sabotageNames96[s96]} (saw: " + Mt96Ev("__log96.join(',')") + ")");
        mt96Engine.Dispose();
    }

    // View level: fetch (fulfill + reject), Response.text and
    // Response.json, under each sabotage.
    const string fetch96 = "window.__fetch96 = function () { var fp = fetch('https://c96.test/data'); __log96.push('fetch:native:' + (fp instanceof __N96)); __then96.call(fp, function (r) { __log96.push('fetch:ok:' + r.status); var tp = r.text(); __log96.push('text:native:' + (tp instanceof __N96)); __then96.call(tp, function (t) { __log96.push('text:ok:' + t); }, function (e) { __log96.push('text:err:' + (e && e.name)); }); }, function (e) { __log96.push('fetch:err:' + (e && e.name) + ':' + (e && e.message)); }); var fj = fetch('https://c96.test/json'); __log96.push('jsonfetch:native:' + (fj instanceof __N96)); __then96.call(fj, function (r) { var jp = r.json(); __log96.push('json:native:' + (jp instanceof __N96)); __then96.call(jp, function (j) { __log96.push('json:ok:' + j.a); }, function (e) { __log96.push('json:err:' + (e && e.name)); }); }, function (e) { __log96.push('jsonfetch:err:' + (e && e.name) + ':' + (e && e.message)); }); var fb = fetch('https://c96.test/boom'); __then96.call(fb, function () { __log96.push('boom:ok'); }, function (e) { __log96.push('boom:err:' + (e && e.name)); }); }; __fetch96();";
    var expected96 = new[] { "fetch:native:true", "fetch:ok:200", "text:native:true", "text:ok:hello fetch", "jsonfetch:native:true", "json:native:true", "json:ok:96", "boom:err:TypeError" };
    for (var s96 = 0; s96 < sabotage96.Length; s96++)
    {
        var fetcher96 = new HostPromiseFetcher96();
        var view96 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher96), fetcher96, pageCapabilities: networkGrant);
        await view96.NavigateAsync(new Uri("https://c96.test/"));
        await view96.RunScriptsAsync();
        view96.Evaluate(capture96);
        view96.Evaluate(sabotage96[s96]);
        view96.Evaluate(fetch96);
        for (var i = 0; i < 60 && ((view96.Evaluate("__log96.length") as double? ?? 0) < expected96.Length); i++)
        {
            view96.PumpScriptTasks();
            await Task.Delay(25);
        }
        var saw96 = ((view96.Evaluate("__log96.join(',')") as string) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        Check(saw96.OrderBy(x => x).SequenceEqual(expected96.OrderBy(x => x)),
            $"96: fetch, Response.text, Response.json and fetch rejection deliver as native promises under {sabotageNames96[s96]} (saw: " + string.Join(",", saw96) + ")");
        view96.Dispose();
    }

    // Integration extension (advisor ruling on the slice merge):
    // the fetch slice's NEW promise-returning entry points —
    // fetch(Request), a constructor-built Response's json(), and a
    // Request's text() (the BodyState helpers) — under the same four
    // sabotages. Their promises must be the realm's intrinsic native
    // promises too: the merged body helpers settle through
    // JSObjectMakeDeferredPromise, never the page's Promise statics.
    const string fetch97 = "window.__fetch97 = function () { var rp = fetch(new Request('https://c96.test/data')); __log96.push('reqfetch:native:' + (rp instanceof __N96)); __then96.call(rp, function (r) { __log96.push('reqfetch:ok:' + r.status); }, function (e) { __log96.push('reqfetch:err:' + (e && e.name)); }); var cp = new Response('{\"a\":96}').json(); __log96.push('ctorjson:native:' + (cp instanceof __N96)); __then96.call(cp, function (j) { __log96.push('ctorjson:ok:' + j.a); }, function (e) { __log96.push('ctorjson:err:' + (e && e.name)); }); var qp = new Request('https://c96.test/data', { method: 'POST', body: 'req-body-96' }).text(); __log96.push('reqbody:native:' + (qp instanceof __N96)); __then96.call(qp, function (t) { __log96.push('reqbody:ok:' + t); }, function (e) { __log96.push('reqbody:err:' + (e && e.name)); }); }; __fetch97();";
    var expected97 = new[] { "reqfetch:native:true", "reqfetch:ok:200", "ctorjson:native:true", "ctorjson:ok:96", "reqbody:native:true", "reqbody:ok:req-body-96" };
    for (var s97 = 0; s97 < sabotage96.Length; s97++)
    {
        var fetcher97 = new HostPromiseFetcher96();
        var view97 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher97), fetcher97, pageCapabilities: networkGrant);
        await view97.NavigateAsync(new Uri("https://c96.test/"));
        await view97.RunScriptsAsync();
        view97.Evaluate(capture96);
        view97.Evaluate(sabotage96[s97]);
        view97.Evaluate(fetch97);
        for (var i = 0; i < 60 && ((view97.Evaluate("__log96.length") as double? ?? 0) < expected97.Length); i++)
        {
            view97.PumpScriptTasks();
            await Task.Delay(25);
        }
        var saw97 = ((view97.Evaluate("__log96.join(',')") as string) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        Check(saw97.OrderBy(x => x).SequenceEqual(expected97.OrderBy(x => x)),
            $"96: fetch(Request), constructor Response.json and Request.text deliver as native promises under {sabotageNames96[s97]} (saw: " + string.Join(",", saw97) + ")");
        view97.Dispose();
    }

    // A host promise rejection the page never handles surfaces
    // through native rejection reporting, like any native rejection.
    {
        var mt96Engine = new JavaScriptCoreEngine();
        var mt96Doc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt96-u"), null).Document;
        mt96Engine.BindDocument(mt96Doc);
        mt96Engine.Evaluate("window.__u96 = []; window.addEventListener('unhandledrejection', function (e) { __u96.push(e.reason && e.reason.name || String(e.reason)); }); crypto.subtle.digest('SHA-999', new Uint8Array(1));");
        for (var i = 0; i < 60; i++) if (mt96Engine.RunTasks(50) == 0) break;
        Check((mt96Engine.Evaluate("__u96.join(',')") as string ?? "") == "NotSupportedError",
            "96: an unhandled host-promise rejection fires unhandledrejection with the host's reason");
        mt96Engine.Dispose();
    }

    // GC pressure and disposal: nothing host-side is captured for
    // promise construction (the capability is the native API), so
    // there is no constructor reference to go stale or leak; a host
    // promise created before heavy churn still delivers, disposal
    // with host promises outstanding is clean, and a fresh engine
    // is unaffected.
    {
        var mt96Engine = new JavaScriptCoreEngine();
        var mt96Doc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt96-gc"), null).Document;
        mt96Engine.BindDocument(mt96Doc);
        mt96Engine.Evaluate("window.__N96 = Promise; window.__then96 = Promise.prototype.then; window.__p96 = crypto.subtle.digest('SHA-256', new Uint8Array([1])); window.__done96 = ''; for (var i = 0; i < 200000; i++) { var o96 = { a: i, b: [i, i + 1] }; } __then96.call(__p96, function (v) { __done96 = 'len:' + v.byteLength; });");
        for (var i = 0; i < 60; i++) if (mt96Engine.RunTasks(50) == 0) break;
        Check((mt96Engine.Evaluate("__done96") as string ?? "") == "len:32", "96: a host promise survives GC churn and still delivers");
        mt96Engine.Dispose();

        var mt96Dead = new JavaScriptCoreEngine();
        var mt96DeadDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt96-dead"), null).Document;
        mt96Dead.BindDocument(mt96DeadDoc);
        mt96Dead.Evaluate("crypto.subtle.digest('SHA-256', new Uint8Array([1]));");
        mt96Dead.Dispose();
        Check(mt96Dead.RunTasks() == 0, "96: disposing an engine with host promises outstanding delivers nothing afterwards");

        var mt96Fresh = new JavaScriptCoreEngine();
        var mt96FreshDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:mt96-fresh"), null).Document;
        mt96Fresh.BindDocument(mt96FreshDoc);
        mt96Fresh.Evaluate("crypto.subtle.digest('SHA-256', new Uint8Array([97, 98, 99])).then(function (v) { window.__d96 = v.byteLength; });");
        for (var i = 0; i < 60; i++) if (mt96Fresh.RunTasks(50) == 0) break;
        Check((mt96Fresh.Evaluate("window.__d96") as double? ?? 0) == 32, "96: a fresh engine's host promises deliver after another engine's disposal");
        mt96Fresh.Dispose();
    }
    Console.WriteLine("Browser intrinsic host promise (Workstream C) checks passed");
}
else Console.WriteLine("96: skipped (no Lexbor/JSC)");
    }
}
