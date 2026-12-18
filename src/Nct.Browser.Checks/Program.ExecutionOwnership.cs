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

/// <summary>Section 156's fetcher: the scriptless-lifecycle
/// pages -- a plain scriptless document, a scriptless styled
/// document, the recorder control, and the edge shapes (inert
/// only, module only, fetch-failing only, scripts only inside
/// a child frame).</summary>
sealed class Lifecycle156Fetcher : PageFetcher
{
    private const string PlainHtml = """
        <!DOCTYPE html><html><head><title>156 plain</title></head><body>
        <div id="t156">plain</div>
        </body></html>
        """;

    private const string StyledHtml = """
        <!DOCTYPE html><html><head><title>156 styled</title>
        <link rel="stylesheet" href="/lc156/sheet.css">
        </head><body>
        <div id="t156">styled</div>
        <img src="/lc156/dot.png" alt="">
        </body></html>
        """;

    private const string ControlHtml = """
        <!DOCTYPE html><html><head><title>156 control</title></head><body>
        <div id="t156">control</div>
        <script>
        window.__rs = []; window.__ev = [];
        window.__rs.push(document.readyState);
        document.addEventListener('DOMContentLoaded', function(){ window.__rs.push(document.readyState); window.__ev.push('dcl-document'); });
        window.addEventListener('DOMContentLoaded', function(){ window.__ev.push('dcl-window'); });
        window.addEventListener('load', function(){ window.__rs.push(document.readyState); window.__ev.push('load'); });
        </script>
        </body></html>
        """;

    private const string InertHtml = """
        <!DOCTYPE html><html><head><title>156 inert</title></head><body>
        <div id="t156">inert</div>
        <script type="text/plain">window.__inertRan = true;</script>
        </body></html>
        """;

    private const string ModuleHtml = """
        <!DOCTYPE html><html><head><title>156 module</title></head><body>
        <div id="t156">module</div>
        <script type="module">window.__mod = 'ran';</script>
        </body></html>
        """;

    private const string FailingHtml = """
        <!DOCTYPE html><html><head><title>156 failing</title>
        <script src="/lc156/missing.js"></script>
        </head><body>
        <div id="t156">failing</div>
        </body></html>
        """;

    private const string FrameHtml = """
        <!DOCTYPE html><html><head><title>156 frame</title></head><body>
        <div id="t156">frame</div>
        <iframe src="/lc156/framechild"></iframe>
        </body></html>
        """;

    private const string FrameChildHtml = """
        <!DOCTYPE html><html><head><title>156 child</title></head><body>
        <script>window.__child = 1;</script>
        </body></html>
        """;

    // Subresources (the linked sheet, the classic script) travel
    // the checked transport, whose base implementation is the
    // real network -- a stub serves them by delegating to the
    // same table as FetchAsync (the DS155 pattern).
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri.AbsolutePath == "/lc156/missing.js")
            throw new System.Net.Http.HttpRequestException("stub: connection refused");
        var html = uri.AbsolutePath switch
        {
            "/lc156/plain" => PlainHtml,
            "/lc156/styled" => StyledHtml,
            "/lc156/control" => ControlHtml,
            "/lc156/inert" => InertHtml,
            "/lc156/module" => ModuleHtml,
            "/lc156/failing" => FailingHtml,
            "/lc156/frame" => FrameHtml,
            "/lc156/framechild" => FrameChildHtml,
            _ => null,
        };
        if (html is not null)
            return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html)));
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/lc156/sheet.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#t156{margin-top:19px}")),
            "/lc156/dot.png" => new FetchedPage(uri, 200, "image/png", null, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

internal partial class Program
{

    // ---- 73. Scriptless pages hold a layout snapshot (P4): the
    internal static async Task Section073()
    {
// ---- 73. Scriptless pages hold a layout snapshot (P4): the
// scripts pass used to return before its layout guarantee when a
// page had no scripts, leaving the paint path as the only layout
// trigger — a window that never presented left the page
// unlaid-out (the 0/25 suite run's mechanism). The guarantee now
// runs unconditionally at the head of the pass.
{
    var plainView = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);
    await plainView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:plain scriptless page"));
    Check(plainView.Layout is not null, "scriptless: a loaded page with no scripts holds a layout snapshot without any paint (the pass guarantee, not the paint path)");
    plainView.Dispose();
    Console.WriteLine("Browser scriptless-layout checks passed");
}
    }

    // ---- 107. Document-execution owner prototype (scrolling
    internal static async Task Section107()
    {
    if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
    {
// ---- 107. Document-execution owner prototype (scrolling
// programme, Report 5, WS1): the FIRST ACCEPTANCE GATE — exclusive
// ownership + idle liveness — proven before any responsiveness
// measurement. Engine level first (attribution is exact there),
// then view level (navigation while the owner is busy).
    var eng107 = new JavaScriptCoreEngine();
    var doc107 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:owner gate"), null).Document;
    eng107.BindDocument(doc107);
    var retired107 = false;
    using var owner107 = new JsExecutionOwner(eng107, () => retired107);
    owner107.Start();
    // Navigation phase: before the transfer, pumps execute as today
    // (this is the no-overlap/no-gap contract's first half).
    eng107.Evaluate("globalThis.__nav = 0; setTimeout(() => { __nav = 1; }, 0);");
    for (var i = 0; i < 50 && (double)eng107.Evaluate("__nav") == 0; i++) { eng107.RunTasks(); await Task.Delay(5); }
    Check((double)eng107.Evaluate("__nav") == 1 && eng107.TasksRunOffOwner >= 1,
        "107: before the transfer, navigation-time pumps execute (no gap at the transfer's near side)");
    eng107.Evaluate("globalThis.__log = []; setTimeout(() => { __log.push('t1'); setTimeout(() => { __log.push('t2'); }, 40); Promise.resolve().then(() => __log.push('p')); }, 60);");
    owner107.TransferToSettled();
    for (var i = 0; i < 100 && !eng107.OwnershipClaimed; i++) await Task.Delay(5);
    Check(eng107.OwnershipClaimed, "107: the owner claims at the transfer");
    var offAtClaim107 = eng107.TasksRunOffOwner;
    // (a) an idle settled page's timer fires with NO pump, paint or
    // navigation activity from this thread — the owner alone runs it.
    // (d) the nested timer preserves ordering; (e) the promise
    // reaction scheduled inside the timer callback runs at the
    // checkpoint, before the nested timer.
    for (var i = 0; i < 200 && (string?)eng107.Evaluate("__log.join(',')") != "t1,p,t2"; i++) await Task.Delay(10);
    Check((string?)eng107.Evaluate("__log.join(',')") == "t1,p,t2",
        "107a/d/e: idle timer executes on the owner alone; nested timer ordering and promise checkpoint preserved");
    Check(eng107.TasksRunByOwner >= 2 && eng107.TasksRunOffOwner == offAtClaim107,
        "107c: settled execution is exclusively the owner's (thread-attributed counters)");
    Check(eng107.RunTasks() == 0 && !eng107.TryRunTasks(8, out var refused107) && refused107 == 0,
        "107c: competing pumps refuse in settled owner mode (exactly-once: they cannot run a callback at all)");
    // (b) a posted host task wakes the owner and runs ON the owner.
    var hostThread107 = 0;
    string? hostThreadName107 = null;
    var hostRan107 = new TaskCompletionSource();
    eng107.QueueTask(() => { hostThread107 = Environment.CurrentManagedThreadId; hostThreadName107 = System.Threading.Thread.CurrentThread.Name; hostRan107.TrySetResult(); });
    var hostDone107 = await Task.WhenAny(hostRan107.Task, Task.Delay(3000)) == hostRan107.Task;
    // Attribution is by the owner thread's identity (id + the name
    // the owner loop thread carries), NOT by inequality with the
    // calling thread: this harness's async continuations migrate
    // across threadpool threads, so "not the caller" is not a
    // stable predicate here — the first run of this section proved
    // exactly that (the continuation landed on a thread whose id
    // matched, while the task itself ran on the named owner).
    Check(hostDone107 && hostThread107 == eng107.OwnerThreadId && hostThreadName107 == "nct-document-owner",
        "107b: a posted host task wakes the owner and executes on the owner thread");
    // (h) idle: with the next timer 60s out, the loop must not poll.
    eng107.Evaluate("setTimeout(() => { globalThis.__far = 1; }, 60000);");
    await Task.Delay(300); // let the owner settle into its wait
    var iter107 = owner107.LoopIterations;
    await Task.Delay(1200);
    Check(owner107.LoopIterations - iter107 <= 3,
        $"107h: idle owner does not poll ({owner107.LoopIterations - iter107} loop iterations in 1200ms)");
    // (g, engine half) after Stop, retired work never executes.
    eng107.Evaluate("globalThis.__ret = 0; setTimeout(() => { __ret = 1; }, 120);");
    owner107.Stop();
    await Task.Delay(450);
    Check((double)eng107.Evaluate("__ret") == 0,
        "107g: a stopped owner executes no retired-document work");
    eng107.Dispose();

    // View level: (f) a timer set during navigation completion is
    // not lost — it fires under the owner with no shell pump at all;
    // (g) navigation while the owner is busy completes (no deadlock)
    // and the new page's owner is live afterwards.
    var savedOwner107f = BrowserPageView.OwnerPumpEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    try
    {
        using var view107 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await view107.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<script>setTimeout(() => { window.__f = 'fired'; }, 500);</script><p>page A</p>"));
        for (var i = 0; i < 200 && (string?)view107.Evaluate("window.__f") != "fired"; i++) await Task.Delay(10);
        Check((string?)view107.Evaluate("window.__f") == "fired",
            "107f: a timer becoming due around navigation completion fires under its one owner, unpumped");
        await view107.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<script>setTimeout(() => { var e = Date.now() + 2500; var x = 0; while (Date.now() < e) { x += Math.sqrt(x + 1); } window.__busyDone = x; }, 100);</script><p>busy A</p>"));
        await Task.Delay(500); // the owner is now inside the busy callback
        var navWatch107 = System.Diagnostics.Stopwatch.StartNew();
        var nav107 = view107.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<script>setTimeout(() => { window.__b = 'alive'; }, 300);</script><p>page B</p>"));
        Check(await Task.WhenAny(nav107, Task.Delay(15000)) == nav107,
            $"107g: navigation while the owner is busy completes without deadlock ({navWatch107.ElapsedMilliseconds}ms)");
        for (var i = 0; i < 200 && (string?)view107.Evaluate("window.__b") != "alive"; i++) await Task.Delay(10);
        Check((string?)view107.Evaluate("window.__b") == "alive",
            "107g: the new page's owner is live after the busy-owner navigation");
    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner107f; }
    }
    }

    // 107i: the WS2 invariant -- a settle is never reported
    internal static async Task Section107i()
    {
    if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
    {
    // ---- 107i/j. Late-creation regression (Report 8, WS2): the
    // Report 7 WS5 defect - a settle that ran before the owner
    // existed was never replayed (1 of 7 contexts ever claimed).
    var savedOwner107ij = BrowserPageView.OwnerPumpEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    try
    {
        // 107i: the WS2 invariant -- a settle is never reported
        // complete for a context whose owner does not exist yet;
        // it records PendingTransfer, and the transfer replays
        // when the owner is created. The Report 8 instantiation
        // produced the no-owner settle with a scriptless page,
        // whose pipeline never created an engine. That premise
        // is gone: since the scriptless-lifecycle fix (section
        // 156) the pass ensures the engine for every document,
        // so a page load can no longer reach the settle
        // engineless (the JSC-unavailable configuration is the
        // only engineless settle left, and it has no late
        // creation either). The invariant is therefore pinned
        // where it now lives -- the PageContext state machine --
        // and the page-level half asserts the outcomes the old
        // shape reached by late creation (Claimed, exactly-once
        // timer, host wake, transfer idempotence) for a
        // scriptless page whose owner is now created in its
        // pipeline.
        using (var bare107i = new PageContext(107001, null))
        {
            Check(!bare107i.RecordSettleOwnership() && bare107i.OwnerSettleRequested
                && bare107i.OwnerState == OwnerLifecycleState.PendingTransfer,
                "107i: a settle with no owner yet records PendingTransfer, not completion");
            Check(bare107i.TryBeginOwnerCreation() && bare107i.OnOwnerCreated(),
                "107i: a recorded settle obliges the transfer replay when the owner is created");
        }
        using var view107i = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await view107i.LoadBytesAsync(Encoding.UTF8.GetBytes("<p>scriptless</p>"));
        var ctx107i = view107i.CurrentContext!;
        Check(ctx107i.ExecutionOwner is not null && ctx107i.OwnerSettleRequested,
            "107i: a scriptless page's settle is delivered to an owner created in its pipeline (section 156: the pass ensures the engine for every document)");
        // The first engine use after the settle runs on that owner.
        view107i.Evaluate("globalThis.__lateCount = 0; setTimeout(() => { __lateCount++; }, 150);");
        for (var i = 0; i < 200 && ctx107i.OwnerState != OwnerLifecycleState.Claimed; i++) await Task.Delay(10);
        Check(ctx107i.OwnerState == OwnerLifecycleState.Claimed && ctx107i.ExecutionOwner is { HasClaimed: true },
            "107i: the scriptless page's context reaches Claimed under its pipeline-created owner");
        for (var i = 0; i < 200 && (double)view107i.Evaluate("__lateCount") == 0; i++) await Task.Delay(10);
        await Task.Delay(400);
        Check((double)view107i.Evaluate("__lateCount") == 1,
            "107i: a timer due on the page's owner executes exactly once, on that owner, with no external pumping");
        // A posted host task wakes the page's owner.
        var hostLate107 = new TaskCompletionSource<int>();
        ctx107i.ExecutionOwner!.PostHostWork(() => hostLate107.TrySetResult(Environment.CurrentManagedThreadId));
        var hostLateDone107 = await Task.WhenAny(hostLate107.Task, Task.Delay(3000)) == hostLate107.Task;
        Check(hostLateDone107 && hostLate107.Task.Result != 0,
            "107i: a posted host task wakes the page's owner");
        // Idempotence: repeated transfers in Claimed are no-ops.
        ctx107i.ExecutionOwner!.TransferToSettled();
        ctx107i.ExecutionOwner!.TransferToSettled();
        Check(ctx107i.OwnerState == OwnerLifecycleState.Claimed,
            "107i: repeated transfers are no-ops in the Claimed state");

    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner107ij; }
    }
    }

    // 107j: coverage across a rapid-navigation cycle set (the
    internal static async Task Section107j()
    {
    if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
    {
    // ---- 107i/j. Late-creation regression (Report 8, WS2): the
    // Report 7 WS5 defect - a settle that ran before the owner
    // existed was never replayed (1 of 7 contexts ever claimed).
    var savedOwner107ij = BrowserPageView.OwnerPumpEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    try
    {
        // 107j: coverage across a rapid-navigation cycle set (the
        // Report 7 1-of-7 reproduction shape): alternate scripted
        // and scriptless pages (both create their owner in the
        // pipeline since section 156; the scriptless cycles'
        // Evaluate now only sets the timer). EVERY settled
        // context must reach Claimed and fire its timer.
        using var view107j = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        var claimed107j = 0;
        var fired107j = 0;
        for (var n = 0; n < 7; n++)
        {
            if (n % 2 == 0)
                await view107j.LoadBytesAsync(Encoding.UTF8.GetBytes(
                    "<script>globalThis.__cyc = 0; setTimeout(() => { __cyc = 1; }, 120);</script><p>scripted</p>"));
            else
            {
                await view107j.LoadBytesAsync(Encoding.UTF8.GetBytes("<p>scriptless</p>"));
                view107j.Evaluate("globalThis.__cyc = 0; setTimeout(() => { __cyc = 1; }, 120);");
            }
            var ctx107j = view107j.CurrentContext!;
            for (var i = 0; i < 200 && ctx107j.OwnerState != OwnerLifecycleState.Claimed; i++) await Task.Delay(10);
            if (ctx107j.OwnerState == OwnerLifecycleState.Claimed) claimed107j++;
            for (var i = 0; i < 200 && (double)view107j.Evaluate("__cyc") == 0; i++) await Task.Delay(10);
            if ((double)view107j.Evaluate("__cyc") == 1) fired107j++;
        }
        Check(claimed107j == 7, $"107j: coverage - all 7 settled contexts reach Claimed (was 1 of 7 in Report 7; now {claimed107j} of 7)");
        Check(fired107j == 7, $"107j: coverage - all 7 contexts' timers fire under their owners ({fired107j} of 7)");

    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner107ij; }
    }
    }

    // ---- 107k. Disposal-race regression (Gate D completion fix):
    internal static async Task Section107k()
    {
    if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
    {
    // ---- 107k. Disposal-race regression (Gate D completion fix):
    // Dispose() must never dispose the owner's signal handle while
    // the owner thread can still wait on it. Deterministic
    // construction: the owner is held inside a host callback past
    // Stop's bounded 2 s join, Dispose returns with the thread
    // provably still alive, and the thread must then exit cleanly
    // on its own. The pre-fix code disposed the handle
    // unconditionally after the join; a later wait on it threw an
    // unhandled ObjectDisposedException on the owner thread and
    // killed the process (Gate D completion run gd-cand9). The
    // rapid-lifecycle stress below is the same lottery the cand9
    // run lost, run deliberately.
    var unhandled107k = new System.Collections.Concurrent.ConcurrentQueue<string>();
    AppDomain.CurrentDomain.UnhandledException += (s, e) => unhandled107k.Enqueue(e.ExceptionObject?.ToString() ?? "?");
    for (var rep107k = 0; rep107k < 3; rep107k++)
    {
        var eng107k = new JavaScriptCoreEngine();
        var doc107k = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:owner disposal"), null).Document;
        eng107k.BindDocument(doc107k);
        var retired107k = false;
        var owner107k = new JsExecutionOwner(eng107k, () => retired107k);
        owner107k.Start();
        owner107k.TransferToSettled();
        for (var i = 0; i < 100 && !eng107k.OwnershipClaimed; i++) await Task.Delay(5);
        Check(eng107k.OwnershipClaimed, $"107k: the owner claims before the disposal construction (rep {rep107k})");
        var entered107k = new ManualResetEventSlim();
        var release107k = new ManualResetEventSlim();
        eng107k.QueueTask(() => { entered107k.Set(); release107k.Wait(TimeSpan.FromSeconds(60)); });
        Check(entered107k.Wait(TimeSpan.FromSeconds(5)), $"107k: the owner is held inside a callback past the join bound (rep {rep107k})");
        var disposeWatch107k = System.Diagnostics.Stopwatch.StartNew();
        owner107k.Dispose();
        disposeWatch107k.Stop();
        Check(disposeWatch107k.ElapsedMilliseconds >= 1500 && owner107k.IsRunning,
            $"107k: Dispose returns after the bounded join with the owner thread still alive ({disposeWatch107k.ElapsedMilliseconds}ms, rep {rep107k})");
        Check(owner107k.State == OwnerLifecycleState.Retiring,
            $"107k: a thread that outlives the join leaves the state Retiring, honestly (rep {rep107k})");
        release107k.Set();
        for (var i = 0; i < 100 && owner107k.IsRunning; i++) await Task.Delay(10);
        Check(!owner107k.IsRunning && owner107k.State == OwnerLifecycleState.Retired,
            $"107k: the outliving owner exits cleanly on its own once the callback ends (rep {rep107k})");
        eng107k.Dispose();
    }
    for (var s107k = 0; s107k < 60; s107k++)
    {
        var engS107k = new JavaScriptCoreEngine();
        var docS107k = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:owner disposal stress"), null).Document;
        engS107k.BindDocument(docS107k);
        var ownerS107k = new JsExecutionOwner(engS107k, () => false);
        ownerS107k.Start();
        if (s107k % 3 != 0) ownerS107k.TransferToSettled();
        if (s107k % 3 == 2) engS107k.Evaluate("setTimeout(() => {}, 60000);");
        ownerS107k.Dispose();
        engS107k.Dispose();
    }
    Check(unhandled107k.IsEmpty, "107k: no unhandled exception escaped any owner disposal (held-callback x3, rapid-lifecycle x60)");
    Console.WriteLine("Document-execution owner checks passed");

CheckSwitchIsolation("before section 108");
    }
    else Console.WriteLine("107: skipped (no Lexbor/JSC)");
    }

    // ---- 107l. Bounded engine-gate disposal (front-info T1):
    internal static async Task Section107l()
    {
    if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
    {
    // ---- 107l. A page task batch can outlive the owner's bounded stop
    // (one long script evaluation holds the engine gate for minutes --
    // Apple home page: the capture process parked on the gate inside
    // Dispose past the 120 s budget). Dispose must stay bounded: it
    // takes the gate with a 10 s bound and abandons the native release
    // when a batch refuses to yield, instead of parking teardown forever.
    var eng107l = new JavaScriptCoreEngine();
    var doc107l = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:engine gate bound"), null).Document;
    eng107l.BindDocument(doc107l);
    var retired107l = false;
    var owner107l = new JsExecutionOwner(eng107l, () => retired107l);
    owner107l.Start();
    owner107l.TransferToSettled();
    for (var i = 0; i < 100 && !eng107l.OwnershipClaimed; i++) await Task.Delay(5);
    Check(eng107l.OwnershipClaimed, "107l: the owner claims before the held-batch construction");
    // Hold the gate with a batch that outlives the 10 s disposal bound.
    var entered107l = new ManualResetEventSlim();
    var release107l = new ManualResetEventSlim();
    eng107l.QueueTask(() => { entered107l.Set(); release107l.Wait(TimeSpan.FromSeconds(60)); });
    Check(entered107l.Wait(TimeSpan.FromSeconds(5)), "107l: the batch holds the gate past any join bound");
    var disposeWatch107l = System.Diagnostics.Stopwatch.StartNew();
    eng107l.Dispose();
    disposeWatch107l.Stop();
    Check(disposeWatch107l.Elapsed < TimeSpan.FromSeconds(25),
        $"107l: Dispose abandons past the bound instead of parking ({disposeWatch107l.Elapsed.TotalSeconds:F1}s)");
    Check(disposeWatch107l.Elapsed > TimeSpan.FromSeconds(3),
        $"107l: Dispose honors the bound instead of skipping eagerly ({disposeWatch107l.Elapsed.TotalSeconds:F1}s)");
    release107l.Set();
    owner107l.Dispose();
    var redisposeWatch107l = System.Diagnostics.Stopwatch.StartNew();
    eng107l.Dispose();
    redisposeWatch107l.Stop();
    Check(redisposeWatch107l.Elapsed < TimeSpan.FromSeconds(3),
        $"107l: second Dispose after abandon is a fast no-op ({redisposeWatch107l.Elapsed.TotalSeconds:F1}s)");
    Console.WriteLine("Engine-gate bound checks passed");

CheckSwitchIsolation("after section 107l");
    }
    else Console.WriteLine("107: skipped (no Lexbor/JSC)");
    }

    // ---- 113. Layout ownership (scrolling programme, Report 7, WS1):
    internal static async Task Section113()
    {
// ---- 113. Layout ownership (scrolling programme, Report 7, WS1):
// the deterministic regression for the Report 6 lifecycle defect -
// two layouts of one context running concurrently and corrupting
// the control-state dictionary (InvalidOperationException from
// Dictionary set_Item/TryGetValue inside box generation). The
// mechanism, established by source inspection plus the debug log's
// own stacks: layout had NO serializer of its own. Relayout borrowed
// the JS engine's gate, resolved from the view's mutable current
// context at entry, while RelayoutCore re-resolved the context
// independently - and between Publish() and engine creation the
// current context has no engine at all, so the borrowed gate did
// not exist and every layout ran unserialized. The pipeline's
// pre-script checkpoint (pipeline thread) and a paint (UI thread)
// interleaved on the fresh context; both drove box generation,
// whose control-metrics callback mutates the context's plain
// Dictionary of control states. For a SCRIPTLESS page the window
// never closes: no engine is ever created. The correction gives
// every context its own layout gate, taken by every layout path,
// and publishes layout state at one point (see PageContext.
// LayoutGate and BrowserPageView.Relayout). This section forces the
// original overlap deterministically through the layout hooks: a
// held first layout, a second relayout attempted from another
// thread. It asserts the MECHANISM (the second layout cannot enter;
// the per-context concurrency high-water mark stays 1), not merely
// the absence of the exception.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var doc113 = new StringBuilder();
    doc113.Append("<style>body{background:#ffffff}</style>");
    for (int i = 0; i < 240; i++)
        doc113.Append($"<div><input type='checkbox' id='c{i}'><input type='text' id='t{i}' value='v{i}'></div>");

    // Phase 1: the forced overlap on a scriptless page (no engine,
    // the permanent pre-engine window).
    using var view113 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view113.LoadBytesAsync(Encoding.UTF8.GetBytes(doc113.ToString()));
    await view113.RunScriptsAsync();
    var first113 = view113.Relayout(800, 600)!;
    var context113 = view113.CurrentContext!;
    Check(first113.Fragments.Count > 400, $"113: the controls fixture laid out ({first113.Fragments.Count} fragments)");
    var entered113 = 0;
    var firstEntered113 = new System.Threading.ManualResetEventSlim();
    var releaseFirst113 = new System.Threading.ManualResetEventSlim();
    var savedEnteredHook113 = BrowserPageView.RelayoutEnteredHook;
    BrowserPageView.RelayoutEnteredHook = gen =>
    {
        if (System.Threading.Interlocked.Increment(ref entered113) == 1)
        {
            firstEntered113.Set();
            releaseFirst113.Wait(TimeSpan.FromSeconds(30));
        }
    };
    Exception? errorA113 = null, errorB113 = null;
    LayoutResult? resultB113 = null;
    var threadA113 = new System.Threading.Thread(() => { try { view113.Relayout(700, 600); } catch (Exception ex) { errorA113 = ex; } });
    threadA113.Start();
    Check(firstEntered113.Wait(TimeSpan.FromSeconds(30)), "113: the first relayout reached the layout operation");
    var threadB113 = new System.Threading.Thread(() => { try { resultB113 = view113.Relayout(760, 600); } catch (Exception ex) { errorB113 = ex; } });
    threadB113.Start();
    var bEntered113 = System.Threading.SpinWait.SpinUntil(() => System.Threading.Volatile.Read(ref entered113) >= 2, TimeSpan.FromMilliseconds(750));
    Check(!bEntered113 && System.Threading.Volatile.Read(ref entered113) == 1,
        $"113: while the first layout is held, a second layout of the same context cannot enter (entered={System.Threading.Volatile.Read(ref entered113)}) - layout ownership is per-context, not borrowed from the engine gate");
    releaseFirst113.Set();
    Check(threadA113.Join(TimeSpan.FromSeconds(30)) && threadB113.Join(TimeSpan.FromSeconds(30)), "113: both relayouts complete");
    BrowserPageView.RelayoutEnteredHook = savedEnteredHook113;
    Check(errorA113 is null && errorB113 is null,
        $"113: no layout exception under the forced overlap (A: {errorA113?.GetType().Name} {errorA113?.Message}, B: {errorB113?.GetType().Name} {errorB113?.Message})");
    Check(context113.MaxConcurrentLayouts == 1,
        $"113: max concurrent layouts of one context == 1 (observed {context113.MaxConcurrentLayouts})");
    Check(resultB113 is not null && ReferenceEquals(view113.Relayout(760, 600), resultB113),
        "113: the second layout is the settled published layout (cache-hit identity)");

    // Phase 2: publication is atomic. A layout held at its
    // publication point leaves the previously published state -
    // above all the committed bundle a gate-free paint reads -
    // fully intact; on release, layout and bundle publish together.
    using var view113b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view113b.LoadBytesAsync(Encoding.UTF8.GetBytes(doc113.ToString()));
    await view113b.RunScriptsAsync();
    var published113 = view113b.Relayout(800, 600)!;
    var context113b = view113b.CurrentContext!;
    var committedBefore113 = context113b.Committed;
    Check(committedBefore113 is not null && ReferenceEquals(committedBefore113.Layout, published113),
        "113: the committed bundle is the published layout");
    var atPublish113 = new System.Threading.ManualResetEventSlim();
    var releasePublish113 = new System.Threading.ManualResetEventSlim();
    var savedPublishingHook113 = BrowserPageView.RelayoutPublishingHook;
    BrowserPageView.RelayoutPublishingHook = gen => { atPublish113.Set(); releasePublish113.Wait(TimeSpan.FromSeconds(30)); };
    Exception? errorP113 = null;
    var threadP113 = new System.Threading.Thread(() => { try { view113b.Relayout(700, 600); } catch (Exception ex) { errorP113 = ex; } });
    threadP113.Start();
    Check(atPublish113.Wait(TimeSpan.FromSeconds(30)), "113: the second layout reached its publication point");
    Check(ReferenceEquals(context113b.Committed, committedBefore113),
        "113: while a layout is held at publication, the committed bundle remains the previous generation (no partial publication)");
    releasePublish113.Set();
    Check(threadP113.Join(TimeSpan.FromSeconds(30)) && errorP113 is null, "113: the held layout completes cleanly on release");
    BrowserPageView.RelayoutPublishingHook = savedPublishingHook113;
    var settled113b = view113b.Relayout(700, 600)!;
    Check(!ReferenceEquals(settled113b, published113) && ReferenceEquals(context113b.Committed?.Layout, settled113b),
        "113: after release, the new layout and its committed bundle publish together");

    // Phase 3: the overlap and stress across the flag combinations.
    // Owner cells need a scripted page (an engine for the owner to
    // own); the scriptless cells cover the pre-engine window.
    foreach (var (ownerOn113, snapOn113, scripted113) in new[] { (false, false, false), (false, true, false), (true, false, true), (true, true, true) })
    {
        var savedOwner113 = BrowserPageView.OwnerPumpEnabled;
        var savedSnapshot113 = BrowserPageView.SnapshotPaintEnabled;
        BrowserPageView.OwnerPumpEnabled = ownerOn113;
        BrowserPageView.SnapshotPaintEnabled = snapOn113;
        try
        {
            using var view113c = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
            await view113c.LoadBytesAsync(Encoding.UTF8.GetBytes(
                (scripted113 ? "<script>setTimeout(() => { window.__tick113 = 1; }, 50);</script>" : "") + doc113.ToString()));
            await view113c.RunScriptsAsync();
            view113c.Relayout(800, 600);
            var context113c = view113c.CurrentContext!;
            var errors113 = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
            var threads113 = new List<System.Threading.Thread>();
            for (int t = 0; t < 4; t++)
            {
                int width113 = 700 + t * 37;
                threads113.Add(new System.Threading.Thread(() =>
                {
                    for (int i = 0; i < 25; i++)
                    {
                        try { view113c.Relayout(width113 + (i % 3) * 11, 600); }
                        catch (Exception ex) { errors113.Enqueue(ex); }
                    }
                }));
            }
            threads113.Add(new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 25; i++)
                {
                    try
                    {
                        using var surface113 = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 300));
                        view113c.Paint(surface113.Canvas, 800);
                    }
                    catch (Exception ex) { errors113.Enqueue(ex); }
                }
            }));
            foreach (var th113 in threads113) th113.Start();
            var joined113 = true;
            foreach (var th113 in threads113) joined113 &= th113.Join(TimeSpan.FromSeconds(60));
            Check(joined113, $"113: stress threads complete (owner={ownerOn113}, snapshot={snapOn113}, scripted={scripted113})");
            Check(errors113.IsEmpty,
                $"113: zero layout/paint exceptions in the stress (owner={ownerOn113}, snapshot={snapOn113})" +
                (errors113.TryPeek(out var firstErr113) ? $" - first: {firstErr113.GetType().Name}: {firstErr113.Message}" : ""));
            Check(context113c.MaxConcurrentLayouts == 1,
                $"113: layout ownership holds under stress (owner={ownerOn113}, snapshot={snapOn113}; max={context113c.MaxConcurrentLayouts})");
            if (scripted113)
            {
                view113c.Evaluate("document.body.insertAdjacentHTML('beforeend', '<div id=\"late113\" style=\"width:123px;height:45px\"></div>'); 'ok'");
                view113c.Relayout(800, 600);
                Check(Math.Abs((double)view113c.Evaluate("document.getElementById('late113').offsetWidth") - 123) < 0.6,
                    $"113: a mutation after the stress is laid out - no lost invalidation (owner={ownerOn113}, snapshot={snapOn113})");
            }
        }
        finally { BrowserPageView.OwnerPumpEnabled = savedOwner113; BrowserPageView.SnapshotPaintEnabled = savedSnapshot113; }
    }

    // Phase 4: the correction must not reintroduce gate-blocked
    // presentation. While a layout is held at publication, a
    // snapshot paint presents the committed state promptly and does
    // not itself start another layout.
    var savedSnapshot113d = BrowserPageView.SnapshotPaintEnabled;
    BrowserPageView.SnapshotPaintEnabled = true;
    try
    {
        using var view113d = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await view113d.LoadBytesAsync(Encoding.UTF8.GetBytes(doc113.ToString()));
        await view113d.RunScriptsAsync();
        view113d.Relayout(800, 600);
        var entered113d = 0;
        var atPublish113d = new System.Threading.ManualResetEventSlim();
        var releasePublish113d = new System.Threading.ManualResetEventSlim();
        var savedEnteredHook113d = BrowserPageView.RelayoutEnteredHook;
        var savedPublishingHook113d = BrowserPageView.RelayoutPublishingHook;
        BrowserPageView.RelayoutEnteredHook = gen => { System.Threading.Interlocked.Increment(ref entered113d); };
        BrowserPageView.RelayoutPublishingHook = gen => { atPublish113d.Set(); releasePublish113d.Wait(TimeSpan.FromSeconds(30)); };
        var threadP113d = new System.Threading.Thread(() => { try { view113d.Relayout(700, 600); } catch { } });
        threadP113d.Start();
        Check(atPublish113d.Wait(TimeSpan.FromSeconds(30)), "113: a layout is held at publication for the paint-wait measurement");
        var enteredBeforePaint113 = System.Threading.Volatile.Read(ref entered113d);
        var paintWatch113 = System.Diagnostics.Stopwatch.StartNew();
        using (var surface113d = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400)))
            view113d.Paint(surface113d.Canvas, 800);
        paintWatch113.Stop();
        Check(paintWatch113.ElapsedMilliseconds < 1000,
            $"113: a snapshot paint during a held layout presents the committed state without waiting for the layout ({paintWatch113.ElapsedMilliseconds}ms)");
        Check(System.Threading.Volatile.Read(ref entered113d) == enteredBeforePaint113,
            "113: the snapshot paint started no layout of its own while one was held");
        releasePublish113d.Set();
        Check(threadP113d.Join(TimeSpan.FromSeconds(30)), "113: the held layout completes after the paint measurement");
        BrowserPageView.RelayoutEnteredHook = savedEnteredHook113d;
        BrowserPageView.RelayoutPublishingHook = savedPublishingHook113d;
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot113d; }
    Console.WriteLine("Layout ownership checks passed");
}
else Console.WriteLine("113: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("before section 114");
    }

    // ---- 135. Microtask generation lifetimes (YouTube parity
    internal static async Task Section135()
    {
// ---- 135. Microtask generation lifetimes (YouTube parity
// programme, reintegration stage 4): the regression set for the
// private-data handle cross-talk that silently ate a live
// generation's queueMicrotask callback. Mechanism (ledger, stage
// 4): the VM delivered a duplicate finalize for one host-function
// object; the shared OnFinalize freed the GCHandle in its private
// data a second time, the freed slot reallocated to the next host
// function created (AbortSignal.abort), and the page's later call
// to the queueMicrotask object dispatched - by its recycled
// private-data handle - to the wrong handler, which consumed the
// callback as an abort reason and returned normally. The promise
// job (intrinsic) ran alone: __o was [p]. The correction ties a
// private-data handle's lifetime to exactly-once-per-object
// finalization (an address-keyed guard in OnFinalize) and
// validates the receiver object's identity at dispatch, so a
// stale dispatch can never execute the wrong handler. The checks
// below pin the generation contract: a callback enqueued while
// its generation is valid executes; a retired generation's work
// never executes; rebinds on the same live context lose nothing
// permanently; promise jobs and native microtasks keep one FIFO;
// full disposal retires everything. (Mechanism revised by
// section 136: the address-keyed guard described above was
// replaced by a live allocation record once the native
// lifetime investigation established that the duplicate
// finalizes are legitimate per-class-level invocations and
// that the guard itself leaked handles under address reuse.
// The generation contract pinned below is unchanged.)
if (JavaScriptCoreEngine.IsAvailable)
{
    var view135 = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);
    await view135.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__v135 = 'init'; queueMicrotask(() => { __v135 = 'ran'; });"));
    await view135.RunScriptsAsync();
    Check((string?)view135.Evaluate("__v135") == "ran",
        "135: a microtask enqueued while its generation is valid executes at the checkpoint");
    await view135.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__o135 = []; queueMicrotask(() => __o135.push('a')); Promise.resolve().then(() => __o135.push('b')); queueMicrotask(() => __o135.push('c'));"));
    await view135.RunScriptsAsync();
    Check((string?)view135.Evaluate("__o135.join(',')") == "a,b,c",
        "135: after a rebind on the same live context, the new generation's microtasks execute in FIFO with promise jobs");
    await view135.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:setTimeout(() => { queueMicrotask(() => { globalThis.__stale135 = 'ran'; }); globalThis.__staleTimer135 = 'fired'; }, 0);"));
    await view135.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__fresh135 = 'gen'; setTimeout(() => { queueMicrotask(() => { globalThis.__freshTimer135 = 'fired'; }); }, 0);"));
    await view135.RunScriptsAsync();
    var freshFired135 = false;
    for (var i135 = 0; i135 < 200 && !freshFired135; i135++)
    {
        view135.PumpScriptTasks();
        freshFired135 = (string?)view135.Evaluate("typeof __freshTimer135 !== 'undefined' ? 'fired' : 'absent'") == "fired";
        if (!freshFired135) await Task.Delay(10);
    }
    Check((string?)view135.Evaluate("typeof __staleTimer135 !== 'undefined' ? 'fired' : 'absent'") == "absent"
        && (string?)view135.Evaluate("typeof __stale135 !== 'undefined' ? 'ran' : 'absent'") == "absent",
        "135: a retired generation's pending timer and the microtask it would enqueue never execute");
    Check(freshFired135,
        "135: the fresh generation's timer-enqueued microtask executes (positive control)");
    var ok135 = true;
    for (var gen135 = 0; gen135 < 3; gen135++)
    {
        await view135.LoadBytesAsync(Encoding.UTF8.GetBytes(
            $"script:globalThis.__g135 = ''; queueMicrotask(() => {{ __g135 = 'gen{gen135}'; }});"));
        await view135.RunScriptsAsync();
        ok135 &= (string?)view135.Evaluate("__g135") == $"gen{gen135}";
    }
    Check(ok135, "135: three successive rebinds each schedule and run their generation's microtask (no permanent loss)");
    JavaScriptCoreEngine? prev135 = null;
    var loopOk135 = true;
    for (var cycle135 = 0; cycle135 < 8; cycle135++)
    {
        var eng135 = new JavaScriptCoreEngine();
        var doc135 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:cycle"), null).Document;
        eng135.BindDocument(doc135);
        if (prev135 != null) { prev135.Dispose(); prev135 = null; }
        eng135.Evaluate("globalThis.__c135 = []; for (let i = 0; i < 40; i++) { const ac = new AbortController(); ac.signal.addEventListener('abort', () => {}); } AbortSignal.abort('pressure'); var junk135 = []; for (let i = 0; i < 3000; i++) junk135.push({ a: i, f: function () { return i; } }); queueMicrotask(() => __c135.push('q')); Promise.resolve().then(() => __c135.push('p'));");
        eng135.RunTasks();
        loopOk135 &= (string?)eng135.Evaluate("__c135.join(',')") == "q,p";
        prev135 = eng135;
    }
    prev135?.Dispose();
    Check(loopOk135, "135: eight engine cycles under host-object finalize pressure keep [q,p] (the private-data cross-talk regression)");
    var dead135 = new JavaScriptCoreEngine();
    var deadDoc135 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:dead"), null).Document;
    dead135.BindDocument(deadDoc135);
    dead135.Evaluate("globalThis.__z135 = 'init'; setTimeout(() => { queueMicrotask(() => { __z135 = 'ran'; }); }, 0);");
    Check(dead135.PendingWorkCount >= 1, "135: work is pending before disposal");
    dead135.Dispose();
    Check(dead135.RunTasks() == 0, "135: a disposed context pumps nothing; its generation's callbacks are retired with it");
    Check(Throws<ObjectDisposedException>(() => dead135.Evaluate("__z135")), "135: a disposed context refuses evaluation");
    Console.WriteLine("Browser microtask-lifetime checks passed");
}
else Console.WriteLine("135: skipped (no JSC)");
    }

    // ---- 136. Private-data handle lifetime (YouTube parity
    internal static Task Section136()
    {
// ---- 136. Private-data handle lifetime (YouTube parity
// programme, native lifetime investigation, 2026-12-04): the
// stress set for the allocation-record correction. The
// investigation's measurements on the previous mechanism: JSC's
// destructor invokes the finalize callback of every class in an
// object's parentClass chain, and the bindings registered the
// shared OnFinalize at every level, so the five classes chained
// to NctEventTarget (element, document, detached document,
// MediaQueryList, shadow root) each delivered a duplicate
// finalize per object (7,086 duplicates in one Checks run, zero
// from any single-level class); the stage-4 address-tombstone
// guard then blocked the first, legitimate finalize of any later
// object allocated at a tombstoned address, leaking its handle
// (11,052 of 27,874 allocations; the tombstone grew
// monotonically and outstanding handles never returned to
// baseline). The correction: CreateClass registers finalize
// only on chain roots, and a live allocation record (object ->
// handle, written by the JSObjectMake wrapper) makes OnFinalize
// retire exactly the allocation it owns. The checks below pin:
// inherited classes release exactly once, realm churn under
// allocation pressure returns the live-record count to baseline
// (address reuse is safe), every allocation is freed exactly
// once, no duplicate finalize fires, and host dispatch under
// pressure still reaches the right handler (the section-135
// contract, re-proven here against the new mechanism).
if (JavaScriptCoreEngine.IsAvailable)
{
    (long Allocs, long Frees, long Duplicates, int Live) Snap136() => DomBindings.PrivateDataDiagnostics();
    void Flush136()
    {
        // A sacrificial engine cycle forces any lagging realm
        // teardown through before counters are read.
        var flush136 = new JavaScriptCoreEngine();
        var flushDoc136 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:flush"), null).Document;
        flush136.BindDocument(flushDoc136);
        flush136.Dispose();
    }
    var base136 = Snap136();
    var stressOk136 = true;
    for (var cycle136 = 0; cycle136 < 6; cycle136++)
    {
        var eng136 = new JavaScriptCoreEngine();
        var doc136 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:stress"), null).Document;
        eng136.BindDocument(doc136);
        eng136.Evaluate("globalThis.__s136 = []; for (let i = 0; i < 120; i++) { const d = document.createElement('div'); d.textContent = 'x' + i; const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); const m = window.matchMedia('(min-width: 100px)'); const dd = document.implementation.createHTMLDocument('t'); dd.createElement('span'); try { d.attachShadow({ mode: 'open' }); } catch (e) {} const ac = new AbortController(); ac.signal.addEventListener('abort', () => {}); d.dispatchEvent(new MouseEvent('click')); __s136.push(d); } queueMicrotask(() => { __s136.push('q'); }); AbortSignal.abort('pressure');");
        eng136.RunTasks();
        stressOk136 &= (string?)eng136.Evaluate("__s136.length === 121 ? 'ok' : 'bad:' + __s136.length") == "ok";
        eng136.Dispose();
    }
    Flush136();
    var settled136 = Snap136();
    for (var settle136 = 0; settle136 < 10 && (settled136.Live != base136.Live || settled136.Frees - base136.Frees != settled136.Allocs - base136.Allocs); settle136++)
    {
        Flush136();
        settled136 = Snap136();
    }
    Check(stressOk136, "136: six realm cycles under finalize pressure keep dispatch and microtask order (no wrong-handler execution)");
    Check(settled136.Allocs - base136.Allocs >= 2000, "136: the stress allocated at pressure scale (thousands of private-data objects)");
    Check(settled136.Duplicates == base136.Duplicates, "136: zero duplicate (non-owned) finalizes across the stress - inherited classes finalize through their chain root only");
    Check(settled136.Frees - base136.Frees == settled136.Allocs - base136.Allocs, "136: every stress allocation was freed exactly once (frees == allocs over the stress window)");
    Check(settled136.Live == base136.Live, "136: the live allocation record returns to baseline after realm churn (address reuse leaks nothing)");
    Console.WriteLine("Browser private-data lifetime checks passed");
}
else Console.WriteLine("136: skipped (no JSC)");
        return Task.CompletedTask;
    }

    // ---- 156. Scriptless documents complete their lifecycle
    internal static async Task Section156()
    {
// ---- 156. Scriptless documents complete their lifecycle
// (YouTube parity programme; found by the state-qualified
// settle tranche): RunScriptsAsync used to return early when
// the parsed document held no <script> elements, skipping
// the pass's single lifecycle firing point entirely -- no
// interactive/complete readyState transitions, no
// DOMContentLoaded, no window load, no DS4 obligation wait,
// and no history-restore completion -- so a scriptless
// page's readyState never left "loading" (observed live: the
// settle marker was visible at 126ms while readyState stayed
// "loading" for 30s; the identical page plus one empty
// <script> settled fully). The fix removes the early return:
// zero scripts is the empty case of the same pass. The
// firing point has exactly one call site for each of its
// steps (BrowserPageView's lifecycle block is the only
// SetDocumentReadyState / DOMContentLoaded / load dispatch
// in the product), so the terminal readyState is a sound
// Checks-level witness for the whole sequence on a page
// that by construction has no script to record the
// intermediate steps; the with-script control below records
// the full sequence in-page and must land on the identical
// terminal state. The audit behind the scoping: both
// pipelines collect styles, SVG roots, images and fonts
// (and, for navigations, frames) over the parsed document
// BEFORE the pass, so the post-script recollection the
// early return also skipped is vacuous for an unmutated
// document; what was not vacuous was the firing itself and
// the history-restore completion that follows it. The DS4
// obligation wait is a no-op here by construction: a
// scriptless document holds no obligations (nothing can
// insert one), and the wait's counters start at zero.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher156 = new Lifecycle156Fetcher();
    using var view156 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher156), fetcher156, networkGrant);
    string S156(string expr) => view156.Evaluate(expr)?.ToString() ?? "";
    async Task Load156(string url)
    {
        await view156.NavigateAsync(new Uri(url));
        await view156.RunScriptsAsync();
    }

    // -- The scriptless page itself: the terminal readyState
    // is reachable only through the firing block (interactive
    // -> DOMContentLoaded -> the obligation wait -> complete
    // -> window load), so "complete" witnesses the sequence.
    await Load156("https://example.com/lc156/plain");
    Check(S156("document.readyState") == "complete",
        "156: a scriptless document's readyState reaches complete (the firing point ran; pre-fix it stayed loading forever)");
    Check(S156("document.scripts.length") == "0",
        "156: the plain page really is scriptless (no script elements in the parsed document)");

    // -- Scriptless with a stylesheet and an image: the
    // pipelines' pre-pass collections are what serve a
    // scriptless document (the sheet applies), and the
    // lifecycle still completes. (Images are not waited on by
    // the lifecycle in this architecture -- the pass's own
    // recorded contract -- so the image asserts nothing; it
    // exercises the pipeline collection on this page shape.)
    await Load156("https://example.com/lc156/styled");
    Check(S156("document.readyState") == "complete",
        "156: a scriptless styled document's readyState reaches complete");
    view156.Relayout(1024);
    Check(S156("getComputedStyle(document.getElementById('t156')).marginTop") == "19px",
        "156: the scriptless page's linked sheet was collected and applies (19px)");

    // -- The control (the section 137 recorder shape): its
    // in-page record is the sequence the scriptless page
    // traverses through the same single firing point.
    await Load156("https://example.com/lc156/control");
    Check(S156("window.__rs.join(',')") == "loading,interactive,complete",
        "156: control: readyState reads loading during script execution, interactive at DOMContentLoaded, complete at load");
    Check(S156("window.__ev.join(',')") == "dcl-document,dcl-window,load",
        "156: control: DOMContentLoaded fires on the document, then on window, then window load fires (the existing event model's delivery)");
    Check(S156("document.readyState") == "complete",
        "156: control: the scripted page lands on the same terminal readyState as the scriptless page");

    // -- Inert scripts only (a text/plain data block): these
    // took the normal path even before the fix -- the early
    // return keyed on the parsed element count, not on
    // executability -- and the lifecycle was and stays
    // complete; the data block is never executed.
    await Load156("https://example.com/lc156/inert");
    Check(S156("document.readyState") == "complete" && S156("typeof window.__inertRan") == "undefined",
        "156: a page whose only script is an inert data block completes its lifecycle and never executes the block");

    // -- Module-only: also the normal path, before and after.
    await Load156("https://example.com/lc156/module");
    Check(S156("window.__mod") == "ran" && S156("document.readyState") == "complete",
        "156: a module-only page executes its module and completes its lifecycle");

    // -- The only script fails to fetch: the failure is
    // diagnosed and the lifecycle still completes (a failing
    // script never held the firing point).
    await Load156("https://example.com/lc156/failing");
    Check(S156("document.readyState") == "complete",
        "156: a page whose only script fails to fetch still completes its lifecycle");
    Check(view156.ScriptDiagnostics.Any(d => d.Contains("fetch failed")),
        "156: the failed fetch is diagnosed, not silent");

    // -- Scripts only inside a child frame: the frame's
    // document is not the parent's script list (child frames
    // carry no JS realm in this architecture -- the recorded
    // browsing-context limitation), so the parent document is
    // the scriptless case and its lifecycle must complete.
    await Load156("https://example.com/lc156/frame");
    Check(S156("document.readyState") == "complete" && S156("document.scripts.length") == "0",
        "156: a page whose only scripts are inside a child frame completes the parent lifecycle (the parent's list is empty)");

    Console.WriteLine("Scriptless lifecycle checks passed");
}
else Console.WriteLine("156: skipped (no Lexbor/JSC)");
    }
}
