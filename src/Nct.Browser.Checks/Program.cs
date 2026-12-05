using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

// Deterministic overlapping-navigation checks for the PageContext boundary.
// A fake fetcher with TaskCompletionSource gates holds individual stages
// (document fetch, stylesheet fetch, image fetch) open while a newer
// navigation runs to completion; the older navigation must then unwind as
// cancelled and must not have published or overwritten anything. A failed
// navigation must leave the last displayed page live (the decided policy).

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"CHECK FAILED: {name}");
    Console.WriteLine($"ok: {name}");
}

// Test isolation (Gate D completion, advisor's ruling on Report 9):
// the feature switches are process-global statics that individual
// sections override temporarily. Every override site saves the
// incoming value and restores it (in a finally where the site has
// one), so no section can silently change the regime later sections
// inherit - once the production defaults are on, restoring to a
// hardcoded false would do exactly that. The values captured here
// are the suite-start regime; CheckSwitchIsolation asserts it still
// holds at ordinary section boundaries after the override-heavy
// sections (102-115).
var suiteStartOwnerPump = BrowserPageView.OwnerPumpEnabled;
var suiteStartSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
var suiteStartOwnerInput = BrowserPageView.OwnerInputEnabled;
var suiteStartFragmentIndex = BrowserPageView.FragmentIndexEnabled;
void CheckSwitchIsolation(string at) => Check(
    BrowserPageView.OwnerPumpEnabled == suiteStartOwnerPump
    && BrowserPageView.SnapshotPaintEnabled == suiteStartSnapshotPaint
    && BrowserPageView.OwnerInputEnabled == suiteStartOwnerInput
    && BrowserPageView.FragmentIndexEnabled == suiteStartFragmentIndex,
    $"isolation: feature switches hold their suite-start values {at} " +
    $"(owner={BrowserPageView.OwnerPumpEnabled}/{suiteStartOwnerPump}, snapshot={BrowserPageView.SnapshotPaintEnabled}/{suiteStartSnapshotPaint}, " +
    $"input={BrowserPageView.OwnerInputEnabled}/{suiteStartOwnerInput}, index={BrowserPageView.FragmentIndexEnabled}/{suiteStartFragmentIndex})");

var traceCheck = new PipelineTrace(7);
var traceRoot = traceCheck.Start("navigation");
var traceChild = traceCheck.Start("request", traceRoot);
Check(traceCheck.Snapshot().Entries.Single(e => e.Id == traceChild).State == TraceState.Running, "pipeline trace exposes running child");
traceCheck.End(traceChild, TraceState.Failed, "test error");
traceCheck.CancelRunning();
var traceResult = traceCheck.Snapshot();
Check(traceResult.Entries.Single(e => e.Id == traceRoot).State == TraceState.Cancelled && traceResult.Entries.Single(e => e.Id == traceChild).Detail == "test error" && traceResult.ToText().Contains("  request [Failed]"), "pipeline trace retains hierarchy, errors and cancellation");

static async Task<bool> ThrowsAsync<TException>(Task task) where TException : Exception
{
    try { await task; return false; }
    catch (TException) { return true; }
}

static string PageText(BrowserPageView view) =>
    view.Document is { } document
        ? string.Concat(document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Text).Select(n => n.Text))
        : "";

// Cancellation remains effective after timer promotion, including between
// tasks in the same pump. These checks need no JavaScriptCore installation.
var scheduler = new JsTaskScheduler();
var timerFired = false;
var timerId = scheduler.Schedule(() => timerFired = true, TimeSpan.Zero);
scheduler.Post(() => scheduler.Cancel(timerId));
scheduler.RunDue(10, () => { });
Check(!timerFired && !scheduler.IsLive(timerId), "promoted timeout can be cancelled by an earlier task");
var intervalId = scheduler.Schedule(() => timerFired = true, TimeSpan.Zero, TimeSpan.FromSeconds(1));
scheduler.Post(() => scheduler.Cancel(intervalId));
scheduler.RunDue(10, () => { });
Check(!timerFired && !scheduler.IsLive(intervalId), "promoted interval can be cancelled by an earlier task");
var fired = 0;
scheduler.Schedule(() => fired++, TimeSpan.Zero);
scheduler.RunDue(10, () => { });
Check(fired == 1, "uncancelled timeout fires once");

var clock = new ManualClock();
var timed = new JsTaskScheduler(clock);
var order = new List<string>();
timed.Schedule(() => order.Add("late"), TimeSpan.FromSeconds(2));
timed.Schedule(() => order.Add("early"), TimeSpan.FromSeconds(1));
clock.Advance(TimeSpan.FromMilliseconds(999));
Check(timed.RunDue(10, () => { }) == 0, "timer waits until monotonic deadline");
clock.Advance(TimeSpan.FromMilliseconds(1001));
timed.RunDue(10, () => { });
Check(order.SequenceEqual(new[] { "early", "late" }), "timers run in deadline order with an injected clock");
timed.Schedule(() => order.Add("cancelled"), TimeSpan.FromSeconds(1));
timed.Post(() => order.Add("queued"));
timed.Clear();
clock.Advance(TimeSpan.FromSeconds(2));
Check(timed.RunDue(10, () => { }) == 0 && order.Count == 2 && timed.PendingCount == 0, "scheduler teardown clears tasks and timers");
var lifecycle = new PageContext(42, new Uri("https://example.test/"));
var lifetimeToken = lifecycle.Token;
Check(!lifecycle.Capabilities.Allows(PageCapability.Network) && !lifecycle.Capabilities.Allows(PageCapability.Shell), "page capability grants default to denied");
lifecycle.Cancel();
Check(lifetimeToken.IsCancellationRequested && !lifecycle.IsDisposed, "page cancellation signals work before disposal");
lifecycle.Dispose();
lifecycle.Dispose();
lifecycle.Cancel();
Check(lifecycle.IsDisposed && lifetimeToken.IsCancellationRequested, "page disposal and repeated teardown are safe");
var grants = new List<PageCapability> { PageCapability.Network };
var capabilities = new PageCapabilities(grants);
grants.Clear();
Check(capabilities.Allows(PageCapability.Network) && !capabilities.Allows(PageCapability.Debug), "capability grants are copied and unlisted capabilities denied");
var debugPolicy = new DebugAccessPolicy(new string('a', 32));
Check(debugPolicy.Allows("127.0.0.1:8797", null, new string('a', 32)), "debug access accepts an authorized local client");
Check(!debugPolicy.Allows("127.0.0.1:8797", null, null) && !debugPolicy.Allows("127.0.0.1:8797", null, new string('b', 32)) && !debugPolicy.Allows("example.test:8797", null, new string('a', 32)) && !debugPolicy.Allows("127.0.0.1:8797", "https://example.test", new string('a', 32)), "debug access rejects missing or wrong token, host and origin");

var transportHandler = new ResourceHandler();
IResourceFetcher transport = new PageFetcher(new HttpClient(transportHandler));
var transportUri = new Uri("https://example.test/start");
var response = await transport.FetchAsync(transportUri);
Check(response.StatusCode == 201 && response.FinalUri.Host == "final.test" && response.ContentType == "text/plain" && response.CharacterSet == "utf-8" && response.Bytes.SequenceEqual(new byte[] { 1, 2, 3 }), "resource transport preserves response metadata and bytes");
await transport.FetchAsync(transportUri, "POST", new byte[] { 4, 5 }, "application/octet-stream");
Check(transportHandler.Method == "POST" && transportHandler.ContentType == "application/octet-stream" && transportHandler.Body.SequenceEqual(new byte[] { 4, 5 }), "resource transport forwards method and body");
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    Check(await ThrowsAsync<OperationCanceledException>(transport.FetchAsync(transportUri, cancelled.Token)), "resource transport observes cancellation");
}
var redirectHandler = new RedirectHandler();
var redirectClient = new HttpClient(redirectHandler);
var checkedFetcher = new PageFetcher(redirectClient, redirectClient);
Check(await ThrowsAsync<UnauthorizedAccessException>(checkedFetcher.FetchCheckedAsync(new Uri("https://example.test/"), uri => { if (uri.Scheme != "https") throw new UnauthorizedAccessException(); })) && redirectHandler.Requests == 1, "redirect policy blocks insecure target before request");
foreach (var status in new[] { 302, 307 })
{
    var postRedirect = new PostRedirectHandler(status);
    var postClient = new HttpClient(postRedirect);
    var postFetcher = new PageFetcher(postClient, postClient);
    await postFetcher.FetchCheckedAsync(new Uri("https://example.test/start"), "POST", Encoding.UTF8.GetBytes("x=1"), "application/x-www-form-urlencoded", _ => { });
    Check(postRedirect.Seen.Count == 2 && postRedirect.Seen[0] == ("POST", "x=1") && postRedirect.Seen[1] == (status == 302 ? ("GET", "") : ("POST", "x=1")), $"checked POST redirect {status} preserves required method and body behavior");
}
var blockedPost = new RedirectHandler();
var blockedPostClient = new HttpClient(blockedPost);
var blockedPostFetcher = new PageFetcher(blockedPostClient, blockedPostClient);
Check(await ThrowsAsync<UnauthorizedAccessException>(blockedPostFetcher.FetchCheckedAsync(new Uri("https://example.test/"), "POST", Encoding.UTF8.GetBytes("x=1"), "application/x-www-form-urlencoded", uri => { if (uri.Scheme != "https") throw new UnauthorizedAccessException(); })) && blockedPost.Requests == 1, "checked POST blocks insecure redirect before sending body");

var fetcher = new FakeFetcher();
// Supplying the transport to the session alone also supplies document and
// subresource requests made by its view.
var networkGrant = new PageCapabilities([PageCapability.Network]);
var deniedView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
await deniedView.NavigateAsync(new Uri("https://c.test/"));
Check(deniedView.StyleDiagnostics.Any(d => d.Contains("capability is unavailable")), "ungranted page cannot fetch a stylesheet");
deniedView.Dispose();
var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), pageCapabilities: networkGrant);
using (var mixedView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()), pageCapabilities: networkGrant))
{
    await mixedView.NavigateAsync(new Uri("https://mixed.test/"));
    Check(mixedView.StyleDiagnostics.Any(d => d.Contains("Insecure page network request blocked")), "HTTPS page blocks an HTTP stylesheet request");
}

// ---- 1. Document stage: slow A, fast B. B publishes; A unwinds cancelled.
var navA = view.NavigateAsync(new Uri("https://a.test/"));
await fetcher.Arrived("https://a.test/");
await view.NavigateAsync(new Uri("https://b.test/"));
Check(PageText(view) == "page B", "fast navigation B published");
Check(view.CurrentUri?.Host == "b.test", "current URI is B");
fetcher.Release("https://a.test/");
Check(await ThrowsAsync<OperationCanceledException>(navA), "superseded document fetch unwinds as cancelled");
Check(PageText(view) == "page B" && view.CurrentGeneration == 2, "A did not overwrite B after release");

// ---- 2. Stylesheet stage: C's document lands, its sheet fetch is gated;
// D publishes meanwhile; C must not publish or add its sheet afterwards.
var navC = view.NavigateAsync(new Uri("https://c.test/"));
await fetcher.Arrived("https://c.test/c.css");
await view.NavigateAsync(new Uri("https://d.test/"));
Check(PageText(view) == "page D", "navigation D published while C collected styles");
fetcher.Release("https://c.test/c.css");
Check(await ThrowsAsync<OperationCanceledException>(navC), "superseded stylesheet stage unwinds as cancelled");
Check(PageText(view) == "page D" && view.AuthorSheetCount == 0, "C's stylesheet never reached the published page");

// ---- 3. Image stage: E's document lands and E publishes with its
// image still gated (progressive publication); F publishes meanwhile
// and replaces it. When E's gate releases, E's late image must not
// alter the page now displayed.
var navE = view.NavigateAsync(new Uri("https://e.test/"));
await fetcher.Arrived("https://e.test/e.png");
await view.NavigateAsync(new Uri("https://f.test/"));
Check(PageText(view) == "page F", "navigation F published while E collected images");
await navE; // E published and completed normally before F replaced it
fetcher.Release("https://e.test/e.png");
await Task.Delay(200);
Check(PageText(view) == "page F" && view.ImageCount == 0, "E's late image never reached the published page");

// A new image added after the initial collection is discovered at the next
// page task checkpoint, even when no JavaScript engine is installed.
{
    var lateFetcher = new FakeFetcher();
    using var lateView = new BrowserPageView(new BrowserSession(new FakeParser(), lateFetcher), lateFetcher, networkGrant);
    await lateView.NavigateAsync(new Uri("https://b.test/"));
    var added = lateView.Document!.CreateElement("img");
    lateView.Document.SetAttribute(added, "src", "https://e.test/e.png");
    lateView.Document.Insert(lateView.Document.DocumentNode.Children[0], added);
    var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    lateView.ContentChanged += () => { if (lateView.GetIntrinsicSize(added.Id) is not null) arrived.TrySetResult(); };
    lateView.PumpScriptTasks();
    await lateFetcher.Arrived("https://e.test/e.png").WaitAsync(TimeSpan.FromSeconds(10));
    lateFetcher.Release("https://e.test/e.png");
    await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Check(lateView.GetIntrinsicSize(added.Id) is not null, "late inserted image is discovered and decoded after a task checkpoint");
}

// ---- 4. Failure policy: a failed navigation keeps the last displayed page.
if (JavaScriptCoreEngine.IsAvailable)
{
    var lifecycleFetcher = new FakeFetcher();
    using var lifecycleView = new BrowserPageView(new BrowserSession(new FakeParser(), lifecycleFetcher), lifecycleFetcher, networkGrant);
    var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    lifecycleView.ContentChanged += () => { if (lifecycleView.ImageCount > 0) updated.TrySetResult(); };
    await lifecycleView.NavigateAsync(new Uri("https://lifecycle.test/"));
    await lifecycleFetcher.Arrived("https://e.test/e.png").WaitAsync(TimeSpan.FromSeconds(10));
    lifecycleFetcher.Release("https://e.test/e.png");
    await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Check(lifecycleView.ImageCount == 1, "DOMContentLoaded-inserted image is fetched and decoded");

    var replacementFetcher = new FakeFetcher();
    using var replacementView = new BrowserPageView(new BrowserSession(new FakeParser(), replacementFetcher), replacementFetcher, networkGrant);
    await replacementView.NavigateAsync(new Uri("https://lifecycle.test/"));
    await replacementFetcher.Arrived("https://e.test/e.png").WaitAsync(TimeSpan.FromSeconds(10));
    await replacementView.NavigateAsync(new Uri("https://f.test/"));
    await replacementFetcher.ImageCancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
    replacementFetcher.Release("https://e.test/e.png");
    Check(replacementView.CurrentUri?.Host == "f.test" && replacementView.ImageCount == 0, "replacement page excludes DOMContentLoaded image from old page");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - DOMContentLoaded image check not run");

// ---- 4. Failure policy: a failed navigation keeps the last displayed page.
var generationBefore = view.CurrentGeneration;
Check(await ThrowsAsync<HttpRequestException>(view.NavigateAsync(new Uri("https://g.test/"))), "failed navigation surfaces its exception");
Check(PageText(view) == "page F" && view.CurrentGeneration == generationBefore, "failed navigation left the displayed page live");
Check(view.LastNavigationError?.Contains("boom") == true, "failure recorded in LastNavigationError");

// ---- 5. LoadBytes publishes through the same boundary.
await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page L"));
Check(PageText(view) == "page L" && view.CurrentGeneration == generationBefore + 2, "LoadBytes published a new context");
Check(view.LastNavigationError is null, "successful navigation clears LastNavigationError");

// ---- 6. The layout snapshot identifies its context, version and viewport.
var layout = view.Relayout(800, 600);
Check(layout is not null && view.LayoutSnapshotInfo.Contains($"gen {view.CurrentGeneration}") && view.LayoutSnapshotInfo.Contains("800x600"),
    "layout snapshot identifies generation, document version and viewport");

// ---- 7. The JS scheduling contract (needs the real engine).
// Regime-aware (Gate D, Report 9): the contract asserted here is
// behavioural and is the SAME in both execution regimes - both due
// timers execute, each exactly once, applicable ordering preserved,
// promise checkpoints preserved, and a timeout or unexpected
// exception fails the section. What differs by regime is WHO may
// execute. Owner disabled: the harness's explicit pump is the
// executor. Owner enabled AND CLAIMED: execution is the owner's
// alone, and an external pump attempt must execute nothing. The
// regime is selected from ownership ACTUALLY CLAIMED - the context
// reaching OwnerLifecycleState.Claimed with the owner reporting
// HasClaimed, polled against a bound (a completion signal produced
// by the owner's own claim, not an arbitrary sleep) - never from
// the enable flag alone.
if (JavaScriptCoreEngine.IsAvailable)
{
    var scriptView = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);

    // True when the owner regime applies to the view's CURRENT
    // context: the flag is on and the owner has actually claimed.
    // Bounded: an enabled owner that never claims fails the caller.
    async Task<bool> OwnerClaimed7()
    {
        if (!BrowserPageView.OwnerPumpEnabled) return false;
        for (var i = 0; i < 1000; i++)
        {
            if (scriptView.CurrentContext is { } ctx7 && ctx7.OwnerState == OwnerLifecycleState.Claimed && ctx7.ExecutionOwner is { HasClaimed: true })
                return true;
            await Task.Delay(10);
        }
        return false;
    }
    // Bounded wait for a JS-observable condition; false on timeout.
    async Task<bool> WaitFor7(Func<bool> condition)
    {
        for (var i = 0; i < 1000; i++)
        {
            if (condition()) return true;
            await Task.Delay(10);
        }
        return condition();
    }

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__log = []; setTimeout(() => __log.push('t1'), 0); Promise.resolve().then(() => __log.push('m1')); setTimeout(() => __log.push('t2'), 0); __log.push('sync');" +
        "\ntext:scripted"));
    await scriptView.RunScriptsAsync();
    var claimed7a = await OwnerClaimed7();
    Check(!BrowserPageView.OwnerPumpEnabled || claimed7a,
        "7: with the owner enabled, the settled context is claimed by its owner (bounded claim signal, no arbitrary sleep)");
    var log7a = (string?)scriptView.Evaluate("__log.join(',')") ?? "";
    Check(log7a.StartsWith("sync,m1"),
        $"7: the microtask checkpoint drains after the script task, ahead of every timer (log: {log7a})");
    if (claimed7a)
        Check(scriptView.PumpScriptTasks() == 0,
            "7: an external pump attempt executes nothing once the owner has claimed (off-owner pumping is prohibited)");
    else
        Check(scriptView.PumpScriptTasks() == 2, "7: pump runs both due timers (owner disabled: the explicit pump is the executor)");
    Check(await WaitFor7(() => (string?)scriptView.Evaluate("__log.join(',')") == "sync,m1,t1,t2"),
        "7: both due timers execute, in due order after the checkpoint");
    await Task.Delay(150);
    Check((string?)scriptView.Evaluate("__log.join(',')") == "sync,m1,t1,t2",
        "7: each timer executed exactly once (the completed log is stable)");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__x = 0; const id = setTimeout(() => { __x = 1; }, 0); clearTimeout(id); setTimeout(() => { __x = 2; }, 0);"));
    await scriptView.RunScriptsAsync();
    var claimed7b = await OwnerClaimed7();
    Check(!BrowserPageView.OwnerPumpEnabled || claimed7b,
        "7: the reloaded context is claimed by its owner (clearTimeout scenario)");
    if (claimed7b)
        Check(scriptView.PumpScriptTasks() == 0,
            "7: an external pump attempt executes nothing in the claimed regime (clearTimeout scenario)");
    else
        scriptView.PumpScriptTasks();
    Check(await WaitFor7(() => (double?)scriptView.Evaluate("__x") == 2),
        "7: clearTimeout cancels; the surviving timer fires");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:setTimeout(() => { Promise.resolve().then(() => { globalThis.__y = 'done'; }); }, 0);"));
    await scriptView.RunScriptsAsync();
    var claimed7c = await OwnerClaimed7();
    Check(!BrowserPageView.OwnerPumpEnabled || claimed7c,
        "7: the reloaded context is claimed by its owner (timer-checkpoint scenario)");
    if (claimed7c)
        Check(scriptView.PumpScriptTasks() == 0,
            "7: an external pump attempt executes nothing in the claimed regime (timer-checkpoint scenario)");
    else
        scriptView.PumpScriptTasks();
    Check(await WaitFor7(() => (string?)scriptView.Evaluate("typeof __y !== 'undefined' ? __y : null") == "done"),
        "7: microtask checkpoint after a timer task");

    Check((bool?)scriptView.Evaluate("typeof window === 'object' && window === globalThis && typeof queueMicrotask === 'function'") == true,
        "window self-reference and queueMicrotask installed");
    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__o = []; queueMicrotask(() => __o.push('q')); Promise.resolve().then(() => __o.push('p'));"));
    await scriptView.RunScriptsAsync();
    Check((string?)scriptView.Evaluate("__o.join(',')") == "q,p", "queueMicrotask orders with promise continuations");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__n = 0; const iv = setInterval(() => { __n++; if (__n === 3) clearInterval(iv); }, 1);"));
    await scriptView.RunScriptsAsync();
    var claimed7d = await OwnerClaimed7();
    Check(!BrowserPageView.OwnerPumpEnabled || claimed7d,
        "7: the reloaded context is claimed by its owner (interval scenario)");
    for (var i = 0; i < 200 && (double?)scriptView.Evaluate("__n") < 3; i++) { if (!claimed7d) scriptView.PumpScriptTasks(); await Task.Delay(5); }
    Check((double?)scriptView.Evaluate("__n") == 3, "setInterval repeats and clearInterval stops it");

    // Teardown: a disposed engine runs nothing ever again.
    var engine = new JavaScriptCoreEngine();
    var teardownDoc = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:engine test"), null).Document;
    engine.BindDocument(teardownDoc);
    engine.Evaluate("globalThis.__z = 0; setTimeout(() => { __z = 1; }, 0);");
    Check(engine.PendingWorkCount == 1, "timer pending before teardown");
    engine.Dispose();
    Check(engine.RunTasks() == 0, "disposed engine pumps nothing");
    var threw = false;
    try { engine.Evaluate("__z"); } catch (ObjectDisposedException) { threw = true; }
    Check(threw, "disposed engine refuses evaluation; its timer can never fire");
    Console.WriteLine("Browser scheduling checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - scheduling checks not run");

// ---- 8. Bidi: ICU levels, and the engine's visual order cross-checked
// against ICU's own visual runs (not against the engine's own logic).
if (IcuBidiResolver.IsAvailable)
{
    var bResolver = new IcuBidiResolver();
    var bLtr = bResolver.Resolve("hello world", BidiParagraphDirection.Auto);
    Check(!bLtr.IsRightToLeft && bLtr.Levels.All(l => l == 0), "ICU: Latin paragraph resolves LTR, all levels 0");
    var bRtl = bResolver.Resolve("مرحبا بالعالم", BidiParagraphDirection.Auto);
    Check(bRtl.IsRightToLeft && bRtl.Levels.All(l => l == 1), "ICU: Arabic paragraph auto-resolves RTL, all levels 1");
    var bMixed = bResolver.Resolve("مرحبا hello 123", BidiParagraphDirection.RightToLeft);
    Check(bMixed.Levels[0] == 1 && bMixed.Levels[6] == 2 && bMixed.Levels[12] == 2, "ICU: in an RTL paragraph, Latin and digits embed at level 2");

    // View level: the same mixed paragraph through the whole pipebLine.
    // ICU's visual runs give the reference word order; the engine's line
    // fragments (listed in visual order, carrying logical offsets) must
    // agree with it.
    const string bMixedText = "مرحبا بالعالم hello";
    using var bView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await bView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:" + bMixedText));
    bView.Relayout(400, 300);
    var bLine = bView.Layout!.Lines.Single(l => l.Fragments.Count == 3);
    Check(string.Join(",", bLine.Fragments.Select(f => f.Text)) == "hello,بالعالم,مرحبا", "view: mixed paragraph displays in visual order");
    Check(string.Join(",", bLine.Fragments.Select(f => f.SourceOffset)) == "14,6,0", "view: visual fragments carry their logical source offsets");
    var bCharOrder = IcuBidiResolver.ReorderVisual(bResolver.Resolve(bMixedText, BidiParagraphDirection.Auto).Levels);
    var bWordOrder = new[] { 0, 6, 14 }.OrderBy(offset => Array.IndexOf(bCharOrder, offset)).ToArray();
    Check(bLine.Fragments.Select(f => f.SourceOffset).SequenceEqual(bWordOrder), "view: engine order matches ICU's own visual runs");

    // The number case: in "…بالعالم 123 test…", ICU gives the space after
    // 123 level 1, so 123 and test are separate level-2 runs and the
    // visual order places test left of 123 — as Chrome renders it.
    using var bView2 = new BrowserPageView(new BrowserSession(new FakeParser()));
    await bView2.LoadBytesAsync(Encoding.UTF8.GetBytes("text:مرحبا hello بالعالم 123 test نهاية الجملة"));
    bView2.Relayout(800, 300);
    var bLine2 = bView2.Layout!.Lines.Single(l => l.Fragments.Count == 7);
    Check(string.Join(",", bLine2.Fragments.Select(f => f.Text)) == "الجملة,نهاية,test,123,بالعالم,hello,مرحبا", "view: a number between Arabic and Latin orders as ICU and Chrome place it");
    Console.WriteLine("Browser bidi checks passed");
}
else Console.WriteLine("skip: ICU unavailable - bidi checks not run");

// ---- 9. Form controls: the host contract end to end. A text input and
// a button: initial state from the document, focus by click and by
// script, editing through the host key path, values visible to script
// through element.value, activation as the button's click event.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var cView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await cView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "input:hello\nbutton:Save\nscript:document.querySelector('button').addEventListener('click', () => { document.querySelector('p').textContent = 'saved ' + document.querySelector('input').value; });\ntext:waiting"));
    await cView.RunScriptsAsync();
    cView.Relayout(400, 300);
    var cControls = cView.GetControls();
    Check(cControls.Count == 2, "controls: the page reports its two controls (n=" + cControls.Count + ")");
    var cInput = cControls.Single(c => c.Kind == "TextInput");
    var cButton = cControls.Single(c => c.Kind == "Button");
    Check(cInput.Value == "hello" && cButton.Name == "Save", "controls: initial value and button label come from the document");
    Check(cInput.Box is { Width: > 50 } && cButton.Box is { Width: > 24 }, "controls: both controls have measured boxes");
    var cInBox = cInput.Box!.Value;
    var qBaseGd1 = cView.QueuedInputsProcessed + cView.QueuedInputsDiscarded;
    cView.DispatchClick(cInBox.X + cInBox.Width / 2, cInBox.Y + cInBox.Height / 2);
    await InputSettled(cView, qBaseGd1);
    Check(cView.FocusedControlId == cInput.NodeId, "controls: clicking the input focuses it");
    Check(cView.Evaluate("document.activeElement === document.querySelector('input')") as bool? == true, "controls: document.activeElement follows the host focus");
    Check(cView.InsertText("!"), "controls: insert text at the caret");
    Check(cView.Evaluate("document.querySelector('input').value") as string == "hello!", "controls: script reads the edited value through element.value");
    Check(cView.SendKey("Backspace"), "controls: backspace edits");
    Check(cView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "controls: the edit landed in the control state");
    cView.Evaluate("document.querySelector('input').value = 'abc'; document.querySelector('button').focus();");
    Check(cView.GetControls().Single(c => c.Kind == "TextInput").Value == "abc", "controls: script writes element.value into the state");
    Check(cView.FocusedControlId == cButton.NodeId, "controls: element.focus() moves the host focus");
    var cBtnBox = cButton.Box!.Value;
    var qBaseGd2 = cView.QueuedInputsProcessed + cView.QueuedInputsDiscarded;
    cView.DispatchClick(cBtnBox.X + cBtnBox.Width / 2, cBtnBox.Y + cBtnBox.Height / 2);
    await InputSettled(cView, qBaseGd2);
    Check(cView.Evaluate("document.querySelector('p').textContent") as string == "saved abc", "controls: button activation dispatches the click with the live value");
    Console.WriteLine("Browser control checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - control checks not run");

// ---- 10. offsetWidth / offsetHeight through the layout bridge --------
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var oView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await oView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"box\" style=\"width: 200px; height: 40px\"></div><p id=\"out\">pending</p>" +
        "<script>document.getElementById('out').textContent = 'w=' + document.getElementById('box').offsetWidth + ' h=' + document.getElementById('box').offsetHeight;</script>"));
    await oView.RunScriptsAsync();
    Check(oView.Evaluate("document.getElementById('out').textContent") as string == "w=200 h=40",
        "offset sizes: a script reads the laid-out border box through the layout bridge (layout ensured before scripts run)");
    oView.Evaluate("document.getElementById('box').style.width = '120px';");
    Check(oView.Evaluate("document.getElementById('box').style.width") as string == "120px",
        "style object: a camelCase property write lands in the inline style and reads back");
    oView.Relayout(1024);
    Check((double)(oView.Evaluate("document.getElementById('box').offsetWidth") ?? 0.0) == 120.0,
        "style object: the written width applies at the next layout");
    Console.WriteLine("Browser offset-size checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - offset-size checks not run");

// ---- 11. More control families on the same host: checkbox, radio
// (with group semantics), textarea, select. Same contract as section
// 9: classification and metrics through the provider, state in the
// page context, painting from the state, script facets through the
// bridge, activation as events.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var fView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "checkbox:0\nradio:grp:1\nradio:grp:0\ntextarea:note\nselect:1:Red,Green,Blue\n" +
        "script:document.querySelector('select').addEventListener('change', () => { document.querySelector('p').textContent = 'changed ' + document.querySelector('select').value; });\ntext:waiting"));
    await fView.RunScriptsAsync();
    fView.Relayout(400, 300);
    var fControls = fView.GetControls();
    Check(fControls.Count == 5, "families: the page reports five controls (n=" + fControls.Count + ")");
    var fCheck = fControls.Single(c => c.Kind == "Checkbox");
    var fRadios = fControls.Where(c => c.Kind == "Radio").ToArray();
    var fArea = fControls.Single(c => c.Kind == "TextArea");
    var fSelect = fControls.Single(c => c.Kind == "Select");
    Check(fCheck.Role == "checkbox" && fRadios[0].Role == "radio" && fArea.Role == "textbox" && fSelect.Role == "combobox", "families: roles map per kind");
    Check(fCheck.Checked == false && fRadios[0].Checked == true && fRadios[1].Checked == false, "families: initial checked states come from the document");
    Check(fArea.Value == "note", "families: a textarea's initial value is its text content");
    Check(fSelect.SelectedIndex == 1 && fSelect.Value == "Green", "families: a select starts on its selected option");
    Check(fCheck.Box is { Width: 13 } && fArea.Box is { Width: > 50 } && fSelect.Box is { Width: > 24 }, "families: host metrics size every family's box");
    async Task Click(ControlInfo c) { var b = c.Box!.Value; var qBase11 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded; fView.DispatchClick(b.X + b.Width / 2, b.Y + b.Height / 2); await InputSettled(fView, qBase11); }
    await Click(fCheck);
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == true, "families: clicking a checkbox toggles it");
    Check(fView.Evaluate("document.querySelectorAll('input')[0].checked") as bool? == true, "families: script reads the toggled state through .checked");
    await Click(fRadios[1]);
    var fRadiosAfter = fView.GetControls().Where(c => c.Kind == "Radio").ToArray();
    Check(fRadiosAfter[1].Checked == true && fRadiosAfter[0].Checked == false, "families: checking a radio unchecks its group");
    fView.Evaluate("document.querySelectorAll('input')[0].checked = false;");
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == false, "families: script writes .checked into the state");
    await Click(fArea);
    Check(fView.InsertText("!"), "families: the textarea takes inserted text");
    Check(fView.SendKey("Enter"), "families: Enter inserts a newline in a textarea");
    Check(fView.Evaluate("document.querySelector('textarea').value") as string == "note!\n", "families: the textarea value carries the edit and the newline");
    await Click(fSelect);
    Check(fView.GetPopup() is { Kind: "Select", Highlight: 1 }, "families: clicking a select opens its drop-down on the current option");
    Check(fView.SendKey("ArrowDown") && fView.GetPopup()?.Highlight == 2, "families: ArrowDown moves the popup highlight");
    Check(fView.SendKey("Enter"), "families: Enter chooses the highlighted option");
    var fSelectAfter = fView.GetControls().Single(c => c.Kind == "Select");
    Check(fSelectAfter.SelectedIndex == 2 && fSelectAfter.Value == "Blue", "families: choosing in the popup sets the selection");
    Check(fView.GetPopup() is null, "families: choosing closed the popup");
    Check(fView.Evaluate("document.querySelector('p').textContent") as string == "changed Blue", "families: the change event fires with the new value");
    Check(fView.SendKey("ArrowUp"), "families: ArrowUp moves the selection");
    Check(fView.GetControls().Single(c => c.Kind == "Select").SelectedIndex == 1, "families: the arrow-key selection landed");
    fView.Evaluate("document.querySelector('select').value = 'Red';");
    Check(fView.GetControls().Single(c => c.Kind == "Select").SelectedIndex == 0, "families: setting .value selects the matching option");
    fView.Evaluate("document.querySelector('select').selectedIndex = 2;");
    Check(fView.Evaluate("document.querySelector('select').value") as string == "Blue", "families: setting .selectedIndex moves the value");
    Console.WriteLine("Browser control-family checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - control-family checks not run");

// ---- 12. Form submission and constraint validation ------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    // GET submission: the successful-control data set, in order.
    var gFetch = new RecordingFetcher();
    using var gView = new BrowserPageView(new BrowserSession(new FakeParser(), gFetch), gFetch, networkGrant);
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/search\nninput:q:hello world\nncheck:flag:1\nnsubmit:go:Search\nendform\ntext:idle"));
    gView.Relayout(400, 300);
    var gSubmit = gView.GetControls().Single(c => c.Kind == "Button");
    var gBox = gSubmit.Box!.Value;
    var qBaseGd3 = gView.QueuedInputsProcessed + gView.QueuedInputsDiscarded;
    gView.DispatchClick(gBox.X + gBox.Width / 2, gBox.Y + gBox.Height / 2);
    await InputSettled(gView, qBaseGd3);
    Check(gView.LastSubmissionTask is not null, "submit: clicking a submit button starts a submission");
    await gView.LastSubmissionTask!;
    Check(gFetch.Requests.Count == 1 && gFetch.Requests[0].Url == "https://example.test:443/search?q=hello+world&flag=on&go=Search",
        "submit: the GET data set is the successful controls in order (" + (gFetch.Requests.Count > 0 ? gFetch.Requests[0].Url : "no request") + ")");
    Check(gView.CurrentUri?.OriginalString == "https://example.test:443/search?q=hello+world&flag=on&go=Search", "submit: the view navigated to the mutated action URL");

    // Validation gates submission.
    var vFetch = new RecordingFetcher();
    using var vView = new BrowserPageView(new BrowserSession(new FakeParser(), vFetch), vFetch, networkGrant);
    await vView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/join\nnreq:email\nnsubmit:go:Join\nscript:document.querySelector('input').addEventListener('invalid', () => { document.querySelector('p').textContent = 'invalid fired'; });\nendform\ntext:waiting"));
    await vView.RunScriptsAsync();
    vView.Relayout(400, 300);
    Check(vView.Evaluate("document.querySelector('form').checkValidity()") as bool? == false, "validation: an empty required field fails the form check");
    Check(vView.Evaluate("document.querySelector('input').validity.valueMissing") as bool? == true, "validation: validity.valueMissing is set");
    Check((vView.Evaluate("document.querySelector('input').validationMessage") as string)?.Length > 0, "validation: a message is provided");
    var vSubmit = vView.GetControls().Single(c => c.Kind == "Button");
    var vBox = vSubmit.Box!.Value;
    var qBaseGd4 = vView.QueuedInputsProcessed + vView.QueuedInputsDiscarded;
    vView.DispatchClick(vBox.X + vBox.Width / 2, vBox.Y + vBox.Height / 2);
    await InputSettled(vView, qBaseGd4);
    Check(vView.LastSubmissionTask is null && vFetch.Requests.Count == 0, "validation: an invalid form does not submit");
    Check(vView.Evaluate("document.querySelector('p').textContent") as string == "invalid fired", "validation: the invalid event fired");
    Check(vView.FocusedControlId == vView.GetControls().Single(c => c.Kind == "TextInput").NodeId, "validation: focus moved to the first invalid control");
    vView.Evaluate("document.querySelector('input').value = 'ada';");
    Check(vView.Evaluate("document.querySelector('form').checkValidity()") as bool? == true, "validation: filling the field passes");
    vView.Evaluate("document.querySelector('input').setCustomValidity('no good');");
    Check(vView.Evaluate("document.querySelector('input').validity.customError") as bool? == true, "validation: setCustomValidity sets customError");
    vView.Evaluate("document.querySelector('input').setCustomValidity('');");
    Check(vView.Evaluate("document.querySelector('input').validity.valid") as bool? == true, "validation: clearing the custom message restores validity");

    // Type mismatch for a typed input.
    using var eView = new BrowserPageView(new BrowserSession(new FakeParser(), new RecordingFetcher()), pageCapabilities: networkGrant);
    await eView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/x\nnemail:addr:not-an-email\nnsubmit:go:Go\nendform\ntext:x"));
    eView.Relayout(400, 300);
    Check(eView.Evaluate("document.querySelector('input').validity.typeMismatch") as bool? == true, "validation: a malformed email is a type mismatch");
    eView.Evaluate("document.querySelector('input').value = 'a@b.co';");
    Check(eView.Evaluate("document.querySelector('input').validity.typeMismatch") as bool? == false, "validation: a well-formed email passes");

    // POST submission, with a cancelable submit event.
    var pFetch = new RecordingFetcher();
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser(), pFetch), pFetch, networkGrant);
    await pView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formpost:https://example.test/save\nninput:a:1\nninput:b:two words\nnsubmit:s:Save\nscript:var armed = true; document.querySelector('form').addEventListener('submit', (e) => { if (armed) e.preventDefault(); });\nendform\ntext:x"));
    await pView.RunScriptsAsync();
    pView.Relayout(400, 300);
    var pSubmit = pView.GetControls().Single(c => c.Kind == "Button");
    var pBox = pSubmit.Box!.Value;
    var qBaseGd5 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd5);
    Check(pView.LastSubmissionTask is null && pFetch.Requests.Count == 0, "submit: a prevented submit event stops the submission");
    pView.Evaluate("armed = false;");
    var qBaseGd6 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd6);
    Check(pView.LastSubmissionTask is not null, "submit: an unprevented submit runs");
    await pView.LastSubmissionTask!;
    Check(pFetch.Requests.Count == 1 && pFetch.Requests[0].Method == "POST" && pFetch.Requests[0].Body == "a=1&b=two+words&s=Save",
        "submit: the POST body is the encoded data set (" + (pFetch.Requests.Count > 0 ? pFetch.Requests[0].Body : "no request") + ")");

    // Implicit submission: Enter in the form's only text control.
    var iFetch = new RecordingFetcher();
    using var iView = new BrowserPageView(new BrowserSession(new FakeParser(), iFetch), iFetch, networkGrant);
    await iView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/one\nninput:only:solo\nendform\ntext:x"));
    iView.Relayout(400, 300);
    var iInput = iView.GetControls().Single(c => c.Kind == "TextInput");
    var iBox = iInput.Box!.Value;
    var qBaseGd7 = iView.QueuedInputsProcessed + iView.QueuedInputsDiscarded;
    iView.DispatchClick(iBox.X + iBox.Width / 2, iBox.Y + iBox.Height / 2);
    await InputSettled(iView, qBaseGd7);
    Check(iView.SendKey("Enter"), "submit: Enter in a lone text control submits implicitly");
    await iView.LastSubmissionTask!;
    Check(iFetch.Requests.Count == 1 && iFetch.Requests[0].Url == "https://example.test:443/one?only=solo", "submit: the implicit submission carried the field");

    // Reset restores the document defaults.
    using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), new RecordingFetcher()), pageCapabilities: networkGrant);
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/r\nninput:name:default\nnreset:Reset\nendform\ntext:x"));
    rView.Relayout(400, 300);
    var rInput = rView.GetControls().Single(c => c.Kind == "TextInput");
    var rBox = rInput.Box!.Value;
    var qBaseGd8 = rView.QueuedInputsProcessed + rView.QueuedInputsDiscarded;
    rView.DispatchClick(rBox.X + rBox.Width / 2, rBox.Y + rBox.Height / 2);
    await InputSettled(rView, qBaseGd8);
    rView.InsertText("!");
    Check(rView.GetControls().Single(c => c.Kind == "TextInput").Value == "default!", "reset: the field was edited");
    var rReset = rView.GetControls().Single(c => c.Kind == "Button");
    var rResetBox = rReset.Box!.Value;
    var qBaseGd9 = rView.QueuedInputsProcessed + rView.QueuedInputsDiscarded;
    rView.DispatchClick(rResetBox.X + rResetBox.Width / 2, rResetBox.Y + rResetBox.Height / 2);
    await InputSettled(rView, qBaseGd9);
    Check(rView.GetControls().Single(c => c.Kind == "TextInput").Value == "default", "reset: the reset button restored the default value");
    Console.WriteLine("Browser form checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - form checks not run");

// ---- 13. The remaining input types and the popups --------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var tView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await tView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "range:vol:0:10:3\ncolor:tint:#FF0000\nfile:upload\ndate:when:2026-12-01\ntext:x"));
    tView.Relayout(500, 300);
    var tControls = tView.GetControls();
    var tRange = tControls.Single(c => c.Kind == "Range");
    var tColor = tControls.Single(c => c.Kind == "Color");
    var tFile = tControls.Single(c => c.Kind == "File");
    var tDate = tControls.Single(c => c.Kind == "TextInput");
    Check(tRange.Role == "slider" && tRange.Value == "3", "types: a range starts at its value attribute");
    Check(tColor.Value == "#ff0000", "types: a color value is normalized to lowercase #rrggbb");
    Check(tDate.Value == "2026-12-01", "types: a date input is a text-editable control carrying its value");
    var tRangeBox = tRange.Box!.Value;
    var qBaseGd10 = tView.QueuedInputsProcessed + tView.QueuedInputsDiscarded;
    tView.DispatchClick(tRangeBox.X + tRangeBox.Width - 1, tRangeBox.Y + tRangeBox.Height / 2);
    await InputSettled(tView, qBaseGd10);
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: clicking a range's right end sets it to max");
    Check(tView.SendKey("ArrowLeft"), "types: ArrowLeft steps a focused range down");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "9", "types: the step landed");
    tView.Evaluate("document.querySelectorAll('input')[0].value = '999';");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: a script-set range value is clamped");
    var tColorBox = tColor.Box!.Value;
    var qBaseGd11 = tView.QueuedInputsProcessed + tView.QueuedInputsDiscarded;
    tView.DispatchClick(tColorBox.X + tColorBox.Width / 2, tColorBox.Y + tColorBox.Height / 2);
    await InputSettled(tView, qBaseGd11);
    Check(tView.GetPopup() is { Kind: "Color", Highlight: 5 }, "types: clicking a color opens its palette on the current color");
    Check(tView.SendKey("ArrowDown") && tView.GetPopup()?.Highlight == 9, "types: the palette highlight moves by a row");
    Check(tView.SendKey("Enter"), "types: Enter chooses the palette color");
    Check(tView.GetControls().Single(c => c.Kind == "Color").Value == "#00ff00", "types: the chosen color landed");
    Check(tView.SetControlFile(tFile.NodeId, "notes.txt"), "types: a file can be chosen through the host");
    Check(tView.GetControls().Single(c => c.Kind == "File").Value == "C:\\fakepath\\notes.txt", "types: a file control reports the fakepath form");
    Check(tView.Evaluate("document.querySelectorAll('input')[2].value") as string == "C:\\fakepath\\notes.txt", "types: script reads the same fakepath value");

    // Hidden, range and file controls submit their values.
    var hFetch = new RecordingFetcher();
    using var hView = new BrowserPageView(new BrowserSession(new FakeParser(), hFetch), hFetch, networkGrant);
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/up\nhidden:token:s3cret\nrange:vol:0:10:4\nfile:upload\nnsubmit:go:Send\nendform\ntext:x"));
    hView.Relayout(500, 300);
    var hFile = hView.GetControls().Single(c => c.Kind == "File");
    hView.SetControlFile(hFile.NodeId, "notes.txt");
    var hSubmit = hView.GetControls().Single(c => c.Kind == "Button");
    var hBox = hSubmit.Box!.Value;
    var qBaseGd12 = hView.QueuedInputsProcessed + hView.QueuedInputsDiscarded;
    hView.DispatchClick(hBox.X + hBox.Width / 2, hBox.Y + hBox.Height / 2);
    await InputSettled(hView, qBaseGd12);
    await hView.LastSubmissionTask!;
    Check(hFetch.Requests.Count == 1 && hFetch.Requests[0].Url == "https://example.test:443/up?token=s3cret&vol=4&upload=notes.txt&go=Send",
        "types: hidden, range and file values submit (" + (hFetch.Requests.Count > 0 ? hFetch.Requests[0].Url : "no request") + ")");
    Console.WriteLine("Browser input-type checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - input-type checks not run");

// ---- 14. Text selection ----------------------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var sView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello\ntextarea:abcd\ntext:x"));
    sView.Relayout(400, 300);
    double SelStart(string selector) => (double)(sView.Evaluate($"document.querySelector('{selector}').selectionStart") ?? -1.0);
    double SelEnd(string selector) => (double)(sView.Evaluate($"document.querySelector('{selector}').selectionEnd") ?? -1.0);
    var sInput = sView.GetControls().Single(c => c.Kind == "TextInput");
    var sBox = sInput.Box!.Value;
    var qBaseGd13 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(sBox.X + sBox.Width / 2, sBox.Y + sBox.Height / 2);
    await InputSettled(sView, qBaseGd13);
    Check(SelStart("input") == 5 && SelEnd("input") == 5, "selection: focus puts the caret at the end");
    sView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(SelStart("input") == 1 && SelEnd("input") == 4, "selection: setSelectionRange lands");
    Check(sView.InsertText("a"), "selection: typing over a selection works");
    Check(sView.GetControls().Single(c => c.Kind == "TextInput").Value == "hao", "selection: typing replaced the selected range");
    Check(SelStart("input") == 2 && SelEnd("input") == 2, "selection: the caret collapsed after the inserted text");
    sView.Evaluate("document.querySelector('input').select();");
    Check(SelStart("input") == 0 && SelEnd("input") == 3, "selection: select() selects the whole value");
    Check(sView.SendKey("Backspace"), "selection: Backspace deletes a selection");
    Check(sView.GetControls().Single(c => c.Kind == "TextInput").Value == "", "selection: the selection was deleted");
    sView.InsertText("xy");
    sView.Evaluate("document.querySelector('input').setSelectionRange(0, 2);");
    Check(sView.SendKey("ArrowLeft") && SelStart("input") == 0 && SelEnd("input") == 0, "selection: a plain arrow collapses to the near edge");
    Check(sView.SendKey("Shift+ArrowRight") && SelStart("input") == 0 && SelEnd("input") == 1, "selection: Shift+Arrow extends the selection");
    sView.Evaluate("document.querySelector('input').selectionStart = 2;");
    Check(SelStart("input") == 2 && SelEnd("input") == 2, "selection: setting selectionStart moves the range");
    var sArea = sView.GetControls().Single(c => c.Kind == "TextArea");
    var sAreaBox = sArea.Box!.Value;
    var qBaseGd14 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(sAreaBox.X + sAreaBox.Width / 2, sAreaBox.Y + sAreaBox.Height / 2);
    await InputSettled(sView, qBaseGd14);
    sView.Evaluate("document.querySelector('textarea').setSelectionRange(1, 3);");
    sView.InsertText("Z");
    Check(sView.GetControls().Single(c => c.Kind == "TextArea").Value == "aZd", "selection: a textarea selection is replaced the same way");
    Console.WriteLine("Browser selection checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - selection checks not run");

// ---- 15. IME composition (page side) ----------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await mView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "input:hello\nscript:const log = (t) => { document.querySelector('p').textContent += t; }; document.querySelector('input').addEventListener('compositionstart', () => log('S')); document.querySelector('input').addEventListener('compositionupdate', () => log('U')); document.querySelector('input').addEventListener('compositionend', () => log('E'));\ntext:"));
    await mView.RunScriptsAsync();
    mView.Relayout(400, 300);
    var mInput = mView.GetControls().Single(c => c.Kind == "TextInput");
    var mBox = mInput.Box!.Value;
    var qBaseGd15 = mView.QueuedInputsProcessed + mView.QueuedInputsDiscarded;
    mView.DispatchClick(mBox.X + mBox.Width / 2, mBox.Y + mBox.Height / 2);
    await InputSettled(mView, qBaseGd15);
    mView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(mView.BeginComposition(), "ime: a composition begins on the focused input");
    Check(mView.UpdateComposition("XY"), "ime: the composition updates");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "ime: the value is untouched while composing");
    Check(!mView.InsertText("!"), "ime: direct text entry is refused during a composition");
    Check(mView.EndComposition(), "ime: the composition commits");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hXYo", "ime: the commit replaced the selected range");
    Check(mView.Evaluate("document.querySelector('p').textContent") as string == "SUE", "ime: compositionstart/update/end fired in order");
    Check(mView.BeginComposition() && mView.UpdateComposition("zz"), "ime: a second composition begins");
    Check(mView.SendKey("Escape"), "ime: Escape cancels the composition");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hXYo", "ime: the cancelled composition changed nothing");
    Console.WriteLine("Browser IME checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - IME checks not run");

// ---- 16. Submission refinements: bypass, form=, enctypes, direction, flip --
if (JavaScriptCoreEngine.IsAvailable)
{
    // selectionDirection
    using var dView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello"));
    dView.Relayout(400, 300);
    var dInput = dView.GetControls().Single(c => c.Kind == "TextInput");
    var dBox = dInput.Box!.Value;
    var qBaseGd16 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(dBox.X + dBox.Width / 2, dBox.Y + dBox.Height / 2);
    await InputSettled(dView, qBaseGd16);
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "none", "direction: a collapsed caret reads none");
    dView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "forward", "direction: anchor before caret reads forward");
    dView.Evaluate("document.querySelector('input').setSelectionRange(1, 4, 'backward');");
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "backward", "direction: setSelectionRange's backward leaves the caret at the start");
    Check((double)dView.Evaluate("document.querySelector('input').selectionStart")! == 1 && (double)dView.Evaluate("document.querySelector('input').selectionEnd")! == 4, "direction: the range itself is unchanged by direction");

    // form.submit() bypasses validation and the submit event. The
    // fetch is gated so the event assertion reads the submitting
    // page itself, before the landing page replaces it.
    var bFetch = new GatedSubmitFetcher();
    using var bView = new BrowserPageView(new BrowserSession(new FakeParser(), bFetch), bFetch, networkGrant);
    await bView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/bypass\nnreq:email\nnsubmit:go:Go\nscript:document.querySelector('form').addEventListener('submit', () => { document.querySelector('p').textContent = 'event fired'; });\nendform\ntext:idle"));
    await bView.RunScriptsAsync();
    bView.Relayout(400, 300);
    bView.Evaluate("document.querySelector('form').submit();");
    Check(bView.LastSubmissionTask is not null, "submit(): form.submit() submits despite the invalid field");
    Check(bView.Evaluate("document.querySelector('p').textContent") as string == "idle", "submit(): the submit event did not fire");
    bFetch.Release();
    await bView.LastSubmissionTask!;
    Check(bFetch.Requests.Count == 1 && bFetch.Requests[0].Contains("email="), "submit(): the data set went out (" + (bFetch.Requests.Count > 0 ? bFetch.Requests[0] : "none") + ")");

    // the form attribute associates an out-of-tree control
    var xFetch = new RecordingFetcher();
    using var xView = new BrowserPageView(new BrowserSession(new FakeParser(), xFetch), xFetch, networkGrant);
    await xView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formid:https://example.test/ext:f1\nnsubmit:go:Go\nendform\nxinput:f1:ext:outer"));
    xView.Relayout(400, 300);
    var xSubmit = xView.GetControls().Single(c => c.Kind == "Button");
    var xBox = xSubmit.Box!.Value;
    var qBaseGd17 = xView.QueuedInputsProcessed + xView.QueuedInputsDiscarded;
    xView.DispatchClick(xBox.X + xBox.Width / 2, xBox.Y + xBox.Height / 2);
    await InputSettled(xView, qBaseGd17);
    Check(xView.LastSubmissionTask is not null, "form=: clicking the in-form submit submits");
    await xView.LastSubmissionTask!;
    Check(xFetch.Requests.Count == 1 && xFetch.Requests[0].Url == "https://example.test:443/ext?go=Go&ext=outer",
        "form=: the out-of-tree control joined the data set in document order (" + (xFetch.Requests.Count > 0 ? xFetch.Requests[0].Url : "none") + ")");

    // multipart and text/plain encodings
    var mFetch = new RecordingFetcher();
    using var mView2 = new BrowserPageView(new BrowserSession(new FakeParser(), mFetch), mFetch, networkGrant);
    await mView2.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formmulti:https://example.test/up\nninput:a:1\nfile:doc\nnsubmit:go:Send\nendform"));
    mView2.Relayout(400, 300);
    var mFile = mView2.GetControls().Single(c => c.Kind == "File");
    mView2.SetControlFile(mFile.NodeId, "notes.txt");
    var mSubmit = mView2.GetControls().Single(c => c.Kind == "Button");
    var mBox2 = mSubmit.Box!.Value;
    var qBaseGd18 = mView2.QueuedInputsProcessed + mView2.QueuedInputsDiscarded;
    mView2.DispatchClick(mBox2.X + mBox2.Width / 2, mBox2.Y + mBox2.Height / 2);
    await InputSettled(mView2, qBaseGd18);
    await mView2.LastSubmissionTask!;
    var mReq = mFetch.Requests.Single();
    Check(mReq.ContentType is not null && mReq.ContentType.StartsWith("multipart/form-data; boundary=", StringComparison.Ordinal), "multipart: the content type carries a boundary");
    Check(mReq.Body is not null && mReq.Body.Contains("name=\"a\"\r\n\r\n1\r\n"), "multipart: the text part is well-formed");
    Check(mReq.Body is not null && mReq.Body.Contains("name=\"doc\"; filename=\"notes.txt\""), "multipart: the file part carries the chosen name");
    Check(mReq.Body is not null && mReq.Body.TrimEnd().EndsWith("--", StringComparison.Ordinal), "multipart: the body closes with the final boundary");

    var tFetch = new RecordingFetcher();
    using var tView2 = new BrowserPageView(new BrowserSession(new FakeParser(), tFetch), tFetch, networkGrant);
    await tView2.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formplain:https://example.test/plain\nninput:a:1\nninput:b:two words\nnsubmit:go:Send\nendform"));
    tView2.Relayout(400, 300);
    var tSubmit = tView2.GetControls().Single(c => c.Kind == "Button");
    var tBox2 = tSubmit.Box!.Value;
    var qBaseGd19 = tView2.QueuedInputsProcessed + tView2.QueuedInputsDiscarded;
    tView2.DispatchClick(tBox2.X + tBox2.Width / 2, tBox2.Y + tBox2.Height / 2);
    await InputSettled(tView2, qBaseGd19);
    await tView2.LastSubmissionTask!;
    var tReq = tFetch.Requests.Single();
    Check(tReq.ContentType == "text/plain" && tReq.Body == "a=1\r\nb=two words\r\ngo=Send\r\n", "text/plain: name=value lines, unencoded (" + (tReq.Body ?? "null").Replace("\r", "R").Replace("\n", "N") + ")");

    // popup flip geometry
    var anchor = new Nct.Layout.Rect(0, 700, 100, 30);
    var flipped = FragmentPainter.PopupGeometry(new PopupPaintInfo("n", ControlKind.Select, anchor, ["a", "b", "c", "d", "e"], 0, 0, 16, new FontFace("Arial"), 0, "list", 768));
    Check(Math.Abs(flipped.Rect.Y - 571) < 0.01, "flip: a list that would overflow flips above its anchor (y=" + flipped.Rect.Y + ")");
    var below = FragmentPainter.PopupGeometry(new PopupPaintInfo("n", ControlKind.Select, anchor, ["a", "b", "c", "d", "e"], 0, 0, 16, new FontFace("Arial"), 0, "list", 0));
    Check(Math.Abs(below.Rect.Y - 731) < 0.01, "flip: without a viewport height the list hangs below (y=" + below.Rect.Y + ")");
    Console.WriteLine("Browser submission-refinement checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - submission-refinement checks not run");

// ---- 17. Date/time popups ---------------------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await pView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "date:when:2026-12-15\nmonth:ym:2026-06\ntime:at:09:00\ndtl:stamp:2026-12-15T08:30"));
    pView.Relayout(500, 400);
    var pIds = pView.GetControls().Select(c => c.NodeId).ToArray(); // document order: date, month, time, datetime-local
    ControlInfo PC(int i) => pView.GetControls().First(c => c.NodeId == pIds[i]);
    var pDate = PC(0);
    var pBox = pDate.Box!.Value;
    var qBaseGd20 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd20);
    Check(pView.GetPopup() is { Form: "calendar", Cursor: "2026-12-15" }, "calendar: clicking a date input opens the calendar on its value");
    Check(pView.SendKey("ArrowRight"), "calendar: ArrowRight moves the day");
    Check(pView.GetPopup()?.Cursor == "2026-12-16", "calendar: the cursor is the 16th");
    pView.SendKey("Enter");
    Check(PC(0).Value == "2026-12-16", "calendar: Enter applies the cursor day");
    Check(pView.GetPopup() is null, "calendar: choosing closes the popup");

    var pMonth = PC(1);
    var pmBox = pMonth.Box!.Value;
    var qBaseGd21 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pmBox.X + pmBox.Width / 2, pmBox.Y + pmBox.Height / 2);
    await InputSettled(pView, qBaseGd21);
    Check(pView.GetPopup() is { Form: "month", Cursor: "2026-06" }, "month: clicking a month input opens the grid");
    pView.SendKey("ArrowDown");
    Check(pView.GetPopup()?.Cursor == "2026-10", "month: ArrowDown moves four months");
    pView.SendKey("Enter");
    Check(PC(1).Value == "2026-10", "month: Enter applies");

    var pTime = PC(2);
    var ptBox = pTime.Box!.Value;
    var qBaseGd22 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(ptBox.X + ptBox.Width / 2, ptBox.Y + ptBox.Height / 2);
    await InputSettled(pView, qBaseGd22);
    Check(pView.GetPopup() is { Form: "time", Highlight: 18 }, "time: the list opens on the current half hour");
    pView.SendKey("ArrowDown");
    pView.SendKey("Enter");
    Check(PC(2).Value == "09:30", "time: choosing the next half hour applies");

    var pDtl = PC(3);
    var pdBox = pDtl.Box!.Value;
    var qBaseGd23 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pdBox.X + pdBox.Width / 2, pdBox.Y + pdBox.Height / 2);
    await InputSettled(pView, qBaseGd23);
    Check(pView.GetPopup() is { Form: "calendar" }, "datetime-local: the calendar opens");
    pView.SendKey("ArrowRight");
    pView.SendKey("Enter");
    Check(PC(3).Value == "2026-12-16T08:30", "datetime-local: the date changes, the time is preserved");

    // a calendar CELL CLICK chooses that day (geometry shared with painting)
    var pDate2 = PC(0);
    var pBox2 = pDate2.Box!.Value;
    var qBaseGd24 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox2.X + pBox2.Width / 2, pBox2.Y + pBox2.Height / 2);
    await InputSettled(pView, qBaseGd24);
    var pPopup = pView.GetPopup()!;
    var pCursor = DateOnly.ParseExact(pPopup.Cursor!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    var pPaint = new PopupPaintInfo(pPopup.NodeId, ControlKind.TextInput, pBox2, [], 0, 0, 16, new FontFace("Arial"), 0, "calendar", 400, pPopup.Cursor);
    var (pRect, _) = FragmentPainter.PopupGeometry(pPaint);
    var m = FragmentPainter.CalendarMetrics();
    var pTarget = pCursor.AddDays(3);
    int pIndex = (pTarget.DayNumber - FragmentPainter.CalendarFirstCell(pCursor).DayNumber);
    double pClickX = pRect.X + m.Pad + m.Cell * (pIndex % 7) + m.Cell / 2;
    double pClickY = pRect.Y + m.Pad + m.Header + m.Weekday + m.Row * (pIndex / 7) + m.Row / 2;
    var qBaseGd25 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pClickX, pClickY);
    await InputSettled(pView, qBaseGd25);
    Check(PC(0).Value == "2026-12-19", "calendar: clicking a cell chooses that day (got " + PC(0).Value + ")");
    Console.WriteLine("Browser date/time popup checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - date/time popup checks not run");

// ---- 18. Week picker + file contents ----------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var wView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await wView.LoadBytesAsync(Encoding.UTF8.GetBytes("week:wk:2026-W51\nweek:ny:2027-W01"));
    wView.Relayout(500, 400);
    var wIds = wView.GetControls().Select(c => c.NodeId).ToArray();
    ControlInfo WC(int i) => wView.GetControls().First(c => c.NodeId == wIds[i]);
    var wBox = WC(0).Box!.Value;
    var qBaseGd26 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(wBox.X + wBox.Width / 2, wBox.Y + wBox.Height / 2);
    await InputSettled(wView, qBaseGd26);
    Check(wView.GetPopup() is { Form: "week", Cursor: "2026-12-16" }, "week: the calendar opens on the Wednesday of the value's week (cursor " + (wView.GetPopup()?.Cursor ?? "none") + ")");
    wView.SendKey("Enter");
    Check(WC(0).Value == "2026-W51", "week: choosing the cursor week round-trips the value");
    var wBox2 = WC(0).Box!.Value;
    var qBaseGd27 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(wBox2.X + wBox2.Width / 2, wBox2.Y + wBox2.Height / 2);
    await InputSettled(wView, qBaseGd27);
    wView.SendKey("ArrowDown"); // +7 days -> the next ISO week
    wView.SendKey("Enter");
    Check(WC(0).Value == "2026-W52", "week: a week later applies W52 (got " + WC(0).Value + ")");
    var nBox = WC(1).Box!.Value;
    var qBaseGd28 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(nBox.X + nBox.Width / 2, nBox.Y + nBox.Height / 2);
    await InputSettled(wView, qBaseGd28);
    Check(wView.GetPopup() is { Form: "week", Cursor: "2027-01-06" }, "week: 2027-W01's Wednesday is 2027-01-06, the week of Jan 4 (cursor " + (wView.GetPopup()?.Cursor ?? "none") + ")");
    wView.SendKey("Enter");
    Check(WC(1).Value == "2027-W01", "week: the ISO week-year survives the round trip");

    // file contents ride a multipart submission
    var fFetch = new RecordingFetcher();
    using var fView = new BrowserPageView(new BrowserSession(new FakeParser(), fFetch), fFetch, networkGrant);
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes("formmulti:https://example.test/up2\nfile:doc\nnsubmit:go:Send\nendform"));
    fView.Relayout(400, 300);
    var fFile = fView.GetControls().Single(c => c.Kind == "File");
    fView.SetControlFile(fFile.NodeId, "notes.txt", Encoding.UTF8.GetBytes("hello file contents"), "text/plain");
    var fSubmit = fView.GetControls().Single(c => c.Kind == "Button");
    var fBox = fSubmit.Box!.Value;
    var qBaseGd29 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(fBox.X + fBox.Width / 2, fBox.Y + fBox.Height / 2);
    await InputSettled(fView, qBaseGd29);
    await fView.LastSubmissionTask!;
    var fReq = fFetch.Requests.Single();
    Check(fReq.Body is not null && fReq.Body.Contains("filename=\"notes.txt\"\r\nContent-Type: text/plain\r\n\r\nhello file contents\r\n"),
        "file contents: the multipart part carries the media type and the bytes");
    Console.WriteLine("Browser week/file-content checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - week/file checks not run");


// ---- 19. Scheduling gaps: exception isolation and nested scheduling.
// A throwing task is recorded and never stops the pump; a timer
// callback may itself schedule timers and post tasks.
{
    var sched2 = new JsTaskScheduler();
    var seq = new List<string>();
    sched2.Post(() => throw new InvalidOperationException("boom"));
    sched2.Post(() => seq.Add("after-error"));
    sched2.Schedule(() => { seq.Add("outer"); sched2.Schedule(() => seq.Add("nested"), TimeSpan.Zero); sched2.Post(() => seq.Add("posted")); }, TimeSpan.Zero);
    Check(sched2.RunDue(10, () => { }) == 4 && seq.SequenceEqual(new[] { "after-error", "outer", "posted" }) && sched2.Errors.Count == 1,
        "w: throwing task isolated, pump continues, nested post runs in the same pump");
    Check(sched2.RunDue(10, () => { }) == 1 && seq.Count == 4 && seq[3] == "nested",
        "w: timer scheduled from a timer callback promotes on the next pump");
}

// ---- 20. Decoding boundary (no JavaScriptCore needed): the declared
// charset is honoured through the code-pages provider, a BOM never
// survives, and an unknown charset falls back to UTF-8.
Check(TextDecoding.DecodeBytes(new byte[] { 0x93, 0x94 }, "windows-1252") == "\u201C\u201D", "d: windows-1252 decodes through the provider");
Check(TextDecoding.DecodeBytes(new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }, "utf-8") == "A", "d: UTF-8 BOM stripped");
Check(TextDecoding.DecodeBytes(new byte[] { 0x41 }, "x-bogus-charset") == "A", "d: unknown charset falls back to UTF-8");
Check(TextDecoding.DecodeBytes(new byte[] { 0xFF, 0xFE, 0x41, 0x00 }, "utf-16") == "A", "d: UTF-16 charset decodes without a BOM");

if (JavaScriptCoreEngine.IsAvailable)
{
    // ---- 19b. Scheduling at the JS level: an exception in one timer
    // does not stop the next; timers nest.
    using var wView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await wView.NavigateAsync(new Uri("https://f.test/"));
    await wView.RunScriptsAsync();
    wView.Evaluate("window.__log = []; setTimeout(() => { throw new Error('task boom'); }, 0); setTimeout(() => window.__log.push('second'), 0); setTimeout(() => { window.__log.push('outer'); setTimeout(() => window.__log.push('nested'), 0); }, 0);");
    // Regime-aware (Gate D completion, Report 9): with the owner
    // claimed, the pump only signals it and the task runs on the
    // owner asynchronously; in the synchronous regime the pump is
    // the executor. Either way, wait (bounded) for the observable
    // outcome before asserting it.
    wView.PumpScriptTasks();
    wView.PumpScriptTasks();
    var wLog19b = false;
    for (var i = 0; i < 300 && !wLog19b; i++) { wLog19b = Equals(wView.Evaluate("window.__log.join(',')"), "second,outer,nested"); if (!wLog19b) await Task.Delay(10); }
    Check(wLog19b, "w: JS task exception isolated; nested timer runs");

    // ---- 20b. Teardown: a replaced page's pending timer never fires.
    using var tView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await tView.NavigateAsync(new Uri("https://f.test/"));
    await tView.RunScriptsAsync();
    tView.Evaluate("window.__fired = false; setTimeout(() => { window.__fired = true; }, 10);");
    await tView.NavigateAsync(new Uri("https://f.test/"));
    await tView.RunScriptsAsync();
    tView.PumpScriptTasks();
    Check(Equals(tView.Evaluate("typeof window.__fired"), "undefined"), "t: replaced page's timer and globals are gone with its context");

    // ---- 21. AbortController / AbortSignal (the Web IDL pilot).
    using var aView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await aView.NavigateAsync(new Uri("https://f.test/"));
    await aView.RunScriptsAsync();
    Check(Equals(aView.Evaluate("var c = new AbortController(); c.signal === c.signal"), true), "a: controller.signal identity is stable");
    Check(Equals(aView.Evaluate("c.signal.aborted"), false), "a: signal starts un-aborted");
    Check(Equals(aView.Evaluate("c.signal.reason === undefined"), true), "a: reason is undefined before abort");
    aView.Evaluate("window.__order = []; c.signal.addEventListener('abort', () => window.__order.push('one')); c.signal.addEventListener('abort', () => window.__order.push('two'), { once: true }); var removed = () => window.__order.push('removed'); c.signal.addEventListener('abort', removed); c.signal.removeEventListener('abort', removed); c.signal.onabort = () => window.__order.push('prop');");
    aView.Evaluate("c.abort(); c.abort();");
    Check(Equals(aView.Evaluate("window.__order.join(',')"), "one,two,prop"), "a: listeners fire once, in order, removal honoured, onabort last");
    Check(Equals(aView.Evaluate("c.signal.aborted && c.signal.reason.name"), "AbortError"), "a: default reason is an AbortError");
    aView.Evaluate("var c2 = new AbortController(); var mine = { code: 7 }; c2.abort(mine); window.__caught = null; try { c2.signal.throwIfAborted(); } catch (e) { window.__caught = e; }");
    Check(Equals(aView.Evaluate("window.__caught === mine && c2.signal.reason === mine"), true), "a: custom reason passes through throwIfAborted by identity");
    Check(Equals(aView.Evaluate("AbortSignal.abort().aborted"), true), "a: AbortSignal.abort() is born aborted");
    aView.Evaluate("window.__ts = AbortSignal.timeout(0);");
    Check(Equals(aView.Evaluate("window.__ts.aborted"), false), "a: timeout signal is not aborted synchronously");
    // Regime-aware (Gate D completion, Report 9): with the owner
    // claimed, the pump only signals it and the task runs on the
    // owner asynchronously; in the synchronous regime the pump is
    // the executor. Either way, wait (bounded) for the observable
    // outcome before asserting it.
    aView.PumpScriptTasks();
    var aTs21 = false;
    for (var i = 0; i < 300 && !aTs21; i++) { aTs21 = Equals(aView.Evaluate("window.__ts.aborted && window.__ts.reason.name"), "TimeoutError"); if (!aTs21) await Task.Delay(10); }
    Check(aTs21, "a: timeout aborts on the task queue with a TimeoutError");
    Console.WriteLine("Browser scheduling/teardown/abort checks passed");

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

// ---- 20c. A late stylesheet from a superseded navigation never
// reaches the published page (lexbor + a gated checked fetcher).
if (LexborHtmlParser.IsAvailable)
{
    var gated = new GatedStyleFetcher();
    using var gView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gated), gated, networkGrant);
    var lateNavA = gView.NavigateAsync(new Uri("https://late.test/a"));
    await gated.StyleRequested.Task;
    await gView.NavigateAsync(new Uri("https://late.test/b"));
    gated.ReleaseStyle();
    try { await lateNavA; } catch (OperationCanceledException) { }
    Check(gView.CurrentUri?.OriginalString == "https://late.test/b" && PageText(gView).Contains("page-b"),
        "t: superseded navigation with a late stylesheet unwinds; the newer page stands");
    Console.WriteLine("Browser late-stylesheet checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - late-stylesheet check not run");

// ---- 24. Preflight: snapshot contract, invalidation, coordinates,
// event-loop details -----------------------------------------------
// The typed snapshot names the published layout's inputs; painting
// and hit testing read the same LayoutResult it describes.
{
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await pView.NavigateAsync(new Uri("https://f.test/"));
    // Image collection completes on a background pass now; wait for
    // its revision bump before reading the snapshot's input identity.
    for (int i = 0; i < 100 && (pView.GetSnapshot()?.ImageRevision ?? 0) < 1; i++) await Task.Delay(20);
    pView.Relayout(400, 300);
    var snap = pView.GetSnapshot();
    Check(snap is not null && snap.Uri!.Contains("f.test") && snap.ViewportWidth == 400 && snap.FragmentCount == pView.Layout!.Fragments.Count && Math.Abs(snap.ContentHeight - pView.Layout.ContentHeight) < 0.01 && snap.DocumentVersion == pView.Document!.Version && snap.StyleRevision >= 1 && snap.ImageRevision >= 1, "snapshot: the typed snapshot describes the published layout and its inputs");
    var nodeIds = new HashSet<string>(pView.Document.Descendants(pView.Document.DocumentNode).Select(n => n.Id));
    Check(pView.Layout.Fragments.All(f => f.SourceNodeId is null || nodeIds.Contains(f.SourceNodeId)), "snapshot: every fragment with a source maps to a node of the current document");
    Check(pView.Layout.Fragments.Where(f => f.Text is not null).All(f => f.SourceNodeId is not null && nodeIds.Contains(f.SourceNodeId)), "snapshot: every text fragment carries its text node's id");
    var before = pView.GetSnapshot()!;
    try { await pView.NavigateAsync(new Uri("https://missing.test/")); } catch (HttpRequestException) { }
    var afterFail = pView.GetSnapshot()!;
    Check(afterFail.Generation == before.Generation && afterFail.Uri == before.Uri, "snapshot: a failed navigation preserves the published snapshot");

    // Resize is a layout input: a narrower viewport re-wraps.
    using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:one two three four five six seven eight nine ten eleven twelve"));
    var wide = rView.Relayout(400, 300)!;
    var narrow = rView.Relayout(120, 300)!;
    Check(rView.GetSnapshot()!.ViewportWidth == 120 && narrow.Lines.Count > wide.Lines.Count, "invalidation: resize re-wraps (lines " + wide.Lines.Count + " -> " + narrow.Lines.Count + ")");
}

// A gated image: publication no longer waits for it (progressive
// presentation). The page publishes with the image outstanding;
// when the gate releases and the background pass lands it, its
// intrinsic size drives the published geometry.
{
    var imgFetch = new GatedImageFetcher();
    using var iView = new BrowserPageView(new BrowserSession(new FakeParser(), imgFetch), imgFetch, networkGrant);
    var nav = iView.NavigateAsync(new Uri("https://img.test/"));
    await nav;
    Check(iView.CurrentUri is not null && iView.ImageCount == 0, "progressive: the page publishes while its image is still gated");
    var imgNode = iView.Document!.Descendants(iView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "img");
    // Lay out BEFORE arrival (the live app's first paint does this):
    // the snapshot must not pin the page to the no-image geometry.
    iView.Relayout(400, 300);
    var earlyFragment = iView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    Check(Math.Abs(earlyFragment.BorderBox.Width - 40) > 1, "progressive: pre-arrival geometry has no intrinsic size yet (" + earlyFragment.BorderBox.Width + "x" + earlyFragment.BorderBox.Height + ")");
    imgFetch.Release();
    for (int i = 0; i < 100 && iView.ImageCount == 0; i++) await Task.Delay(50);
    Check(iView.ImageCount == 1, "progressive: the gated image lands in the published page after release");
    iView.Relayout(400, 300);
    var imgFragment = iView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    Check(Math.Abs(imgFragment.BorderBox.Width - 40) < 0.6 && Math.Abs(imgFragment.BorderBox.Height - 20) < 0.6, "progressive: the late image's intrinsic size drives geometry (" + imgFragment.BorderBox.Width + "x" + imgFragment.BorderBox.Height + ")");
}

// Coordinates: hit testing reads the same snapshot the painter
// uses, and a display:none target leaves the hit surface.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var hView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:first para\ntext:second para"));
    hView.Relayout(400, 300);
    var p1 = hView.Document!.Descendants(hView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
    var textId = p1.Children[0].Id;
    var frag = hView.Layout!.Fragments.First(f => f.SourceNodeId == textId);
    var cx = frag.BorderBox.X + frag.BorderBox.Width / 2;
    var cy = frag.BorderBox.Y + frag.BorderBox.Height / 2;
    Check(hView.Layout.HitTest(cx, cy)?.SourceNodeId == textId, "coordinates: hit test at a fragment's centre returns its node");
    hView.Evaluate("document.querySelector('p').style.display = 'none'");
    hView.Relayout(400, 300);
    Check(!hView.Layout!.Fragments.Any(f => f.SourceNodeId == textId) && hView.Layout.HitTest(cx, cy)?.SourceNodeId != textId, "coordinates: a display:none target is not hittable");
}

// Event loop: nested microtasks drain fully at the checkpoint
// before any timer runs; an unhandled rejection neither throws
// nor breaks the engine.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await mView.NavigateAsync(new Uri("https://f.test/"));
    mView.Evaluate("window.__o = []; Promise.resolve().then(() => { window.__o.push('m1'); queueMicrotask(() => window.__o.push('m2')); Promise.resolve().then(() => window.__o.push('m3')); }); setTimeout(() => window.__o.push('t'), 0);");
    // Regime-aware (Tier-3 reconciliation): the instantaneous
    // readback assumed the microtask checkpoint drains inside
    // Evaluate; with the owner claimed the drain runs on the owner
    // and a readback can beat it. Wait (bounded) for the drained
    // state, asserting the order contract throughout: m1,m2,m3
    // first - a timer entry anywhere before them fails the wait.
    var mDrained = false;
    for (var i = 0; i < 300 && !mDrained; i++)
    {
        var mJoined = mView.Evaluate("window.__o.join(',')") as string;
        mDrained = mJoined == "m1,m2,m3" || (mJoined is not null && mJoined.StartsWith("m1,m2,m3,", StringComparison.Ordinal));
        if (!mDrained) await Task.Delay(10);
    }
    Check(mDrained, "event loop: nested microtasks drain at the checkpoint, before timers");
    // Regime-aware (Gate D completion, Report 9): with the owner
    // claimed, the pump only signals it and the task runs on the
    // owner asynchronously; in the synchronous regime the pump is
    // the executor. Either way, wait (bounded) for the observable
    // outcome before asserting it.
    mView.PumpScriptTasks();
    var mT = false;
    for (var i = 0; i < 300 && !mT; i++) { mT = mView.Evaluate("window.__o.join(',')") as string == "m1,m2,m3,t"; if (!mT) await Task.Delay(10); }
    Check(mT, "event loop: the timer runs after the checkpoint");
    Check(mView.Evaluate("Promise.reject(new Error('boom')); 1") is double one && one == 1, "event loop: an unhandled rejection does not throw out of evaluation");
    Check(mView.Evaluate("1 + 1") is double two && two == 2, "event loop: the engine still works after an unhandled rejection");
}
Console.WriteLine("Browser preflight checks passed");


// 25. First flight: performance.now, window.location (bridge-driven
// navigation, relative resolution), and <noscript> under scripting
// (lexbor parses its contents as inert text; the UA sheet hides the
// element; a style inside it must not reach the cascade).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var navView = new BrowserPageView(new BrowserSession(new FakeParser(), new NavStubFetcher()), pageCapabilities: networkGrant);
    await navView.NavigateAsync(new Uri("https://nav.test/start?x=1"));
    Check(navView.Evaluate("typeof performance.now()") as string == "number", "flight: performance.now exists");
    var now1 = (double)navView.Evaluate("performance.now()");
    var now2 = (double)navView.Evaluate("performance.now()");
    Check(now1 >= 0 && now2 >= now1, "flight: performance.now is monotonic");
    Check(navView.Evaluate("location.href") as string == "https://nav.test/start?x=1", "flight: location.href reads the final URL");
    Check(navView.Evaluate("location.pathname + location.search") as string == "/start?x=1", "flight: location parts");
    Check(navView.Evaluate("location.protocol + '//' + location.host") as string == "https://nav.test", "flight: location protocol and host");
    navView.Evaluate("location.assign('https://nav.test/two')");
    for (int i = 0; i < 40 && navView.CurrentUri?.ToString() != "https://nav.test/two"; i++) await Task.Delay(10);
    Check(navView.CurrentUri?.ToString() == "https://nav.test/two", "flight: location.assign navigates");
    navView.Evaluate("location.href = '/three'");
    for (int i = 0; i < 40 && navView.CurrentUri?.ToString() != "https://nav.test/three"; i++) await Task.Delay(10);
    Check(navView.CurrentUri?.ToString() == "https://nav.test/three", "flight: relative location.href resolves against the page URL");
    Console.WriteLine("flight location/performance checks passed");
    // Non-ASCII form data is UTF-8 percent-encoded (flight section 3).
    var encFetcher = new RecordingFetcher();
    using var encView = new BrowserPageView(new BrowserSession(new FakeParser(), encFetcher), encFetcher, networkGrant);
    await encView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/s\nninput:q:café ☕\nnsubmit:go:Go\nendform"));
    encView.Evaluate("document.querySelector('form').requestSubmit()");
    if (encView.LastSubmissionTask is { } encSubmission) await encSubmission;
    Check(encFetcher.Requests.Any(r => r.Url.Contains("q=caf%C3%A9+%E2%98%95")), "flight: non-ASCII query is UTF-8 percent-encoded");

    // Cookies (G12): the fetcher's jar backs document.cookie; scripts
    // set and read their own cookies, HttpOnly stays invisible to
    // script but present on the wire header.
    navView.Evaluate("document.cookie = 'nct=1; path=/'");
    Check(navView.Evaluate("document.cookie") as string == "nct=1", "flight: document.cookie round trip");
    Check(navView.Evaluate("navigator.cookieEnabled") as bool? == true, "flight: navigator.cookieEnabled");
    var navFetcher = new NavStubFetcher();
    Check(navFetcher.Cookies is not null, "flight: the fetcher owns a cookie jar");
    navFetcher.Cookies.SetCookies(new Uri("https://nav.test/"), "secret=abc; HttpOnly");
    Check(navFetcher.Cookies.GetCookieHeader(new Uri("https://nav.test/")).Contains("secret=abc"), "flight: HttpOnly cookie is in the wire header");
    Check(!navFetcher.Cookies.GetDocumentCookie(new Uri("https://nav.test/")).Contains("secret"), "flight: HttpOnly cookie is hidden from document.cookie");

    // A form submission's landing page runs its scripts through the
    // pipeline alone - no explicit RunScriptsAsync call.
    using var formScriptView = new BrowserPageView(new BrowserSession(new FakeParser(), new FormScriptFetcher()), pageCapabilities: networkGrant);
    await formScriptView.NavigateAsync(new Uri("https://fs.test/form"));
    formScriptView.Evaluate("document.querySelector('form').requestSubmit()");
    if (formScriptView.LastSubmissionTask is { } submission) await submission;
    Check(formScriptView.Document is not null && FlightCheckHelpers.TextOfDoc(formScriptView.Document).Contains("script ran"), "flight: the landing page's script ran via the pipeline");

}
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var nsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new NavStubFetcher()), pageCapabilities: networkGrant);
    await nsView.LoadBytesAsync(Encoding.UTF8.GetBytes("<html><body><noscript><style>p{display:none}</style><p>inside noscript</p></noscript><p id=\"real\">real content</p></body></html>"));
    var nsLayout = nsView.Relayout(400, 300);
    Check(nsLayout is not null && nsLayout.Fragments.Any(f => f.Text == "real"), "flight: content after noscript renders (its style stayed inert)");
    Check(nsLayout is not null && !nsLayout.Fragments.Any(f => f.Text == "inside"), "flight: noscript content does not render");
    Check(nsView.Evaluate("document.querySelector('noscript').textContent.includes('display:none')") as bool? == true, "flight: noscript text is preserved as text");
    Console.WriteLine("flight noscript checks passed");
}

// ---- 26. innerHTML: the setter parses through the same Lexbor
// fragment path as insertAdjacentHTML, so the new children are
// ordinary document nodes that lay out; the getter serializes the
// live subtree. (Before this, innerHTML was not wired at all: setting
// it was an expando no-op and the element stayed empty - height 0,
// no child fragments.)
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var hView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"host\"></div>" +
        "<script>document.getElementById('host').innerHTML = '<span id=\"kid\" style=\"font-size: 20px;\">Hello</span> world';</script>"));
    await hView.RunScriptsAsync();
    Check(hView.Evaluate("document.getElementById('host').children.length") as double? == 1,
        "innerHTML: the parsed element child lands in the document");
    Check(hView.Evaluate("document.getElementById('kid').textContent") as string == "Hello",
        "innerHTML: the fragment's elements are addressable and carry their content");
    Check(hView.Evaluate("document.getElementById('host').textContent") as string == "Hello world",
        "innerHTML: element and text children both arrive");
    hView.Relayout(1024);
    Check((hView.Evaluate("document.getElementById('host').offsetHeight") as double? ?? 0) >= 20,
        "innerHTML: the set children lay out (the host has the 20px line's height, not 0)");
    Check((hView.Evaluate("document.getElementById('host').innerHTML") as string ?? "").Contains("id=\"kid\""),
        "innerHTML: the getter serializes the live subtree, attributes included");
    hView.Evaluate("document.getElementById('host').innerHTML = '<b>New</b>';");
    Check(hView.Evaluate("document.getElementById('host').textContent") as string == "New",
        "innerHTML: setting again replaces the previous children");
    hView.Evaluate("document.getElementById('host').innerHTML = '';");
    hView.Relayout(1024);
    Check(hView.Evaluate("document.getElementById('host').offsetHeight") as double? == 0,
        "innerHTML: setting the empty string clears the children and the height");
    Console.WriteLine("Browser innerHTML checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - innerHTML checks not run");

// ---- 27. SVG geometry service (GEOMETRY-CONTRACT class 2): script
// getBBox() is answered by the paint layer's geometry service, not
// by layout fragments (SVG children have none, permanently).
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"plain\">x</div>" +
        "<svg width=\"200\" height=\"200\" viewBox=\"0 0 100 100\">" +
        "<rect id=\"r\" x=\"10\" y=\"20\" width=\"30\" height=\"40\"/>" +
        "<circle id=\"c\" cx=\"50\" cy=\"50\" r=\"10\"/>" +
        "<path id=\"p\" d=\"M0 0 Q 15 30 30 0\"/>" +
        "<g id=\"g\" transform=\"translate(100 0)\"><rect x=\"10\" y=\"20\" width=\"30\" height=\"40\"/></g>" +
        "<g id=\"outer\"><g transform=\"translate(100 0)\"><rect x=\"10\" y=\"20\" width=\"30\" height=\"40\"/></g></g>" +
        "<use id=\"u\" href=\"#r\" x=\"5\" y=\"5\"/>" +
        "<g id=\"wrap\"><svg width=\"100\" height=\"100\" viewBox=\"10 10 10 10\"><rect x=\"10\" y=\"10\" width=\"5\" height=\"5\"/></svg></g>" +
        "</svg>"));
    sView.Relayout(1024);
    double BBox(string id, string prop) => sView.Evaluate($"document.getElementById('{id}').getBBox().{prop}") as double? ?? double.NaN;
    bool Near(double a, double b) => Math.Abs(a - b) < 0.01;
    Check(Near(BBox("r", "x"), 10) && Near(BBox("r", "y"), 20) && Near(BBox("r", "width"), 30) && Near(BBox("r", "height"), 40), "svg geometry: a rect reports its geometry bounds");
    Check(Near(BBox("c", "x"), 40) && Near(BBox("c", "width"), 20), "svg geometry: a circle reports its bounding square");
    Check(Near(BBox("p", "width"), 30) && Near(BBox("p", "height"), 15), "svg geometry: a path reports tight curve bounds, not control-point bounds (h=" + BBox("p", "height") + ")");
    Check(Near(BBox("g", "x"), 10) && Near(BBox("g", "width"), 30), "svg geometry: a group's own transform is excluded from its local bounds");
    Check(Near(BBox("outer", "x"), 110), "svg geometry: a descendant's transform applies inside an ancestor's bounds");
    Check(Near(BBox("u", "x"), 15) && Near(BBox("u", "y"), 25), "svg geometry: a use reports the referenced bounds at its x/y");
    Check(Near(BBox("wrap", "x"), 0) && Near(BBox("wrap", "width"), 50), "svg geometry: a nested svg's contents map through its viewBox (x=" + BBox("wrap", "x") + ", w=" + BBox("wrap", "width") + ")");
    Check((sView.Evaluate("document.getElementById('plain').getBBox().width") as double? ?? -1) == 0, "svg geometry: a non-SVG element reads the defined zero rect");
    Console.WriteLine("Browser SVG geometry checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - SVG geometry checks not run");

// ---- 28. Dynamic selector state: the view feeds pointer and focus
// state into the cascade, so :hover/:focus rules restyle the page
// (asserted through the fragments' font sizes: the page default
// normally, 40px under the dynamic rule).
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var dView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>a:hover { font-size: 40px } input:focus { font-size: 40px }</style>" +
        "<p><a id=\"lnk\" href=\"https://example.test/\">linktext</a></p>" +
        "<p><input id=\"fld\" type=\"text\"></p>"));
    var dDoc = dView.Document!;
    var dLink = dDoc.GetElementById("lnk")!;
    var dInput = dDoc.GetElementById("fld")!;
    double HeightOf(LayoutResult? layout, string nodeId) => layout!.Fragments.Where(f => f.SourceNodeId == nodeId).Select(f => f.BorderBox.Height).DefaultIfEmpty(0).Max();
    var dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) < 24 && HeightOf(dLayout, dInput.Id) < 40, "dynamic state: no :hover/:focus styles before any interaction (link h=" + HeightOf(dLayout, dLink.Id) + ", input h=" + HeightOf(dLayout, dInput.Id) + ")");
    var dLinkFrag = dLayout!.Fragments.First(f => f.SourceNodeId == dLink.Id);
    Check(dView.PointerMoved(dLinkFrag.BorderBox.X + 2, dLinkFrag.BorderBox.Y + 2), "dynamic state: moving the pointer over the link reports a hover change");
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) > 35, "dynamic state: the :hover rule applies while the pointer is over the link (h=" + HeightOf(dLayout, dLink.Id) + ")");
    Check(dView.PointerExited(), "dynamic state: the pointer leaving reports a change");
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) < 24, "dynamic state: the :hover rule clears when the pointer leaves");
    var dInputFrag = dLayout!.Fragments.First(f => f.SourceNodeId == dInput.Id);
    var qBaseGd30 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(dInputFrag.BorderBox.X + 2, dInputFrag.BorderBox.Y + 2);
    await InputSettled(dView, qBaseGd30);
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dInput.Id) > 45, "dynamic state: clicking the input focuses it and the :focus rule applies (h=" + HeightOf(dLayout, dInput.Id) + ")");
    Console.WriteLine("Browser dynamic-state checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - dynamic-state checks not run");

// ---- 29. Concurrent resource work: fetches overlap with bounded
// parallelism, but stylesheet application keeps document order and
// duplicate image URLs fetch once per pass. The fetchers are built
// so sequential collection would deadlock: the first resource's
// response waits until the second has been requested.
{
    var orderFetch = new OrderFetcher();
    using var oView = new BrowserPageView(new BrowserSession(new FakeParser(), orderFetch), orderFetch, networkGrant);
    var navTask = oView.NavigateAsync(new Uri("https://order.test/"));
    var finished = await Task.WhenAny(navTask, Task.Delay(10000));
    Check(finished == navTask, "concurrency: stylesheet fetches overlap (sequential collection would deadlock)");
    await navTask;
    oView.Relayout(400, 300);
    var styled = oView.Layout!.Fragments.First(f => f.Text == "styled");
    Check(styled.Color == "#020202", "concurrency: the later stylesheet in document order wins, though it responded first (color=" + styled.Color + ")");

    var concFetch = new ConcurrencyFetcher();
    using var cView = new BrowserPageView(new BrowserSession(new FakeParser(), concFetch), concFetch, networkGrant);
    await cView.NavigateAsync(new Uri("https://conc.test/"));
    for (int i = 0; i < 100 && cView.ImageCount < 7; i++) await Task.Delay(50);
    Check(cView.ImageCount == 7, "concurrency: all seven image elements collected (count=" + cView.ImageCount + ")");
    Check(concFetch.Requests("https://conc.test/one.png") == 1, "concurrency: a duplicated image URL is fetched once per pass (requests=" + concFetch.Requests("https://conc.test/one.png") + ")");
    Check(concFetch.Peak >= 2 && concFetch.Peak <= 4, "concurrency: fetch parallelism is real and bounded at 4 (peak=" + concFetch.Peak + ")");
    Console.WriteLine("Browser concurrency checks passed");
}

// ---- 30. Snapshot coherence: work landing while a snapshot exists
// produces a NEW snapshot; the one already published to readers is
// not mutated underneath them.
{
    var cohFetch = new GatedImageFetcher();
    using var sView = new BrowserPageView(new BrowserSession(new FakeParser(), cohFetch), cohFetch, networkGrant);
    await sView.NavigateAsync(new Uri("https://img.test/"));
    var layoutA = sView.Relayout(400, 300)!;
    var snapA = sView.GetSnapshot()!;
    var imgNode = sView.Document!.Descendants(sView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "img");
    var fragA = layoutA.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    cohFetch.Release();
    for (int i = 0; i < 100 && sView.ImageCount == 0; i++) await Task.Delay(50);
    var layoutB = sView.Relayout(400, 300)!;
    var snapB = sView.GetSnapshot()!;
    Check(!ReferenceEquals(layoutA, layoutB), "coherence: the image arrival produced a new layout snapshot");
    Check(Math.Abs(fragA.BorderBox.Width - 40) > 1 && Math.Abs(layoutA.Fragments.First(f => f.SourceNodeId == imgNode.Id).BorderBox.Width - fragA.BorderBox.Width) < 0.01,
        "coherence: the earlier snapshot still describes the pre-arrival geometry");
    Check(snapB.ImageRevision > snapA.ImageRevision && Math.Abs(layoutB.Fragments.First(f => f.SourceNodeId == imgNode.Id).BorderBox.Width - 40) < 0.6,
        "coherence: the new snapshot names the newer image revision and carries the intrinsic size");
    Console.WriteLine("Browser snapshot-coherence checks passed");
}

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
        Check(serverB.Requests.Count == 1 && serverB.Requests[0].Cookie is null, "fetch subset: the cross-origin request WAS sent (CORS protects reading) but carried no cookies");
        Check(await Result("redirCross") == "err", "fetch subset: a cross-origin redirect target without a grant rejects");
        Check(serverB.Requests.Count == 1 && serverB.Requests.All(r => r.Cookie is null), "fetch subset: the cross-origin redirect hop is denied BEFORE sending (per-hop CORS is unimplemented — de635ea); only the direct request reached the other origin, credential-free");
        Check(await Result("setCookie") == "ok:200", "fetch subset: the cookie-setting fetch succeeds");
        Check(await Result("redirSame") == "ok:200:a-data", "fetch subset: a same-origin redirect resolves");
        Check(serverA.Requests.Any(r => r.Path == "/data" && r.Cookie is not null && r.Cookie.Contains("sid=abc")),
            "fetch subset: the session cookie rides the same-origin redirect's second request");
        Check(await Result("scheme") == "err", "fetch subset: an https URL on an http origin rejects (scheme is part of the origin)");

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

// ---- 32. Relayout revision capture: a layout that runs WHILE an
// image is accepted must not record the new revision as laid out —
// its boxes never saw the image, and pinning the revision would
// freeze the pre-arrival geometry as current (the gated-probe flake
// of 2026-12-01: fast_pre stayed 0x0 whenever acceptance landed
// mid-layout). Stress the interleaving; the settled layout must
// always carry the intrinsic size.
{
    for (int iter = 0; iter < 25; iter++)
    {
        var raceFetch = new GatedImageFetcher();
        using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), raceFetch), raceFetch, networkGrant);
        await rView.NavigateAsync(new Uri("https://img.test/"));
        using var stop = new CancellationTokenSource();
        var spin = Task.Run(() => { while (!stop.IsCancellationRequested) rView.Relayout(400, 300); });
        raceFetch.Release();
        for (int i = 0; i < 200 && rView.ImageCount == 0; i++) await Task.Delay(5);
        stop.Cancel();
        await spin;
        var settled = rView.Relayout(400, 300)!;
        var rImg = rView.Document!.Descendants(rView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "img");
        var frag = settled.Fragments.First(f => f.SourceNodeId == rImg.Id);
        Check(Math.Abs(frag.BorderBox.Width - 40) < 0.6, $"relayout race (iter {iter}): the settled layout carries the intrinsic size, never a revision-pinned stale one");
    }
    Console.WriteLine("Browser relayout-race checks passed");
}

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
        Check(await CResult("redirToA") == "err", "cors: a redirect chain that changes origin rejects before the hop is sent (de635ea restriction, documented in docs/cors-design.md — supersedes the earlier chain-resolves behavior)");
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

// ---- 35. URL / origin audit against the URL Standard. Each case
// names the WHATWG behaviour and asserts NCT matches it, either in
// PageOrigin's normalization or in the recorded .NET Uri behaviour
// the codebase relies on. Cases where .NET diverges and NCT does
// NOT compensate are recorded in docs/standards-backlog.md, not
// asserted away.
{
    // IPv4 forms: one address, many spellings (URL Standard,
    // IPv4 parser). System.Uri keeps the spellings distinct; the
    // origin must not.
    Check(PageOrigin.SameOrigin(new Uri("http://0x7f.1/"), new Uri("http://127.0.0.1/")), "url audit: 0x7f.1 is 127.0.0.1");
    Check(PageOrigin.SameOrigin(new Uri("http://2130706433/"), new Uri("http://127.0.0.1/")), "url audit: 2130706433 is 127.0.0.1");
    Check(PageOrigin.SameOrigin(new Uri("http://0177.0.0.1/"), new Uri("http://127.0.0.1/")), "url audit: 0177.0.0.1 is 127.0.0.1 (octal)");
    Check(PageOrigin.SameOrigin(new Uri("http://127.1/"), new Uri("http://127.0.0.1/")), "url audit: 127.1 is 127.0.0.1 (last part fills)");
    Check(PageOrigin.Serialize(new Uri("http://0x7f.1/")) == "http://127.0.0.1", "url audit: IPv4 forms serialize canonically");
    Check(PageOrigin.Of(new Uri("http://256.0.0.1/")) is null, "url audit: an out-of-range IPv4 part establishes no origin (a browser fails the URL)");
    Check(PageOrigin.Of(new Uri("http://1.2.3.4.5/")) is null, "url audit: five IPv4 parts establish no origin");
    Check(PageOrigin.Of(new Uri("http://127.0.0.1./")) is not null && PageOrigin.SameOrigin(new Uri("http://127.0.0.1./"), new Uri("http://127.0.0.1/")),
        "url audit: a trailing dot on an IPv4 host is one empty label, dropped");
    Check((await HostAddressResolver.ResolveAsync("0x7f.1"))[0].Equals(IPAddress.Parse("127.0.0.1")),
        "url audit: the address resolver parses IPv4 forms itself (the gate never asks DNS to guess them)");
    Check(await ThrowsAsync<UriFormatException>(HostAddressResolver.ResolveAsync("999.1")),
        "url audit: an invalid IPv4-form host fails closed in resolution instead of falling back to DNS");

    // Host normalization: case, IDN, percent-encoding, userinfo.
    Check(PageOrigin.SameOrigin(new Uri("http://BÜCHER.de/"), new Uri("http://xn--bcher-kva.de/")),
        "url audit: a Unicode host and its punycode form are one origin");
    Check(PageOrigin.Serialize(new Uri("http://bücher.de/")) == "http://xn--bcher-kva.de",
        "url audit: IDN hosts serialize as punycode");
    Check(!Uri.TryCreate("http://%65xample.com/", UriKind.Absolute, out _),
        "url audit: a percent-encoded host is rejected by .NET Uri parsing outright (WHATWG would decode it to example.com — a recorded fail-closed divergence, see the standards backlog)");
    Check(PageOrigin.SameOrigin(new Uri("http://user:pass@a.test/"), new Uri("http://a.test/")),
        "url audit: userinfo is not part of an origin");
    Check(PageOrigin.SameOrigin(new Uri("HTTP://A.TEST/"), new Uri("http://a.test/")),
        "url audit: scheme and host case fold");

    // Ports: defaults fold, everything else distinguishes.
    Check(PageOrigin.SameOrigin(new Uri("http://a.test:080/"), new Uri("http://a.test/")),
        "url audit: a zero-padded default port folds away");
    Check(!PageOrigin.SameOrigin(new Uri("http://a.test:0/"), new Uri("http://a.test/"))
        && PageOrigin.Serialize(new Uri("http://a.test:0/")) == "http://a.test:0",
        "url audit: port 0 is a real (non-default) port");
    Check(!Uri.TryCreate("http://a.test:99999/", UriKind.Absolute, out _),
        "url audit: an out-of-range port fails URL parsing in .NET, as in the URL Standard (the bridge reports it unresolvable)");
    Check(!Uri.TryCreate("http:///path", UriKind.Absolute, out var hostless) || PageOrigin.Of(hostless) is null,
        "url audit: hostless special-scheme URLs establish no origin (.NET rejects them at parse; anything hostless that parses still gets no origin)");
    Console.WriteLine("Browser URL/origin audit checks passed");
}

// ---- 36. Labels: association (explicit for / implicit nesting),
// activation forwarding through the click path, and the accessible
// name. Association reads the live document, so dynamic for/id
// changes resolve on demand. Event order follows the HTML
// activation behaviour: the label's click, then the control's
// click, then input/change.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var lView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await lView.LoadBytesAsync(Encoding.UTF8.GetBytes("""
        <label id="lab1" for="cb1">Agree</label><input type="checkbox" id="cb1">
        <label>Subscribe <input type="checkbox" id="cb2"></label>
        <label for="missing">Missing</label><input type="checkbox" id="cb3">
        <label for="dv">Not labelable</label><div id="dv">x</div>
        <label for="cb5">First</label><label for="cb5">Second</label><input type="checkbox" id="cb5">
        <label>Name <input type="text" id="tx1" value="v"></label>
        <input type="checkbox" id="dcb" disabled><label for="dcb">Disabled</label>
        <label for="dup">Dup</label><input type="checkbox" id="dup" data-x="first"><input type="checkbox" id="dup" data-x="second">
        <input type="text" id="al" aria-label="Aria Name"><label for="al">Label Name</label>
        <span id="ref1">Ref</span> <span id="ref2">Name</span><input type="text" id="lb" aria-labelledby="ref1 ref2"><label for="lb">Other</label>
        <label id="pdl" for="cb6">Prevent</label><input type="checkbox" id="cb6">
        <script>
          window.__log = [];
          document.getElementById('lab1').addEventListener('click', () => window.__log.push('click@lab1'));
          for (const t of ['click', 'input', 'change']) document.getElementById('cb1').addEventListener(t, () => window.__log.push(t + '@cb1'));
          document.getElementById('pdl').addEventListener('click', e => e.preventDefault());
        </script>
        """));
    await lView.RunScriptsAsync();
    var lDoc = lView.Document!;
    BrowserDocument.Node ById(string id) => lDoc.Descendants(lDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    BrowserDocument.Node LabelAt(int i) => lDoc.Descendants(lDoc.DocumentNode).Where(n => n.Name == "label").ElementAt(i);
    async Task ClickInside(BrowserDocument.Node node)
    {
        var lay = lView.Relayout(800, 600)!;
        var ids = new HashSet<string>(lDoc.Descendants(node).Select(d => d.Id)) { node.Id };
        var f = lay.Fragments.First(fr => fr.SourceNodeId is not null && ids.Contains(fr.SourceNodeId));
        var qBaseGd31 = lView.QueuedInputsProcessed + lView.QueuedInputsDiscarded;
        lView.DispatchClick(f.BorderBox.X + f.BorderBox.Width / 2, f.BorderBox.Y + f.BorderBox.Height / 2);
        await InputSettled(lView, qBaseGd31);
    }
    async Task ClickNode(BrowserDocument.Node node)
    {
        var lay = lView.Relayout(800, 600)!;
        var f = lay.Fragments.First(fr => fr.SourceNodeId == node.Id);
        var qBaseGd32 = lView.QueuedInputsProcessed + lView.QueuedInputsDiscarded;
        lView.DispatchClick(f.BorderBox.X + f.BorderBox.Width / 2, f.BorderBox.Y + f.BorderBox.Height / 2);
        await InputSettled(lView, qBaseGd32);
    }
    string NameOf(string id) => lView.GetControls().Single(c => c.NodeId == ById(id).Id).Name;
    bool CheckedOf(string id) => lView.Evaluate($"document.getElementById('{id}').checked") as bool? == true;

    // Association through the script surface.
    Check(lView.Evaluate("document.getElementById('lab1').control === document.getElementById('cb1')") as bool? == true,
        "labels: an explicit for resolves to its control");
    Check(lView.Evaluate("document.querySelectorAll('label')[1].control === document.getElementById('cb2')") as bool? == true,
        "labels: implicit association takes the nested control");
    Check(lView.Evaluate("document.querySelectorAll('label')[2].control === null") as bool? == true,
        "labels: an unresolvable for has no labeled control (no implicit fallback)");
    Check(lView.Evaluate("document.querySelectorAll('label')[3].control === null") as bool? == true,
        "labels: a for pointing at a non-labelable element resolves to null");
    Check(lView.Evaluate("document.querySelectorAll('label')[8].control.getAttribute('data-x')") as string == "first",
        "labels: duplicate ids resolve to the first in tree order");
    Check(lView.Evaluate("document.getElementById('cb5').labels.length") as double? == 2,
        "labels: a control with two labels reports both");
    Check(lView.Evaluate("document.getElementById('cb3').labels.length") as double? == 0,
        "labels: an unlabeled control reports none");

    // Accessible names (the internal snapshot behind /controls).
    Check(NameOf("cb1") == "Agree", "labels: the label text names its control");
    Check(NameOf("cb5") == "First Second", "labels: multiple labels concatenate in tree order");
    Check(NameOf("tx1") == "Name", "labels: an implicit label names its control, its own subtree excluded");
    Check(NameOf("al") == "Aria Name", "labels: aria-label beats the label element");
    Check(NameOf("lb") == "Ref Name", "labels: aria-labelledby beats the label element");

    // Activation forwarding: click the label, the control activates.
    await ClickInside(ById("lab1"));
    Check(CheckedOf("cb1"), "labels: clicking the label toggles the checkbox");
    Check(lView.FocusedControlId == ById("cb1").Id, "labels: clicking the label focuses the control");
    Check(lView.Evaluate("window.__log.join(',')") as string == "click@lab1,click@cb1,input@cb1,change@cb1",
        "labels: event order is the label's click, the control's click, then input/change");
    await ClickInside(ById("lab1"));
    Check(!CheckedOf("cb1"), "labels: a second label click toggles back");

    // Implicit forwarding, and no duplication on a direct click.
    await ClickInside(LabelAt(1));
    Check(CheckedOf("cb2"), "labels: clicking an implicit label's text toggles its checkbox");
    await ClickNode(ById("cb2"));
    Check(!CheckedOf("cb2"), "labels: clicking the control itself activates exactly once");

    // Implicit label focuses a text control.
    await ClickInside(LabelAt(6));
    Check(lView.FocusedControlId == ById("tx1").Id, "labels: clicking a text control's label focuses it");

    // preventDefault on the label's click stops the forwarding.
    await ClickInside(ById("pdl"));
    Check(!CheckedOf("cb6"), "labels: a prevented label click does not forward");

    // A disabled control takes no forwarding and no focus (the
    // click itself still lands on the label and clears control
    // focus, as a click on non-focusable content does).
    await ClickInside(LabelAt(7));
    Check(lView.FocusedControlId != ById("dcb").Id && !CheckedOf("dcb"),
        "labels: a disabled control's label click activates and focuses nothing");

    // Dynamic association: retarget for, then break it.
    lView.Evaluate("document.getElementById('lab1').setAttribute('for', 'cb3')");
    Check(lView.Evaluate("document.getElementById('lab1').control === document.getElementById('cb3')") as bool? == true,
        "labels: a changed for retargets the association");
    await ClickInside(ById("lab1"));
    Check(CheckedOf("cb3"), "labels: activation follows the retargeted for");
    lView.Evaluate("document.getElementById('cb3').setAttribute('id', 'cb3x')");
    Check(lView.Evaluate("document.getElementById('lab1').control === null") as bool? == true,
        "labels: renaming the target's id dissolves the association");
    Console.WriteLine("Browser label checks passed");
}
else Console.WriteLine("Browser label checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 37. Control metrics calibration: the host's intrinsic sizes
// compose with the UA sheet's control defaults (13.3333px control
// font, per-kind padding/border/box-sizing) to land on Chrome's
// measured boxes. Sizes asserted here are Chrome for Testing's at
// the default control font; the geometry suite (metrics-reduced,
// forms, controls) holds the full comparison.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await mView.LoadBytesAsync(Encoding.UTF8.GetBytes("""
        <div><input type="text" id="t1"></div>
        <div><button id="btn">Save</button></div>
        <div><select id="sel"><option>Alpha</option><option>Beta longer</option></select></div>
        <div><textarea id="ta" rows="2" cols="20">x</textarea></div>
        <div id="after">after</div>
        <div><input type="date" id="dt"></div>
        <div><input type="range" id="rg"></div>
        """));
    await mView.RunScriptsAsync();
    mView.Relayout(800, 600);
    var mDoc = mView.Document!;
    BrowserDocument.Node MById(string id) => mDoc.Descendants(mDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    (double W, double H) MBox(string id)
    {
        var c = mView.GetControls().Single(c => c.NodeId == MById(id).Id);
        return c.Box is { } b ? (b.Width, b.Height) : (0, 0);
    }
    bool Near(double a, double b) => Math.Abs(a - b) <= 1.0;
    var (t1w, t1h) = MBox("t1");
    Check(Near(t1w, 177) && Near(t1h, 21), $"metrics: a default text input is Chrome's 177x21 (got {t1w}x{t1h})");
    var (bw, bh) = MBox("btn");
    Check(Near(bw, 46.4) && Near(bh, 21), $"metrics: a button is its label + 16, one line tall (got {bw}x{bh})");
    var (sw, sh) = MBox("sel");
    Check(Near(sw, 91) && Near(sh, 19), $"metrics: a select is its widest option + 23, 19 tall (got {sw}x{sh})");
    var (taw, tah) = MBox("ta");
    Check(Near(taw, 168) && Near(tah, 36), $"metrics: a 20x2 textarea is 168x36 (got {taw}x{tah})");
    var mLayout = mView.Relayout(800, 600)!;
    double FragY(string id) => mLayout.Fragments.First(f => f.SourceNodeId == MById(id).Id).BorderBox.Y;
    Check(Near(FragY("after") - FragY("ta"), 40),
        "metrics: a textarea's line grows by the strut descent below its bottom edge (bottom-edge baseline)");
    var (dw, dh) = MBox("dt");
    Check(Math.Abs(dw - 116.3) <= 1.5 && Near(dh, 21), $"metrics: a date input takes Chrome's field width (got {dw}x{dh})");
    var (rw, rh) = MBox("rg");
    Check(Near(rw, 129) && Near(rh, 16), $"metrics: a range is Chrome's fixed 129x16 (got {rw}x{rh})");
    Console.WriteLine("Browser control-metrics checks passed");
}
else Console.WriteLine("Browser control-metrics checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 38. Fieldset and legend: the legend straddles the fieldset's
// top border (geometry lives in the engine; ParityChecks pins the
// numbers, the geometry suite compares against Chrome), and a
// disabled fieldset disables its descendant controls except those
// inside its first legend element child — for focus, activation,
// validation and submission alike, dynamically.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string fsPage = """
        <form id="f" action="https://fs.test/submit" method="get">
        <fieldset id="fs" disabled>
          <legend><input type="text" id="inLegend" name="inLegend" value="L"></legend>
          <input type="text" id="plain" name="plain" value="P">
          <input type="text" id="req" name="req" required>
          <fieldset id="inner"><legend><input type="text" id="innerLegendIn" name="innerLegendIn" value="X"></legend><input type="text" id="innerIn" name="innerIn" value="I"></fieldset>
        </fieldset>
        <input type="text" id="outside" name="outside" value="O">
        </form>
        """;
    using var fView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes(fsPage));
    await fView.RunScriptsAsync();
    fView.Relayout(800, 600);
    var fDoc = fView.Document!;
    BrowserDocument.Node FById(string id) => fDoc.Descendants(fDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    bool FDisabled(string id) => fView.GetControls().Single(c => c.NodeId == FById(id).Id).Disabled;
    Check(FDisabled("plain"), "fieldset: a control inside a disabled fieldset is disabled");
    Check(!FDisabled("inLegend"), "fieldset: a control inside the first legend stays enabled");
    Check(FDisabled("innerIn"), "fieldset: a nested fieldset's control is disabled by the outer fieldset");
    Check(FDisabled("innerLegendIn"), "fieldset: the inner fieldset's legend exception does not exempt it from the outer fieldset");
    Check(!FDisabled("outside"), "fieldset: a control outside the fieldset is unaffected");
    // Focus follows the same rule.
    (double X, double Y) FCenter(string id)
    {
        var lay = fView.Relayout(800, 600)!;
        var box = lay.Fragments.First(fr => fr.SourceNodeId == FById(id).Id).BorderBox;
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }
    var (px, py) = FCenter("plain");
    var qBaseGd33 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(px, py);
    await InputSettled(fView, qBaseGd33);
    Check(fView.Evaluate("document.activeElement.id") as string != "plain", "fieldset: clicking a fieldset-disabled control does not focus it");
    var (lx, ly) = FCenter("inLegend");
    var qBaseGd34 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(lx, ly);
    await InputSettled(fView, qBaseGd34);
    Check(fView.Evaluate("document.activeElement.id") as string == "inLegend", "fieldset: clicking the legend's control focuses it");
    // Validation: the required empty control inside is barred (valid).
    Check(fView.Evaluate("document.getElementById('req').validity.valid") as bool? == true,
        "fieldset: a fieldset-disabled control is barred from constraint validation");
    // Submission: the data set carries the legend's and the outside
    // control, none of the disabled ones. A separate view, because a
    // submission navigates.
    var fsFetcher = new RecordingFetcher();
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fsFetcher), fsFetcher, networkGrant);
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(fsPage));
    await sView.RunScriptsAsync();
    sView.Relayout(800, 600);
    sView.Evaluate("document.querySelector('form').requestSubmit()");
    if (sView.LastSubmissionTask is { } fSub) await fSub;
    var fUrl = fsFetcher.Requests.LastOrDefault().Url ?? "";
    Check(fUrl.Contains("inLegend=L") && fUrl.Contains("outside=O") && !fUrl.Contains("plain=") && !fUrl.Contains("innerIn=") && !fUrl.Contains("req="),
        $"fieldset: submission skips fieldset-disabled controls (url: {fUrl})");
    // Dynamic: removing the attribute enables the whole subtree.
    fView.Evaluate("document.getElementById('fs').removeAttribute('disabled')");
    fView.Relayout(800, 600);
    Check(!FDisabled("plain") && !FDisabled("innerIn"), "fieldset: removing disabled re-enables the subtree");
    Check(fView.Evaluate("document.getElementById('req').validity.valid") as bool? == false,
        "fieldset: the required control validates again once enabled");
    // Dynamic: moving a control into the first legend exempts it.
    fView.Evaluate("document.getElementById('fs').setAttribute('disabled',''); document.querySelector('legend').appendChild(document.getElementById('plain'))");
    fView.Relayout(800, 600);
    Check(!FDisabled("plain") && FDisabled("innerIn"), "fieldset: moving a control into the first legend exempts it; siblings stay disabled");
    Console.WriteLine("Browser fieldset checks passed");
}
else Console.WriteLine("Browser fieldset checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 39. Multipart submission through the REAL fetcher: a file
// control's name and bytes travel in a multipart/form-data body
// whose Content-Type the HTTP layer accepts. (The fake-fetcher
// sections cannot see this layer: the header is only constructed
// inside PageFetcher. Found by slice 4's manual OS-picker proof —
// every multipart submission failed there with a header-format
// error while urlencoded forms worked.)
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var upServer = new MiniHttpServer(_ => (200, "Content-Type: text/html", "<p>ok</p>"));
    using var uView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()), pageCapabilities: networkGrant);
    upServer.SetRoot($"""
        <form action="http://127.0.0.1:{upServer.Port}/upload" method="post" enctype="multipart/form-data">
        <input type="text" name="note" value="hello">
        <input type="file" id="up" name="upload">
        </form>
        """);
    await uView.NavigateAsync(new Uri($"http://127.0.0.1:{upServer.Port}/"));
    await uView.RunScriptsAsync();
    uView.Relayout(800, 600);
    var uDoc = uView.Document!;
    var upNode = uDoc.Descendants(uDoc.DocumentNode).First(n => n.GetAttribute("id") == "up");
    var fileBytes = new byte[] { 0x4E, 0x43, 0x54, 0x00, 0xFF, 0x42 };
    Check(uView.SetControlFile(upNode.Id, "proof.bin", fileBytes, "application/octet-stream"),
        "multipart: the host accepts a chosen file for the control");
    uView.Evaluate("document.querySelector('form').requestSubmit()");
    if (uView.LastSubmissionTask is { } uSub) await uSub;
    var upReq = upServer.Requests.LastOrDefault(r => r.Path == "/upload");
    Check(upReq.Path is not null, "multipart: the submission reached the server");
    Check(upReq.ContentType is not null && upReq.ContentType.StartsWith("multipart/form-data; boundary=", StringComparison.Ordinal),
        $"multipart: the Content-Type carries the boundary (got: {upReq.ContentType})");
    var upBody = upReq.Body is not null ? Encoding.Latin1.GetString(upReq.Body) : "";
    Check(upBody.Contains("name=\"note\"") && upBody.Contains("hello")
        && upBody.Contains("filename=\"proof.bin\"")
        && upBody.Contains(Encoding.Latin1.GetString(fileBytes)),
        "multipart: the body carries the text field, the file name and the exact file bytes");
    Console.WriteLine("Browser multipart checks passed");
}
else Console.WriteLine("Browser multipart checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 40. Progress and meter: the gauge elements' value rules,
// IDL numbers, boxes, snapshot roles, label behaviour and
// submission exclusion.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string gaugePage = """
        <label id="plab" for="pg1">Upload</label>
        <progress id="pg1" value="30" max="100"></progress>
        <progress id="pg2"></progress>
        <meter id="mt1" value="0.6"></meter>
        <meter id="mt2" value="30" min="0" max="100" low="40" high="80" optimum="90"></meter>
        <form action="https://g.test/s"><input type="text" name="t" value="v"><progress name="nope" value="0.5"></progress><meter name="nope2" value="0.5"></meter></form>
        """;
    using var gView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(gaugePage));
    await gView.RunScriptsAsync();
    gView.Relayout(800, 600);
    object? GEv(string script) => gView.Evaluate(script);
    double GNum(string script) => Convert.ToDouble(GEv(script), System.Globalization.CultureInfo.InvariantCulture);
    Check(GNum("document.getElementById('pg1').value") == 30 && GNum("document.getElementById('pg1').max") == 100
        && Math.Abs(GNum("document.getElementById('pg1').position") - 0.3) < 1e-9,
        "gauge: progress value/max/position read through the IDL numbers");
    Check(GNum("document.getElementById('pg2').position") == -1 && GNum("document.getElementById('pg2').value") == 0,
        "gauge: an indeterminate progress has position -1 and value 0");
    Check(GNum("document.getElementById('mt1').min") == 0 && GNum("document.getElementById('mt1').max") == 1
        && GNum("document.getElementById('mt1').low") == 0 && GNum("document.getElementById('mt1').high") == 1
        && GNum("document.getElementById('mt1').optimum") == 0.5,
        "gauge: meter defaults are min 0, max 1, low min, high max, optimum midpoint");
    Check(GNum("document.getElementById('mt2').low") == 40 && GNum("document.getElementById('mt2').high") == 80
        && GNum("document.getElementById('mt2').optimum") == 90 && GNum("document.getElementById('mt2').value") == 30,
        "gauge: meter attributes read through");
    GEv("document.getElementById('pg1').value = 150");
    Check(GNum("document.getElementById('pg1').value") == 100 && GNum("document.getElementById('pg1').position") == 1,
        "gauge: a set value clamps to the max");
    GEv("document.getElementById('pg1').max = 0");
    Check(GNum("document.getElementById('pg1').max") == 1, "gauge: a non-positive max reads as 1");
    GEv("document.getElementById('mt2').setAttribute('high', '10')");
    Check(GNum("document.getElementById('mt2').high") == 40, "gauge: a high below the low rises to the low");
    GEv("document.getElementById('mt2').setAttribute('min', '200')");
    Check(GNum("document.getElementById('mt2').max") == 200, "gauge: a max below the min rises to the min");
    // Boxes and the snapshot.
    var gControls = gView.GetControls();
    var pg1 = gControls.First(c => c.NodeId == gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == "pg1").Id);
    var mt1 = gControls.First(c => c.NodeId == gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == "mt1").Id);
    Check(pg1.Kind == "Progress" && pg1.Role == "progressbar" && pg1.Name == "Upload" && pg1.Value == "1",
        $"gauge: the snapshot shows the progress with its label name and current value ({pg1.Kind}/{pg1.Role}/{pg1.Name}/{pg1.Value})");
    Check(mt1.Kind == "Meter" && mt1.Role == "meter" && mt1.Value == "0.6", "gauge: the snapshot shows the meter");
    Check(pg1.Box is { Width: 160, Height: 16 } && mt1.Box is { Width: 80, Height: 16 },
        $"gauge: default boxes are 10em and 5em wide, 1em tall (progress {pg1.Box?.Width}x{pg1.Box?.Height}, meter {mt1.Box?.Width}x{mt1.Box?.Height})");
    // A label click reaches the gauge but never focuses it.
    gView.Evaluate("window.__log=[]; document.getElementById('pg1').addEventListener('click', e => window.__log.push('click'))");
    var qBaseGd35 = gView.QueuedInputsProcessed + gView.QueuedInputsDiscarded;
    gView.DispatchClick(20, (pg1.Box?.Y ?? 0) + 8);
    await InputSettled(gView, qBaseGd35);
    Check(gView.Evaluate("window.__log.join(',')") as string == "click" && gView.FocusedControlId is null,
        "gauge: clicking the label fires the gauge's click without focusing it");
    // Submission excludes both gauges.
    var gFetch = new RecordingFetcher();
    using var gsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gFetch), pageCapabilities: networkGrant);
    await gsView.LoadBytesAsync(Encoding.UTF8.GetBytes(gaugePage));
    await gsView.RunScriptsAsync();
    gsView.Relayout(800, 600);
    gsView.Evaluate("document.querySelector('form').requestSubmit()");
    if (gsView.LastSubmissionTask is { } gSub) await gSub;
    Check(gFetch.Requests.Count == 1 && gFetch.Requests[0].Url == "https://g.test:443/s?t=v",
        $"gauge: submission carries neither gauge (url: {(gFetch.Requests.Count > 0 ? gFetch.Requests[0].Url : "none")})");
    Console.WriteLine("Browser gauge checks passed");
}
else Console.WriteLine("Browser gauge checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 41. Details/summary, dialog, datalist: disclosure state and
// activation, the scoped dialog, and the suggestion popup.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string ddPage = """
        <details id="d1"><summary id="s1">More</summary><p id="d1body">Hidden text</p></details>
        <details id="d2" open><summary id="s2">Shown</summary><p id="d2body">Visible text</p></details>
        <dialog id="dlg"><p>Dialog body</p></dialog>
        <input id="inp" list="dl">
        <datalist id="dl"><option value="apple"></option><option value="apricot"></option><option value="banana"></option></datalist>
        """;
    using var dView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes(ddPage));
    await dView.RunScriptsAsync();
    dView.Relayout(800, 600);
    BrowserDocument.Node DNode(string id) => dView.Document!.Descendants(dView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
    bool HasFragment(string id) => dView.Layout!.Fragments.Any(f => f.SourceNodeId == DNode(id).Id);
    Check(!HasFragment("d1body") && HasFragment("s1"), "disclosure: a closed details renders only its summary");
    Check(HasFragment("d2body"), "disclosure: an open details renders its content");
    Check(!HasFragment("dlg"), "dialog: a closed dialog renders nothing");
    Check(!HasFragment("dl"), "datalist: the datalist itself renders nothing");
    // Pointer activation: click the summary, the details opens, a
    // toggle event fires, and the summary holds the focus.
    dView.Evaluate("window.__toggles = 0; document.getElementById('d1').addEventListener('toggle', () => window.__toggles++)");
    var s1Box = dView.Layout!.Fragments.First(f => f.SourceNodeId == DNode("s1").Id).BorderBox;
    var qBaseGd36 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(s1Box.X + s1Box.Width / 2, s1Box.Y + s1Box.Height / 2);
    await InputSettled(dView, qBaseGd36);
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == true
        && Convert.ToInt32(dView.Evaluate("window.__toggles")) == 1,
        "disclosure: clicking the summary opens the details and fires toggle");
    Check(dView.Evaluate("document.activeElement.id") as string == "s1", "disclosure: the summary takes focus on activation");
    dView.Relayout(800, 600);
    Check(HasFragment("d1body"), "disclosure: the opened content lays out");
    // Keyboard activation closes it again.
    Check(dView.SendKey("Enter"), "disclosure: Enter activates the focused summary");
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == false
        && Convert.ToInt32(dView.Evaluate("window.__toggles")) == 2,
        "disclosure: the keyboard toggle closed the details and fired toggle again");
    // A prevented click does not toggle.
    dView.Evaluate("document.getElementById('s2').addEventListener('click', e => e.preventDefault())");
    var s2Box = dView.Layout!.Fragments.First(f => f.SourceNodeId == DNode("s2").Id).BorderBox;
    var qBaseGd37 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(s2Box.X + s2Box.Width / 2, s2Box.Y + s2Box.Height / 2);
    await InputSettled(dView, qBaseGd37);
    Check(dView.Evaluate("document.getElementById('d2').hasAttribute('open')") as bool? == true,
        "disclosure: a prevented summary click leaves the state alone");
    // The open IDL property reflects the attribute both ways.
    dView.Evaluate("document.getElementById('d1').open = true");
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == true
        && dView.Evaluate("document.getElementById('d1').open") as bool? == true,
        "disclosure: the open property sets and reads the state");
    // Dialog: show renders, close fires close and keeps returnValue.
    dView.Evaluate("window.__closed = 0; document.getElementById('dlg').addEventListener('close', () => window.__closed++)");
    dView.Evaluate("document.getElementById('dlg').show()");
    dView.Relayout(800, 600);
    Check(HasFragment("dlg"), "dialog: show() renders the dialog");
    dView.Evaluate("document.getElementById('dlg').close('yes')");
    Check(Convert.ToInt32(dView.Evaluate("window.__closed")) == 1
        && dView.Evaluate("document.getElementById('dlg').returnValue") as string == "yes"
        && dView.Evaluate("document.getElementById('dlg').open") as bool? == false,
        "dialog: close(result) fires close and stores the return value");
    dView.Relayout(800, 600);
    Check(!HasFragment("dlg"), "dialog: a closed dialog vanishes again");
    dView.Evaluate("document.getElementById('dlg').showModal()");
    Check(dView.Evaluate("document.getElementById('dlg').open") as bool? == true,
        "dialog: showModal opens the dialog (modality itself is not implemented in this slice)");
    dView.Evaluate("document.getElementById('dlg').close()");
    // Datalist: click opens the suggestions, keys choose, typing
    // filters.
    var inpBox = dView.GetControls().First(c => c.NodeId == DNode("inp").Id).Box!.Value;
    var qBaseGd38 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(inpBox.X + inpBox.Width / 2, inpBox.Y + inpBox.Height / 2);
    await InputSettled(dView, qBaseGd38);
    var popup = dView.GetPopup();
    Check(popup is not null && popup.Form == "suggestions" && string.Join(",", popup.Options) == "apple,apricot,banana",
        $"datalist: clicking the input opens all suggestions (got: {(popup is null ? "none" : string.Join(",", popup.Options))})");
    dView.Evaluate("window.__changes = 0; document.getElementById('inp').addEventListener('change', () => window.__changes++)");
    dView.SendKey("ArrowDown");
    dView.SendKey("Enter");
    Check(dView.Evaluate("document.getElementById('inp').value") as string == "apricot"
        && Convert.ToInt32(dView.Evaluate("window.__changes")) == 1,
        "datalist: choosing a suggestion sets the value and fires change");
    dView.Evaluate("document.getElementById('inp').value = ''");
    dView.InsertText("ban");
    var filtered = dView.GetPopup();
    Check(filtered is not null && string.Join(",", filtered.Options) == "banana",
        $"datalist: typing filters the suggestions (got: {(filtered is null ? "none" : string.Join(",", filtered.Options))})");
    Console.WriteLine("Browser disclosure/dialog/datalist checks passed");
}
else Console.WriteLine("Browser disclosure/dialog/datalist checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 42. Page-level text selection: pointer drag, extraction,
// keyboard extension, painting, mutation invalidation, and
// isolation from control selection.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string selPage = """
        <p id="p1">Alpha bravo charlie delta echo</p>
        <p id="p2">Second paragraph here</p>
        <p id="p3" dir="rtl">אבג דהו</p>
        <input id="inp" value="control text">
        """;
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(selPage));
    await sView.RunScriptsAsync();
    sView.Relayout(800, 600);
    var p1Text = sView.Document!.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "p1").Children[0];
    Nct.Layout.Browser.Fragment Word(string text) => sView.Layout!.Fragments.First(f => f.SourceNodeId == p1Text.Id && f.Text == text);
    var bravo = Word("bravo");
    var delta = Word("delta");
    sView.Evaluate("window.__selChanges = 0; document.addEventListener('selectionchange', () => window.__selChanges++)");
    // Drag from the start of "bravo" to the end of "delta".
    sView.PointerPressed(bravo.BorderBox.X + 0.5, bravo.BorderBox.Y + 2);
    Check(sView.GetSelectedText() == "", "selection: a press alone selects nothing (collapsed)");
    sView.PointerMoved(delta.BorderBox.X + delta.BorderBox.Width - 0.5, delta.BorderBox.Y + 2);
    sView.PointerReleased();
    Check(sView.GetSelectedText() == "bravo charlie delta", $"selection: the drag extracts the words between (got: '{sView.GetSelectedText()}')");
    Check(Convert.ToInt32(sView.Evaluate("window.__selChanges")) == 1, "selection: selectionchange fired once at the drag's end");
    Check(sView.Evaluate("getSelection().rangeCount") is double rc && rc == 1
        && sView.Evaluate("getSelection().anchorOffset") is double ao && ao == 6
        && sView.Evaluate("getSelection().focusOffset") is double fo && fo == 25
        && sView.Evaluate("getSelection().toString()") as string == "bravo charlie delta",
        "selection: getSelection reports the anchor, focus and text");
    // Keyboard: one step consumes the space, the next enters "echo".
    sView.SendKey("Shift+ArrowRight");
    Check(sView.Evaluate("getSelection().focusOffset") is double f1 && f1 == 26, "selection: Shift+Right steps over the space");
    sView.SendKey("Shift+ArrowRight");
    Check(sView.GetSelectedText() == "bravo charlie delta e", $"selection: extension enters the next word (got: '{sView.GetSelectedText()}')");
    // Shift+Home takes the focus to the line's start; the range
    // flips and now covers the first word.
    sView.SendKey("Shift+Home");
    Check(sView.GetSelectedText() == "Alpha", $"selection: Shift+Home flips the range to the line start (got: '{sView.GetSelectedText()}')");
    // Relayout at another width keeps the same selected text.
    sView.Relayout(300, 600);
    Check(sView.GetSelectedText() == "Alpha", "selection: the endpoints are document-anchored across relayout");
    sView.Relayout(800, 600);
    // Painting: the highlight color covers the selected word.
    using (var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200)))
    {
        sView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        int highlighted = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                var px = bitmap.GetPixel(x, y);
                if (px.Red == 172 && px.Green == 206 && px.Blue == 247) highlighted++;
            }
        Check(highlighted > 200, $"selection: the highlight paints under the selected text ({highlighted}px)");
    }
    // Bidi: in the RTL paragraph the first logical word sits at
    // the right; dragging from its right edge to the second word's
    // left edge selects the logical string.
    var p3Text = sView.Document!.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "p3").Children[0];
    var rtlWords = sView.Layout!.Fragments.Where(f => f.SourceNodeId == p3Text.Id && f.Text is not null).OrderBy(f => f.SourceOffset).ToList();
    Check(rtlWords.Count == 2, $"selection: the RTL paragraph lays out as two words (got {rtlWords.Count})");
    var rtlFirst = rtlWords[0];
    var rtlSecond = rtlWords[1];
    sView.PointerPressed(rtlFirst.BorderBox.X + rtlFirst.BorderBox.Width - 0.5, rtlFirst.BorderBox.Y + 2);
    sView.PointerMoved(rtlSecond.BorderBox.X + 0.5, rtlSecond.BorderBox.Y + 2);
    sView.PointerReleased();
    Check(sView.GetSelectedText() == "אבג דהו", $"selection: the RTL drag extracts the logical text (got: '{sView.GetSelectedText()}')");
    // Mutation: replacing the text removes the endpoint's node and
    // collapses the selection.
    sView.Evaluate("document.getElementById('p3').textContent = 'Changed entirely'");
    Check(sView.GetSelectedText() == "" && sView.Evaluate("getSelection().rangeCount") is double rc2 && rc2 == 0,
        "selection: losing an endpoint's node collapses the selection");
    // Control isolation: clicking the input and shift-selecting in
    // it uses the control's own selection, never the page's.
    var inpBox = sView.GetControls().First(c => c.NodeId == sView.Document.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "inp").Id).Box!.Value;
    var qBaseGd39 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(inpBox.X + inpBox.Width / 2, inpBox.Y + inpBox.Height / 2);
    await InputSettled(sView, qBaseGd39);
    sView.SendKey("Shift+ArrowLeft");
    Check(sView.GetSelectedText() == ""
        && sView.Evaluate("document.getElementById('inp').selectionStart") is double ss && ss == "control text".Length - 1,
        "selection: a control's shift-selection stays the control's own");
    Console.WriteLine("Browser page-selection checks passed");
}
else Console.WriteLine("Browser page-selection checks skipped (JavaScriptCore or lexbor unavailable)");

// ---- 43. The bounded work scheduler: budgets, urgency, aging,
// dependencies, cancellation at each stage, queue bounds,
// shutdown — all deterministic (manual executor, fake clock,
// TaskCompletionSource gates; no timing sleeps).
{
    static async Task Swallow(Task task) { try { await task; } catch { /* the state assertions carry the meaning */ } }
    var fakeClock = new FakeClock();
    var sink = new ListSink();
    var exec = new ManualWorkExecutor();
    var pageA = new object();
    var pageB = new object();
    using var sched = new BrowserWorkScheduler(
        new WorkBudget(MaxConcurrentIoPerPage: 1, MaxConcurrentIoTotal: 2, MaxConcurrentCpuPerPage: 1, MaxConcurrentCpuTotal: 2, MaxQueuedPerPage: 2, MaxQueuedTotal: 8),
        ioExecutor: exec, cpuExecutor: exec, trace: sink, clock: fakeClock, coordinator: new WorkBudgetCoordinator());
    var started = new List<string>();
    WorkRequest Gated(string name, object page, TaskCompletionSource gate, WorkUrgency urgency = WorkUrgency.Normal,
        IReadOnlyList<WorkHandle>? deps = null, CancellationToken ct = default) =>
        new() { Name = name, PageKey = page, Urgency = urgency, DependsOn = deps, Cancellation = ct,
                Run = async token => { lock (started) started.Add(name); await gate.Task; } };

    // A. Per-page budget + FIFO.
    var g1 = new TaskCompletionSource(); var g2 = new TaskCompletionSource(); var g3 = new TaskCompletionSource();
    var h1 = sched.Enqueue(Gated("a1", pageA, g1));
    var h2 = sched.Enqueue(Gated("a2", pageA, g2));
    var h3 = sched.Enqueue(Gated("b1", pageB, g3));
    Check(exec.PendingCount == 2 && h1.State == WorkState.Running && h3.State == WorkState.Running && h2.State == WorkState.Queued,
        "scheduler: per-page budget admits one per page; the second same-page item queues");
    exec.RunAll();
    Check(started.SequenceEqual(new[] { "a1", "b1" }), "scheduler: dispatched work starts in dispatch order");
    g1.SetResult();
    await h1.Completion;
    Check(h1.State == WorkState.Completed && h2.State == WorkState.Running, "scheduler: completing a run admits the queued same-page item");
    exec.RunAll();

    // B. Urgency outranks arrival order.
    var g4 = new TaskCompletionSource(); var g5 = new TaskCompletionSource();
    var hBg = sched.Enqueue(Gated("a-bg", pageA, g4, WorkUrgency.Background));
    var hUrg = sched.Enqueue(Gated("a-urg", pageA, g5, WorkUrgency.Urgent));
    Check(hBg.State == WorkState.Queued && hUrg.State == WorkState.Queued, "scheduler: both wait behind the running item");
    g2.SetResult();
    await h2.Completion;
    Check(hUrg.State == WorkState.Running && hBg.State == WorkState.Queued, "scheduler: urgency outranks arrival order");
    exec.RunAll();
    g5.SetResult(); await hUrg.Completion;
    exec.RunAll();
    Check(hBg.State == WorkState.Running, "scheduler: the background item runs once the slot frees");

    // C. Aging: a Background item that waited a minute ties with
    // a fresh Normal item and wins on arrival order.
    var g6 = new TaskCompletionSource(); var g7 = new TaskCompletionSource();
    var hOld = sched.Enqueue(Gated("a-old", pageA, g6, WorkUrgency.Background));
    fakeClock.Advance(TimeSpan.FromMinutes(1));
    var hNew = sched.Enqueue(Gated("a-new", pageA, g7, WorkUrgency.Normal));
    g4.SetResult(); await hBg.Completion;
    Check(hOld.State == WorkState.Running && hNew.State == WorkState.Queued, "scheduler: aging lifts a long-waiting background item");
    exec.RunAll();
    g6.SetResult(); await hOld.Completion;
    exec.RunAll();
    g7.SetResult(); await hNew.Completion;
    g3.SetResult(); await h3.Completion;
    await sched.WhenSettled;
    Check(sched.Snapshot.Queued == 0 && sched.Snapshot.Completed >= 7, "scheduler: WhenSettled completes once everything drains");

    // D. Dependencies: wait for completion; failure cancels.
    var gA = new TaskCompletionSource(); var gChild = new TaskCompletionSource();
    var hDep = sched.Enqueue(Gated("dep", pageA, gA));
    var hChild = sched.Enqueue(Gated("child", pageA, gChild, deps: [hDep]));
    exec.RunAll();
    Check(hDep.State == WorkState.Running && hChild.State == WorkState.Queued, "scheduler: a dependent waits for its dependency");
    var hFail = sched.Enqueue(new WorkRequest { Name = "failer", PageKey = pageB, Run = token => throw new InvalidOperationException("boom") });
    var hOrphan = sched.Enqueue(Gated("orphan", pageB, new TaskCompletionSource(), deps: [hFail]));
    exec.RunAll();
    await Swallow(hFail.Completion);
    Check(hFail.State == WorkState.Failed && hFail.Error is InvalidOperationException, "scheduler: a throwing item fails with its exception");
    Check(hOrphan.State == WorkState.Cancelled && hOrphan.CancelReason == "dependency" && !started.Contains("orphan"),
        "scheduler: a failed dependency cancels its dependent, which never runs");
    gA.SetResult(); await hDep.Completion;
    exec.RunAll();
    Check(hChild.State == WorkState.Running, "scheduler: a completed dependency admits its dependent");

    // E. Cancelling a running item cancels its queued dependent
    // when it settles.
    var hChild2 = sched.Enqueue(Gated("child2", pageA, new TaskCompletionSource(), deps: [hChild]));
    hChild.Cancel();
    gChild.SetResult();
    await Swallow(hChild.Completion);
    Check(hChild.State == WorkState.Cancelled, "scheduler: a running item cancelled mid-flight settles Cancelled");
    Check(hChild2.State == WorkState.Cancelled && hChild2.CancelReason == "dependency", "scheduler: the cancellation cascades to the dependent");

    // F. Cancellation while queued: the delegate never runs.
    var gBlock = new TaskCompletionSource();
    var hBlock = sched.Enqueue(Gated("blocker", pageB, gBlock));
    exec.RunAll();
    using var callerCts = new CancellationTokenSource();
    var hQ = sched.Enqueue(Gated("queued", pageB, new TaskCompletionSource(), ct: callerCts.Token));
    Check(hQ.State == WorkState.Queued, "scheduler: the item queues behind the blocker");
    callerCts.Cancel();
    Check(hQ.State == WorkState.Cancelled && hQ.CancelReason == "caller" && !started.Contains("queued"),
        "scheduler: cancelling queued work settles it without running it");
    gBlock.SetResult(); await hBlock.Completion;

    // G. Cancellation while running: signalled cooperatively; a
    // late success still settles Cancelled.
    var gRun = new TaskCompletionSource();
    var tokenSeen = new TaskCompletionSource();
    var hRun = sched.Enqueue(new WorkRequest { Name = "runner", PageKey = pageB, Run = async token => { token.Register(() => tokenSeen.TrySetResult()); await gRun.Task; } });
    exec.RunAll();
    Check(hRun.State == WorkState.Running, "scheduler: the runner is running");
    hRun.Cancel();
    Check(tokenSeen.Task.IsCompleted, "scheduler: running work receives the cancellation signal");
    gRun.SetResult();
    await Swallow(hRun.Completion);
    Check(hRun.State == WorkState.Cancelled, "scheduler: a late success after cancellation settles Cancelled");

    // H. Queue bound: rejection settles Cancelled with the
    // reason, reaches the trace, and the scheduler keeps working.
    var gFill = new TaskCompletionSource();
    var hFill = sched.Enqueue(Gated("fill", pageB, gFill));
    exec.RunAll();
    var hQ1 = sched.Enqueue(Gated("q1", pageB, new TaskCompletionSource()));
    var hQ2 = sched.Enqueue(Gated("q2", pageB, new TaskCompletionSource()));
    var hQ3 = sched.Enqueue(Gated("q3", pageB, new TaskCompletionSource()));
    Check(hQ1.State == WorkState.Queued && hQ2.State == WorkState.Queued
        && hQ3.State == WorkState.Cancelled && hQ3.CancelReason == "queue full",
        "scheduler: enqueueing past the per-page queue bound rejects the item");
    Check(sink.Events.Any(e => e.Kind == WorkTraceKind.Rejected && e.Name == "q3"), "scheduler: the rejection reaches the trace sink");
    gFill.SetResult(); await hFill.Completion;
    exec.RunAll();
    hQ1.Cancel(); hQ2.Cancel();

    // I. Typed results, and the trace lifecycle of a clean item.
    var hVal = sched.Enqueue(new WorkRequest<int> { Name = "value", PageKey = pageA, Run = token => Task.FromResult(42) });
    exec.RunAll();
    Check(await hVal.Result == 42 && hVal.State == WorkState.Completed, "scheduler: a typed result is delivered");
    var kinds = sink.Events.Where(e => e.Name == "value").Select(e => e.Kind).ToList();
    Check(kinds.SequenceEqual(new[] { WorkTraceKind.Queued, WorkTraceKind.Started, WorkTraceKind.Completed }),
        "scheduler: the trace records the lifecycle in order");

    // The Activity sink: scheduler transitions land in the page
    // trace as spans the drawer already knows how to draw.
    using var traceContext = new PageContext(99, new Uri("https://example.test/"));
    var traceSink = new PipelineTraceWorkSink(traceContext);
    using var sched3 = new BrowserWorkScheduler(ioExecutor: exec, cpuExecutor: exec, trace: traceSink, coordinator: new WorkBudgetCoordinator());
    var gT = new TaskCompletionSource();
    var hT = sched3.Enqueue(Gated("traced", pageA, gT));
    exec.RunAll();
    gT.SetResult(); await hT.Completion;
    var entries = traceContext.Trace.Snapshot().Entries;
    Check(entries.Any(e => e.Name == "Work queued: traced" && e.State == TraceState.Completed)
        && entries.Any(e => e.Name == "Work: traced" && e.State == TraceState.Completed),
        "scheduler: transitions reach the page trace for the Activity drawer");

    // J. Shutdown: queued work cancels; new work is refused;
    // running work is signalled and settles Cancelled.
    using var sched2 = new BrowserWorkScheduler(new WorkBudget(MaxConcurrentIoTotal: 1), ioExecutor: exec, cpuExecutor: exec, coordinator: new WorkBudgetCoordinator());
    var gS = new TaskCompletionSource();
    var hs1 = sched2.Enqueue(Gated("s1", pageA, gS));
    var hs2 = sched2.Enqueue(Gated("s2", pageA, new TaskCompletionSource()));
    exec.RunAll();
    sched2.Dispose();
    Check(hs2.State == WorkState.Cancelled && hs2.CancelReason == "shutdown", "scheduler: shutdown cancels queued work");
    var refused = false;
    try { sched2.Enqueue(Gated("late", pageA, new TaskCompletionSource())); } catch (ObjectDisposedException) { refused = true; }
    Check(refused, "scheduler: enqueueing after shutdown is refused");
    gS.SetResult();
    await Swallow(hs1.Completion);
    Check(hs1.State == WorkState.Cancelled, "scheduler: shutdown signals running work, which settles Cancelled");

    // K. REGRESSION (lifecycle fix 1): a cancellation landing in
    // the window between the old code's IsCancellationRequested
    // check and its Register call settled the item inline — and
    // the old code then queued and pumped the settled item, so
    // cancelled work RAN. The seam hook lands the cancellation
    // in exactly that window, deterministically.
    {
        using var raceSched = new BrowserWorkScheduler(ioExecutor: exec, cpuExecutor: exec, coordinator: new WorkBudgetCoordinator());
        using var raceCts = new CancellationTokenSource();
        raceSched.BeforeRegisterHook = () => raceCts.Cancel();
        var raceRan = false;
        var hRace = raceSched.Enqueue(new WorkRequest
        {
            Name = "race", PageKey = pageA, Cancellation = raceCts.Token,
            Run = token => { raceRan = true; return Task.CompletedTask; },
        });
        raceSched.BeforeRegisterHook = null;
        Check(hRace.State == WorkState.Cancelled && hRace.CancelReason == "caller",
            "scheduler race: a cancellation in the register window settles the item at enqueue");
        exec.RunAll();
        // Force another pump cycle; a settled item must never dispatch.
        var hAfter = raceSched.Enqueue(new WorkRequest { Name = "after", PageKey = pageA, Run = token => Task.CompletedTask });
        exec.RunAll();
        await Swallow(hAfter.Completion);
        Check(!raceRan && raceSched.Snapshot.Queued == 0,
            "scheduler race: the settled item is never queued, pumped or run");
        raceSched.DrainDisposalsSync();
    }

    // L. Result ownership (lifecycle fix 4): a result produced
    // just before cancellation is not delivered — it goes to the
    // request's DiscardResult exactly once. A delivered result
    // is never discarded.
    {
        using var discardSched = new BrowserWorkScheduler(ioExecutor: exec, cpuExecutor: exec, coordinator: new WorkBudgetCoordinator());
        var discarded = new List<string>();
        var gate = new TaskCompletionSource<string>();
        using var cts = new CancellationTokenSource();
        var hDrop = discardSched.Enqueue(new WorkRequest<string>
        {
            Name = "drop", PageKey = pageA, Cancellation = cts.Token,
            Run = async token => await gate.Task,
            DiscardResult = value => { lock (discarded) discarded.Add(value); },
        });
        exec.RunAll();
        cts.Cancel();                    // lands while the delegate is still gated
        gate.SetResult("payload");       // the delegate then produces its result
        await Swallow(hDrop.Completion);
        Check(hDrop.State == WorkState.Cancelled && discarded.SequenceEqual(new[] { "payload" }),
            "scheduler discard: an undelivered result reaches DiscardResult exactly once");
        var hKeep = discardSched.Enqueue(new WorkRequest<string>
        {
            Name = "keep", PageKey = pageA,
            Run = token => Task.FromResult("kept"),
            DiscardResult = value => { lock (discarded) discarded.Add(value); },
        });
        exec.RunAll();
        Check(await hKeep.Result == "kept" && discarded.Count == 1,
            "scheduler discard: a delivered result is never discarded");
        discardSched.DrainDisposalsSync();
    }

    // A separate enqueue can flush scheduler completions while a discarded
    // payload is being disposed. The original handle must remain pending.
    {
        using var handoff = new BrowserWorkScheduler(coordinator: new WorkBudgetCoordinator());
        using var cancel = new CancellationTokenSource();
        using var releaseDiscard = new ManualResetEventSlim();
        var handoffStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var produce = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = handoff.Enqueue(new WorkRequest<string>
        {
            Name = "discard handoff", PageKey = pageA, Cancellation = cancel.Token,
            Run = _ => { handoffStarted.TrySetResult(); return produce.Task; },
            DiscardResult = _ => { discarding.TrySetResult(); releaseDiscard.Wait(TimeSpan.FromSeconds(10)); },
        });
        await handoffStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancel.Cancel();
        produce.SetResult("payload");
        await discarding.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            using var alreadyCancelled = new CancellationTokenSource();
            alreadyCancelled.Cancel();
            var other = handoff.Enqueue(new WorkRequest { Name = "flush", PageKey = pageA, Cancellation = alreadyCancelled.Token, Run = _ => Task.CompletedTask });
            await Swallow(other.Completion);
            Check(!handle.Completion.IsCompleted, "scheduler discard: concurrent completion flush cannot overtake disposal");
        }
        finally { releaseDiscard.Set(); }
        await Swallow(handle.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // M. Stress (lifecycle fix 2): concurrent caller cancels,
    // dependency cascades and enqueue churn across threads, with
    // a watchdog — the registration-disposal deadlock this guards
    // shows up as a hang, which the watchdog turns into a
    // failure. Every handle must settle exactly once.
    {
        using var stressSched = new BrowserWorkScheduler(
            new WorkBudget(MaxConcurrentIoPerPage: 4, MaxConcurrentIoTotal: 8, MaxQueuedPerPage: 64, MaxQueuedTotal: 256), coordinator: new WorkBudgetCoordinator());
        var handles = new System.Collections.Concurrent.ConcurrentBag<WorkHandle>();
        var workers = new List<Task>();
        for (var w = 0; w < 6; w++)
        {
            var workerId = w;
            workers.Add(Task.Run(async () =>
            {
                for (var i = 0; i < 60; i++)
                {
                    using var cts = new CancellationTokenSource();
                    var parent = stressSched.Enqueue(new WorkRequest
                    {
                        Name = $"s{workerId}-{i}-p", PageKey = pageA, Cancellation = cts.Token,
                        Run = async token => { await Task.Delay(1); if (i % 5 == 0) throw new InvalidOperationException("boom"); },
                    });
                    var child = stressSched.Enqueue(new WorkRequest
                    {
                        Name = $"s{workerId}-{i}-c", PageKey = pageA, Cancellation = cts.Token, DependsOn = new[] { parent },
                        Run = token => Task.CompletedTask,
                    });
                    handles.Add(parent); handles.Add(child);
                    if (i % 3 == 0) cts.Cancel();
                    if (i % 7 == 0) child.Cancel();
                }
            }));
        }
        var allWorkers = Task.WhenAll(workers);
        Check(await Task.WhenAny(allWorkers, Task.Delay(TimeSpan.FromSeconds(60))) == allWorkers,
            "scheduler stress: concurrent cancel/cascade/churn completes (no deadlock)");
        await allWorkers;
        var settled = Task.WhenAll(handles.Select(h => Swallow(h.Completion)));
        Check(await Task.WhenAny(settled, Task.Delay(TimeSpan.FromSeconds(60))) == settled,
            "scheduler stress: every handle settles");
        var snap = stressSched.Snapshot;
        Check(snap.Queued == 0 && snap.RunningIo == 0 && snap.Completed + snap.Failed + snap.Cancelled == handles.Count,
            "scheduler stress: settled counts account for every item exactly once");
        stressSched.DrainDisposalsSync();
    }
    Console.WriteLine("Browser work-scheduler checks passed");
}

// ---- 44. The pilot's shared limits: two pages' image passes
// compete for one scheduler. Page A's pass parks four fetches on
// a gate; page B replaces A (A's context is disposed, its queued
// work cancels, its in-flight fetches settle as cancelled and
// their results never land anywhere); B's pass may only use the
// remaining total budget, and exactly B's images land.
{
    var limitFetch = new SharedLimitFetcher();
    using var lView = new BrowserPageView(new BrowserSession(new FakeParser(), limitFetch), limitFetch, networkGrant);
    await lView.NavigateAsync(new Uri("https://a.test/"));
    for (int i = 0; i < 100 && limitFetch.Started < 4; i++) await Task.Delay(50);
    Check(limitFetch.Started == 4, $"pilot: page A's pass runs four fetches at once (started {limitFetch.Started})");
    await lView.NavigateAsync(new Uri("https://b.test/"));
    for (int i = 0; i < 100 && limitFetch.Started < 8; i++) await Task.Delay(50);
    Check(limitFetch.Started == 8, $"pilot: page B's pass admits four more — the shared total is eight (started {limitFetch.Started})");
    Check(limitFetch.Peak <= 8, $"pilot: fetch concurrency never exceeds the shared budget (peak {limitFetch.Peak})");
    limitFetch.Release();
    for (int i = 0; i < 100 && lView.ImageCount < 6; i++) await Task.Delay(50);
    Check(lView.ImageCount == 6, $"pilot: exactly page B's six images land after the gate releases (count {lView.ImageCount})");
    Console.WriteLine("Browser pilot shared-limit checks passed");
}

// ---- 45. Section 5's switches: the legacy image path (the A/B
// baseline) still collects correctly with the scheduler off, and
// the priority experiment does not change what lands.
{
    async Task GatedLands(string label)
    {
        var fetch = new GatedImageFetcher();
        using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, networkGrant);
        await view.NavigateAsync(new Uri("https://img.test/"));
        Check(view.ImageCount == 0, $"{label}: the page publishes while its image is still gated");
        fetch.Release();
        for (int i = 0; i < 100 && view.ImageCount == 0; i++) await Task.Delay(50);
        Check(view.ImageCount == 1, $"{label}: the gated image lands after release");
    }
    var savedWorkScheduler45 = Environment.GetEnvironmentVariable("NCT_WORK_SCHEDULER");
    Environment.SetEnvironmentVariable("NCT_WORK_SCHEDULER", "0");
    try { await GatedLands("legacy path (NCT_WORK_SCHEDULER=0)"); }
    finally { Environment.SetEnvironmentVariable("NCT_WORK_SCHEDULER", savedWorkScheduler45); }
    var savedWorkSchedulerPriority45 = Environment.GetEnvironmentVariable("NCT_WORK_SCHEDULER_PRIORITY");
    Environment.SetEnvironmentVariable("NCT_WORK_SCHEDULER_PRIORITY", "1");
    try { await GatedLands("priority experiment (NCT_WORK_SCHEDULER_PRIORITY=1)"); }
    finally { Environment.SetEnvironmentVariable("NCT_WORK_SCHEDULER_PRIORITY", savedWorkSchedulerPriority45); }
    Console.WriteLine("Browser section-5 switch checks passed");
}

// ---- 46. The budget's TOTAL is process-wide (lifecycle fix 3):
// three VIEWS sharing one coordinator. Each view's page runs a
// six-image pass with per-page fetch concurrency 4, so three
// uncoordinated views would run 12 fetches at once; the shared
// coordinator must hold the combined peak at the total of 8 —
// the claim section 44 (two contexts, one view) could not make.
{
    var coordinator = new WorkBudgetCoordinator();
    var sharedFetch = new SharedLimitFetcher();
    var views = new List<BrowserPageView>();
    foreach (var host in new[] { "a.test", "b.test", "c.test" })
    {
        var cView = new BrowserPageView(new BrowserSession(new FakeParser(), sharedFetch), sharedFetch, networkGrant, coordinator);
        views.Add(cView);
        await cView.NavigateAsync(new Uri($"https://{host}/"));
    }
    for (int i = 0; i < 100 && sharedFetch.Started < 8; i++) await Task.Delay(50);
    Check(sharedFetch.Started == 8, $"coordinator: three views together admit eight fetches, not twelve (started {sharedFetch.Started})");
    Check(sharedFetch.Peak <= 8, $"coordinator: combined fetch concurrency never exceeds the process-wide total (peak {sharedFetch.Peak})");
    sharedFetch.Release();
    foreach (var cView in views)
    {
        for (int i = 0; i < 100 && cView.ImageCount < 6; i++) await Task.Delay(50);
        Check(cView.ImageCount == 6, $"coordinator: every view's six images land (count {cView.ImageCount})");
    }
    Check(coordinator.Snapshot() == (0, 0), "coordinator: all slots are released when the work settles");
    Console.WriteLine("Browser coordinator scope checks passed");
}

// ---- 47. Incremental admission (lifecycle fix 5): a page with
// more images than the scheduler's queue bound must still be
// collected in full. The view's queue bound is 8 and its page
// has 24 images; enqueueing the whole pass at once (the old
// behavior) rejected everything past the bound and lost it.
{
    var manyFetch = new ManyImageFetcher(24);
    using var mView = new BrowserPageView(
        new BrowserSession(new FakeParser(), manyFetch), manyFetch, networkGrant,
        workBudget: new WorkBudget(MaxQueuedPerPage: 8));
    await mView.NavigateAsync(new Uri("https://many.test/"));
    for (int i = 0; i < 100 && mView.ImageCount < 24; i++) await Task.Delay(50);
    Check(mView.ImageCount == 24, $"admission: all 24 images land although the queue bound is 8 (count {mView.ImageCount})");
    mView.Relayout(1024);
    var snapshot = mView.GetSnapshot();
    Check(snapshot is not null && !snapshot.Diagnostics.Any(d => d.Contains("queue full")),
        "admission: no image was rejected by the queue bound");
    Console.WriteLine("Browser incremental-admission checks passed");
}

// ---- 48. Stylesheet fetches through the scheduler: application
// stays in document order although fetches complete in reverse
// order (each sheet's response waits for the NEXT sheet's
// request), and a page with more sheets than the queue bound is
// collected in full via incremental admission. The winning
// color identifies the last-applied sheet: document order ends
// at sheet 12 (#787878); completion order would end at sheet 1.
{
    var stylesFetch = new ManyStylesFetcher(12);
    using var s48View = new BrowserPageView(new BrowserSession(new FakeParser(), stylesFetch), stylesFetch, networkGrant);
    await s48View.NavigateAsync(new Uri("https://styles.test/"));
    Check(s48View.AuthorSheetCount == 12, $"styles-scheduler: all twelve sheets collected (count {s48View.AuthorSheetCount})");
    s48View.Relayout(400, 300);
    var styledFrag = s48View.Layout!.Fragments.First(f => f.Text == "styled");
    Check(styledFrag.Color == "#787878", $"styles-scheduler: application kept document order (winning color {styledFrag.Color})");

    var stylesFetch2 = new ManyStylesFetcher(12);
    using var s48Small = new BrowserPageView(new BrowserSession(new FakeParser(), stylesFetch2), stylesFetch2, networkGrant,
        workBudget: new WorkBudget(MaxQueuedPerPage: 8));
    await s48Small.NavigateAsync(new Uri("https://styles.test/"));
    Check(s48Small.AuthorSheetCount == 12, $"styles-scheduler: all twelve sheets collected under a queue bound of 8 (count {s48Small.AuthorSheetCount})");
    s48Small.Relayout(400, 300);
    var styledFrag2 = s48Small.Layout!.Fragments.First(f => f.Text == "styled");
    Check(styledFrag2.Color == "#787878", $"styles-scheduler: document order also holds under the small bound (winning color {styledFrag2.Color})");
    Console.WriteLine("Browser stylesheet-scheduler checks passed");
}

// ---- 49. Contended multi-view BENCH (timed; prints its numbers
// for docs/page-work-evaluation.md rather than asserting them):
// one view alone collects 12 images at 50 ms each; then three
// views sharing one coordinator collect the same page at once.
// Assertions cover only the structural facts — the process-wide
// peak bound and every image landing; the printed times are the
// measurement (contention cost and finish-time spread).
{
    static async Task<long> TimeViewAsync(BrowserPageView view, string host)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await view.NavigateAsync(new Uri($"https://{host}/"));
        for (int i = 0; i < 400 && view.ImageCount < 12; i++) await Task.Delay(5);
        sw.Stop();
        return sw.ElapsedMilliseconds;
    }

    var soloFetch = new DelayedImageFetcher(12, 50);
    using var soloView = new BrowserPageView(new BrowserSession(new FakeParser(), soloFetch), soloFetch, networkGrant, new WorkBudgetCoordinator());
    var soloMs = await TimeViewAsync(soloView, "solo.test");
    Check(soloView.ImageCount == 12, $"bench: the solo view collects its twelve images (count {soloView.ImageCount})");

    var benchCoordinator = new WorkBudgetCoordinator();
    var contendedFetch = new DelayedImageFetcher(12, 50);
    var benchViews = new List<BrowserPageView>();
    foreach (var host in new[] { "v1.test", "v2.test", "v3.test" })
        benchViews.Add(new BrowserPageView(new BrowserSession(new FakeParser(), contendedFetch), contendedFetch, networkGrant, benchCoordinator));
    var times = await Task.WhenAll(benchViews.Select((v, i) => TimeViewAsync(v, $"v{i + 1}.test")));
    Check(benchViews.All(v => v.ImageCount == 12), "bench: every contended view collects its twelve images");
    Check(contendedFetch.Peak <= 8, $"bench: the shared peak stays within the process-wide total (peak {contendedFetch.Peak})");
    Console.WriteLine($"BENCH multi-view: solo={soloMs}ms contended=[{string.Join(", ", times)}]ms peak={contendedFetch.Peak} (12 images x 50ms per view; per-page 4, process-wide 8)");
    Console.WriteLine("Browser multi-view bench recorded");
}

// ---- 50. Indefinite flex main size (Tom's Hardware T01): a column
// flex container with an auto height has an INDEFINITE main size, so
// flex-grow has no free space to distribute. Before the fix,
// ResolveMain handed the grow item an infinite main size; the
// container's height went infinite and downstream arithmetic turned
// it into NaN line bounds that wedged paint on tomshardware.com
// (a column flex promo block with a flex-grow child). The container
// must size to its items' base sizes (30 + 50 = 80), the following
// block must stack directly below it, and every fragment must land
// at finite coordinates.
if (LexborHtmlParser.IsAvailable)
{
    var flexFetch = new FlexColumnFetcher();
    using var f50View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), flexFetch), flexFetch, networkGrant);
    await f50View.NavigateAsync(new Uri("https://flexcol.test/"));
    var f50 = f50View.Relayout(400, 300)!;
    Check(f50.Fragments.All(f => double.IsFinite(f.BorderBox.X) && double.IsFinite(f.BorderBox.Y) && double.IsFinite(f.BorderBox.Width) && double.IsFinite(f.BorderBox.Height)),
        "flex-column-indefinite: every fragment lands at finite coordinates");
    Check(double.IsFinite(f50.ContentHeight), $"flex-column-indefinite: content height is finite ({f50.ContentHeight})");
    var first50 = f50.Fragments.First(f => f.Text == "first");
    var second50 = f50.Fragments.First(f => f.Text == "second");
    var after50 = f50.Fragments.First(f => f.Text == "after");
    Check(Math.Abs(second50.BorderBox.Y - (first50.BorderBox.Y + 30)) < 0.01,
        $"flex-column-indefinite: the grow item keeps its 30px base size (second at {second50.BorderBox.Y}, first at {first50.BorderBox.Y})");
    Check(Math.Abs(after50.BorderBox.Y - (first50.BorderBox.Y + 80)) < 0.01,
        $"flex-column-indefinite: the container sizes to its items (after at {after50.BorderBox.Y}, first at {first50.BorderBox.Y})");
    Console.WriteLine("Browser flex-column indefinite-main checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - flex-column indefinite-main check not run");

// ---- 51. Attribute selector operators (Slashdot task): ~= |= ^=
// $= *= and the i flag work in the cascade AND in querySelectorAll
// (one shared engine parser), escapes are honoured, and matching
// reacts to attribute mutation in both surfaces. Slashdot's own
// sheets carry ~20 such rules that were previously skipped whole,
// and a page script died on the same parser error (script 27).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var attrFetch = new AttrSelectorFetcher();
    using var a51View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), attrFetch), attrFetch, networkGrant);
    await a51View.NavigateAsync(new Uri("https://attrsel.test/"));
    a51View.Relayout(400, 300);
    var one51 = a51View.Layout!.Fragments.First(f => f.Text == "one");
    Check(one51.Color == "#222222", $"attr-selectors: the ~= rule wins the cascade for a token match (color {one51.Color})");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind~=beta]').length") == 1, "attr-selectors: querySelectorAll ~= counts token members only");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind^=alp]').length") == 2, "attr-selectors: querySelectorAll ^= matches prefixes");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind$=beta]').length") == 1, "attr-selectors: querySelectorAll $= matches suffixes");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind*=pha]').length") == 2, "attr-selectors: querySelectorAll *= matches substrings");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind|=alpha]').length") == 0, "attr-selectors: querySelectorAll |= needs exact or hyphenated");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind=\"ALPHA BETA\" i]').length") == 1, "attr-selectors: the i flag compares case-insensitively");
    a51View.Evaluate("document.querySelectorAll('p')[1].setAttribute('data-kind', 'alpha-x')");
    Check((double?)a51View.Evaluate("document.querySelectorAll('[data-kind|=alpha]').length") == 1, "attr-selectors: |= sees the mutated attribute");
    a51View.Evaluate("document.querySelectorAll('p')[0].setAttribute('data-kind', 'gamma delta')");
    a51View.Relayout(400, 300);
    var one51b = a51View.Layout!.Fragments.First(f => f.Text == "one");
    Check(one51b.Color == "#333333", $"attr-selectors: the cascade restyles after mutation (color {one51b.Color})");
    Console.WriteLine("Browser attribute-selector checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - attribute-selector checks not run");

// ---- 52. Live collections (Slashdot task): getElementsByTagName /
// getElementsByClassName on document and elements return LIVE
// collections — the same wrapper reflects insertions, removals and
// class changes, with stable identity per (scope, kind, query).
// This is the API whose absence killed Slashdot's all-minified.js
// bundle (script 10) before jQuery was ever assigned.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var collFetch = new LiveCollectionFetcher();
    using var c52View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), collFetch), collFetch, networkGrant);
    await c52View.NavigateAsync(new Uri("https://livecoll.test/"));
    Check((double?)c52View.Evaluate("document.getElementsByTagName('*').length") == 7, "live-collections: tag '*' counts every element");
    Check((double?)c52View.Evaluate("document.getElementsByTagName('p').length") == 2, "live-collections: tag name filters");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('a').length") == 3, "live-collections: class name filters");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('a b').length") == 1, "live-collections: multiple classes must all be present");
    Check((double?)c52View.Evaluate("document.getElementsByClassName('').length") == 0, "live-collections: an empty class query matches nothing");
    Check((double?)c52View.Evaluate("document.getElementById('host').getElementsByTagName('span').length") == 1, "live-collections: element scope searches descendants");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p') === document.getElementsByTagName('p')") == true, "live-collections: wrapper identity is stable");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('div').namedItem('host') === document.getElementById('host')") == true, "live-collections: namedItem resolves by id");
    c52View.Evaluate("window.__c = document.getElementsByClassName('a')");
    c52View.Evaluate("window.__n = document.createElement('p'); __n.setAttribute('class', 'a'); document.getElementById('host').appendChild(__n)");
    Check((double?)c52View.Evaluate("__c.length") == 4, "live-collections: an insertion is visible through the same wrapper");
    Check((bool?)c52View.Evaluate("__c[3] === __n") == true, "live-collections: indexed access returns the inserted node");
    Check((bool?)c52View.Evaluate("__c.item(99) === null") == true, "live-collections: item() out of range is null");
    c52View.Evaluate("__n.setAttribute('class', 'x')");
    Check((double?)c52View.Evaluate("__c.length") == 3, "live-collections: a class change is visible through the same wrapper");
    // The core Node surface the bundle chain hit next: nodeType,
    // child/sibling navigation, parentNode, dataset.
    Check((double?)c52View.Evaluate("document.nodeType") == 9, "node-surface: document nodeType is 9");
    Check((double?)c52View.Evaluate("document.getElementById('host').nodeType") == 1, "node-surface: element nodeType is 1");
    Check((double?)c52View.Evaluate("document.getElementById('host').firstChild.firstChild.nodeType") == 3, "node-surface: text nodeType is 3");
    Check((bool?)c52View.Evaluate("document.getElementById('host').firstChild === document.getElementsByTagName('p')[0]") == true, "node-surface: firstChild is the first element child here");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[0].nextSibling === document.getElementsByTagName('p')[1]") == true, "node-surface: nextSibling walks children");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[1].previousSibling === document.getElementsByTagName('p')[0]") == true, "node-surface: previousSibling walks back");
    Check((bool?)c52View.Evaluate("document.getElementById('host').lastChild === __n") == true, "node-surface: lastChild is the appended node");
    Check((bool?)c52View.Evaluate("document.getElementsByTagName('p')[0].parentNode === document.getElementById('host')") == true, "node-surface: parentNode reaches the host");
    Check((bool?)c52View.Evaluate("document.documentElement.parentNode === document") == true, "node-surface: the root element's parentNode is the document");
    Check((double?)c52View.Evaluate("document.getElementById('host').childNodes.length") == 4, "node-surface: childNodes counts all child kinds (incl. the appended node)");
    Check((string?)c52View.Evaluate("document.getElementById('host').dataset.source") == "wire", "node-surface: dataset reads data-* attributes");
    Check((string?)c52View.Evaluate("document.getElementById('host').dataset.longName") == "x", "node-surface: dataset maps kebab-case to camelCase");
    c52View.Evaluate("document.getElementById('host').dataset.newKey = 'v'");
    Check((string?)c52View.Evaluate("document.getElementById('host').getAttribute('data-new-key')") == "v", "node-surface: dataset writes become attributes");
    c52View.Evaluate("delete document.getElementById('host').dataset.source");
    Check((bool?)c52View.Evaluate("document.getElementById('host').getAttribute('data-source') === null") == true, "node-surface: dataset delete removes the attribute");
    Check((double?)c52View.Evaluate("document.getElementById('host').cloneNode(false).childNodes.length") == 0, "node-surface: a shallow clone has no children");
    Check((bool?)c52View.Evaluate("document.getElementById('host').cloneNode(false).getAttribute('id') === 'host'") == true, "node-surface: a shallow clone copies attributes");
    Check((double?)c52View.Evaluate("document.getElementById('host').cloneNode(true).childNodes.length") == 4, "node-surface: a deep clone copies the subtree");
    Check((bool?)c52View.Evaluate("document.getElementById('host').cloneNode(true).parentNode === null") == true, "node-surface: a clone is detached");
    c52View.Evaluate("window.__clone = document.getElementById('host').cloneNode(true); __clone.setAttribute('id', 'clone')");
    Check((bool?)c52View.Evaluate("document.getElementById('host') !== null && __clone.getAttribute('id') === 'clone'") == true, "node-surface: mutating a clone leaves the original alone");
    c52View.Evaluate("window.__frag = document.createDocumentFragment(); window.__fp = document.createElement('em'); __frag.appendChild(__fp); __frag.appendChild(document.createElement('em'))");
    Check((double?)c52View.Evaluate("__frag.nodeType") == 11, "node-surface: a fragment's nodeType is 11");
    Check((double?)c52View.Evaluate("__frag.childNodes.length") == 2, "node-surface: a fragment holds children before insertion");
    c52View.Evaluate("window.__hostCount = document.getElementById('host').childNodes.length; document.getElementById('host').appendChild(__frag)");
    Check((bool?)c52View.Evaluate("__frag.childNodes.length === 0 && document.getElementById('host').childNodes.length === __hostCount + 2") == true, "node-surface: inserting a fragment splices its children and empties it");
    c52View.Evaluate("window.__marker = document.createElement('b'); document.getElementById('host').insertBefore(__marker, document.getElementById('host').firstChild)");
    Check((bool?)c52View.Evaluate("document.getElementById('host').firstChild === __marker") == true, "node-surface: insertBefore places the node at the reference");
    c52View.Evaluate("document.getElementById('host').removeChild(__marker)");
    Check((bool?)c52View.Evaluate("__marker.parentNode === null") == true, "node-surface: removeChild detaches the node");
    Console.WriteLine("Browser live-collection checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - live-collection checks not run");

// ---- 53. document.URL / document.location (Slashdot task): the
// document reads the same navigation bridge as window.location —
// the final URL after redirects, refreshed on page replacement,
// one shared Location object. Slashdot scripts 4/22/24/25 died on
// document.URL.indexOf; script 29 on document.location.href.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var u53View = new BrowserPageView(new BrowserSession(new FakeParser(), new RedirectStubFetcher()), pageCapabilities: networkGrant);
    await u53View.NavigateAsync(new Uri("https://docurl.test/start"));
    Check(u53View.CurrentUri?.ToString() == "https://docurl.test/landing?from=start", "document-url: the stub redirect lands on the final URL");
    Check(u53View.Evaluate("document.URL") as string == "https://docurl.test/landing?from=start", "document-url: document.URL reads the final (post-redirect) URL");
    Check((double?)u53View.Evaluate("document.URL.indexOf('landing')") == 20, "document-url: the Slashdot script-4 pattern (document.URL.indexOf) works");
    Check(u53View.Evaluate("document.location.href") as string == "https://docurl.test/landing?from=start", "document-url: document.location.href agrees");
    Check((bool?)u53View.Evaluate("document.location === location") == true, "document-url: document.location is the window's Location object");
    Check(u53View.Evaluate("document.location.pathname + document.location.search") as string == "/landing?from=start", "document-url: document.location parts come from the final URL");
    await u53View.NavigateAsync(new Uri("https://docurl.test/other"));
    Check(u53View.Evaluate("document.URL") as string == "https://docurl.test/other", "document-url: page replacement refreshes document.URL");
    u53View.Evaluate("document.location.assign('https://docurl.test/start')");
    for (int i = 0; i < 40 && u53View.CurrentUri?.ToString() != "https://docurl.test/landing?from=start"; i++) await Task.Delay(10);
    Check(u53View.CurrentUri?.ToString() == "https://docurl.test/landing?from=start", "document-url: document.location.assign navigates (through the redirect)");
    Console.WriteLine("Browser document-url checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - document-url checks not run");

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

// ---- 55. @font-face (Slashdot task): the rule is parsed, the font
// is fetched through the checked resource path, registered under
// the page context, and matched by family in measurement — text in
// the registered family measures exactly like the typeface the
// font was decoded from (here a system font's bytes standing in
// for a redistributable test font), while an unregistered family
// falls back. Slashdot's sdicon icon font is the site check.
// The probe text is "QQ": Arial and Times New Roman coincide on
// most short strings (Arial kerns Q,j by exactly its Q-advance
// difference — Chrome-verified), but their Q advances differ.
if (LexborHtmlParser.IsAvailable && File.Exists(@"C:\Windows\Fonts\arial.ttf") && File.Exists(@"C:\Windows\Fonts\times.ttf"))
{
    var fontFetch = new FontFaceFetcher(@"C:\Windows\Fonts\arial.ttf");
    var f55View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetch), fontFetch, networkGrant);
    await f55View.NavigateAsync(new Uri("https://fontface.test/"));
    // Fonts land in the background since the responsiveness
    // programme (publication no longer waits for them): poll the
    // relayout until the registration is visible or 5s pass.
    var f55 = f55View.Relayout(600, 300)!;
    for (int i = 0; i < 100; i++)
    {
        var probePs = f55View.Document!.Descendants(f55View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
        double ProbeWidth(int idx)
        {
            var tid = probePs[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            return f55.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
        }
        if (Math.Abs(ProbeWidth(0) - ProbeWidth(1)) < 0.01) break;
        await Task.Delay(50);
        f55 = f55View.Relayout(600, 300)!;
    }
    var ps55 = f55View.Document!.Descendants(f55View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
    double TextWidth55(int i)
    {
        var textId = ps55[i].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return f55.Fragments.First(f => f.SourceNodeId == textId).BorderBox.Width;
    }
    Check(Math.Abs(TextWidth55(0) - TextWidth55(1)) < 0.01, $"font-face: the registered face measures like its source typeface (web {TextWidth55(0)} vs system {TextWidth55(1)})");
    Check(!f55View.StyleDiagnostics.Any(d => d.Contains("@font-face")), "font-face: no font diagnostics on the happy path");
    f55View.Dispose();
    // A second page registering the same family name from different
    // bytes must measure with ITS font: the first page's registration
    // died with its context (no registry leakage across pages).
    var fontFetch2 = new FontFaceFetcher(@"C:\Windows\Fonts\times.ttf");
    using var f55bView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetch2), fontFetch2, networkGrant);
    await f55bView.NavigateAsync(new Uri("https://fontface.test/"));
    var f55b = f55bView.Relayout(600, 300)!;
    for (int i = 0; i < 100; i++)
    {
        var probePsB = f55bView.Document!.Descendants(f55bView.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
        double ProbeWidthB(int idx)
        {
            var tid = probePsB[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            return f55b.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
        }
        if (Math.Abs(ProbeWidthB(0) - ProbeWidthB(2)) < 0.01) break;
        await Task.Delay(50);
        f55b = f55bView.Relayout(600, 300)!;
    }
    var ps55b = f55bView.Document!.Descendants(f55bView.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
    double TextWidth55b(int i)
    {
        var textId = ps55b[i].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return f55b.Fragments.First(f => f.SourceNodeId == textId).BorderBox.Width;
    }
    Check(Math.Abs(TextWidth55b(0) - TextWidth55b(2)) < 0.01, $"font-face: the second page's registration measures like its own bytes (web {TextWidth55b(0)} vs Times {TextWidth55b(2)})");
    Check(Math.Abs(TextWidth55b(0) - TextWidth55b(1)) > 0.5, $"font-face: the first page's Arial registration did not leak (web {TextWidth55b(0)} vs Arial {TextWidth55b(1)})");
    Console.WriteLine("Browser font-face checks passed");
}
else Console.WriteLine("skip: lexbor unavailable or no system font fixture - font-face checks not run");

// ---- 56. calc() (Slashdot task): typed arithmetic resolves at the
// used-value boundary — a percentage/length mix for width, a
// product-plus-length for height, an em sum for a margin, a
// parenthesised division for a second width, a length sum for
// font-size — and a type-mixing calc (length + number) is invalid,
// leaving the property at its automatic value.
if (LexborHtmlParser.IsAvailable)
{
    var calcFetch = new CalcFetcher();
    using var c56View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), calcFetch), calcFetch, networkGrant);
    await c56View.NavigateAsync(new Uri("https://calc.test/"));
    var c56 = c56View.Relayout(600, 400)!;
    var doc56 = c56View.Document!;
    Fragment BoxOf56(string id)
    {
        var node = doc56.Descendants(doc56.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == id);
        return c56.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null);
    }
    var a56 = BoxOf56("a");
    Check(Math.Abs(a56.BorderBox.Width - 282) < 0.01 && Math.Abs(a56.BorderBox.Height - 45) < 0.01 && Math.Abs(a56.BorderBox.X - 28) < 0.01, $"calc: width calc(50% - 10px), height calc(20px * 2 + 5px), margin-left calc(1em + 4px) (got {a56.BorderBox})");
    var b56 = BoxOf56("b");
    Check(Math.Abs(b56.BorderBox.Width - 584) < 0.01 && Math.Abs(b56.BorderBox.Height - 30) < 0.01, $"calc: width calc(10px + 5) is invalid and stays automatic (got {b56.BorderBox})");
    var c56Box = BoxOf56("c");
    Check(Math.Abs(c56Box.BorderBox.Width - 272) < 0.01, $"calc: width calc((100% - 40px) / 2) (got {c56Box.BorderBox})");
    Console.WriteLine("Browser calc checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - calc checks not run");

// ---- 57. Table fixup (Slashdot task): the exact child isolated
// from the live page was a whitespace-only text node directly
// under <table id="bottomadtable"> — box generation kept it (a row
// group is not a "block-level sibling"), and table layout dropped
// it with a diagnostic on every layout. CSS 2.1 §17.2.1: such text
// generates no box, a caption is a caption, and misplaced content
// (here script-inserted, the form-in-table shape) is wrapped in
// anonymous row/cell boxes and renders instead of vanishing.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tableFetch = new TableFixupFetcher();
    using var t57View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tableFetch), tableFetch, networkGrant);
    await t57View.NavigateAsync(new Uri("https://tablefix.test/"));
    var t57 = t57View.Relayout(600, 400)!;
    Check(!t57.Diagnostics.Any(d => d.Contains("non-row child")), "table fixup: no table child is skipped");
    Check(t57.Fragments.Any(f => f.Text == "MisText"), "table fixup: script-inserted misplaced content renders inside the table");
    var doc57 = t57View.Document!;
    var form57 = doc57.Descendants(doc57.DocumentNode).First(n => n.GetAttribute("id") == "frm");
    Check(t57.Fragments.Any(f => f.SourceNodeId == form57.Id), "table fixup: a form inserted into a table keeps its box (form semantics preserved)");
    var cap57 = t57.Fragments.First(f => f.Text == "CapText");
    var cell57 = t57.Fragments.First(f => f.Text == "CellText");
    Check(cap57.BorderBox.Y < cell57.BorderBox.Y, $"table fixup: the caption renders above the rows (caption y {cap57.BorderBox.Y}, cell y {cell57.BorderBox.Y})");
    Console.WriteLine("Browser table-fixup checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - table-fixup checks not run");

// ---- 58. <picture>/<source>/srcset (Tom's Hardware task: 94
// pictures, 188 srcset attributes): the URL an img loads is the
// selection, not necessarily its src. Asserted on the fetcher's
// recorded requests — the observable end of the pipeline — at the
// pre-layout snapshot viewport (1024, the collection default).
if (LexborHtmlParser.IsAvailable)
{
    var srcsetFetch = new SrcsetFetcher();
    using var s58View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), srcsetFetch), srcsetFetch, networkGrant);
    await s58View.NavigateAsync(new Uri("https://srcset.test/"));
    for (int i = 0; i < 100 && s58View.ImageCount < 7; i++) await Task.Delay(50);
    Check(s58View.ImageCount == 7, $"srcset: all seven images land (count {s58View.ImageCount})");
    var got58 = srcsetFetch.ImageRequests;
    Check(got58.Contains("https://srcset.test/d1.png") && !got58.Contains("https://srcset.test/d2.png"), "srcset: density candidates pick the smallest density >= 1 (1x over 2x)");
    Check(got58.Contains("https://srcset.test/w800.png") && !got58.Contains("https://srcset.test/w400.png") && !got58.Contains("https://srcset.test/w1600.png"), "srcset: width candidates resolve sizes (50vw of 1024 = 512 -> 800w)");
    Check(got58.Contains("https://srcset.test/pic-small.png") && !got58.Contains("https://srcset.test/pic-big.png") && !got58.Contains("https://srcset.test/pic-own.png"), "picture: the first source whose media matches supplies the image");
    Check(got58.Contains("https://srcset.test/img4.png") && !got58.Contains("https://srcset.test/future.png"), "picture: a source with an unsupported type is passed over");
    Check(got58.Contains("https://srcset.test/good.png") && !got58.Contains("https://srcset.test/bad.png"), "srcset: an invalid candidate (0w) is dropped; the largest wins when none meets the need");
    Check(got58.Contains("https://srcset.test/only.png") && !got58.Contains("https://srcset.test/fallback.png"), "srcset: the img's own srcset beats its src");
    Console.WriteLine("Browser srcset checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - srcset checks not run");

// ---- 59. localStorage (Slashdot task; design in
// docs/page-network-access.md): origin-scoped areas, the Storage
// surface (methods, length, key order, named properties), string
// coercion, persistence across navigations, views and — through a
// file-backed store — browser restarts; isolation between origins
// and between http/https; the quota error; and the opaque-origin
// error. Slashdot's script 32 threw ReferenceError for the missing
// global before this slice.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var storageFetch = new StorageFetcher();
    using var s59View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59View.NavigateAsync(new Uri("https://storage.test/"));
    object? Ev(string script) => s59View.Evaluate(script);
    Check((string?)Ev("localStorage.setItem('a', '1'); localStorage.getItem('a')") == "1", "storage: set/get roundtrip");
    Check((double?)Ev("localStorage.length") == 1, "storage: length counts the area's keys");
    Check((string?)Ev("localStorage.setItem('n', 42); localStorage.getItem('n')") == "42", "storage: values are coerced to strings");
    Check((string?)Ev("localStorage.key(0) + '|' + localStorage.key(1)") == "a|n", "storage: key(n) reports insertion order");
    Check((bool?)Ev("localStorage.key(9) === null && localStorage.getItem('absent') === null") == true, "storage: absent keys and indexes read as null");
    Check((string?)Ev("localStorage.named = 'via-prop'; localStorage.getItem('named') + '|' + localStorage.named") == "via-prop|via-prop", "storage: named properties are the keys, both ways");
    Check((string?)Ev("Object.keys(localStorage).join(',')") == "a,n,named", "storage: enumeration reports the keys in order");
    Check((bool?)Ev("localStorage.getItem === localStorage.getItem") == true, "storage: method identity is stable");
    Check((string?)Ev("localStorage.removeItem('a'); localStorage.length + '|' + (localStorage.getItem('a') === null)") == "2|true", "storage: removeItem shrinks the area");
    await s59View.NavigateAsync(new Uri("https://storage.test/other"));
    Check((string?)Ev("localStorage.getItem('n')") == "42", "storage: the area survives navigation within the origin");
    using var s59Second = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Second.NavigateAsync(new Uri("https://storage.test/elsewhere"));
    Check((string?)s59Second.Evaluate("localStorage.getItem('named')") == "via-prop", "storage: a second view of the session shares the origin's area");
    using var s59Other = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Other.NavigateAsync(new Uri("https://other.test/"));
    Check((bool?)s59Other.Evaluate("localStorage.getItem('n') === null && localStorage.length === 0") == true, "storage: another origin's area is empty (isolation)");
    await s59Other.NavigateAsync(new Uri("http://storage.test/"));
    Check((bool?)s59Other.Evaluate("localStorage.getItem('n') === null") == true, "storage: http and https areas of one host are distinct");
    Check((double?)Ev("localStorage.setItem('long', 'y'.repeat(100000)); localStorage.getItem('long').length") == 100000, "storage: a 100k value round-trips at full length (the JS-to-managed string path does not truncate)");
    Check((string?)Ev("localStorage.removeItem('long'); var fill = 'x'.repeat(1000000); for (var i = 0; i < 5; i++) localStorage.setItem('fill' + i, fill); 'filled'") == "filled", "storage: five 1M values fit under the quota");
    Check((string?)Ev("try { localStorage.setItem('one-more', 'x'.repeat(300000)); 'no-throw' } catch (e) { e.name }") == "QuotaExceededError", "storage: a setItem past the quota throws QuotaExceededError");
    Check((bool?)Ev("localStorage.getItem('one-more') === null") == true, "storage: the failed setItem stored nothing");
    Check((string?)Ev("try { localStorage.setItem('fill0', 'y'.repeat(2000000)); 'no-throw' } catch (e) { e.name }") == "QuotaExceededError", "storage: an over-quota overwrite also throws QuotaExceededError");
    Check((string?)Ev("localStorage.getItem('fill0').length + '|' + localStorage.getItem('fill0')[0] + '|' + localStorage.length + '|' + Object.keys(localStorage).join(',')") == "1000000|x|7|n,named,fill0,fill1,fill2,fill3,fill4", "storage: a rejected write leaves the previous value, the reported length and the key order unchanged");
    Check((string?)Ev("localStorage.clear(); localStorage.length + '|' + (localStorage.getItem('n') === null)") == "0|true", "storage: clear empties the area");
    // Persistence across a restart: a fresh store instance over the
    // same file sees what a previous instance wrote.
    var storageDir = Path.Combine(Path.GetTempPath(), "nct-checks-storage-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(storageDir);
    var storagePath = Path.Combine(storageDir, "storage.json");
    var fileFetch1 = new StorageFetcher { Storage = new WebStorage(storagePath) };
    using (var fileView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fileFetch1), fileFetch1, networkGrant))
    {
        await fileView.NavigateAsync(new Uri("https://persist.test/"));
        fileView.Evaluate("localStorage.setItem('kept', 'across-restarts')");
    }
    var fileFetch2 = new StorageFetcher { Storage = new WebStorage(storagePath) };
    using var fileView2 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fileFetch2), fileFetch2, networkGrant);
    await fileView2.NavigateAsync(new Uri("https://persist.test/"));
    Check((string?)fileView2.Evaluate("localStorage.getItem('kept')") == "across-restarts", "storage: a file-backed store survives a new store instance (restart)");
    Directory.Delete(storageDir, recursive: true);
    // An opaque origin has no area: operations throw SecurityError.
    using var s59Opaque = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Opaque.NavigateAsync(new Uri("about:blank"));
    Check((string?)s59Opaque.Evaluate("try { localStorage.getItem('x'); 'no-throw' } catch (e) { e.name }") == "SecurityError", "storage: an opaque origin's operations throw SecurityError");
    Console.WriteLine("Browser storage checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - storage checks not run");

// ---- 60. linear-gradient backgrounds (Slashdot task): the painter
// renders the computed background-image's gradient layer over the
// background color. Verified by sampling painted pixels: direction
// keywords and angles, explicit stop positions, the shorthand
// carrying the gradient, and a translucent gradient blending over
// the background color beneath it.
if (LexborHtmlParser.IsAvailable)
{
    var gradientPage = """
        <html><head><style>
        div { width: 200px; height: 100px; }
        #g1 { background-image: linear-gradient(to bottom, rgb(255,0,0), rgb(0,0,255)); }
        #g2 { background: linear-gradient(to right, rgb(0,0,0) 25%, rgb(255,255,255) 75%); }
        #g3 { background-color: rgb(0,255,0); background-image: linear-gradient(to bottom, rgba(255,0,0,0.5), rgba(255,0,0,0.5)); }
        #g4 { background-image: linear-gradient(90deg, rgb(255,0,0), rgb(0,0,255)); }
        </style></head><body>
        <div id="g1"></div><div id="g2"></div><div id="g3"></div><div id="g4"></div>
        </body></html>
        """;
    var gradientFetch = new StorageFetcher();
    using var gView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gradientFetch), gradientFetch, networkGrant);
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(gradientPage));
    gView.Relayout(800, 600);
    using var gSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500));
    gView.Paint(gSurface.Canvas, 800);
    gSurface.Canvas.Flush();
    using var gSnapshot = gSurface.Snapshot();
    using var gBitmap = SkiaSharp.SKBitmap.FromImage(gSnapshot);
    SkiaSharp.SKColor Px(string id, double dx, double dy)
    {
        var node = gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = gView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return gBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool Near(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(Near(Px("g1", 100, 3), 255, 0, 0) && Near(Px("g1", 100, 96), 0, 0, 255), "gradient: to bottom runs red at the top to blue at the bottom");
    Check(Near(Px("g1", 100, 50), 128, 0, 128), "gradient: the midpoint blends the stops");
    Check(Near(Px("g2", 10, 50), 0, 0, 0) && Near(Px("g2", 100, 50), 128, 128, 128) && Near(Px("g2", 190, 50), 255, 255, 255), "gradient: explicit percentage stops hold, blend and hold (shorthand-carried)");
    Check(Near(Px("g3", 100, 50), 128, 128, 0), "gradient: a translucent gradient blends over the background color");
    Check(Near(Px("g4", 3, 50), 255, 0, 0) && Near(Px("g4", 196, 50), 0, 0, 255), "gradient: 90deg runs left to right like 'to right'");
    Console.WriteLine("Browser gradient checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - gradient checks not run");

// ---- 61. box-shadow painting (Slashdot task): outer shadows below
// the background and masked out of the border box, spread, blur,
// inset shadows above the background, and `none`. Verified by
// sampling painted pixels around known boxes.
if (LexborHtmlParser.IsAvailable)
{
    var shadowPage = """
        <html><head><style>
        div { width: 100px; height: 100px; margin-bottom: 40px; background-color: rgb(255,255,255); }
        #s1 { box-shadow: 10px 10px 0 0 rgb(0,0,0); }
        #s2 { box-shadow: 0 0 0 10px rgb(0,0,255); }
        #s3 { box-shadow: inset 0 0 0 10px rgb(255,0,0); }
        #s4 { box-shadow: 0 0 12px 0 rgb(0,0,0); }
        #s5 { box-shadow: none; }
        </style></head><body>
        <div id="s1"></div><div id="s2"></div><div id="s3"></div><div id="s4"></div><div id="s5"></div>
        </body></html>
        """;
    var shadowFetch = new StorageFetcher();
    using var shView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), shadowFetch), shadowFetch, networkGrant);
    await shView.LoadBytesAsync(Encoding.UTF8.GetBytes(shadowPage));
    shView.Relayout(800, 800);
    using var shSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 800));
    shView.Paint(shSurface.Canvas, 800);
    shSurface.Canvas.Flush();
    using var shSnapshot = shSurface.Snapshot();
    using var shBitmap = SkiaSharp.SKBitmap.FromImage(shSnapshot);
    SkiaSharp.SKColor SPx(string id, double dx, double dy)
    {
        var node = shView.Document!.Descendants(shView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = shView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return shBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool SNear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(SNear(SPx("s1", 105, 105), 0, 0, 0) && SNear(SPx("s1", 50, 50), 255, 255, 255) && SNear(SPx("s1", 116, 116), 255, 255, 255), "shadow: an offset outer shadow paints outside the box, is masked inside it, and ends at its shape");
    Check(SNear(SPx("s2", -5, 50), 0, 0, 255) && SNear(SPx("s2", 105, 50), 0, 0, 255), "shadow: spread expands the shadow shape on every side");
    Check(SNear(SPx("s3", 5, 50), 255, 0, 0) && SNear(SPx("s3", 50, 50), 255, 255, 255), "shadow: an inset shadow bands the inside edge and leaves the center");
    var blurred = SPx("s4", -6, 50);
    Check(Math.Abs(blurred.Red - blurred.Green) <= 12 && Math.Abs(blurred.Green - blurred.Blue) <= 12 && blurred.Red is > 40 and < 215 && SNear(SPx("s4", 50, 50), 255, 255, 255), "shadow: blur softens the shadow's edge (gray outside, masked inside)");
    Check(SNear(SPx("s5", 105, 50), 255, 255, 255) && SNear(SPx("s5", 50, 105), 255, 255, 255), "shadow: box-shadow none paints nothing");
    Console.WriteLine("Browser box-shadow checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - box-shadow checks not run");

// ---- 62. CSS transforms (Slashdot task): layout boxes stay put;
// painting applies each element's transform about its origin,
// composed through ancestors, and hit testing inverse-maps the
// point through the same matrices. Verified by painted pixels and
// by link hit testing at transformed positions.
if (LexborHtmlParser.IsAvailable)
{
    var transformPage = """
        <html><head><style>
        .box { width: 100px; height: 100px; margin-bottom: 60px; }
        #t1 { transform: translate(50px, 20px); background-color: rgb(255,0,0); }
        #t2 { transform: rotate(45deg); background-color: rgb(0,0,255); }
        #t3 { width: 50px; height: 50px; transform: scale(2); background-color: rgb(0,200,0); }
        #p { transform: translate(100px, 0px); width: 200px; height: 100px; }
        #c { width: 50px; height: 50px; background-color: rgb(255,0,0); }
        </style></head><body>
        <div id="t1" class="box"></div><div id="t2" class="box"></div><div id="t3" class="box"></div>
        <div id="p"><div id="c"></div></div>
        </body></html>
        """;
    var transformFetch = new StorageFetcher();
    using var tView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), transformFetch), transformFetch, networkGrant);
    await tView.LoadBytesAsync(Encoding.UTF8.GetBytes(transformPage));
    tView.Relayout(800, 900);
    using var tSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 900));
    tView.Paint(tSurface.Canvas, 800);
    tSurface.Canvas.Flush();
    using var tSnapshot = tSurface.Snapshot();
    using var tBitmap = SkiaSharp.SKBitmap.FromImage(tSnapshot);
    (Nct.Layout.Rect Box, SkiaSharp.SKColor At) Probe(string id, double dx, double dy)
    {
        var node = tView.Document!.Descendants(tView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = tView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box, tBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy)));
    }
    bool TNear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(TNear(Probe("t1", 100, 70).At, 255, 0, 0) && TNear(Probe("t1", 25, 10).At, 255, 255, 255), "transform: translate moves the painted box by the offset (and vacates the origin corner)");
    var t2Box = Probe("t2", 50, -15);
    Check(TNear(t2Box.At, 0, 0, 255) && TNear(Probe("t2", 3, 3).At, 255, 255, 255) && TNear(Probe("t2", 50, 50).At, 0, 0, 255), "transform: rotate(45deg) paints the diamond (vertex above the box, corner vacated, center covered)");
    Check(TNear(Probe("t3", 65, 25).At, 0, 200, 0) && TNear(Probe("t3", 85, 25).At, 255, 255, 255), "transform: scale(2) about the center doubles the painted extent");
    Check(TNear(Probe("c", 125, 25).At, 255, 0, 0) && TNear(Probe("c", 25, 25).At, 255, 255, 255), "transform: an ancestor's transform composes onto descendants");
    // Hit testing follows the painted geometry.
    var linkPage = """
        <html><body>
        <a id="lnk" href="https://example.com/target" style="display: block; width: 100px; height: 50px; transform: translate(200px, 30px)">go</a>
        </body></html>
        """;
    using var hView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), transformFetch), transformFetch, networkGrant);
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(linkPage));
    hView.Relayout(800, 600);
    var linkNode = hView.Document!.Descendants(hView.Document.DocumentNode).First(n => n.GetAttribute("id") == "lnk");
    var linkBox = hView.Layout!.Fragments.First(f => f.SourceNodeId == linkNode.Id && f.Text is null).BorderBox;
    Check(hView.HitTestLink(linkBox.X + 250, linkBox.Y + 55) == "https://example.com/target", "transform: hit testing finds the link at its translated position");
    Check(hView.HitTestLink(linkBox.X + 50, linkBox.Y + 25) is null, "transform: hit testing misses the link at its untransformed position");
    Console.WriteLine("Browser transform checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - transform checks not run");

// ---- 63. navigator.userAgent (Slashdot bundle trace): the bundle
// carrying the page's jQuery died at load on
// uaMatch(navigator.userAgent) — userAgent was absent, so the call
// received undefined and threw on a.toLowerCase(). The property now
// returns the fetcher's wire UA; appVersion shares it (the UA has
// no "Mozilla/" prefix to strip). The uaMatch-shaped probe below
// is the bundle's own call shape, reduced.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var navFetch = new FakeFetcher();
    using var navView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), navFetch), navFetch, networkGrant);
    await navView.LoadBytesAsync(Encoding.UTF8.GetBytes("<html><body><p>nav</p></body></html>"));
    Check((string?)navView.Evaluate("navigator.userAgent") == PageFetcher.UserAgentString, "navigator: userAgent returns the wire UA string");
    Check((string?)navView.Evaluate("navigator.appVersion") == PageFetcher.UserAgentString, "navigator: appVersion returns the same string (no Mozilla/ prefix to strip)");
    Check((string?)navView.Evaluate("function uaMatch(a){ a = a.toLowerCase(); var b = /(chrome)[ \\/]([\\w.]+)/.exec(a) || /(webkit)[ \\/]([\\w.]+)/.exec(a) || []; return b[1] || ''; } uaMatch(navigator.userAgent)") == "", "navigator: the bundle's uaMatch call shape runs without throwing");
    Console.WriteLine("Browser navigator checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - navigator checks not run");

// ---- 64. URL / URLSearchParams / Image (Slashdot follow-on):
// scripts 4 and 27 threw ReferenceError for the missing URL and
// URLSearchParams globals, script 32 for Image. The URL model
// (UrlModel.cs) parses on System.Uri and serializes in the WHATWG
// shape; searchParams is the URL's own pair list, so the two
// surfaces reflect each other. Image constructs a detached <img>
// element (the beacon pattern), and img.src IDL reflection — set
// writes the attribute, get resolves it against the document URL —
// comes with it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var urlFetch = new UrlTestFetcher();
    using var urlView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), urlFetch), urlFetch, networkGrant);
    await urlView.NavigateAsync(new Uri("https://url.test/dir/page.html?init=1"));
    object? UEv(string script) => urlView.Evaluate(script);
    Check((string?)UEv("new URL('https://EXAMPLE.com:443/a/b?x=1&x=2#frag').href") == "https://example.com/a/b?x=1&x=2#frag", "url: href normalizes case and elides the default port");
    Check((string?)UEv("var u = new URL('https://user:pw@example.com:8443/p'); u.protocol + '|' + u.username + '|' + u.password + '|' + u.host + '|' + u.hostname + '|' + u.port + '|' + u.pathname + '|' + u.origin") == "https:|user|pw|example.com:8443|example.com|8443|/p|https://example.com:8443", "url: components parse (userinfo, host, port, origin)");
    Check((string?)UEv("new URL('https://example.com').pathname + '|' + new URL('https://example.com').href") == "/|https://example.com/", "url: an authority with an empty path serializes with /");
    Check((string?)UEv("new URL('../up?q=1', 'https://base.test/a/b/c.html').href") == "https://base.test/a/up?q=1", "url: relative input resolves against an explicit base");
    Check((string?)UEv("new URL('/abs').href") == "https://url.test/abs", "url: the document URL is the implicit base");
    Check((string?)UEv("try { new URL('http://'); 'no-throw' } catch (e) { e.name }") == "TypeError", "url: an invalid URL throws TypeError");
    Check((bool?)UEv("new URL('https://x.test/') instanceof URL && new URLSearchParams() instanceof URLSearchParams") == true, "url: instances satisfy instanceof");
    Check((string?)UEv("var u2 = new URL('https://x.test/p'); u2.search = 'a=1&b=2'; u2.hash = 'sec'; u2.pathname = 'q/r'; u2.port = '8080'; u2.href") == "https://x.test:8080/q/r?a=1&b=2#sec", "url: setters rewrite the href");
    Check((string?)UEv("var u3 = new URL('https://x.test/?a=1'); u3.searchParams.append('b', '2'); u3.search + '|' + (u3.searchParams === u3.searchParams) + '|' + u3.href") == "?a=1&b=2|true|https://x.test/?a=1&b=2", "url: searchParams is the URL's own list (identity, reflection into href)");
    Check((string?)UEv("var u4 = new URL('https://x.test/'); u4.search = 'k=v'; u4.searchParams.get('k')") == "v", "url: setting search re-parses into searchParams");
    Check((string?)UEv("var p = new URLSearchParams('a=1&a=2&b=hello+world&c=%7E'); p.get('a') + '|' + p.getAll('a').join(',') + '|' + p.get('b') + '|' + p.get('c') + '|' + p.size") == "1|1,2|hello world|~|4", "params: string init decodes + and %, get/getAll/size");
    Check((string?)UEv("var p2 = new URLSearchParams(); p2.append('sp', 'a b'); p2.append('tilde', '~'); p2.toString()") == "sp=a+b&tilde=%7E", "params: serialization is the urlencoded form");
    Check((string?)UEv("var p3 = new URLSearchParams('b=1&a=2&b=3'); p3.set('b', '9'); p3.delete('a'); p3.toString() + '|' + p3.has('a') + '|' + p3.has('b', '9')") == "b=9|false|true", "params: set collapses duplicates, delete and has(value)");
    Check((string?)UEv("new URLSearchParams([['x', '1'], ['y', '2']]).toString()") == "x=1&y=2", "params: sequence init");
    Check((string?)UEv("new URLSearchParams({m: '3'}).get('m')") == "3", "params: record init");
    Check((string?)UEv("new URLSearchParams(new URLSearchParams('q=9')).toString()") == "q=9", "params: copy init");
    Check((string?)UEv("var seen = []; new URLSearchParams('a=1&b=2').forEach(function(v, k) { seen.push(k + '=' + v); }); seen.join('&')") == "a=1&b=2", "params: forEach visits pairs in order");
    Check((string?)UEv("try { new URLSearchParams([['only-one']]); 'no-throw' } catch (e) { e.name }") == "TypeError", "params: a non-pair sequence item throws TypeError");
    Check((string?)UEv("var im = new Image(); im.tagName.toUpperCase() + '|' + im.nodeType") == "IMG|1", "image: the constructor returns an img element");
    Check((string?)UEv("var im2 = new Image(10, 20); im2.getAttribute('width') + '|' + im2.getAttribute('height')") == "10|20", "image: width/height arguments set the attributes");
    Check((string?)UEv("var im3 = new Image(); im3.src = 'pix/a.png'; im3.getAttribute('src') + '|' + im3.src") == "pix/a.png|https://url.test/dir/pix/a.png", "image: src set writes the attribute; get resolves it against the document");
    Check((bool?)UEv("var im4 = new Image(); document.body.appendChild(im4); im4.parentNode === document.body") == true, "image: a constructed image joins the document");
    Console.WriteLine("Browser URL/Image checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - URL/Image checks not run");

// ---- 65. SVG files as <img> resources (Tom's Hardware residual):
// Skia has no SVG codec, so fetched SVGs "did not decode" while
// inline <svg> painted. The decode path now falls back to
// rasterizing the file with the inline painter (SvgImageRasterizer):
// the root's width/height give the intrinsic size; a viewBox-only
// SVG fits the default object size (300x150) preserving ratio.
// A genuinely undecodable resource still reports the diagnostic.
if (LexborHtmlParser.IsAvailable)
{
    var svgImgFetch = new SvgImgFetcher();
    using var svgImgView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), svgImgFetch), svgImgFetch, networkGrant);
    await svgImgView.NavigateAsync(new Uri("https://svgimg.test/"));
    for (int i = 0; i < 100 && svgImgView.ImageCount < 2; i++) await Task.Delay(50);
    Check(svgImgView.ImageCount == 2, $"svg-img: both SVG images land (count {svgImgView.ImageCount})");
    Check(!svgImgView.ImageDiagnostics.Any(d => d.Contains("did not decode") && (d.Contains("icon.svg") || d.Contains("ratio.svg"))), "svg-img: no did-not-decode diagnostic for the SVG files");
    Check(svgImgView.ImageDiagnostics.Any(d => d.Contains("did not decode") && d.Contains("bad.png")), "svg-img: a non-SVG undecodable image still reports did-not-decode");
    svgImgView.Relayout(800, 600);
    var iconNode = svgImgView.Document!.Descendants(svgImgView.Document.DocumentNode).First(n => n.GetAttribute("src") == "icon.svg");
    var ratioNode = svgImgView.Document!.Descendants(svgImgView.Document.DocumentNode).First(n => n.GetAttribute("src") == "ratio.svg");
    var iconBox = svgImgView.Layout!.Fragments.First(f => f.SourceNodeId == iconNode.Id && f.Text is null).BorderBox;
    var ratioBox = svgImgView.Layout!.Fragments.First(f => f.SourceNodeId == ratioNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(iconBox.Width - 40) < 0.6 && Math.Abs(iconBox.Height - 20) < 0.6, $"svg-img: width/height attributes give the intrinsic size (box {iconBox.Width}x{iconBox.Height})");
    Check(Math.Abs(ratioBox.Width - 150) < 0.6 && Math.Abs(ratioBox.Height - 150) < 0.6, $"svg-img: a viewBox-only SVG fits 300x150 preserving ratio (box {ratioBox.Width}x{ratioBox.Height})");
    using var svgSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    svgImgView.Paint(svgSurface.Canvas, 800);
    svgSurface.Canvas.Flush();
    using var svgSnapshot = svgSurface.Snapshot();
    using var svgBitmap = SkiaSharp.SKBitmap.FromImage(svgSnapshot);
    var iconPx = svgBitmap.GetPixel((int)(iconBox.X + 5), (int)(iconBox.Y + 5));
    var ratioPx = svgBitmap.GetPixel((int)(ratioBox.X + 75), (int)(ratioBox.Y + 75));
    Check(iconPx.Red > 200 && iconPx.Green < 60 && iconPx.Blue < 60, $"svg-img: the attribute-sized SVG paints its rect (pixel {iconPx})");
    Check(ratioPx.Green > 200 && ratioPx.Red < 60 && ratioPx.Blue < 60, $"svg-img: the viewBox SVG paints its rect (pixel {ratioPx})");
    Console.WriteLine("Browser SVG-image checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - SVG-image checks not run");

// ---- 66. Script-initiated navigation and the private-network
// gate (P1). The location bridge now runs the navigation pipeline
// over the checked transport with the gate keyed on the navigating
// page: a public page's script cannot navigate the browser to a
// non-public target (denied before any request is sent; the page
// stays), while a loopback page's script navigates to a loopback
// target normally. User-initiated navigation keeps the plain
// transport and its exemption. The gate's resolver is the view's
// test seam, so no real DNS is consulted.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var navServer = new MiniHttpServer(path => path switch
    {
        "/start" => (200, "Content-Type: text/html", "<html><body><script>location.href = \"/landed\";</script>start</body></html>"),
        "/landed" => (200, "Content-Type: text/html", "<html><body>landed</body></html>"),
        _ => (200, "Content-Type: text/html", "<html><body>other</body></html>"),
    });
    Task<IPAddress[]> NavResolve(string host, CancellationToken ct) =>
        Task.FromResult<IPAddress[]>(IPAddress.TryParse(host, out var literal) ? [literal]
            : [IPAddress.Parse("93.184.216.34")]);

    // Denied: public page, script aims at a loopback target.
    var deniedFetcher = new ScriptNavFetcher($"http://127.0.0.1:{navServer.Port}/secret");
    using var deniedNavView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), deniedFetcher), deniedFetcher, networkGrant);
    deniedNavView.SetAddressResolverOverride(NavResolve);
    await deniedNavView.NavigateAsync(new Uri("http://pub.test/"));
    await deniedNavView.RunScriptsAsync();
    var deniedDeadline = DateTime.UtcNow.AddSeconds(3);
    while (DateTime.UtcNow < deniedDeadline) await Task.Delay(100);
    Check(navServer.Requests.Count == 0,
        "script-nav gate: a public page's script navigation to a loopback target sent no request");
    Check(deniedNavView.CurrentUri?.Host == "pub.test",
        "script-nav gate: the denied navigation leaves the public page in place");

    // Allowed: loopback page, script navigates within the loopback origin.
    var realFetcher = new PageFetcher();
    using var allowedNavView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), realFetcher), realFetcher, networkGrant);
    allowedNavView.SetAddressResolverOverride(NavResolve);
    await allowedNavView.NavigateAsync(new Uri($"http://127.0.0.1:{navServer.Port}/start"));
    await allowedNavView.RunScriptsAsync();
    var landedDeadline = DateTime.UtcNow.AddSeconds(5);
    while (DateTime.UtcNow < landedDeadline && allowedNavView.CurrentUri?.AbsolutePath != "/landed")
        await Task.Delay(100);
    Check(allowedNavView.CurrentUri?.AbsolutePath == "/landed",
        "script-nav gate: a loopback page's script navigation to a loopback target completes");
    Check(navServer.Requests.Any(r => r.Path == "/landed"),
        "script-nav gate: the allowed navigation's request reached the server");
    Console.WriteLine("Browser script-navigation gate checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - script-navigation gate checks not run");

// ---- 67. Cookie SameSite on the checked transport (P1). The
// checked handlers now run with handler cookies OFF; the fetch
// loops compose the Cookie header and store Set-Cookie manually
// through CookieJar, which enforces SameSite against the
// initiator's schemeful site: Strict never crosses sites, Lax
// (and the Lax default for attribute-less cookies) crosses only
// on top-level safe-method requests, None requires Secure and is
// storage-rejected without it. Jar level first (including the
// read-back that the container preserves the parsed SameSite
// value the filter relies on), then the real transport between
// two loopback sites (127.0.0.1 vs localhost: different sites).
{
    var jar = new CookieJar();
    var shop = new Uri("https://shop.example.com/");
    jar.SetCheckedCookies(shop, "strict=1; SameSite=Strict; Domain=example.com");
    jar.SetCheckedCookies(shop, "lax=1; SameSite=Lax; Domain=example.com");
    jar.SetCheckedCookies(shop, "plain=1; Domain=example.com");
    jar.SetCheckedCookies(shop, "noneok=1; SameSite=None; Secure; Domain=example.com");
    jar.SetCheckedCookies(shop, "nonebad=1; SameSite=None; Domain=example.com");
    var stored = jar.Container.GetCookies(shop).Cast<Cookie>().ToList();
    Check(stored.Any(c => c.Name == "strict" && jar.SameSiteOf(c) == CookieSameSite.Strict),
        "samesite: the jar records the SameSite=Strict mode at storage");
    Check(stored.Any(c => c.Name == "lax" && jar.SameSiteOf(c) == CookieSameSite.Lax),
        "samesite: the jar records the SameSite=Lax mode at storage");
    Check(!stored.Any(c => c.Name == "nonebad"),
        "samesite: SameSite=None without Secure is rejected at storage");

    // SameSite bites on requests TO the cookie's own domain from a
    // cross-site initiator (the domain match is the container's;
    // the site match is the filter's).
    var crossTarget = new Uri("https://shop.example.com/track");
    var crossInitiator = new Uri("https://news.other.com/article");
    var sub = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.Subresource, "GET");
    Check(sub.Contains("noneok=1") && !sub.Contains("strict=1") && !sub.Contains("lax=1") && !sub.Contains("plain=1"),
        "samesite: a cross-site subresource request carries only the None+Secure cookie");
    var topGet = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.TopLevel, "GET");
    Check(topGet.Contains("lax=1") && topGet.Contains("plain=1") && topGet.Contains("noneok=1") && !topGet.Contains("strict=1"),
        "samesite: a cross-site top-level GET carries Lax, Lax-default and None cookies, not Strict");
    var topPost = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.TopLevel, "POST");
    Check(topPost.Contains("noneok=1") && !topPost.Contains("lax=1") && !topPost.Contains("plain=1"),
        "samesite: a cross-site top-level POST carries no Lax cookies");
    var sameSite = jar.GetCheckedCookieHeader(new Uri("https://cdn.example.com/x"), new Uri("https://blog.example.com/"), CookieJar.RequestKind.Subresource, "GET");
    Check(sameSite.Contains("strict=1") && sameSite.Contains("lax=1") && sameSite.Contains("plain=1") && sameSite.Contains("noneok=1"),
        "samesite: a same-site (cross-origin) subresource request carries every cookie");
    Check(CookieJar.SiteOf(new Uri("https://a.b.example.com/")) == "https://example.com"
        && CookieJar.SiteOf(new Uri("http://a.b.example.com/")) != CookieJar.SiteOf(new Uri("https://a.b.example.com/"))
        && CookieJar.SiteOf(new Uri("http://127.0.0.1:9000/")) == "http://127.0.0.1",
        "samesite: sites are schemeful, collapse subdomains, and treat an IP literal as its own site");

    using var cookieServer = new MiniHttpServer(path => path switch
    {
        "/set-strict" => (200, "Content-Type: text/plain\r\nSet-Cookie: tstrict=1; SameSite=Strict", "ok"),
        "/set-lax" => (200, "Content-Type: text/plain\r\nSet-Cookie: tlax=1; SameSite=Lax", "ok"),
        _ => (200, "Content-Type: text/plain", "ok"),
    });
    // The cookies live on the localhost domain; the requests go to
    // that same domain (so the container matches them) from an
    // initiator on 127.0.0.1 — a different SITE, so SameSite is
    // what decides, not domain matching.
    var cookieFetcher = new PageFetcher();
    var loopPage = new Uri($"http://127.0.0.1:{cookieServer.Port}/page");
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/set-strict"), _ => { });
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/set-lax"), _ => { });
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/echo"), _ => { },
        cookieInitiator: loopPage, cookieKind: CookieJar.RequestKind.Subresource);
    var echoSub = cookieServer.Requests[^1].Cookie ?? "";
    Check(!echoSub.Contains("tstrict=1") && !echoSub.Contains("tlax=1"),
        "samesite: the real transport sends neither Strict nor Lax cookies on a cross-site subresource request");
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/echo2"), _ => { },
        cookieInitiator: loopPage, cookieKind: CookieJar.RequestKind.TopLevel);
    var echoTop = cookieServer.Requests[^1].Cookie ?? "";
    Check(echoTop.Contains("tlax=1") && !echoTop.Contains("tstrict=1"),
        "samesite: the real transport sends the Lax cookie (not Strict) on a cross-site top-level GET");
    Console.WriteLine("Browser SameSite cookie checks passed");
}

// ---- 68. window.location assignment (P2's first reduced issue,
// found by section 66's fixtures): location is an accessor on the
// global object, not a plain value — assigning to it navigates,
// reading it returns the one Location object, and the descriptor
// has the [LegacyUnforgeable] shape (enumerable, not
// configurable).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var locView = new BrowserPageView(new BrowserSession(new FakeParser(), new NavStubFetcher()), pageCapabilities: networkGrant);
    await locView.NavigateAsync(new Uri("https://nav.test/start"));
    Check((bool?)locView.Evaluate("Object.getOwnPropertyDescriptor(window, 'location').configurable === false && typeof Object.getOwnPropertyDescriptor(window, 'location').set === 'function'") == true,
        "location-set: window.location is a non-configurable accessor with a setter");
    Check((bool?)locView.Evaluate("location === window.location && location.href === 'https://nav.test/start'") == true,
        "location-set: reading location still returns the Location object for the current page");
    locView.Evaluate("location = 'https://nav.test/two'");
    for (int i = 0; i < 40 && locView.CurrentUri?.ToString() != "https://nav.test/two"; i++) await Task.Delay(10);
    Check(locView.CurrentUri?.ToString() == "https://nav.test/two",
        "location-set: assigning a URL string to window.location navigates");
    Console.WriteLine("Browser window.location assignment checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - window.location assignment checks not run");

// ---- 69. MutationObserver (P2): records captured from the
// facade's mutation hook at mutation time, delivered batched at
// the microtask checkpoint. Each Evaluate is its own script task
// and JSC drains the job queue when the stack empties, so a
// delivery queued by one Evaluate has run before the next reads
// the log — the assertions are deterministic.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var moView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new MutationFetcher()), pageCapabilities: networkGrant);
    await moView.NavigateAsync(new Uri("https://mo.test/"));
    Check((bool?)moView.Evaluate("new MutationObserver(() => {}) instanceof MutationObserver") == true,
        "mutation: the constructor builds real MutationObserver instances");
    Check((bool?)moView.Evaluate("window.location === location && window.location.pathname === '/' && document.location.href === 'https://mo.test/' && typeof window.location.pathname.indexOf === 'function'") == true,
        "mutation: window.location and document.location read live values on a real-HTML page (the live Slashdot script-25 shape)");
    Check((bool?)moView.Evaluate("new AbortController() instanceof AbortController && new AbortSignal() instanceof AbortSignal && AbortSignal.abort() instanceof AbortSignal") == true,
        "mutation: AbortController/AbortSignal constructors also satisfy instanceof (the section-64 follow-on, closed with the same conversion)");
    moView.Evaluate("window.__log = []; window.__calls = 0; window.__root = document.getElementById('root');" +
        "window.__obs = new MutationObserver(rs => { window.__calls++; for (const r of rs) window.__log.push(r); });" +
        "__obs.observe(__root, { childList: true });" +
        "var s = document.createElement('span'); s.id = 'c'; __root.appendChild(s);");
    Check((double?)moView.Evaluate("__calls") == 1 && (double?)moView.Evaluate("__log.length") == 1,
        "mutation: one append delivers one callback with one record at the checkpoint");
    Check((bool?)moView.Evaluate("__log[0].type === 'childList' && __log[0].target === __root && __log[0].addedNodes.length === 1 && __log[0].addedNodes[0].id === 'c' && __log[0].removedNodes.length === 0 && __log[0].previousSibling.id === 'b' && __log[0].nextSibling === null") == true,
        "mutation: the childList record carries target, added node and exact siblings");
    moView.Evaluate("__log = []; __calls = 0; var d = document.createElement('i'); __root.appendChild(d); var e = document.createElement('i'); __root.appendChild(e);");
    Check((double?)moView.Evaluate("__calls") == 1 && (double?)moView.Evaluate("__log.length") == 2,
        "mutation: two mutations in one task batch into one callback with two records");
    moView.Evaluate("__log = []; __root.removeChild(document.getElementById('a'));");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].removedNodes.length === 1 && __log[0].removedNodes[0].id === 'a' && __log[0].nextSibling.id === 'b' && __log[0].previousSibling === null") == true,
        "mutation: a removal record carries the removed node and its former siblings");
    moView.Evaluate("__obs.disconnect(); __log = []; __calls = 0;" +
        "window.__aobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var b = document.getElementById('b'); __aobs.observe(b, { attributes: true, attributeOldValue: true });" +
        "b.setAttribute('class', 'x');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].type === 'attributes' && __log[0].attributeName === 'class' && __log[0].oldValue === null") == true,
        "mutation: an attribute record names the attribute, oldValue null for a new attribute");
    moView.Evaluate("__log = []; document.getElementById('b').setAttribute('class', 'y');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].oldValue === 'x'") == true,
        "mutation: attributeOldValue reports the previous value");
    moView.Evaluate("__aobs.disconnect(); __log = [];" +
        "window.__fobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var bb = document.getElementById('b'); __fobs.observe(bb, { attributeFilter: ['id'] });" +
        "bb.setAttribute('class', 'z'); bb.setAttribute('id', 'b2');");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].attributeName === 'id'") == true,
        "mutation: attributeFilter suppresses unlisted attributes and passes listed ones");
    moView.Evaluate("__fobs.disconnect(); __log = [];" +
        "window.__tobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "var t = document.getElementById('b2').firstChild; __tobs.observe(t, { characterData: true, characterDataOldValue: true });" +
        "t.textContent = 'TWO';");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].type === 'characterData' && __log[0].oldValue === 'two'") == true,
        "mutation: a characterData record carries the old text");
    moView.Evaluate("__tobs.disconnect(); __log = [];" +
        "window.__sobs = new MutationObserver(rs => { for (const r of rs) __log.push(r); });" +
        "__sobs.observe(__root, { childList: true, subtree: true });" +
        "document.getElementById('b2').appendChild(document.createElement('u'));");
    Check((bool?)moView.Evaluate("__log.length === 1 && __log[0].target.id === 'b2'") == true,
        "mutation: subtree observation reports a descendant mutation with the descendant as target");
    moView.Evaluate("__sobs.disconnect(); __log = []; __calls = 0;" +
        "window.__dobs = new MutationObserver(rs => { __calls++; });" +
        "__dobs.observe(__root, { childList: true });" +
        "var before = __dobs.takeRecords(); __root.appendChild(document.createElement('s')); var taken = __dobs.takeRecords();" +
        "window.__taken = taken.length; window.__before = before.length;");
    Check((double?)moView.Evaluate("__taken") == 1 && (double?)moView.Evaluate("__before") == 0,
        "mutation: takeRecords returns the pending records and drains them");
    moView.Evaluate("__dobs.disconnect(); __root.appendChild(document.createElement('s'));");
    Check((double?)moView.Evaluate("__calls") == 0,
        "mutation: after disconnect, mutations deliver nothing (and the drained queue stays silent)");
    Console.WriteLine("Browser MutationObserver checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - MutationObserver checks not run");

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

// ---- 72. Image source changes (P3 resource lifecycle): a
// collection pass used to skip any node that already held an
// image, so an img whose src a script rewrote kept painting the
// old resource forever. Acceptance is now keyed on the source the
// node's image was collected from: a changed source is refetched
// and replaces the image (the replaced one is retired, disposed
// with the context); an unchanged source is not refetched.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var swapFetch = new ImageSwapFetcher();
    using var swapView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), swapFetch), swapFetch, networkGrant);
    await swapView.NavigateAsync(new Uri("https://swap.test/"));
    for (int i = 0; i < 100 && swapView.ImageCount < 2; i++) await Task.Delay(50);
    Check(swapView.ImageCount == 2, "img-swap: both images land initially");
    (int R, int G, int B) SampleSwap()
    {
        swapView.Relayout(800, 600);
        var node = swapView.Document!.Descendants(swapView.Document.DocumentNode).First(n => n.GetAttribute("id") == "swap");
        var box = swapView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
        swapView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        var px = bitmap.GetPixel((int)(box.X + 10), (int)(box.Y + 10));
        return (px.Red, px.Green, px.Blue);
    }
    var before = SampleSwap();
    Check(before.R > 200 && before.B < 60, $"img-swap: the first source paints (pixel {before})");
    swapView.Evaluate("document.getElementById('swap').setAttribute('src', 'two.png')");
    swapView.PumpScriptTasks();
    var after = before;
    for (int i = 0; i < 100; i++)
    {
        after = SampleSwap();
        if (after.B > 200 && after.R < 60) break;
        await Task.Delay(50);
    }
    Check(after.B > 200 && after.R < 60, $"img-swap: after the src change, the replacement image is collected and paints (pixel {after})");
    Check(swapFetch.Count("/one.png") == 1 && swapFetch.Count("/two.png") == 1 && swapFetch.Count("/still.png") == 1,
        "img-swap: each source was fetched exactly once — the unchanged image was not refetched");
    Console.WriteLine("Browser image-swap checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - image-swap checks not run");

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

// ---- 74. Cascade layers (P4 — the Tom's Hardware mechanism):
// the page's Tailwind stylesheet puts .hidden{display:none} in
// @layer tw-utilities; with @layer skipped wholesale, the mobile
// nav's hiding rule never applied and the subtree sat in flow
// ~30K tall. Layers now parse and cascade (unlayered beats
// layered; later layers beat earlier; !important reverses), so
// the layered display:none removes the box.
if (LexborHtmlParser.IsAvailable)
{
    using var layerView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new LayerFetcher()), pageCapabilities: networkGrant);
    await layerView.NavigateAsync(new Uri("https://layer.test/"));
    layerView.Relayout(800, 600);
    var navNode = layerView.Document!.Descendants(layerView.Document.DocumentNode).First(n => n.GetAttribute("id") == "nav");
    var afterNode = layerView.Document!.Descendants(layerView.Document.DocumentNode).First(n => n.GetAttribute("id") == "after");
    Check(!layerView.Layout!.Fragments.Any(f => f.SourceNodeId == navNode.Id),
        "layers: the @layer-hidden element generates no fragment");
    var afterBox = layerView.Layout!.Fragments.First(f => f.SourceNodeId == afterNode.Id && f.Text is null).BorderBox;
    Check(afterBox.Y < 50, $"layers: content after the hidden nav sits at the top (y {afterBox.Y:0}, not below a 500px nav)");
    Console.WriteLine("Browser cascade-layer checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - cascade-layer checks not run");

// ---- 75. Flex min greater than max (P4 — the live Tom's
// failure once layered utility CSS applied): an item with
// min-width 595px and max-width 50% inside a 783px container has
// max 391.5 < min; Math.Clamp threw on every paint and the page
// never laid out. The min wins (CSS Sizing) and layout completes.
if (LexborHtmlParser.IsAvailable)
{
    using var flexView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new FlexClampFetcher()), pageCapabilities: networkGrant);
    await flexView.NavigateAsync(new Uri("https://flexclamp.test/"));
    var laidOut = flexView.Relayout(783, 600);
    Check(laidOut is not null, "flex-clamp: layout completes for a min>max flex item");
    var itemNode = flexView.Document!.Descendants(flexView.Document.DocumentNode).First(n => n.GetAttribute("id") == "it");
    var itemBox = flexView.Layout!.Fragments.First(f => f.SourceNodeId == itemNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(itemBox.Width - 595) < 0.6, $"flex-clamp: the item takes its min width (box {itemBox.Width:0.0}, max ignored)");
    Console.WriteLine("Browser flex-clamp checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - flex-clamp checks not run");

// ---- 76. sessionStorage and storage events (P6): the session
// store is per-view (per tab) and in-memory; the local store is
// the fetcher's, shared across views. A mutation in one document
// raises a storage event in the OTHER documents sharing the
// store and origin — never in the document that made it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var sharedStore = new StorageFetcher();
    using var storeA = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sharedStore), pageCapabilities: networkGrant);
    using var storeB = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sharedStore), pageCapabilities: networkGrant);
    await storeA.NavigateAsync(new Uri("https://store.test/"));
    await storeB.NavigateAsync(new Uri("https://store.test/"));
    await storeA.RunScriptsAsync();
    await storeB.RunScriptsAsync();
    const string listen = "window.__ev = []; window.addEventListener('storage', e => __ev.push([e.key, e.oldValue, e.newValue, e.url, e.storageArea === localStorage, e.storageArea === sessionStorage]));";
    storeA.Evaluate(listen);
    storeB.Evaluate(listen);
    storeA.Evaluate("localStorage.setItem('k', 'v1')");
    Check((double?)storeB.Evaluate("__ev.length") == 1, "storage-events: the other document receives the set event");
    Check((bool?)storeB.Evaluate("__ev[0][0] === 'k' && __ev[0][1] === null && __ev[0][2] === 'v1' && __ev[0][3] === 'https://store.test/' && __ev[0][4] === true && __ev[0][5] === false") == true,
        "storage-events: the event carries key, old/new values, the mutating document's URL and the local storageArea");
    Check((double?)storeA.Evaluate("__ev.length") == 0, "storage-events: the mutating document never receives its own event");
    storeA.Evaluate("localStorage.setItem('k', 'v2')");
    Check((bool?)storeB.Evaluate("__ev.length === 2 && __ev[1][1] === 'v1' && __ev[1][2] === 'v2'") == true,
        "storage-events: an overwrite reports the previous value as oldValue");
    storeA.Evaluate("localStorage.removeItem('k')");
    Check((bool?)storeB.Evaluate("__ev.length === 3 && __ev[2][0] === 'k' && __ev[2][2] === null") == true,
        "storage-events: a removal reports a null newValue");
    storeA.Evaluate("localStorage.setItem('z', '1'); localStorage.clear()");
    Check((bool?)storeB.Evaluate("__ev.length === 5 && __ev[4][0] === null && __ev[4][1] === null && __ev[4][2] === null") == true,
        "storage-events: a clear reports a null key and null values");
    storeA.Evaluate("sessionStorage.setItem('s', 'x')");
    Check((string?)storeA.Evaluate("sessionStorage.getItem('s')") == "x" && storeB.Evaluate("sessionStorage.getItem('s')") is null,
        "session-storage: the session store is per-view — the other view (tab) sees nothing");
    Check((bool?)storeB.Evaluate("__ev.length === 5") == true,
        "session-storage: a session mutation in another tab raises no event here (the stores are not shared)");
    await storeA.NavigateAsync(new Uri("https://store.test/again"));
    await storeA.RunScriptsAsync();
    Check((string?)storeA.Evaluate("sessionStorage.getItem('s')") == "x",
        "session-storage: the session store survives a same-tab navigation (new context, same view)");
    Console.WriteLine("Browser session-storage checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - session-storage checks not run");

// ---- 77. Canvas 2D pilot (P7): a canvas element's backing store
// is created at getContext('2d'), drawn through the host, and
// painted through the replaced-element image path; toDataURL
// reads it back as PNG.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var canvasView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await canvasView.NavigateAsync(new Uri("https://canvas.test/"));
    Check((bool?)canvasView.Evaluate("window.__drawn === true") == true, "canvas: the page's drawing script ran");
    Check((bool?)canvasView.Evaluate("document.getElementById('cv').getContext('webgl') === null") == true,
        "canvas: a non-2d context kind returns null in the pilot");
    Check((bool?)canvasView.Evaluate("document.createElement('div').getContext === undefined || typeof document.getElementById('cv').getContext === 'function'") == true,
        "canvas: getContext exists on the canvas element");
    Check((string?)canvasView.Evaluate("window.__fillStyle") == "#ff0000", "canvas: fillStyle round-trips through the host accessor");
    Check((bool?)canvasView.Evaluate("document.getElementById('cv').toDataURL().startsWith('data:image/png;base64,')") == true,
        "canvas: toDataURL returns a PNG data URL");
    canvasView.Relayout(800, 600);
    var cvNode = canvasView.Document!.Descendants(canvasView.Document.DocumentNode).First(n => n.GetAttribute("id") == "cv");
    var cvBox = canvasView.Layout!.Fragments.First(f => f.SourceNodeId == cvNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(cvBox.Width - 100) < 0.6 && Math.Abs(cvBox.Height - 50) < 0.6, $"canvas: the element lays out at its attribute size (box {cvBox.Width}x{cvBox.Height})");
    using var cvSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    canvasView.Paint(cvSurface.Canvas, 800);
    cvSurface.Canvas.Flush();
    using var cvSnapshot = cvSurface.Snapshot();
    using var cvBitmap = SkiaSharp.SKBitmap.FromImage(cvSnapshot);
    var leftPx = cvBitmap.GetPixel((int)(cvBox.X + 25), (int)(cvBox.Y + 25));
    var rightPx = cvBitmap.GetPixel((int)(cvBox.X + 75), (int)(cvBox.Y + 25));
    Check(leftPx.Red > 200 && leftPx.Blue < 60, $"canvas: the red fillRect paints (pixel {leftPx})");
    Check(rightPx.Blue > 200 && rightPx.Red < 60, $"canvas: the blue path fill paints (pixel {rightPx})");
    Console.WriteLine("Browser canvas checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - canvas checks not run");

// ---- 78. Iframe pilot (P7): a same-origin child document is
// fetched through the checked transport, styled with its own
// sheets, laid out in the iframe's content box and painted
// composited into the parent. A cross-origin child is diagnosed
// and left empty; the child's realm is not exposed.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var frameView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new FrameFetcher()), pageCapabilities: networkGrant);
    await frameView.NavigateAsync(new Uri("https://frame.test/"));
    for (int i = 0; i < 100 && frameView.ChildFrameCount < 1; i++) await Task.Delay(50);
    Check(frameView.ChildFrameCount == 1, $"iframe: the same-origin child loaded (count {frameView.ChildFrameCount})");
    Check(frameView.FrameDiagnostics.Any(d => d.Contains("cross-origin")), "iframe: the cross-origin child was refused with a diagnostic");
    Check(frameView.Evaluate("document.getElementById('fr').contentDocument === null && document.getElementById('fr').contentWindow === null") as bool? == true,
        "iframe: contentDocument/contentWindow read as null in the pilot (separate context groups)");
    frameView.Relayout(800, 600);
    var frNode = frameView.Document!.Descendants(frameView.Document.DocumentNode).First(n => n.GetAttribute("id") == "fr");
    var frBox = frameView.Layout!.Fragments.First(f => f.SourceNodeId == frNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(frBox.Width - 200) < 0.6 && Math.Abs(frBox.Height - 100) < 0.6, $"iframe: the element lays out at its attribute size (box {frBox.Width}x{frBox.Height})");
    using var frSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    frameView.Paint(frSurface.Canvas, 800);
    frSurface.Canvas.Flush();
    using var frSnapshot = frSurface.Snapshot();
    using var frBitmap = SkiaSharp.SKBitmap.FromImage(frSnapshot);
    var childPx = frBitmap.GetPixel((int)(frBox.X + 10), (int)(frBox.Y + 10));
    Check(childPx.Green > 180 && childPx.Red < 80 && childPx.Blue < 80, $"iframe: the child's styled content paints inside the frame (pixel {childPx})");
    Console.WriteLine("Browser iframe checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - iframe checks not run");

// ---- 79. Responsiveness programme: navigation progress reports
// name the stages as they run; @font-face fonts no longer block
// publication (they load in the background, concurrently, and
// register when they land); a data: URL image decodes locally
// with no network request. Fixture delays: stylesheet 300ms,
// each of two font faces 1200ms — serial or blocking font work
// cannot meet the deadlines below.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && File.Exists(@"C:\Windows\Fonts\arial.ttf"))
{
    var respFetch = new ResponsivenessFetcher(@"C:\Windows\Fonts\arial.ttf");
    using var respView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), respFetch), respFetch, networkGrant);
    var progressStages = new List<string>();
    respView.NavigationProgress += info => { lock (progressStages) progressStages.Add(info.Stage); };
    var respWatch = System.Diagnostics.Stopwatch.StartNew();
    await respView.NavigateAsync(new Uri("https://resp.test/"));
    var navMs = respWatch.ElapsedMilliseconds;
    Check(navMs < 900, $"responsiveness: navigation completed without waiting for the 1200ms fonts (took {navMs}ms)");
    string[] stagesSnapshot;
    lock (progressStages) stagesSnapshot = progressStages.ToArray();
    Check(stagesSnapshot.Contains("Downloading") && stagesSnapshot.Contains("Loading styles and fonts") && stagesSnapshot.Contains("Running scripts") && stagesSnapshot.Contains("Complete"),
        $"responsiveness: progress reported the lifecycle stages (saw: {string.Join(", ", stagesSnapshot.Distinct())})");
    // Both faces land in the background, concurrently: parallel
    // arrival is ~300 (sheet) + 1200 (one round trip); serial
    // would need a second 1200ms trip after the first.
    var fontsDeadline = 2400 - (int)navMs;
    var fontsLanded = false;
    for (int i = 0; i < fontsDeadline / 50 && !fontsLanded; i++)
    {
        await Task.Delay(50);
        fontsLanded = FontResolver.Resolve(new FontFace("SlowFaceA")).FamilyName == "Arial"
            && FontResolver.Resolve(new FontFace("SlowFaceB")).FamilyName == "Arial";
    }
    Check(fontsLanded, $"responsiveness: both delayed faces registered concurrently in the background (elapsed {respWatch.ElapsedMilliseconds}ms)");
    Check(respView.ImageCount == 1, $"responsiveness: the data: image decoded locally (images {respView.ImageCount})");
    Check(respView.ImageDiagnostics.Count == 0, $"responsiveness: no image diagnostics for the data: image (saw: {string.Join("; ", respView.ImageDiagnostics)})");
    var respLayout = respView.Relayout(800, 600)!;
    var imgNode = respView.Document!.Descendants(respView.Document.DocumentNode).First(n => n.Name == "img");
    var imgBox = respLayout.Fragments.First(f => f.SourceNodeId == imgNode.Id).BorderBox;
    using var respSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    respView.Paint(respSurface.Canvas, 800);
    respSurface.Canvas.Flush();
    using var respSnapshot = respSurface.Snapshot();
    using var respBitmap = SkiaSharp.SKBitmap.FromImage(respSnapshot);
    var imgPx = respBitmap.GetPixel((int)(imgBox.X + 2), (int)(imgBox.Y + 2));
    Check(imgPx.Red > 180 && imgPx.Green < 90 && imgPx.Blue < 90, $"responsiveness: the data: image paints its own pixels (pixel {imgPx})");
    Console.WriteLine("Browser responsiveness checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable or no system font fixture - responsiveness checks not run");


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


// 81: viewport-culled painting must be pixel-identical to a full
// paint inside the painted band — including a box-shadow cast into
// the band from a box outside it (shadow casters are never culled)
// and a transformed fragment whose layout box sits in another band
// (culled by its mapped bounds). Bands are compared exhaustively.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable)
{
    var cullFetcher = new CullFetcher();
    var cullView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), cullFetcher), cullFetcher, pageCapabilities: networkGrant);
    await cullView.NavigateAsync(new Uri("https://cull.test/"));
    const int cullWidth = 400, cullHeight = 2800, bandHeight = 700;
    using var fullSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(cullWidth, cullHeight));
    cullView.Paint(fullSurface.Canvas, cullWidth);
    fullSurface.Canvas.Flush();
    using var fullSnap = fullSurface.Snapshot();
    using var fullBitmap = SkiaSharp.SKBitmap.FromImage(fullSnap);
    int bandsChecked = 0;
    for (int bandTop = 0; bandTop < cullHeight; bandTop += bandHeight)
    {
        using var bandSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(cullWidth, bandHeight));
        bandSurface.Canvas.Translate(0, -bandTop);
        cullView.Paint(bandSurface.Canvas, cullWidth, new SkiaSharp.SKRect(0, bandTop, cullWidth, bandTop + bandHeight));
        bandSurface.Canvas.Flush();
        using var bandSnap = bandSurface.Snapshot();
        using var bandBitmap = SkiaSharp.SKBitmap.FromImage(bandSnap);
        int diffs = 0;
        for (int y = 0; y < bandHeight; y++)
            for (int x = 0; x < cullWidth; x++)
                if (bandBitmap.GetPixel(x, y) != fullBitmap.GetPixel(x, bandTop + y)) diffs++;
        Check(diffs == 0, $"81: band {bandTop}-{bandTop + bandHeight} of the culled paint matches the full paint pixel for pixel ({diffs} differ)");
        bandsChecked++;
    }
    Check(bandsChecked == 4, "81: all four bands compared");
    // Spot-check the three effects the culling rules protect.
    Check(fullBitmap.GetPixel(10, 1350) == new SkiaSharp.SKColor(0, 0, 255), "81: the shadow lands in its band in the full paint");
    Check(fullBitmap.GetPixel(10, 2580) == new SkiaSharp.SKColor(0, 200, 0), "81: the transformed block paints at its mapped position");
    cullView.Dispose();
}
else Console.WriteLine("81: skipped (no Lexbor)");


// 82: painting and relayout are serialized against script
// execution through the engine gate. A timer mutates the DOM
// continuously (pumped here) while a second thread paints in a
// loop; before the gate, this pairing corrupted a child list on
// slashdot.org and latched the surface (the paint threw, the page
// never settled). The guard asserts the pairing stays clean and
// the document keeps growing/shrinking under the painter.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var stressFetcher = new StressFetcher();
    var stressView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), stressFetcher), stressFetcher, pageCapabilities: networkGrant);
    await stressView.NavigateAsync(new Uri("https://stress.test/"));
    using var stressSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 300));
    Exception? paintError = null;
    bool stopPainting = false;
    var painter = Task.Run(() =>
    {
        while (!Volatile.Read(ref stopPainting))
        {
            try { stressView.Paint(stressSurface.Canvas, 400); }
            catch (Exception ex) { paintError = ex; break; }
        }
    });
    for (int i = 0; i < 400 && paintError is null; i++)
    {
        stressView.PumpScriptTasks();
        stressView.Relayout(400);
    }
    Volatile.Write(ref stopPainting, true);
    await painter;
    Check(paintError is null, $"82: concurrent paint + relayout against a mutating document stays clean ({paintError?.GetType().Name}: {paintError?.Message})");
    Check((stressView.Evaluate("window.__mutations") as double?) is > 50, "82: the mutation timer ran throughout the painting");
    stressView.Dispose();
}
else Console.WriteLine("82: skipped (no Lexbor/JSC)");


// 83: window platform surface, slice 1 (web-platform API
// programme): self/globalThis identity, atob/btoa, crypto
// randomness + SHA digests, performance marks/measures, and the
// interface constructors with wrapper prototype chains — the
// observed Tom's Hardware / NVIDIA first failures.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var apiFetcher = new ApiFetcher();
    var apiView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), apiFetcher), apiFetcher, pageCapabilities: networkGrant);
    await apiView.NavigateAsync(new Uri("https://api.test/"));
    string AEv(string script) => apiView.Evaluate(script) as string ?? "";
    bool AB(string script) => AEv(script) == "yes";
    string Probe(string expr) => AEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");

    Check(AB("self === window && globalThis === window && self === globalThis ? 'yes' : 'no'"), "83: self, window and globalThis are the same object");
    Check(Probe("atob('aGVsbG8=')") == "hello", "83: atob decodes padded base64");
    Check(Probe("atob('aGVs bG8')") == "hello", "83: atob strips whitespace and supplies missing padding");
    Check(Probe("btoa('hello')") == "aGVsbG8=", "83: btoa encodes with padding");
    Check(Probe("atob('aGVsbG8!')") == "ERR:InvalidCharacterError", "83: atob rejects characters outside the alphabet by name");
    Check(Probe("btoa('\\u0100')") == "ERR:InvalidCharacterError", "83: btoa rejects code points above 255 by name");
    Check(Probe("atob('')") == "", "83: atob of the empty string");

    Check(AB("(function(){ const a = new Uint8Array(64); const r = crypto.getRandomValues(a); return (r === a && a.some(v => v !== 0)) ? 'yes' : 'no'; })()"), "83: getRandomValues fills the array in place and returns it");
    Check(Probe("(function(){ try { crypto.getRandomValues(new Float64Array(4)); return 'no-throw'; } catch (e) { return e.name; } })()") == "TypeError", "83: getRandomValues rejects float arrays");
    Check(Probe("(function(){ try { crypto.getRandomValues(new Uint8Array(65537)); return 'no-throw'; } catch (e) { return e.name; } })()") == "QuotaExceededError", "83: getRandomValues enforces the 64KiB quota");
    Check(Probe("crypto.randomUUID()") is { Length: 36 } uuid && uuid[8] == '-' && uuid[13] == '-' && uuid[14] == '4' && "89ab".Contains(uuid[19]), "83: randomUUID has the v4 shape");
    Check(AB("crypto.randomUUID() !== crypto.randomUUID() ? 'yes' : 'no'"), "83: randomUUID values differ");

    apiView.Evaluate("crypto.subtle.digest('SHA-256', new Uint8Array([97, 98, 99])).then(ab => { window.__digest = Array.from(new Uint8Array(ab)).map(b => b.toString(16).padStart(2, '0')).join(''); }, e => { window.__digest = 'ERR:' + e.name; });");
    for (int i = 0; i < 50 && AEv("window.__digest || ''") == ""; i++) { apiView.PumpScriptTasks(); await Task.Delay(10); }
    Check(AEv("window.__digest || ''") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "83: subtle.digest SHA-256 of 'abc' matches the known vector");

    apiView.Evaluate("performance.mark('a'); performance.mark('b'); window.__m = performance.measure('m1', 'a', 'b');");
    Check(AB("performance.getEntriesByType('mark').length === 2 ? 'yes' : 'no'"), "83: marks are recorded");
    Check(AB("performance.getEntriesByName('m1', 'measure').length === 1 && performance.getEntriesByName('m1', 'measure')[0].duration >= 0 ? 'yes' : 'no'"), "83: a measure between two marks is recorded with a duration");
    Check(AB("typeof performance.mark('c').startTime === 'number' ? 'yes' : 'no'"), "83: mark returns its entry");
    Check(Probe("performance.measure('x', 'missing-mark')") == "ERR:SyntaxError", "83: measuring from an unknown mark throws SyntaxError");
    apiView.Evaluate("performance.clearMarks();");
    Check(AB("performance.getEntriesByType('mark').length === 0 && performance.getEntriesByType('measure').length === 1 ? 'yes' : 'no'"), "83: clearMarks clears marks only");

    Check(AB("typeof Element === 'function' && typeof Node === 'function' && typeof HTMLElement === 'function' && typeof Document === 'function' && typeof EventTarget === 'function' && typeof Event === 'function' && typeof CustomEvent === 'function' ? 'yes' : 'no'"), "83: the interface constructors exist");
    Check(AB("document.getElementById('x') instanceof Element && document.getElementById('x') instanceof HTMLElement && document.getElementById('x') instanceof Node ? 'yes' : 'no'"), "83: element wrappers are instanceof Element, HTMLElement and Node");
    Check(AB("document.querySelector('circle') instanceof Element && !(document.querySelector('circle') instanceof HTMLElement) ? 'yes' : 'no'"), "83: svg-subtree elements are Element but not HTMLElement");
    Check(AB("document instanceof Document && document instanceof Node ? 'yes' : 'no'"), "83: the document wrapper joins the Document chain");
    Check(Probe("new Node()") == "ERR:TypeError", "83: Node is an illegal constructor");
    Check(AB("new Event('click') instanceof Event && new CustomEvent('x') instanceof CustomEvent && new CustomEvent('x') instanceof Event && !(new Event('x') instanceof CustomEvent) ? 'yes' : 'no'"), "83: constructed events are instanceof Event/CustomEvent as constructed");

    apiView.Evaluate("window.__order = []; document.getElementById('x').addEventListener('ping', e => { window.__order.push('child:' + e.detail); e.preventDefault(); }); document.body.addEventListener('ping', e => window.__order.push('body:' + (e.target.id || '?'))); window.__ret = document.getElementById('x').dispatchEvent(new CustomEvent('ping', { bubbles: true, cancelable: true, detail: 7 }));");
    Check(AEv("window.__order.join(',')") == "child:7,body:x", "83: a constructed CustomEvent bubbles with its detail");
    Check(AB("window.__ret === false ? 'yes' : 'no'"), "83: dispatchEvent returns false when a cancelable event was prevented");
    apiView.Evaluate("window.__nb = 0; document.body.addEventListener('nb', () => window.__nb++); document.getElementById('x').dispatchEvent(new Event('nb'));");
    Check(AB("window.__nb === 0 ? 'yes' : 'no'"), "83: a non-bubbling constructed event stays at its target");
    apiView.Dispose();
}
else Console.WriteLine("83: skipped (no Lexbor/JSC)");


// 84: event phases and listener options (web-platform API
// programme, slice 2): capture/target/bubble ordering with
// eventPhase, stopPropagation vs stopImmediatePropagation, once,
// capture-aware removal and dedup — plus MutationObserver
// reentrancy (a callback that mutates again) and disconnect.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var evFetcher = new ApiFetcher();
    var evView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), evFetcher), evFetcher, pageCapabilities: networkGrant);
    await evView.NavigateAsync(new Uri("https://api.test/"));
    string EEv(string script) => evView.Evaluate(script) as string ?? "";
    bool EB(string script) => EEv(script) == "yes";

    evView.Evaluate("window.__log = []; document.body.addEventListener('ev', e => window.__log.push('cap:' + e.eventPhase), true); document.getElementById('x').addEventListener('ev', e => window.__log.push('bub:' + e.eventPhase)); document.getElementById('y').addEventListener('ev', e => window.__log.push('tgt:' + e.eventPhase));");
    evView.Evaluate("document.getElementById('y').dispatchEvent(new Event('ev', { bubbles: true }));");
    Check(EEv("window.__log.join(',')") == "cap:1,tgt:2,bub:3", "84: a bubbling event runs capture, target, bubble with eventPhase 1/2/3");
    evView.Evaluate("window.__log = []; document.getElementById('y').dispatchEvent(new Event('ev'));");
    Check(EEv("window.__log.join(',')") == "cap:1,tgt:2", "84: a non-bubbling event still captures but does not bubble");

    evView.Evaluate("window.__hit = []; document.body.addEventListener('ev2', e => { window.__hit.push('cap'); e.stopPropagation(); }, true); document.getElementById('y').addEventListener('ev2', () => window.__hit.push('tgt')); document.getElementById('y').dispatchEvent(new Event('ev2', { bubbles: true }));");
    Check(EEv("window.__hit.join(',')") == "cap", "84: stopPropagation in capture keeps the event from the target");

    evView.Evaluate("window.__hit2 = []; var x = document.getElementById('x'); x.addEventListener('ev3', e => { window.__hit2.push('first'); e.stopImmediatePropagation(); }); x.addEventListener('ev3', () => window.__hit2.push('second')); document.body.addEventListener('ev3', () => window.__hit2.push('body')); document.getElementById('y').dispatchEvent(new Event('ev3', { bubbles: true }));");
    Check(EEv("window.__hit2.join(',')") == "first", "84: stopImmediatePropagation ends delivery at once");

    evView.Evaluate("window.__hit3 = []; x.addEventListener('ev4', e => { window.__hit3.push('first'); e.stopPropagation(); }); x.addEventListener('ev4', () => window.__hit3.push('second')); document.body.addEventListener('ev4', () => window.__hit3.push('body')); document.getElementById('y').dispatchEvent(new Event('ev4', { bubbles: true }));");
    Check(EEv("window.__hit3.join(',')") == "first,second", "84: stopPropagation leaves same-node listeners alone but stops the bubble");

    evView.Evaluate("window.__once = 0; document.getElementById('y').addEventListener('ev5', () => window.__once++, { once: true }); document.getElementById('y').dispatchEvent(new Event('ev5')); document.getElementById('y').dispatchEvent(new Event('ev5'));");
    Check(EB("window.__once === 1 ? 'yes' : 'no'"), "84: a once listener fires exactly once");

    evView.Evaluate("window.__rm = 0; var rmFn = () => window.__rm++; document.body.addEventListener('ev6', rmFn, true); document.body.removeEventListener('ev6', rmFn, false); document.getElementById('y').dispatchEvent(new Event('ev6', { bubbles: true }));");
    Check(EB("window.__rm === 1 ? 'yes' : 'no'"), "84: removal with the wrong capture flag does not remove the listener");
    evView.Evaluate("document.body.removeEventListener('ev6', rmFn, true); document.getElementById('y').dispatchEvent(new Event('ev6', { bubbles: true }));");
    Check(EB("window.__rm === 1 ? 'yes' : 'no'"), "84: removal with the matching capture flag removes the listener");

    evView.Evaluate("window.__dup = 0; var dupFn = () => window.__dup++; var y = document.getElementById('y'); y.addEventListener('ev7', dupFn); y.addEventListener('ev7', dupFn); y.dispatchEvent(new Event('ev7'));");
    Check(EB("window.__dup === 1 ? 'yes' : 'no'"), "84: registering the same listener twice is a no-op");

    evView.Evaluate("window.__moLog = []; window.__moCount = 0; var mo = new MutationObserver(recs => { window.__moLog.push(recs.length); if (window.__moCount++ === 0) document.getElementById('y').setAttribute('data-a', '1'); }); mo.observe(document.getElementById('x'), { childList: true, subtree: true, attributes: true }); document.getElementById('x').appendChild(document.createElement('i'));");
    evView.Evaluate("0");
    evView.Evaluate("0");
    Check(EEv("window.__moLog.join(',')") == "1,1", "84: a MutationObserver callback that mutates is delivered again, in order");
    evView.Evaluate("mo.disconnect(); document.getElementById('x').appendChild(document.createElement('b'));");
    evView.Evaluate("0");
    Check(EEv("window.__moLog.join(',')") == "1,1", "84: a disconnected MutationObserver stays silent");
    evView.Dispose();
}
else Console.WriteLine("84: skipped (no Lexbor/JSC)");


// 85: session history (web-platform API programme, slice 3): the
// view owns the entry list; pushState/replaceState add and update
// same-document entries, traversal settles in place or reloads
// and restores, and popstate/hashchange fire with the entry's
// state. State crosses documents as its JSON form.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var histFetcher = new HistFetcher();
    var histView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), histFetcher), histFetcher, pageCapabilities: networkGrant);
    await histView.NavigateAsync(new Uri("https://hist.test/a"));
    string HEv(string script) => histView.Evaluate(script) as string ?? "";
    bool HB(string script) => HEv(script) == "yes";
    string HProbe(string expr) => HEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");
    // Regime-aware (Gate D completion, Report 9): a history
    // traversal is a queued task - with the owner claimed it
    // completes on the owner asynchronously, not inside
    // PumpScriptTasks. Poll the asserted condition (bounded); the
    // pump calls remain as the synchronous regime's executor and
    // the claimed regime's signal.
    async Task<bool> HW(string script)
    {
        for (int i = 0; i < 300; i++) { if (HB(script)) return true; histView.PumpScriptTasks(); await Task.Delay(10); }
        return HB(script);
    }

    Check(HB("history.length === 1 && history.state === null ? 'yes' : 'no'"), "85: a fresh document has one entry and null state");
    histView.Evaluate("history.pushState({ n: 1 }, '', '/a2');");
    Check(HB("location.pathname === '/a2' && history.length === 2 && history.state.n === 1 ? 'yes' : 'no'"), "85: pushState updates the URL, length and state");
    Check(HProbe("history.pushState({}, '', 'https://other.test/x')") == "ERR:SecurityError", "85: a cross-origin pushState URL is a SecurityError");
    Check(HProbe("(function(){ var o = {}; o.self = o; history.pushState(o, ''); })()") == "ERR:DataCloneError", "85: cyclic state is a DataCloneError");
    histView.Evaluate("history.replaceState({ n: 2 }, '', '/a3');");
    Check(HB("location.pathname === '/a3' && history.length === 2 && history.state.n === 2 ? 'yes' : 'no'"), "85: replaceState rewrites the current entry in place");

    histView.Evaluate("window.__pop = 'unset'; window.addEventListener('popstate', e => { window.__pop = JSON.stringify(e.state); }); history.back();");
    histView.PumpScriptTasks();
    Check(await HW("location.pathname === '/a' && window.__pop === 'null' ? 'yes' : 'no'"), "85: back() traverses in place and fires popstate with the entry state");
    histView.Evaluate("history.forward();");
    histView.PumpScriptTasks();
    Check(await HW("location.pathname === '/a3' && window.__pop === '{\"n\":2}' ? 'yes' : 'no'"), "85: forward() restores the pushed state");
    histView.Evaluate("history.go(-1);");
    histView.PumpScriptTasks();
    Check(await HW("location.pathname === '/a' ? 'yes' : 'no'"), "85: go(-1) traverses by delta");
    histView.Evaluate("history.go(10);");
    histView.PumpScriptTasks();
    Check(await HW("location.pathname === '/a' && history.length === 2 ? 'yes' : 'no'"), "85: an out-of-range go() is a no-op");

    histView.Evaluate("history.pushState(null, '', '/a#frag'); history.replaceState({ n: 7 }, '', '/a#frag');");
    Check(HB("history.length === 2 && location.hash === '#frag' && history.state.n === 7 ? 'yes' : 'no'"), "85: pushState truncates the forward entries");
    histView.Evaluate("history.back();");
    histView.PumpScriptTasks();
    var hHash85 = false;
    for (int i = 0; i < 300 && !hHash85; i++) { hHash85 = HEv("localStorage.getItem('hist-hash') || ''") == "https://hist.test/a"; if (!hHash85) { histView.PumpScriptTasks(); await Task.Delay(10); } }
    Check(hHash85, "85: traversing off a fragment entry fires hashchange with the new URL");

    histView.Evaluate("history.forward();");
    histView.PumpScriptTasks();
    await histView.NavigateAsync(new Uri("https://hist.test/b"));
    Check(HB("history.length === 3 && history.state === null ? 'yes' : 'no'"), "85: a cross-document navigation appends an entry");
    histView.Evaluate("localStorage.removeItem('hist-pop'); history.back();");
    for (int i = 0; i < 100 && HEv("localStorage.getItem('hist-pop') || ''") != "{\"n\":7}"; i++) { histView.PumpScriptTasks(); await Task.Delay(20); }
    Check(HEv("localStorage.getItem('hist-pop') || ''") == "{\"n\":7}", "85: cross-document traversal reloads, restores state and fires popstate in the new document");
    Check(HB("location.pathname === '/a' && location.hash === '#frag' && history.length === 3 && history.state.n === 7 ? 'yes' : 'no'"), "85: the restored document sees the entry URL and state");
    histView.Dispose();
}
else Console.WriteLine("85: skipped (no Lexbor/JSC)");


// 86: text encoding and Blob (web-platform API programme,
// slice 4a): TextEncoder/TextDecoder (UTF-8 + Latin1 labels,
// fatal mode, BOM handling) and Blob construction, slicing and
// the promise readbacks — including the digest tie-in slice 1
// had to route around.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tbFetcher = new ApiFetcher();
    var tbView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tbFetcher), tbFetcher, pageCapabilities: networkGrant);
    await tbView.NavigateAsync(new Uri("https://api.test/"));
    string TEv(string script) => tbView.Evaluate(script) as string ?? "";
    bool TB(string script) => TEv(script) == "yes";
    string TProbe(string expr) => TEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");

    Check(TB("typeof TextEncoder === 'function' && typeof TextDecoder === 'function' && typeof Blob === 'function' ? 'yes' : 'no'"), "86: the constructors exist as functions");
    Check(TB("(function(){ var b = new TextEncoder().encode('héllo'); return (b instanceof Uint8Array && b.length === 6 && b[1] === 195 && b[2] === 169 && new TextEncoder().encoding === 'utf-8') ? 'yes' : 'no'; })()"), "86: TextEncoder encodes UTF-8");
    Check(TB("new TextDecoder().decode(new TextEncoder().encode('héllo')) === 'héllo' ? 'yes' : 'no'"), "86: TextDecoder round-trips UTF-8");
    Check(TB("new TextDecoder().decode() === '' && new TextDecoder('utf8').encoding === 'utf-8' && new TextDecoder('latin1').encoding === 'windows-1252' ? 'yes' : 'no'"), "86: decoder labels normalize");
    Check(TProbe("new TextDecoder('bogus-label')") == "ERR:RangeError", "86: an unknown encoding label is a RangeError");
    Check(TProbe("new TextDecoder('utf-8', { fatal: true }).decode(new Uint8Array([0xff]))") == "ERR:TypeError", "86: a fatal decoder throws TypeError on invalid bytes");
    Check(TB("new TextDecoder().decode(new Uint8Array([0xef, 0xbb, 0xbf, 65])) === 'A' && new TextDecoder('utf-8', { ignoreBOM: true }).decode(new Uint8Array([0xef, 0xbb, 0xbf, 65])) === '\\uFEFFA' ? 'yes' : 'no'"), "86: the BOM is stripped unless ignoreBOM");

    tbView.Evaluate("crypto.subtle.digest('SHA-256', new TextEncoder().encode('abc')).then(ab => { window.__d2 = Array.from(new Uint8Array(ab)).map(b => b.toString(16).padStart(2, '0')).join(''); }, e => { window.__d2 = 'ERR:' + e.name; });");
    for (int i = 0; i < 50 && TEv("window.__d2 || ''") == ""; i++) { tbView.PumpScriptTasks(); await Task.Delay(10); }
    Check(TEv("window.__d2 || ''") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "86: subtle.digest over TextEncoder output matches the known vector");

    Check(TB("(function(){ var b = new Blob(['hé', new Uint8Array([108, 108]), 'o'], { type: 'TEXT/PLAIN' }); return (b.size === 6 && b.type === 'text/plain') ? 'yes' : 'no'; })()"), "86: a Blob assembles string and buffer parts; its type normalizes");
    tbView.Evaluate("window.__blob = new Blob(['hé', new Uint8Array([108, 108]), 'o']); window.__bt = 'pending'; window.__blob.text().then(t => window.__bt = t); window.__blob.arrayBuffer().then(ab => window.__ba = ab.byteLength); window.__blob.slice(1, 3).text().then(t => window.__bs = t);");
    for (int i = 0; i < 50 && TEv("window.__bt || ''") == "pending"; i++) { tbView.PumpScriptTasks(); await Task.Delay(10); }
    Check(TEv("window.__bt || ''") == "héllo", "86: Blob.text() resolves with the assembled string");
    Check(TB("window.__ba === 6 && window.__bs === 'é' ? 'yes' : 'no'"), "86: Blob.arrayBuffer() and slice() agree with the parts");
    Check(TB("(function(){ var b = new Blob(['ab']); return (new Blob([b, 'c']).size === 3) ? 'yes' : 'no'; })()"), "86: a Blob part contributes its bytes");
    tbView.Dispose();
}
else Console.WriteLine("86: skipped (no Lexbor/JSC)");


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


// 88: geometry and layout observers (web-platform API
// programme, slice 5): getBoundingClientRect and the window
// metrics from the layout bridge; IntersectionObserver and
// ResizeObserver delivered on layout/scroll notifications.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var geoFetcher = new GeometryFetcher();
    var geoView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), geoFetcher), geoFetcher, pageCapabilities: networkGrant);
    await geoView.NavigateAsync(new Uri("https://geo.test/"));
    geoView.Relayout(1024, 768);
    string GEv(string script) => geoView.Evaluate(script) as string ?? "";
    bool GB(string script) => GEv(script) == "yes";
    // Regime-aware (Gate D completion, Report 9): observer/message
    // delivery is a queued task - with the owner claimed it lands
    // on the owner asynchronously, not inside PumpScriptTasks.
    // Poll the asserted outcome (bounded); the pump calls remain
    // as the synchronous regime's executor / claimed signal.
    async Task<bool> GW(string script, string expected)
    {
        for (int i = 0; i < 300; i++) { if (GEv(script) == expected) return true; geoView.PumpScriptTasks(); await Task.Delay(10); }
        return GEv(script) == expected;
    }

    Check(GB("(function(){ var r = document.getElementById('vis').getBoundingClientRect(); return (r.x === 0 && r.y === 0 && r.width === 120 && r.height === 40 && r.right === 120 && r.bottom === 40) ? 'yes' : 'no'; })()"), "88: getBoundingClientRect reads the laid-out border box");
    Check(GB("document.getElementById('far').getBoundingClientRect().y === 2040 ? 'yes' : 'no'"), "88: a below-fold element reports its document position");
    Check(GB("(function(){ var h = document.getElementById('hidden'); var r = h.getBoundingClientRect(); return (r.width === 0 && r.height === 0 && h.getClientRects().length === 0 && document.getElementById('vis').getClientRects().length === 1) ? 'yes' : 'no'; })()"), "88: a display:none element has no client rects");
    Check(GB("innerWidth === 1024 && innerHeight === 768 && scrollX === 0 && scrollY === 0 && pageYOffset === 0 ? 'yes' : 'no'"), "88: the window metrics read the viewport");

    geoView.Evaluate("window.__io = {}; var io = new IntersectionObserver(es => { for (var e of es) window.__io[e.target.id] = e.isIntersecting + '/' + e.intersectionRatio; }, { threshold: [0, 0.5, 1] }); io.observe(document.getElementById('vis')); io.observe(document.getElementById('far'));");
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.vis + '|' + window.__io.far", "true/1|false/0"), "88: initial IntersectionObserver delivery separates visible from below-fold");
    geoView.SetScrollOffset(0, 2000);
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.vis + '|' + window.__io.far", "false/0|true/1"), "88: scrolling re-delivers with flipped intersections");
    Check(GB("scrollY === 2000 && document.getElementById('far').getBoundingClientRect().y === 40 ? 'yes' : 'no'"), "88: client rects and scrollY follow the shell-reported offset");
    geoView.SetScrollOffset(0, 2090);
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.far", "true/0.5"), "88: a half-visible target reports ratio 0.5");

    geoView.Evaluate("window.__ro = []; var ro = new ResizeObserver(es => { for (var e of es) window.__ro.push(e.contentRect.width + 'x' + e.contentRect.height); }); ro.observe(document.getElementById('vis'));");
    geoView.PumpScriptTasks();
    Check(await GW("window.__ro.join(',')", "120x40"), "88: ResizeObserver delivers the initial size");
    geoView.Evaluate("document.getElementById('vis').style.width = '200px';");
    geoView.Relayout(1024, 768);
    geoView.PumpScriptTasks();
    Check(await GW("window.__ro.join(',')", "120x40,200x40"), "88: a relayout after a size change delivers the new size");
    geoView.Dispose();
}
else Console.WriteLine("88: skipped (no Lexbor/JSC)");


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
    Check(PProbe("(function(){ var o = {}; o.self = o; postMessage(o, '*'); })()") == "ERR:DataCloneError", "89: cyclic data is a DataCloneError");
    pmView.Dispose();
}
else Console.WriteLine("89: skipped (no Lexbor/JSC)");


// 90: task and microtask ordering (web-platform API programme,
// slice 7 — the section 5 verification): one script interleaves
// promise continuations, queueMicrotask, a MutationObserver
// delivery and a timer, and the observed order is pinned.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ordFetcher = new ApiFetcher();
    var ordView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ordFetcher), ordFetcher, pageCapabilities: networkGrant);
    await ordView.NavigateAsync(new Uri("https://api.test/"));
    string OEv(string script) => ordView.Evaluate(script) as string ?? "";
    // Regime-aware (Gate D completion, Report 9): the timer is a
    // later task - with the owner claimed it may run at any point
    // after the script task, including before a later evaluation
    // reads the log. The microtask ORDER is therefore asserted as
    // the log's prefix, and the timer's arrival is awaited
    // (bounded) rather than assumed inside PumpScriptTasks.
    async Task<bool> OW(string script, string expected)
    {
        for (int i = 0; i < 300; i++) { if (OEv(script) == expected) return true; ordView.PumpScriptTasks(); await Task.Delay(10); }
        return OEv(script) == expected;
    }

    ordView.Evaluate("window.__ord = []; Promise.resolve().then(() => window.__ord.push('promise')); queueMicrotask(() => window.__ord.push('micro')); setTimeout(() => window.__ord.push('timer'), 0); new MutationObserver(() => window.__ord.push('mo')).observe(document.body, { childList: true }); document.body.appendChild(document.createElement('i')); window.__ord.push('sync');");
    Check(OEv("window.__ord.join(',')").StartsWith("sync,promise,micro,mo"), "90: microtasks (promises, queueMicrotask, observer delivery) drain in order after the task");
    ordView.PumpScriptTasks();
    Check(await OW("window.__ord.join(',')", "sync,promise,micro,mo,timer"), "90: the timer runs as a later task, after the microtask checkpoint");

    ordView.Evaluate("window.__ord2 = []; setTimeout(() => { window.__ord2.push('t1'); Promise.resolve().then(() => window.__ord2.push('t1-micro')); }, 0); setTimeout(() => window.__ord2.push('t2'), 0);");
    ordView.PumpScriptTasks();
    Check(await OW("window.__ord2.join(',')", "t1,t1-micro,t2"), "90: each task gets its own microtask checkpoint before the next task");
    ordView.Dispose();
}
else Console.WriteLine("90: skipped (no Lexbor/JSC)");


// 91: live-site API gaps closed against the December 2026 captures
// (Tom's Hardware and Slashdot at browser cd1803a): the NodeList
// global, CharacterData and its Text/Comment constructors,
// document.head, window.dispatchEvent and window.frames, and
// Function.prototype on host functions (crypto.randomUUID.bind).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var liveFetcher = new LiveFixFetcher();
    var liveView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), liveFetcher), liveFetcher, pageCapabilities: networkGrant);
    await liveView.NavigateAsync(new Uri("https://live.test/"));
    string LEv(string script) => liveView.Evaluate(script) as string ?? "";
    bool LB(string script) => LEv($"({script}) ? 'yes' : 'no'") == "yes";
    string LProbe(string script)
    {
        try { liveView.Evaluate(script); return "ok"; }
        catch (JavaScriptException ex) { return "ERR:" + (ex.Message.Contains("IndexSizeError") ? "IndexSizeError" : ex.Message); }
    }

    Check(LB("typeof NodeList === 'function'"), "91: the NodeList global exists");
    Check(LB("document.querySelectorAll('div') instanceof NodeList"), "91: querySelectorAll returns a NodeList");
    Check(LB("document.querySelectorAll('div').item(0) === document.querySelectorAll('div')[0]"), "91: NodeList item(0) is the first element");
    Check(LB("document.querySelectorAll('div').item(99) === null"), "91: NodeList item() out of range is null");
    Check(LB("typeof document.querySelectorAll('div').forEach === 'function'"), "91: NodeList forEach is available");
    Check(LB("document.body.childNodes instanceof NodeList && document.body.childNodes.item(0) === document.body.childNodes[0]"), "91: childNodes is a NodeList with item()");
    Check(LB("document.getElementsByTagName('div') instanceof HTMLCollection"), "91: getElementsByTagName returns an HTMLCollection");
    Check(LB("document.getElementsByTagName('div').item(0) === document.querySelector('div')"), "91: HTMLCollection item(0) matches");

    Check(LB("typeof CharacterData === 'function' && typeof Text === 'function' && typeof Comment === 'function'"), "91: CharacterData, Text and Comment globals exist");
    liveView.Evaluate("window.__t = document.createTextNode('hello');");
    Check(LB("window.__t instanceof CharacterData && window.__t instanceof Text"), "91: a text node is CharacterData and Text");
    Check(LEv("window.__t.data") == "hello" && LEv("window.__t.nodeValue") == "hello" && LEv("window.__t.nodeName") == "#text", "91: data, nodeValue and nodeName read the text");
    Check(LB("window.__t.length === 5"), "91: CharacterData length");
    Check(LEv("window.__t.substringData(1, 3)") == "ell", "91: substringData");
    liveView.Evaluate("window.__t.appendData('!'); window.__t.insertData(0, '>'); window.__t.deleteData(0, 1); window.__t.replaceData(5, 1, '?');");
    Check(LEv("window.__t.data") == "hello?", "91: appendData/insertData/deleteData/replaceData compose");
    liveView.Evaluate("window.__t2 = window.__t.splitText(2); document.body.appendChild(window.__t);");
    Check(LEv("window.__t.data + '|' + window.__t2.data") == "he|llo?", "91: splitText splits and returns the new node");
    Check(LB("new Text('made').data === 'made' && new Text('made') instanceof Text"), "91: the Text constructor builds a text node");
    Check(LB("new Comment('note') instanceof CharacterData && new Comment('note').data === 'note'"), "91: the Comment constructor builds a comment node");
    Check(LB("document.querySelector('div').nodeValue === null && document.querySelector('div').data === undefined"), "91: elements have null nodeValue and no data");
    Check(LProbe("window.__t.substringData(99, 1)") == "ERR:IndexSizeError", "91: substringData out of range is an IndexSizeError");

    Check(LB("document.head !== null && document.head.tagName === 'HEAD'"), "91: document.head is the head element");
    Check(LB("document.head === document.querySelector('head')"), "91: document.head is the same wrapper as querySelector('head')");
    liveView.Evaluate("document.head.appendChild(document.createElement('meta'));");
    Check(LB("document.head.querySelector('meta') !== null"), "91: document.head.appendChild works (the Tom's Hardware shape)");

    Check(LB("typeof window.dispatchEvent === 'function'"), "91: window.dispatchEvent exists");
    liveView.Evaluate("window.__hits = []; window.addEventListener('nct-test', e => window.__hits.push(e.type));");
    Check(LB("window.dispatchEvent(new Event('nct-test')) === true && window.__hits.join(',') === 'nct-test'"), "91: window.dispatchEvent delivers to window listeners and returns true");
    liveView.Evaluate("window.addEventListener('nct-cancel', e => e.preventDefault());");
    Check(LB("window.dispatchEvent(new Event('nct-cancel', { cancelable: true })) === false"), "91: window.dispatchEvent returns false when a cancelable event is prevented");
    Check(LB("window.frames === window && window.parent === window && window.top === window"), "91: frames, parent and top are the window in a top-level page");

    Check(LB("typeof DocumentType === 'function' && document.doctype === null"), "91: the DocumentType global exists and document.doctype is null (the import omits the doctype node)");
    liveView.Evaluate("document.head.append(document.createElement('link'));");
    Check(LB("document.head.querySelector('link') !== null"), "91: Element.append inserts (the document.head.append shape)");
    Check(LB("typeof crypto.randomUUID.bind === 'function'"), "91: crypto.randomUUID has Function.prototype (bind exists)");
    Check(LB("typeof crypto.randomUUID.bind(crypto)() === 'string' && crypto.randomUUID.bind(crypto)().length === 36"), "91: crypto.randomUUID.bind(crypto)() produces a UUID");
    Check(LB("atob.bind(null)('aGk=') === 'hi' && typeof setTimeout.bind === 'function'"), "91: host functions generally carry bind");
    liveView.Dispose();
}
else Console.WriteLine("91: skipped (no Lexbor/JSC)");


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

// ---- 93. Shell navigation history (second-flight section 5's
// open box): links, back, forward, reload, and a slow navigation
// interrupted by a newer one — final URL, visible page, history
// behavior and diagnostics — plus the failure policy at history
// level and the shell/script distinction. The view owns session
// history; the shell drives it through NavigateAsync (Go and link
// taps), TraverseHistoryAsync (Back/Forward) and ReloadAsync
// (Reload). Link taps follow the shell's own path (MainPage
// OnSurfaceTapped): DispatchClick, and only when no listener
// prevented, HitTestLink then NavigateAsync. Script navigation
// rides the checked transport with the private-network gate
// (§66); shell navigation rides the plain transport and is
// exempt. Classic-script parts need only stock JavaScriptCore;
// module scripts are not involved.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable)
{
    static (double X, double Y) LinkCenter(BrowserPageView v, string href)
    {
        var document = v.Document!;
        var anchor = document.Descendants(document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element
            && string.Equals(n.Name, "a", StringComparison.OrdinalIgnoreCase)
            && n.GetAttribute("href") == href);
        var ids = document.Descendants(anchor).Append(anchor).Select(n => n.Id).ToHashSet();
        var frag = v.Layout!.Fragments.First(f => f.SourceNodeId is not null && ids.Contains(f.SourceNodeId)
            && f.BorderBox.Width > 0 && f.BorderBox.Height > 0);
        return (frag.BorderBox.X + frag.BorderBox.Width / 2, frag.BorderBox.Y + frag.BorderBox.Height / 2);
    }

    var navFetcher = new NavHistFetcher();
    using var navView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), navFetcher), navFetcher, pageCapabilities: networkGrant);
    var navHistoryEvents = 0;
    navView.HistoryChanged += () => navHistoryEvents++;

    // A link tap through the shell path: click (unprevented),
    // hit-test, then a shell navigation to the target.
    await navView.NavigateAsync(new Uri("https://navhist.test/start"));
    Check(PageText(navView).Contains("page one") && navView.CurrentUri?.AbsolutePath == "/start", "93: the shell start page publishes its URL and text");
    Check(navView.SessionHistoryCount == 1 && navView.SessionHistoryIndex == 0, "93: the first page is the only history entry");
    navView.Relayout(800, 600);
    var (linkX, linkY) = LinkCenter(navView, "/page2");
    Check(!navView.DispatchClick(linkX, linkY), "93: clicking the link runs no preventing listener");
    var linkTarget = navView.HitTestLink(linkX, linkY);
    Check(linkTarget == "https://navhist.test/page2", "93: the tap hit-tests to the link target (saw " + linkTarget + ")");
    var eventsBeforeLink = navHistoryEvents;
    await navView.NavigateAsync(new Uri(linkTarget!));
    Check(PageText(navView).Contains("page two") && navView.CurrentUri?.AbsolutePath == "/page2", "93: the shell link navigation lands on the target page");
    Check(navView.LastNavigationError is null, "93: the link navigation reports no error");
    Check(navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 1, "93: the link navigation appends one history entry");
    Check(navHistoryEvents > eventsBeforeLink, "93: publishing the link target raises HistoryChanged");
    navView.Relayout(800, 600);
    Check(navView.Layout!.Fragments.Count > 0, "93: the landed page lays out visible fragments");

    // Shell back and forward restore the pages in place.
    await navView.TraverseHistoryAsync(-1);
    Check(navView.CurrentUri?.AbsolutePath == "/start" && PageText(navView).Contains("page one"), "93: shell back restores the first page");
    Check(navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 0, "93: back moves the index without adding entries");
    await navView.TraverseHistoryAsync(1);
    Check(navView.CurrentUri?.AbsolutePath == "/page2" && PageText(navView).Contains("page two"), "93: shell forward restores the second page");
    Check(navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 1, "93: forward returns to the newest entry");
    Check(navView.LastNavigationError is null, "93: traversal reports no error");

    // A new navigation after back truncates the forward entries.
    await navView.TraverseHistoryAsync(-1);
    await navView.NavigateAsync(new Uri("https://navhist.test/page3"));
    Check(PageText(navView).Contains("page three"), "93: navigating after back lands on the new page");
    Check(navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 1, "93: the new navigation truncates the forward entries");

    // Shell reload republishes in place: no new entry, generation advances.
    var reloadGenBefore = navView.CurrentGeneration;
    var eventsBeforeReload = navHistoryEvents;
    await navView.ReloadAsync();
    Check(PageText(navView).Contains("page three") && navView.CurrentUri?.AbsolutePath == "/page3", "93: shell reload republishes the same page");
    Check(navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 1, "93: reload replaces the entry in place (no new entry)");
    Check(navView.CurrentGeneration > reloadGenBefore, "93: reload runs the pipeline again (generation advances)");
    Check(navHistoryEvents > eventsBeforeReload, "93: reload raises HistoryChanged");
    Check(navView.LastNavigationError is null, "93: reload reports no error");
    // Reloading an older entry keeps the forward entry alive.
    await navView.TraverseHistoryAsync(-1);
    await navView.ReloadAsync();
    Check(navView.CurrentUri?.AbsolutePath == "/start" && navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 0, "93: reloading an older entry keeps the forward entry");
    await navView.TraverseHistoryAsync(1);
    Check(navView.CurrentUri?.AbsolutePath == "/page3", "93: the forward entry survives a reload of its predecessor");

    // Reload with no page loaded is a no-op.
    using var emptyView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), navFetcher), navFetcher, pageCapabilities: networkGrant);
    Check((await emptyView.ReloadAsync()).Count == 0 && emptyView.SessionHistoryCount == 0 && emptyView.CurrentUri is null, "93: reload with no page is a no-op");

    // A slow navigation interrupted by a newer one, end to end:
    // the superseded fetch unwinds cancelled and leaves no entry.
    using var slowView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), navFetcher), navFetcher, pageCapabilities: networkGrant);
    await slowView.NavigateAsync(new Uri("https://navhist.test/first"));
    var slowNav = slowView.NavigateAsync(new Uri("https://navhist.test/slow"));
    await navFetcher.SlowArrived;
    await slowView.NavigateAsync(new Uri("https://navhist.test/fast"));
    Check(slowView.CurrentUri?.AbsolutePath == "/fast" && PageText(slowView).Contains("page fast"), "93: the newer navigation wins the interruption");
    Check(slowView.SessionHistoryCount == 2 && slowView.SessionHistoryIndex == 1, "93: the superseded navigation leaves no history entry");
    navFetcher.ReleaseSlow();
    Check(await ThrowsAsync<OperationCanceledException>(slowNav), "93: the interrupted navigation unwinds as cancelled");
    Check(PageText(slowView).Contains("page fast") && slowView.SessionHistoryCount == 2, "93: releasing the slow fetch cannot overwrite the published page or its history");

    // Failure before publication preserves the page AND its history.
    var failGen = navView.CurrentGeneration;
    Check(await ThrowsAsync<HttpRequestException>(navView.NavigateAsync(new Uri("https://navhist.test/boom"))), "93: the failing navigation surfaces its exception");
    Check(PageText(navView).Contains("page three") && navView.CurrentUri?.AbsolutePath == "/page3", "93: failure before publication keeps the previous page");
    Check(navView.CurrentGeneration == failGen && navView.SessionHistoryCount == 2 && navView.SessionHistoryIndex == 1, "93: failure before publication leaves history untouched");
    Check(navView.LastNavigationError?.Contains("navhist-boom") == true, "93: the failure is recorded in LastNavigationError");

    // A post-publication image failure is reported, not a navigation error.
    await navView.NavigateAsync(new Uri("https://navhist.test/badimg"));
    for (int i = 0; i < 100 && navView.ImageDiagnostics.Count == 0; i++) await Task.Delay(50);
    Check(navView.ImageDiagnostics.Count > 0, "93: a post-publication image failure is reported (saw: " + string.Join("; ", navView.ImageDiagnostics) + ")");
    Check(PageText(navView).Contains("bad image page"), "93: the image failure leaves the published page live");
    Check(navView.LastNavigationError is null, "93: a post-publication resource failure is not a navigation error");
    Console.WriteLine("Browser shell navigation-history checks passed");
}
else Console.WriteLine("93: skipped (no Lexbor)");

// 93b: the script side of the same history — preventDefault links,
// script navigation appending entries, reload keeping state without
// popstate, post-publication script failures, and the denied script
// navigation leaving history untouched (needs classic script).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var jsFetcher = new NavHistFetcher();
    using var jsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), jsFetcher), jsFetcher, pageCapabilities: networkGrant);
    string JEv(string script) => jsView.Evaluate(script) as string ?? "";
    await jsView.NavigateAsync(new Uri("https://navhist.test/scripthome"));

    // A prevented link click navigates nowhere (the shell checks
    // DispatchClick's result before following the hit-tested link).
    await jsView.NavigateAsync(new Uri("https://navhist.test/guarded"));
    jsView.Relayout(800, 600);
    var guardedDoc = jsView.Document!;
    var guardedAnchor = guardedDoc.Descendants(guardedDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element
        && string.Equals(n.Name, "a", StringComparison.OrdinalIgnoreCase));
    var guardedIds = guardedDoc.Descendants(guardedAnchor).Append(guardedAnchor).Select(n => n.Id).ToHashSet();
    var guardedFrag = jsView.Layout!.Fragments.First(f => f.SourceNodeId is not null && guardedIds.Contains(f.SourceNodeId)
        && f.BorderBox.Width > 0 && f.BorderBox.Height > 0);
    var (guardedX, guardedY) = (guardedFrag.BorderBox.X + guardedFrag.BorderBox.Width / 2, guardedFrag.BorderBox.Y + guardedFrag.BorderBox.Height / 2);
    // Regime-aware (Gate D completion, Report 9): the synchronous
    // dispatch RETURNS the prevention verdict; a queued dispatch
    // cannot - the verdict is published when the owner processes
    // the click, as the ABSENCE of a link-navigation request (the
    // product fires LinkNavigationRequested only for an
    // unprevented click, before the processed counter moves).
    var linkNavRequests93 = 0;
    jsView.LinkNavigationRequested += _ => linkNavRequests93++;
    var qBase93 = jsView.QueuedInputsProcessed + jsView.QueuedInputsDiscarded;
    var prevented93 = jsView.DispatchClick(guardedX, guardedY);
    if (jsView.DispatchClickWasQueued)
    {
        await InputSettled(jsView, qBase93);
        Check(linkNavRequests93 == 0, "93: a prevented link click reports prevention (queued regime: the processed click requested no navigation)");
    }
    else
        Check(prevented93, "93: a prevented link click reports prevention");
    Check(jsView.HitTestLink(guardedX, guardedY) == "https://navhist.test/page2", "93: the guarded link still resolves its target");
    Check(jsView.CurrentUri?.AbsolutePath == "/guarded" && jsView.SessionHistoryCount == 2 && jsView.SessionHistoryIndex == 1, "93: the prevented click starts no navigation and adds no entry");

    // Script navigation appends a history entry like shell navigation.
    jsView.Evaluate("location.href = 'https://navhist.test/scripted';");
    var scriptLanded = false;
    for (int i = 0; i < 100 && !scriptLanded; i++) { await Task.Delay(20); scriptLanded = jsView.CurrentUri?.AbsolutePath == "/scripted"; }
    Check(scriptLanded, "93: script navigation lands on its target");
    Check(PageText(jsView).Contains("page scripted"), "93: the script-navigated page is visible");
    Check(jsView.SessionHistoryCount == 3 && jsView.SessionHistoryIndex == 2, "93: script navigation appends a history entry");
    Check(jsView.LastNavigationError is null, "93: script navigation reports no error");

    // Reload keeps the entry's state and fires no popstate (the new
    // document re-registers the listener through its inline script,
    // so a popstate would be recorded if one fired).
    await jsView.NavigateAsync(new Uri("https://navhist.test/stateful"));
    jsView.Evaluate("history.pushState({ n: 9 }, '', '/stateful');");
    Check(JEv("(history.length === 5 && history.state.n === 9) ? 'yes' : 'no'") == "yes", "93: pushState appends a same-document entry with state");
    jsView.Evaluate("localStorage.removeItem('nav93-pop');");
    await jsView.ReloadAsync();
    Check(JEv("(history.state && history.state.n === 9) ? 'yes' : 'no'") == "yes", "93: reload keeps the entry's history state");
    Check(JEv("history.length === 5 ? 'yes' : 'no'") == "yes" && jsView.SessionHistoryCount == 5 && jsView.SessionHistoryIndex == 4, "93: reload replaces the entry in place (no new entry)");
    Check(JEv("localStorage.getItem('nav93-pop') || ''") == "", "93: reload fires no popstate");
    Check(PageText(jsView).Contains("page stateful"), "93: the reloaded page is visible");

    // A post-publication script failure is a diagnostic: the page
    // stays, history is untouched, and it is not a navigation error.
    var throwGen = jsView.CurrentGeneration;
    await jsView.NavigateAsync(new Uri("https://navhist.test/thrower"));
    Check(jsView.ScriptDiagnostics.Any(d => d.Contains("post-pub-boom")), "93: a post-publication script failure is reported (saw: " + string.Join("; ", jsView.ScriptDiagnostics) + ")");
    Check(PageText(jsView).Contains("page thrower"), "93: the script failure leaves the published page live");
    Check(jsView.CurrentGeneration == throwGen + 1 && jsView.LastNavigationError is null, "93: a post-publication script failure is not a navigation error");

    // A denied script navigation (public page to a loopback target)
    // fails closed: the page and its history are untouched. The
    // fetcher serves the public page but the target rides the real
    // checked transport, so the private-network gate denies it
    // before any request is sent (§66).
    var denyFetcher = new DenyNavFetcher();
    using var denyView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), denyFetcher), denyFetcher, pageCapabilities: networkGrant);
    denyView.SetAddressResolverOverride((host, _) => Task.FromResult<IPAddress[]>(IPAddress.TryParse(host, out var literal) ? [literal] : [IPAddress.Parse("93.184.216.34")]));
    await denyView.NavigateAsync(new Uri("http://pubnav.test/home"));
    var denyCount = denyView.SessionHistoryCount;
    denyView.Evaluate("location.href = 'http://127.0.0.1:9/unreachable';");
    for (int i = 0; i < 150 && denyView.LastNavigationError is null; i++) await Task.Delay(20);
    Check(denyView.LastNavigationError is not null, "93: the denied script navigation fails with a recorded error");
    Check(denyView.CurrentUri?.Host == "pubnav.test" && PageText(denyView).Contains("page pub home"), "93: a denied script navigation keeps the page");
    Check(denyView.SessionHistoryCount == denyCount && denyView.SessionHistoryIndex == denyCount - 1, "93: a denied script navigation leaves history untouched");

    // The same target through shell navigation is exempt and lands.
    await denyView.NavigateAsync(new Uri("http://127.0.0.1:9/unreachable"));
    Check(denyView.CurrentUri?.Host == "127.0.0.1" && PageText(denyView).Contains("page loopback target"), "93: shell navigation to the same target is exempt and succeeds");
    Check(denyView.SessionHistoryCount == denyCount + 1 && denyView.SessionHistoryIndex == denyCount, "93: the exempt shell navigation appends its entry");
    Console.WriteLine("Browser script navigation-history checks passed");
}
else Console.WriteLine("93b: skipped (no Lexbor/JSC)");

// 93c: the page-side IME state machine fails closed headlessly (no
// focus, or no active composition, refuses the step and changes
// nothing). No OS input method exists in this harness — composition
// is driven directly — so this covers the page side only; the OS
// candidate session is recorded as blocked in the slice report.
{
    using var imeView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await imeView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello"));
    Check(!imeView.BeginComposition(), "93: a composition with no focused control is refused");
    Check(!imeView.UpdateComposition("x"), "93: an update with no active composition is refused");
    Check(!imeView.EndComposition(), "93: an end with no active composition is refused");
    Check(imeView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "93: the refused steps change nothing");
    Console.WriteLine("Browser IME fail-closed checks passed");
}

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
    Check(await T2("(async () => { var out = ''; try { await fetch('/data', {mode:'no-cors'}); } catch (e) { out += e.name; } try { await fetch('/data', {integrity:'sha256-x'}); } catch (e) { out += e.name; } try { await fetch('/data', {method:'POST', body:'b', duplex:'full'}); } catch (e) { out += e.name; } window.__t2 = out; })().catch(e => window.__t2 = 'err:' + e.name);")
        == "TypeErrorTypeErrorTypeError", "97: unsupported members fail closed");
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
// ---- 98. webappapis timers and primitives (Tier-2 slice; was section 95 on the integration branch): the nesting
// clamp at the scheduler level, on an injected clock. Timer nesting
// follows the HTML timeout initialization steps: a timer scheduled
// from a timer callback nests one deeper, anything else nests at 0,
// and past level 5 the timeout clamps to 4 ms.
{
    var nestClock = new ManualClock();
    var nestSched = new JsTaskScheduler(nestClock);
    var nestOrder = new List<int>();
    Action<int> arm = null!;
    arm = level => nestSched.Schedule(() =>
    {
        nestOrder.Add(level);
        if (level < 7) arm(level + 1);
    }, TimeSpan.Zero);
    arm(0);
    while (nestSched.RunDue(100, () => { }) > 0) { }
    Check(nestOrder.SequenceEqual([0, 1, 2, 3, 4, 5]) && nestSched.PendingCount == 1,
        "98: nesting past level 5 clamps — levels 0-5 fire at once, level 6 stays pending");
    nestClock.Advance(TimeSpan.FromMilliseconds(3));
    while (nestSched.RunDue(100, () => { }) > 0) { }
    Check(nestOrder.Count == 6, "98: the clamped level-6 timer waits the full 4 ms");
    nestClock.Advance(TimeSpan.FromMilliseconds(1));
    while (nestSched.RunDue(100, () => { }) > 0) { }
    Check(nestOrder.SequenceEqual([0, 1, 2, 3, 4, 5, 6]) && nestSched.PendingCount == 1,
        "98: level 6 fires at its clamp and arms level 7");
    nestClock.Advance(TimeSpan.FromMilliseconds(3));
    while (nestSched.RunDue(100, () => { }) > 0) { }
    Check(nestOrder.Count == 7, "98: level 7 waits its own 4 ms clamp");
    nestClock.Advance(TimeSpan.FromMilliseconds(1));
    while (nestSched.RunDue(100, () => { }) > 0) { }
    Check(nestOrder.SequenceEqual([0, 1, 2, 3, 4, 5, 6, 7]) && nestSched.PendingCount == 0,
        "98: level 7 fires at its clamp; the chain drains");

    // An interval armed past the nesting limit re-arms on the clamp.
    var gapClock = new ManualClock();
    var gapSched = new JsTaskScheduler(gapClock);
    var gapFires = new List<long>();
    Action<int> armGap = null!;
    armGap = level => gapSched.Schedule(() =>
    {
        if (level < 6) armGap(level + 1);
        else gapSched.Schedule(() => gapFires.Add(gapClock.GetTimestamp() / TimeSpan.TicksPerMillisecond), TimeSpan.Zero, TimeSpan.Zero);
    }, TimeSpan.Zero);
    armGap(0);
    while (gapSched.RunDue(100, () => { }) > 0) { }
    gapClock.Advance(TimeSpan.FromMilliseconds(4));
    while (gapSched.RunDue(100, () => { }) > 0) { }
    Check(gapFires.Count == 0, "98: an interval armed past the nesting limit waits the clamp for its first firing");
    gapClock.Advance(TimeSpan.FromMilliseconds(3));
    while (gapSched.RunDue(100, () => { }) > 0) { }
    Check(gapFires.Count == 0, "98: the nested interval does not fire before the clamp elapses");
    gapClock.Advance(TimeSpan.FromMilliseconds(1));
    while (gapSched.RunDue(100, () => { }) > 0) { }
    Check(gapFires.SequenceEqual([8]), "98: the nested interval fires on the clamp");
    gapClock.Advance(TimeSpan.FromMilliseconds(4));
    while (gapSched.RunDue(100, () => { }) > 0) { }
    Check(gapFires.SequenceEqual([8, 12]), "98: the nested interval keeps the clamped spacing");
    Console.WriteLine("Browser timer-nesting checks passed");
}

// ---- 98 (continued). The same slice at the JS level (needs the real engine):
// handles, cancellation after promotion, argument and delay rules,
// queueMicrotask conformance, base64 validation, structuredClone.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var wapiFetcher = new ApiFetcher();
    var wapiView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), wapiFetcher), wapiFetcher, pageCapabilities: networkGrant);
    await wapiView.NavigateAsync(new Uri("https://wapi.test/"));
    string WEv(string script) => wapiView.Evaluate(script) as string ?? "";
    // Regime-aware (Gate D completion, Report 9): timer effects are
    // awaited (bounded) on their observable outcome; the pump calls
    // remain as the synchronous regime's executor / claimed signal.
    async Task<bool> WW(string script, string expected)
    {
        for (int i = 0; i < 300; i++) { if (WEv(script) == expected) return true; wapiView.PumpScriptTasks(); await Task.Delay(10); }
        return WEv(script) == expected;
    }
    bool WB(string script) => WEv($"({script}) ? 'yes' : 'no'") == "yes";
    string WProbe(string expr) => WEv($"(function(){{ try {{ var r = ({expr}); return (r === undefined) ? 'undef' : String(r); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");

    wapiView.Evaluate("window.__h = [setTimeout(() => {}, 0), setInterval(() => {}, 1000), setTimeout(() => {}, 0)];");
    Check(WB("window.__h.every(h => Number.isInteger(h) && h > 0)"), "98: timer handles are positive integers");
    Check(WB("new Set(window.__h).size === 3"), "98: live timer handles are distinct");
    wapiView.Evaluate("window.__h.forEach(h => { clearTimeout(h); clearInterval(h); });");

    wapiView.Evaluate("window.__c = []; setTimeout(() => { clearTimeout(window.__v); clearInterval(window.__iv); }, 0); window.__v = setTimeout(() => window.__c.push('victim'), 0); window.__iv = setInterval(() => window.__c.push('ivictim'), 0);");
    wapiView.PumpScriptTasks();
    wapiView.PumpScriptTasks();
    Check((double?)wapiView.Evaluate("window.__c.length") == 0, "98: a timer cancelled by an earlier task in the same pump never fires");
    wapiView.Evaluate("window.__x = 0; var xa = setTimeout(() => window.__x++, 0); clearInterval(xa); var xb = setInterval(() => window.__x++, 0); clearTimeout(xb);");
    wapiView.PumpScriptTasks();
    Check((double?)wapiView.Evaluate("window.__x") == 0, "98: clearTimeout and clearInterval cancel each other's timers");

    wapiView.Evaluate("window.__a = null; setTimeout(function(){ window.__a = Array.prototype.join.call(arguments, '|'); }, 0, 1, 'two', null);");
    wapiView.PumpScriptTasks();
    Check(await WW("window.__a", "1|two|"), "98: extra timer arguments are forwarded to the callback");
    wapiView.Evaluate("window.__d = []; setTimeout(() => window.__d.push('neg'), -100); setTimeout(() => window.__d.push('missing')); setTimeout(() => window.__d.push('wrapped'), Math.pow(2, 32));");
    wapiView.PumpScriptTasks();
    Check(await WW("window.__d.join(',')", "neg,missing,wrapped"), "98: negative, missing and 2^32 delays all fire as 0 ms");

    wapiView.Evaluate("window.__m = 'pending'; queueMicrotask(() => { setTimeout(() => { window.__m = 'fired'; }, 0); }); queueMicrotask(() => { window.__mCp = window.__m; });");
    Check(WEv("window.__mCp") == "pending", "98: a timer scheduled from a microtask waits for the pump");
    wapiView.PumpScriptTasks();
    Check(await WW("window.__m", "fired"), "98: the microtask-scheduled timer fires on the pump");

    wapiView.Evaluate("window.__qm = []; [undefined, null, 0, {}, 'x'].forEach(v => { try { queueMicrotask(v); window.__qm.push('no-throw'); } catch (e) { window.__qm.push(e.name); } }); try { queueMicrotask(); } catch (e) { window.__qm.push(e.name); }");
    Check(WEv("window.__qm.join(',')") == "TypeError,TypeError,TypeError,TypeError,TypeError,TypeError", "98: queueMicrotask throws TypeError for non-functions");
    Check(WB("(function(){ try { queueMicrotask({}); return false; } catch (e) { return e instanceof TypeError; } })()"), "98: the queueMicrotask TypeError is a genuine TypeError");
    wapiView.Evaluate("window.__argc = -1; queueMicrotask(function(){ window.__argc = arguments.length; });");
    Check((double?)wapiView.Evaluate("window.__argc") == 0, "98: queueMicrotask calls back with no arguments");
    Check(WB("queueMicrotask.length === 1 && queueMicrotask.name === 'queueMicrotask'"), "98: queueMicrotask has the Web IDL length and name");

    Check(WProbe("atob('ab')") == "i", "98: atob decodes an unpadded 2-char input");
    Check(WB("atob('abc').length === 2"), "98: atob supplies missing padding for a 3-char input");
    Check(WProbe("atob('aGVsbG8')") == "hello", "98: atob supplies missing padding");
    Check(WProbe("atob('\\taGVsbG8=\\n')") == "hello", "98: atob strips ASCII whitespace");
    Check(WProbe("atob('abcde')") == "ERR:InvalidCharacterError", "98: atob rejects a length that leaves remainder 1");
    Check(WProbe("atob('ab=c')") == "ERR:InvalidCharacterError", "98: atob rejects interior padding");
    Check(WProbe("atob('ab===')") == "ERR:InvalidCharacterError", "98: atob rejects over-padding");
    Check(WProbe("btoa('\\u00FF')") == "/w==", "98: btoa encodes code point 255");
    Check(WProbe("btoa()") == "ERR:TypeError", "98: btoa without an argument is a TypeError");
    Check(WProbe("atob()") == "ERR:TypeError", "98: atob without an argument is a TypeError");

    Check(WB("typeof structuredClone === 'function' && structuredClone.length === 1 && structuredClone.name === 'structuredClone'"), "98: structuredClone is installed with the Web IDL shape");
    Check(WB("structuredClone(5) === 5 && structuredClone('x') === 'x' && structuredClone(null) === null && structuredClone(undefined) === undefined && structuredClone(true) === true"), "98: structuredClone passes primitives through");
    Check(WB("typeof structuredClone(10n) === 'bigint' && structuredClone(10n) === 10n"), "98: structuredClone passes BigInt through");
    Check(WB("Number.isNaN(structuredClone(NaN)) && 1 / structuredClone(-0) === -Infinity"), "98: structuredClone keeps NaN and negative zero");
    Check(WB("(function(){ var o = { a: [1, { b: 2 }] }; var c = structuredClone(o); c.a[1].b = 99; return o.a[1].b === 2 && c.a[1].b === 99; })()"), "98: structuredClone deep-clones plain objects");
    Check(WB("(function(){ var o = {}; o.self = o; var c = structuredClone(o); return c.self === c && c !== o; })()"), "98: structuredClone preserves cycles by identity");
    Check(WB("(function(){ var s = {}; var c = structuredClone([s, s]); return c[0] === c[1] && c[0] !== s; })()"), "98: structuredClone preserves shared references");
    Check(WB("(function(){ var c = structuredClone(new Array(3)); return c.length === 3 && !(0 in c); })()"), "98: structuredClone keeps array holes");
    Check(WB("(function(){ var d = structuredClone(new Date(0)); return d instanceof Date && d.getTime() === 0; })()"), "98: structuredClone clones Dates");
    Check(WB("(function(){ var r = new RegExp('ab+', 'gi'); r.lastIndex = 5; var c = structuredClone(r); return c instanceof RegExp && c.source === 'ab+' && c.global && c.ignoreCase && c.flags === 'gi' && c.lastIndex === 0; })()"), "98: structuredClone clones RegExps and resets lastIndex");
    Check(WB("(function(){ var k = { x: 1 }; var m = structuredClone(new Map([[k, 'v']])); var e = Array.from(m.entries())[0]; return e[1] === 'v' && e[0].x === 1 && e[0] !== k; })()"), "98: structuredClone clones Map keys and values");
    Check(WB("(function(){ var s = { x: 1 }; var c = structuredClone(new Set([s])); var v = Array.from(c)[0]; return v.x === 1 && v !== s; })()"), "98: structuredClone clones Set values");
    Check(WB("(function(){ var b = new Uint8Array([1,2,3]).buffer; var c = structuredClone(b); return c instanceof ArrayBuffer && c.byteLength === 3 && new Uint8Array(c)[2] === 3 && c !== b; })()"), "98: structuredClone copies ArrayBuffers");
    Check(WB("(function(){ var v = new Uint16Array([10,20,30,40]).subarray(1,3); var c = structuredClone(v); return c instanceof Uint16Array && c.length === 2 && c[0] === 20 && c[1] === 30 && c.byteOffset === 2 && c.buffer !== v.buffer; })()"), "98: structuredClone copies views with offset and length");
    Check(WB("(function(){ var d = new DataView(new Uint8Array([7]).buffer); var c = structuredClone(d); return c instanceof DataView && c.getUint8(0) === 7 && c.buffer !== d.buffer; })()"), "98: structuredClone copies DataViews");
    Check(WB("(function(){ var n = structuredClone(new Number(5)); return (n instanceof Number) && Number(n) === 5; })()"), "98: structuredClone keeps boxed primitives");
    Check(WB("(function(){ var e = structuredClone(new TypeError('boom')); return e instanceof TypeError && e.constructor === TypeError && e.message === 'boom'; })()"), "98: structuredClone keeps the Error constructor and message");
    Check(WB("(function(){ var e = new Error('x'); e.foo = 1; return structuredClone(e).foo === undefined; })()"), "98: structuredClone drops Error custom properties");
    Check(WB("structuredClone(new Error('x', { cause: 7 })).cause === 7"), "98: structuredClone keeps the Error cause");
    Check(WB("Object.getPrototypeOf(structuredClone(Object.create(null))) === null"), "98: structuredClone keeps null prototypes");
    Check(WB("(function(){ var s = Symbol('k'); var o = {}; o[s] = 5; return structuredClone(o)[s] === 5; })()"), "98: structuredClone copies enumerable symbol keys");
    Check(WB("(function(){ var o = {}; Object.defineProperty(o, 'h', { value: 1 }); return !('h' in structuredClone(o)); })()"), "98: structuredClone drops non-enumerable properties");
    Check(WB("(function(){ function F() {} F.prototype.p = 1; return !('p' in structuredClone(new F())); })()"), "98: structuredClone drops prototypes");
    Check(WProbe("structuredClone(function(){})") == "ERR:DataCloneError", "98: structuredClone rejects functions");
    Check(WProbe("structuredClone(Symbol('s'))") == "ERR:DataCloneError", "98: structuredClone rejects symbols");
    Check(WProbe("structuredClone(Promise.resolve())") == "ERR:DataCloneError", "98: structuredClone rejects promises");
    Check(WProbe("structuredClone(new WeakMap())") == "ERR:DataCloneError", "98: structuredClone rejects WeakMaps");
    Check(WProbe("structuredClone(document.body)") == "ERR:DataCloneError", "98: structuredClone rejects DOM nodes");
    Check(WProbe("structuredClone({ el: document.body })") == "ERR:DataCloneError", "98: structuredClone rejects nested host objects instead of copying them silently");
    Check(WProbe("structuredClone({}, { transfer: [new ArrayBuffer(1)] })") == "ERR:DataCloneError", "98: structuredClone rejects transfer lists");
    Check(WProbe("structuredClone({}, 5)") == "ERR:TypeError", "98: structuredClone rejects a non-object options value");
    Check(WB("(function(){ var b = new Blob(['hello'], { type: 'text/plain' }); var c = structuredClone(b); return c.size === 5 && c.type === 'text/plain' && c !== b; })()"), "98: structuredClone copies Blobs");
    Check(WB("structuredClone({ b: new Blob(['x']) }).b.size === 1"), "98: structuredClone copies nested Blobs");
    wapiView.Evaluate("window.__bt = ''; structuredClone(new Blob(['nested'])).text().then(t => { window.__bt = t; });");
    for (var i = 0; i < 50 && WEv("window.__bt") == ""; i++) { wapiView.PumpScriptTasks(); await Task.Delay(10); }
    Check(WEv("window.__bt") == "nested", "98: a cloned Blob keeps its bytes");
    wapiView.Dispose();
    Console.WriteLine("Browser webappapis checks passed");
}
else Console.WriteLine("98: skipped (no Lexbor/JSC)");


Console.WriteLine("Browser page-context checks passed");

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

// ---- 99. URL Tier-2: WHATWG parse/serialize/components/setters.
// The model parses on System.Uri but conforms the Tier-2 surface:
// ASCII input processing, backslash handling for the special
// schemes, punycode hosts, canonical IPv4/IPv6 forms, the
// canParse/parse statics, construction failure modes, and the
// search/hash empty-value edges. Classic script only.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var url94Fetch = new UrlTestFetcher();
    using var url94View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), url94Fetch), url94Fetch, networkGrant);
    await url94View.NavigateAsync(new Uri("https://url.test/dir/page.html?init=1"));
    object? U94(string script) => url94View.Evaluate(script);
    string Probe94(string expr) => (string?)U94("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()") ?? "";
    Check((string?)U94("new URL('HTTP://User:Pass@EXAMPLE.com:80/a/../b?x=1#F').href") == "http://User:Pass@example.com/b?x=1#F", "99: href normalizes case, elides the default port and resolves dot segments");
    Check((string?)U94("new URL('http://b\u00FCcher.de/').hostname") == "xn--bcher-kva.de", "99: a Unicode host serializes as punycode");
    Check((string?)U94("new URL('http://b\u00FCcher.de/').href") == "http://xn--bcher-kva.de/", "99: the href carries the punycode host");
    Check((string?)U94("new URL('http://b\u00FCcher.de/').origin") == "http://xn--bcher-kva.de", "99: the origin carries the punycode host");
    Check((string?)U94("new URL('http://0x7f.1/').hostname") == "127.0.0.1", "99: an IPv4-form host canonicalizes");
    Check((string?)U94("new URL('http://0x7f.1/').href") == "http://127.0.0.1/", "99: the href carries the canonical IPv4 host");
    Check(Probe94("new URL('http://256.0.0.1/')") == "ERR:TypeError", "99: an unparseable IPv4-form host fails the URL");
    Check(Probe94("new URL('http://1.2.3.4.5/')") == "ERR:TypeError", "99: a five-part IPv4-form host fails the URL");
    Check((string?)U94("new URL('http://[::1]:8080/x').hostname") == "[::1]", "99: an IPv6 hostname keeps its brackets");
    Check((string?)U94("new URL('http://[::1]:8080/x').host") == "[::1]:8080", "99: an IPv6 host keeps brackets around the port");
    Check((string?)U94("new URL('http://a\\\\b/c').href") == "http://a/b/c", "99: a backslash counts as a slash for a special scheme");
    Check((string?)U94("new URL('a\\\\b', 'https://base.test/d/').href") == "https://base.test/d/a/b", "99: a relative backslash resolves as a slash against a special base");
    Check((string?)U94("new URL('mailto:a\\\\b').href") == "mailto:a\\b", "99: a backslash is kept for a non-special scheme");
    Check((string?)U94("new URL('  https://x.test/  ').href") == "https://x.test/", "99: leading and trailing spaces are stripped");
    Check((string?)U94("var u = new URL('https://x.test/?a=1#s'); u.search = ''; u.hash = ''; u.href") == "https://x.test/", "99: clearing search and hash clears the query and fragment");
    Check((string?)U94("var u = new URL('https://x.test/?a=1#s'); u.search = ''; u.hash = ''; u.search + '|' + u.hash") == "|", "99: the cleared getters read back empty");
    Check((string?)U94("new URL('https://x.test/?').search") == "", "99: an empty query reads back empty");
    Check((string?)U94("new URL('https://x.test/?').href") == "https://x.test/?", "99: the href keeps the empty-query mark");
    Check((string?)U94("new URL('https://x.test/#').hash") == "", "99: an empty fragment reads back empty");
    Check((string?)U94("new URL('https://x.test/#').href") == "https://x.test/#", "99: the href keeps the empty-fragment mark");
    Check((bool?)U94("URL.canParse('aaa:b')") == true, "99: canParse accepts an opaque absolute URL");
    Check((bool?)U94("URL.canParse('https://test:test')") == false, "99: canParse rejects a port-less authority");
    Check((bool?)U94("URL.canParse('a', 'https://b/')") == true, "99: canParse resolves against a base");
    Check((bool?)U94("URL.canParse('http://a.test:99999/')") == false, "99: canParse rejects an out-of-range port");
    Check(Probe94("URL.canParse()") == "ERR:TypeError", "99: canParse without a URL throws TypeError");
    Check(Probe94("URL.parse()") == "ERR:TypeError", "99: parse without a URL throws TypeError");
    Check((string?)U94("URL.parse('https://x.test/a').href") == "https://x.test/a", "99: parse returns the URL");
    Check(U94("URL.parse('http://')") is null, "99: parse returns null on failure");
    Check((string?)U94("URL.parse('a', 'https://b/').href") == "https://b/a", "99: parse resolves against a base");
    Check((bool?)U94("URL.parse('https://x.test/a') instanceof URL") == true, "99: a parsed URL is a URL instance");
    Check((string?)U94("var u = new URL('https://x.test/'); u.protocol = '1http:'; u.protocol") == "https:", "99: an invalid protocol setter is ignored");
    Check((string?)U94("var u = new URL('https://x.test/'); u.port = 'abc'; u.port") == "", "99: an invalid port setter is ignored");
    Check((string?)U94("var u = new URL('https://x.test:8443/'); u.port = ''; u.href") == "https://x.test/", "99: clearing the port restores the default");
    Check((string?)U94("var u = new URL('https://x.test/'); u.port = '443'; u.port + '|' + u.href") == "|https://x.test/", "99: setting the default port elides it");
    Check((string?)U94("var u = new URL('https://x.test/'); u.hostname = 'b\u00FCcher.de'; u.hostname") == "xn--bcher-kva.de", "99: the hostname setter punycodes");
    Check((string?)U94("var u = new URL('https://x.test/'); u.host = 'a.test:8443'; u.host") == "a.test:8443", "99: the host setter takes a port");
    Check(Probe94("URL('https://x.test/')") == "ERR:TypeError", "99: calling URL without new throws TypeError");
    Check(Probe94("URLSearchParams('a=1')") == "ERR:TypeError", "99: calling URLSearchParams without new throws TypeError");
    Check((string?)U94("new URL('https://x.test/a b').pathname") == "/a%20b", "99: a space in the path percent-encodes");
    Check((string?)U94("new URL('https://x.test/%41').pathname") == "/%41", "99: an encoded path stays encoded");
    Check((string?)U94("new URL('data:text/plain,hi').pathname") == "text/plain,hi", "99: an opaque path is preserved");
    Check((string?)U94("new URL('data:text/plain,hi').origin") == "null", "99: a data URL has an opaque origin");
    Check((string?)U94("new URL('file:///p').protocol") == "file:", "99: a file URL keeps its scheme");
    Check((string?)U94("new URL('file:///p').origin") == "null", "99: a file URL has an opaque origin");
    Check((double?)U94("URL.length") == 1, "99: the URL constructor takes one required argument");
    Console.WriteLine("Browser URL Tier-2 checks passed");
}
else Console.WriteLine("99: skipped (no Lexbor/JSC)");

// ---- 100. TextEncoder/TextDecoder Tier-2: labels, fatal/streaming
// options and incremental decode. Labels resolve through the same
// WHATWG table the transport decodes through; UTF-8/16 decode with
// exact per-byte error behaviour; every other encoding decodes
// through its index or code page with fatal mapped to TypeError.
// Needs only the script engine (no parser).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var eView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await eView.NavigateAsync(new Uri("https://f.test/"));
    await eView.RunScriptsAsync();
    object? E95(string script) => eView.Evaluate(script);
    string Probe95(string expr) => (string?)E95("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()") ?? "";
    Check((string?)E95("new TextEncoder().encoding") == "utf-8", "100: the TextEncoder default encoding is utf-8");
    Check((string?)E95("new TextDecoder().encoding") == "utf-8", "100: the TextDecoder default encoding is utf-8");
    Check((bool?)E95("new TextDecoder().fatal") == false, "100: fatal defaults to false");
    Check((string?)E95("typeof new TextDecoder().ignoreBOM") == "boolean" && (bool?)E95("new TextDecoder().ignoreBOM") == false, "100: ignoreBOM is a boolean defaulting to false");
    Check((string?)E95("new TextEncoder('utf-16').encoding") == "utf-8", "100: the TextEncoder ignores its label");
    Check((string?)E95(@"var pairs = [['utf8','utf-8'],['unicode-1-1-utf-8','utf-8'],['UTF-8','utf-8'],[' latin1 ','windows-1252'],['ascii','windows-1252'],['us-ascii','windows-1252'],['iso-8859-1','windows-1252'],['windows-1252','windows-1252'],['utf-16','utf-16le'],['unicode','utf-16le'],['utf-16le','utf-16le'],['unicodefffe','utf-16be'],['utf-16be','utf-16be'],['shift_jis','shift_jis'],['SHIFT_JIS','shift_jis'],['ms932','shift_jis'],['windows-31j','shift_jis'],['sjis','shift_jis'],['euc-jp','euc-jp'],['euc-kr','euc-kr'],['windows-949','euc-kr'],['iso-2022-jp','iso-2022-jp'],['gbk','gbk'],['gb2312','gbk'],['gb18030','gb18030'],['big5','big5'],['ibm866','ibm866'],['koi8-r','koi8-r'],['koi8-u','koi8-u'],['macintosh','macintosh'],['mac','macintosh'],['x-mac-roman','macintosh'],['x-mac-cyrillic','x-mac-cyrillic'],['windows-874','windows-874'],['windows-1250','windows-1250'],['windows-1251','windows-1251'],['windows-1253','windows-1253'],['windows-1254','windows-1254'],['windows-1255','windows-1255'],['windows-1256','windows-1256'],['windows-1257','windows-1257'],['windows-1258','windows-1258'],['iso-8859-2','iso-8859-2'],['iso-8859-3','iso-8859-3'],['iso-8859-4','iso-8859-4'],['iso-8859-5','iso-8859-5'],['iso-8859-6','iso-8859-6'],['iso-8859-7','iso-8859-7'],['iso-8859-8','iso-8859-8'],['iso-8859-8-i','iso-8859-8-i'],['iso-8859-10','iso-8859-10'],['iso-8859-13','iso-8859-13'],['iso-8859-14','iso-8859-14'],['iso-8859-15','iso-8859-15'],['iso-8859-16','iso-8859-16'],['x-user-defined','x-user-defined'],['csiso2022kr','replacement'],['hz-gb-2312','replacement'],['iso-2022-cn','replacement']]; var bad = []; for (var i = 0; i < pairs.length; i++) { var got; try { got = new TextDecoder(pairs[i][0]).encoding; } catch (e) { bad.push(pairs[i][0] + '!THROW'); continue; } if (got !== pairs[i][1]) bad.push(pairs[i][0] + '->' + got); } bad.join(';')") == "", "100: every Tier-2 label resolves to its canonical name");
    Check(Probe95("new TextDecoder('invalid-label')") == "ERR:RangeError", "100: an unknown label is a RangeError");
    Check(Probe95("new TextDecoder('')") == "ERR:RangeError", "100: the empty label is a RangeError");
    Check((string?)E95("new TextDecoder('hz-gb-2312').decode(new Uint8Array([65, 66]))") == "\uFFFD", "100: a replacement label decodes to one replacement character");
    Check((string?)E95("new TextDecoder('replacement').decode(new Uint8Array([]))") == "", "100: replacement of empty input is empty");
    Check((string?)E95("new TextDecoder('windows-1252').decode(new Uint8Array([0x80, 0x41]))") == "\u20ACA", "100: windows-1252 maps its high bytes");
    Check((string?)E95("new TextDecoder('latin1').decode(new Uint8Array([0x81]))") == "\u0081", "100: latin1 is windows-1252 (0x81 is a control)");
    Check((string?)E95("new TextDecoder('shift_jis').decode(new Uint8Array([0x82, 0xA0]))") == "\u3042", "100: shift_jis decodes a double-byte character");
    Check((string?)E95("new TextDecoder('euc-jp').decode(new Uint8Array([0xA4, 0xA2]))") == "\u3042", "100: euc-jp decodes a double-byte character");
    Check((string?)E95("new TextDecoder('gbk').decode(new Uint8Array([0xD6, 0xD0]))") == "\u4E2D", "100: gbk decodes a double-byte character");
    Check((string?)E95("new TextDecoder('big5').decode(new Uint8Array([0xA4, 0xA4]))") == "\u4E2D", "100: big5 decodes a double-byte character");
    Check((string?)E95("new TextDecoder('euc-kr').decode(new Uint8Array([0xB0, 0xA1]))") == "\uAC00", "100: euc-kr decodes a double-byte character");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x41, 0x00]))") == "A", "100: utf-16le decodes units");
    Check((string?)E95("new TextDecoder('utf-16be').decode(new Uint8Array([0x00, 0x41]))") == "A", "100: utf-16be decodes units");
    Check((string?)E95("new TextDecoder('x-user-defined').decode(new Uint8Array([0x80, 0x41]))") == "\uF780A", "100: x-user-defined maps high bytes to the private use area");
    Check((string?)E95("new TextDecoder('koi8-u').decode(new Uint8Array([0xAE]))") == "\u045E", "100: koi8-u maps its Ukrainian letters");
    Check((string?)E95("new TextDecoder('macintosh').decode(new Uint8Array([0xBD]))") == "\u03A9", "100: macintosh maps its omega");
    Check((string?)E95("new TextDecoder().decode(new TextEncoder().encode('z\u00A2\u6C34\uD834\uDD1E'))") == "z\u00A2\u6C34\uD834\uDD1E", "100: utf-8 round-trips through encode");
    Check(Probe95("new TextDecoder('utf-8', {fatal: true}).decode(new Uint8Array([0xFF]))") == "ERR:TypeError", "100: fatal invalid utf-8 throws TypeError");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xFF]))") == "\uFFFD", "100: non-fatal invalid utf-8 is a replacement character");
    Check(Probe95("new TextDecoder('iso-8859-3', {fatal: true}).decode(new Uint8Array([0xA5]))") == "ERR:TypeError", "100: fatal unmapped single byte throws");
    Check((string?)E95("new TextDecoder('iso-8859-3').decode(new Uint8Array([0xE0]))") == "\u00E0", "100: a mapped single byte does not throw");
    Check(Probe95("new TextDecoder('utf-16le', {fatal: true}).decode(new Uint8Array([0x00]))") == "ERR:TypeError", "100: a fatal truncated unit throws");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x00, 0xD8]))") == "\uFFFD", "100: a lone surrogate is a replacement character");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x00, 0xD8, 0x00, 0x00]))") == "\uFFFD\0", "100: an unmatched lead consumes only itself");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xEF, 0xBB, 0xBF, 0x41]))") == "A", "100: the utf-8 BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0xFF, 0xFE, 0x41, 0x00]))") == "A", "100: the utf-16le BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-16be').decode(new Uint8Array([0xFE, 0xFF, 0x00, 0x41]))") == "A", "100: the utf-16be BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-8').decode(new Uint8Array([0xFF, 0xFE, 0x41, 0x00]))") == "\uFFFD\uFFFDA\0", "100: a mismatching BOM decodes as data");
    Check((string?)E95("new TextDecoder('utf-8', {ignoreBOM: true}).decode(new Uint8Array([0xEF, 0xBB, 0xBF, 0x41]))") == "\uFEFFA", "100: ignoreBOM keeps the byte-order mark");
    Check((string?)E95("var d = new TextDecoder(); [d.decode(new Uint8Array([0xE2]), {stream: true}), d.decode(new Uint8Array([0x82, 0xAC])), d.decode()].join('|')") == "|\u20AC|", "100: a split sequence streams across chunks");
    Check((string?)E95("var d = new TextDecoder(); var o = []; var b = [0xF0, 0x9D, 0x84, 0x9E]; for (var i = 0; i < 4; i++) o.push(d.decode(new Uint8Array([b[i]]), {stream: true})); o.push(d.decode()); o.join('|')") == "|||\uD834\uDD1E|", "100: single-byte windows stream a four-byte character");
    Check((string?)E95("var d = new TextDecoder('utf-16le'); var o = []; var b = [0x41, 0x00, 0x7A, 0x00]; for (var i = 0; i < 4; i++) o.push(d.decode(new Uint8Array([b[i]]), {stream: true})); o.push(d.decode()); o.join('|')") == "|A||z|", "100: odd splits hold the half unit");
    Check(Probe95("(function(){ var d = new TextDecoder('utf-8', {fatal: true}); d.decode(new Uint8Array([0xC2]), {stream: true}); return d.decode(new Uint8Array([0x41]), {stream: true}); })()") == "ERR:TypeError", "100: a fatal error surfaces mid-stream");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xF0]))") == "\uFFFD", "100: a truncated tail flushes to a replacement character");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xF0, 0x9F, 0x41]))") == "\uFFFDA", "100: an error consumes one byte and continues");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(10); var r = e.encodeInto('A', d); [r.read, r.written, d[0]].join(',')") == "1,1,65", "100: encodeInto writes and reports");
    Check((string?)E95("var e = new TextEncoder(); var r = e.encodeInto('\uD834\uDD1EA', new Uint8Array(3)); [r.read, r.written].join(',')") == "0,0", "100: encodeInto stops before an overflowing character");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4); var r = e.encodeInto('A\uDF06', d); [r.read, r.written, d[0], d[1], d[2], d[3]].join(',')") == "2,4,65,239,191,189", "100: a lone surrogate encodes as a replacement character");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4).fill(0x80); var r = e.encodeInto('\u00A5\u00A5', d); [r.read, r.written, d[0], d[1], d[2], d[3]].join(',')") == "2,4,194,165,194,165", "100: encodeInto writes full multibyte characters");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4).fill(0x80); var r = e.encodeInto('A', d); [r.read, r.written, d[1], d[2], d[3]].join(',')") == "1,1,128,128,128", "100: the destination tail is left unmodified");
    Check(Probe95("new TextEncoder().encodeInto('A', new Uint8ClampedArray(4))") == "ERR:TypeError", "100: encodeInto requires a Uint8Array destination");
    Console.WriteLine("Browser encoding Tier-2 checks passed");
}
else Console.WriteLine("100: skipped (no JSC)");

// ---- 101. Blob/File and object URLs (FileAPI Tier-2): construction
// and slicing (parts sequences, endings, type normalization, the
// File name/lastModified surface) plus URL.createObjectURL /
// revokeObjectURL backed by page-scoped lifetimes tied to
// PageContext disposal. fetch() and XHR resolve blob: URLs against
// the same store. Classic script only.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var url96Fetch = new UrlTestFetcher();
    using var url96View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), url96Fetch), url96Fetch, networkGrant);
    await url96View.NavigateAsync(new Uri("https://url.test/"));
    object? U96(string script) => url96View.Evaluate(script);
    string Probe96(string expr) => (string?)U96("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()") ?? "";
    async Task<string> Pumped96(string setup)
    {
        url96View.Evaluate("window.__w96 = 'pending';" + setup);
        for (int i = 0; i < 100 && ((string?)url96View.Evaluate("window.__w96")) == "pending"; i++) { url96View.PumpScriptTasks(); await Task.Delay(15); }
        return (string?)url96View.Evaluate("window.__w96") ?? "";
    }
    Check((bool?)U96("new Blob() instanceof Blob") == true, "101: a Blob is a Blob instance");
    Check((double?)U96("new Blob().size") == 0 && (string?)U96("new Blob().type") == "", "101: an empty Blob has size 0 and an empty type");
    Check((string?)U96("Object.prototype.toString.call(new Blob())") == "[object Blob]", "101: a Blob carries its class string");
    Check((double?)U96("Blob.length") == 0, "101: the Blob constructor takes no required arguments");
    Check(Probe96("Blob()") == "ERR:TypeError", "101: calling Blob without new throws TypeError");
    Check(Probe96("new Blob('FAIL')") == "ERR:TypeError", "101: string parts throw TypeError");
    Check(Probe96("new Blob(7)") == "ERR:TypeError", "101: number parts throw TypeError");
    Check(Probe96("new Blob(null)") == "ERR:TypeError", "101: null parts throw TypeError");
    Check(Probe96("new Blob({})") == "ERR:TypeError", "101: parts without an iterator throw TypeError");
    Check((double?)U96("new Blob(['a', 'b']).size") == 2, "101: string parts encode as UTF-8");
    Check((double?)U96("new Blob([null, undefined, true, 0]).size") == 18, "101: parts stringify like ordinary values");
    Check((double?)U96("new Blob([new Uint8Array([65, 66])]).size") == 2, "101: a typed array part contributes raw bytes");
    Check((double?)U96("new Blob({[Symbol.iterator]: function*(){ yield 'ab'; yield 'cde'; }}).size") == 5, "101: a custom iterable is a parts sequence");
    Check((string?)U96("new Blob([], {type: 'TeXt/PlAiN'}).type") == "text/plain", "101: the type lowercases ASCII");
    Check((string?)U96("new Blob([], {type: 't\u00EBxt'}).type") == "", "101: a non-ASCII type is dropped");
    Check((string?)U96("new Blob([], {type: 'a\x7Fb'}).type") == "", "101: a non-printable type is dropped");
    Check((double?)U96("new Blob(['a\\nb'], {endings: 'native'}).size") == 4, "101: native endings rewrite newlines");
    Check((double?)U96("new Blob(['a\\nb']).size") == 3, "101: transparent endings keep newlines");
    Check(Probe96("new Blob([], {endings: 'x'})") == "ERR:TypeError", "101: an invalid endings value throws TypeError");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([], { get endings() { throw te; } }); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing endings getter propagates exactly");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([], { get type() { throw te; } }); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing type getter propagates exactly");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([{ toString: function() { throw te; } }]); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing part conversion propagates exactly");
    Check((bool?)U96("var __b96 = ''; for (var i = 0; i < 2000; i++) __b96 += 'A'; var __s96 = new Blob([__b96]); __s96.slice(-1, __s96.size).size === 1 && __s96.slice(__s96.size + 1, __s96.size).size === 0 && __s96.slice(__s96.size - 2, -1).size === 1 && __s96.slice(__s96.size - 2, __s96.size + 999).size === 2") == true, "101: slice clamps negative and overflowing bounds");
    Check((string?)U96("new Blob().slice(0, 0, 'TeXt/X').type") == "text/x", "101: slice normalizes its content type");
    Check((string?)U96("new Blob().slice(0, 0, null).type") == "null", "101: a null slice type stringifies");
    Check((string?)U96("new Blob().slice(0, 0, undefined).type") == "", "101: slice without a type is untyped");
    Check((bool?)U96("var __sl = new Blob(['abcd']).slice(1, 3); __sl instanceof Blob && !(__sl instanceof File)") == true, "101: a slice is a Blob, not a File");
    Check(await Pumped96("new Blob(['squiggle']).slice(1, -2).text().then(t => { window.__w96 = t; });") == "quigg", "101: slice keeps the selected bytes");
    Check((bool?)U96("var __f = new File(['bits'], 'world.txt'); __f instanceof File && __f instanceof Blob && __f.name === 'world.txt' && __f.size === 4 && __f.type === ''") == true, "101: a File is a Blob with a name and size");
    Check((string?)U96("Object.prototype.toString.call(new File([], 'n'))") == "[object File]", "101: a File carries its class string");
    Check((double?)U96("File.length") == 2, "101: the File constructor takes two required arguments");
    Check(Probe96("File(['x'], 'n')") == "ERR:TypeError", "101: calling File without new throws TypeError");
    Check(Probe96("new File()") == "ERR:TypeError", "101: File bits are required");
    Check(Probe96("new File([])") == "ERR:TypeError", "101: the File name is required");
    Check((string?)U96("new File(['a'], null).name") == "null", "101: a null File name stringifies");
    Check((bool?)U96("var __b = Date.now(), __fl = new File([], 'n'), __a = Date.now(); __fl.lastModified >= __b - 5000 && __fl.lastModified <= __a + 5000") == true, "101: lastModified defaults to the construction time");
    Check((double?)U96("new File([], 'n', {lastModified: 42}).lastModified") == 42, "101: lastModified takes the option");
    Check((string?)U96("new File(['a'], 'n', {type: 'X/Y'}).type") == "x/y", "101: the File type normalizes");
    Check((double?)U96("new File(['a\\nb'], 'n', {endings: 'native'}).size") == 4, "101: File honors the endings option");
    Check((double?)U96("new File([new ArrayBuffer(8)], 'n').size") == 8, "101: an ArrayBuffer part contributes raw bytes");
    Check((double?)U96("new File([12], 'n').size") == 2, "101: a number part stringifies");
    Check((double?)U96("new File([[1, 2, 3]], 'n').size") == 5, "101: an array part stringifies with commas");
    Check((double?)U96("new File([{}], 'n').size") == 15, "101: an object part stringifies to its class string");
    Check((string?)U96("var __bb = new Blob(['test blob contents'], {type: 'image/png'}); var __bu = URL.createObjectURL(__bb); [typeof __bu, __bu.startsWith('blob:'), new URL(__bu).protocol, new URL(__bu).origin === location.origin, /\\/[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(new URL(__bu).pathname), new URL(new URL(__bu).pathname).origin === location.origin].join('|')") == "string|true|blob:|true|true|true", "101: a blob URL carries the page origin and a UUID path");
    Check((bool?)U96("var __one = new Blob(['x']); URL.createObjectURL(__one) !== URL.createObjectURL(__one)") == true, "101: blob URLs are unique");
    Check((bool?)U96("new URL(URL.createObjectURL(new File(['x'], 'n'))).origin === location.origin") == true, "101: a File blob URL carries the page origin");
    Check(Probe96("URL.createObjectURL('x')") == "ERR:TypeError", "101: createObjectURL requires a Blob");
    Check(Probe96("URL.createObjectURL()") == "ERR:TypeError", "101: createObjectURL without an argument throws TypeError");
    Check(Probe96("URL.revokeObjectURL('blob:unknown')") == "undefined", "101: revoking an unknown URL is a no-op");
    Check(await Pumped96("var __bb2 = new Blob(['test blob contents']); fetch(URL.createObjectURL(__bb2)).then(r => r.text().then(t => { window.__w96 = r.status + '|' + t; })).catch(e => { window.__w96 = 'error:' + e.name; });") == "200|test blob contents", "101: fetch resolves a blob URL to its bytes");
    Check(await Pumped96("var __bb3 = new Blob(['x'], {type: 'image/png'}); fetch(URL.createObjectURL(__bb3)).then(r => { window.__w96 = String(r.headers.get('Content-Type')); });") == "image/png", "101: the blob type rides as the Content-Type");
    Check(await Pumped96("var __bb4 = new Blob(['gone']); var __bu4 = URL.createObjectURL(__bb4); URL.revokeObjectURL(__bu4); fetch(__bu4).then(r => r.text().then(t => { window.__w96 = t; })).catch(e => { window.__w96 = 'error:' + e.name; });") == "error:TypeError", "101: a revoked blob URL fails to fetch");
    Check(await Pumped96("var __x = new XMLHttpRequest(); __x.open('GET', URL.createObjectURL(new Blob(['xhr-blob']))); __x.addEventListener('load', () => { window.__w96 = __x.status + ':' + __x.responseText; }); __x.addEventListener('error', () => { window.__w96 = 'error'; }); __x.send();") == "200:xhr-blob", "101: XHR resolves a blob URL to its bytes");
    url96View.Evaluate("window.__gone = URL.createObjectURL(new Blob(['old']));");
    var goneUrl = (string?)url96View.Evaluate("window.__gone") ?? "";
    await url96View.NavigateAsync(new Uri("https://url.test/other"));
    Check(await Pumped96($"fetch('{goneUrl}').then(r => r.text().then(t => {{ window.__w96 = t; }})).catch(e => {{ window.__w96 = 'error:' + e.name; }});") == "error:TypeError", "101: a torn-down page's blob URL stops resolving");
    Console.WriteLine("Browser Blob/File checks passed");
}
else Console.WriteLine("101: skipped (no Lexbor/JSC)");
// ---- 116. CSS animations and transitions (Tier-3 rendering slice).
// The WPT css-animations / css-transitions suites are the behavior
// spec, not runnable gates (no testharness here); each behavior below
// is pinned by a local deterministic check instead — a ManualClock
// drives every clock, so no check waits on real time.
{
    // Keyframes parsing: from/to/percent, multi-selector merging,
    // tolerant declarations, empty rules.
    var kf = KeyframesParser.Parse("@keyframes s { from { opacity: 0; } 50% { opacity: 0.5; } to { opacity: 1; } }");
    Check(kf.Count == 1 && kf[0].Name == "s" && kf[0].Stops.Count == 3
        && kf[0].Stops[0].Offset == 0 && kf[0].Stops[1].Offset == 0.5 && kf[0].Stops[2].Offset == 1
        && kf[0].Stops[0].Declarations["opacity"] == "0" && kf[0].Stops[1].Declarations["opacity"] == "0.5" && kf[0].Stops[2].Declarations["opacity"] == "1",
        "116: @keyframes parses from/to/percent stops in order");
    var merge = KeyframesParser.Parse("@keyframes m { 0%, 100% { left: 0px; } 100% { left: 10px; } }");
    Check(merge.Count == 1 && merge[0].Stops.Count == 2 && merge[0].Stops[1].Declarations["left"] == "10px",
        "116: multi-selector stops merge with later declarations winning");
    var empty = KeyframesParser.Parse("@keyframes empty { }");
    Check(empty.Count == 1 && empty[0].Name == "empty" && empty[0].Stops.Count == 0,
        "116: an empty @keyframes rule still names a rule");
    var tolerant = KeyframesParser.Parse("@keyframes t { foo { opacity: 0; } from { opacity: 0; bad } to { opacity: 1; } }");
    Check(tolerant.Count == 1 && tolerant[0].Stops.Count == 2 && tolerant[0].Stops[0].Declarations["opacity"] == "0",
        "116: unknown keyframe selectors and bad declarations are dropped tolerantly");
    var prefixed = KeyframesParser.Parse("@-webkit-keyframes v { to { opacity: 1; } }");
    Check(prefixed.Count == 1 && prefixed[0].Name == "v", "116: vendor-prefixed @keyframes carries under its unprefixed name");

    // Shorthand parsing: the animation and transition shorthands.
    var single = AnimationSpecParser.Parse(new Dictionary<string, string> { ["animation"] = "sample 5s" });
    Check(single.Count == 1 && single[0].Name == "sample" && single[0].Duration == TimeSpan.FromSeconds(5) && single[0].Delay == TimeSpan.Zero,
        "116: 'animation: sample 5s' names the animation with a 5 s duration");
    var orderFree = AnimationSpecParser.Parse(new Dictionary<string, string> { ["animation"] = "1s 2s width" });
    Check(orderFree.Count == 1 && orderFree[0].Name == "width" && orderFree[0].Duration == TimeSpan.FromSeconds(1) && orderFree[0].Delay == TimeSpan.FromSeconds(2),
        "116: the first time sets duration, the second delay, the identifier the name");
    var full = AnimationSpecParser.Parse(new Dictionary<string, string> { ["animation"] = "slide 2s ease-in 1s infinite alternate both paused" });
    Check(full.Count == 1 && full[0].Name == "slide" && full[0].Duration == TimeSpan.FromSeconds(2) && full[0].Delay == TimeSpan.FromSeconds(1)
        && double.IsPositiveInfinity(full[0].Iterations) && full[0].Direction == AnimationDirection.Alternate
        && full[0].Fill == AnimationFillMode.Both && full[0].Paused,
        "116: the full animation shorthand resolves every longhand");
    var longhandWins = AnimationSpecParser.Parse(new Dictionary<string, string>
    {
        ["animation"] = "foo 1s",
        ["animation-duration"] = "5s",
    });
    Check(longhandWins.Count == 1 && longhandWins[0].Name == "foo" && longhandWins[0].Duration == TimeSpan.FromSeconds(5),
        "116: an explicit longhand wins over the shorthand");
    var cycling = AnimationSpecParser.Parse(new Dictionary<string, string>
    {
        ["animation-name"] = "a, b",
        ["animation-duration"] = "3s",
    });
    Check(cycling.Count == 2 && cycling[1].Name == "b" && cycling[1].Duration == TimeSpan.FromSeconds(3),
        "116: shorter longhand lists cycle across the animation list");
    var tr = TransitionSpecParser.Parse(new Dictionary<string, string> { ["transition"] = "width .1s ease-in .2s" });
    Check(tr.Count == 1 && tr[0].Property == "width" && tr[0].Duration == TimeSpan.FromMilliseconds(100)
        && tr[0].Delay == TimeSpan.FromMilliseconds(200),
        "116: 'transition: width .1s ease-in .2s' parses property, duration, timing and delay");
    var trAll = TransitionSpecParser.Parse(new Dictionary<string, string> { ["transition"] = "1s 2s" });
    Check(trAll.Count == 1 && trAll[0].Property == "all" && trAll[0].Duration == TimeSpan.FromSeconds(1) && trAll[0].Delay == TimeSpan.FromSeconds(2),
        "116: a bare two-time transition defaults to all with duration then delay");

    // Timing math: delay/fill, direction, zero-duration, easing.
    var fillBoth = new AnimationSpec("s", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5), 1,
        AnimationDirection.Normal, AnimationFillMode.Both, TimingFunction.Identity, false);
    Check(AnimationClock.Sample(fillBoth, TimeSpan.FromSeconds(2)) is { Phase: AnimationPhase.Before, Progress: 0 },
        "116: before the delay with backwards fill the animation holds its start");
    Check(AnimationClock.Sample(fillBoth, TimeSpan.FromSeconds(5)) is { Phase: AnimationPhase.Active, Progress: 0 },
        "116: at the delay point the animation starts");
    Check(AnimationClock.Sample(fillBoth, TimeSpan.FromSeconds(15)) is { Phase: AnimationPhase.After, Progress: 1 },
        "116: at the end with forwards fill the animation holds its end");
    var fillNone = fillBoth with { Fill = AnimationFillMode.None };
    Check(AnimationClock.Sample(fillNone, TimeSpan.FromSeconds(2)).Phase == AnimationPhase.None
        && AnimationClock.Sample(fillNone, TimeSpan.FromSeconds(15)).Phase == AnimationPhase.None,
        "116: fill none has no effect outside the active phase");
    var alternate = new AnimationSpec("s", TimeSpan.FromSeconds(10), TimeSpan.Zero, 2,
        AnimationDirection.Alternate, AnimationFillMode.None, TimingFunction.Identity, false);
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(5)) is { Phase: AnimationPhase.Active, Progress: 0.5 },
        "116: the first alternate iteration runs forwards");
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(15)) is { Phase: AnimationPhase.Active, Progress: 0.5 },
        "116: the second alternate iteration runs backwards");
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(20)).Phase == AnimationPhase.None,
        "116: after the last iteration a non-filling animation has no effect");
    var zeroDur = new AnimationSpec("s", TimeSpan.Zero, TimeSpan.Zero, 1,
        AnimationDirection.Normal, AnimationFillMode.Forwards, TimingFunction.Identity, false);
    Check(AnimationClock.Sample(zeroDur, TimeSpan.Zero) is { Phase: AnimationPhase.After, Progress: 1 },
        "116: a zero-duration forwards animation applies its end value immediately");
    var easeIn = TimingFunction.Parse("ease-in");
    var eased = easeIn.Evaluate(0.5);
    Check(easeIn.Evaluate(0) == 0 && easeIn.Evaluate(1) == 1 && eased > 0.30 && eased < 0.33,
        "116: cubic-bezier ease-in eases the midpoint to ~0.315 (saw " + eased + ")");
    var steps = TimingFunction.Parse("steps(2, end)");
    Check(steps.Evaluate(0.24) == 0 && steps.Evaluate(0.5) == 0.5 && steps.Evaluate(1) == 1,
        "116: steps(2, end) holds each step to its end");
    var stepStart = TimingFunction.Parse("step-start");
    Check(stepStart.Evaluate(0) == 1 && stepStart.Evaluate(0.5) == 1 && stepStart.Evaluate(1) == 1,
        "116: step-start jumps to the end immediately");

    // Interpolation: lengths, colors, numbers, transforms, discrete.
    Check(ValueInterpolator.Interpolate("width", "0px", "100px", 0.25) == "25px",
        "116: lengths interpolate in specified units");
    Check(ValueInterpolator.Interpolate("width", "0%", "50%", 0.5) == "25%",
        "116: percentages interpolate in percentage space");
    Check(ValueInterpolator.Interpolate("width", "0px", "100%", 0.25) == "0px"
        && ValueInterpolator.Interpolate("width", "0px", "100%", 0.75) == "100%",
        "116: mixed length units fall back to a discrete flip");
    Check(ValueInterpolator.Interpolate("background-color", "black", "white", 0.5) == "rgba(128, 128, 128, 1)",
        "116: colors interpolate in sRGB");
    Check(ValueInterpolator.Interpolate("opacity", "0", "1", 0.3) == "0.3",
        "116: numbers interpolate");
    Check(ValueInterpolator.Interpolate("transform", "translateX(0px)", "translateX(100px)", 0.5) == "translatex(50px)",
        "116: matching transform lists interpolate per function");
    Check(ValueInterpolator.Interpolate("transform", "translateX(0px)", "scale(2)", 0.25) == "translateX(0px)"
        && ValueInterpolator.Interpolate("transform", "translateX(0px)", "scale(2)", 0.75) == "scale(2)",
        "116: mismatched transform lists flip discretely at mid-progress");
    Check(ValueInterpolator.Interpolate("width", "auto", "100px", 0.25) == "auto",
        "116: unresolvable lengths stay discrete");
    Console.WriteLine("Browser animation timing-model checks passed");
}

{
    // CSS animations end to end through the real pipeline (fake
    // parser, no script engine): @keyframes collection, cascade,
    // overlay, and layout invalidation off the injected clock.
    var animClock = new ManualClock();
    using var animView = new BrowserPageView(new BrowserSession(new FakeParser()));
    animView.SetAnimationClock(animClock);
    await animView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear; width: 50px; }\nbox:b:hi"));
    animView.Relayout(400, 300);
    var bNode = animView.Document!.GetElementById("b")!;
    string W(string property) => animView.GetAnimatedProperty(bNode.Id, property) ?? "<missing>";
    Check(W("width") == "100px", "116: the animation overrides the base width with its start value (saw " + W("width") + ")");
    Check(animView.GetPageAnimations(bNode.Id, false).Count == 1, "116: the running animation is listed");
    animClock.Advance(TimeSpan.FromSeconds(5));
    animView.Relayout(400, 300);
    Check(W("width") == "150px", "116: halfway through, the animated width interpolates (saw " + W("width") + ")");
    var mid = animView.GetPageAnimations(bNode.Id, false)[0];
    Check(mid.PlayState == "running" && mid.Kind == "CSSAnimation" && mid.Name == "grow"
        && mid.CurrentTimeMs >= 5000 && mid.StartTimeMs <= mid.CurrentTimeMs,
        "116: the snapshot carries kind, name, play state and clock times");
    animClock.Advance(TimeSpan.FromSeconds(5));
    animView.Relayout(400, 300);
    Check(W("width") == "50px" && animView.GetPageAnimations(bNode.Id, false).Count == 0,
        "116: at the exact end a non-filling animation is in its after phase: base value, unlisted (saw " + W("width") + ")");
    animClock.Advance(TimeSpan.FromMilliseconds(1));
    animView.Relayout(400, 300);
    Check(W("width") == "50px" && animView.GetPageAnimations(bNode.Id, false).Count == 0,
        "116: a finished non-filling animation releases the base value and unlists (saw " + W("width") + ")");

    // fill forwards: the end value persists and stays listed.
    using var fillView = new BrowserPageView(new BrowserSession(new FakeParser()));
    fillView.SetAnimationClock(animClock);
    await fillView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear forwards; width: 50px; }\nbox:b:hi"));
    fillView.Relayout(400, 300);
    var fNode = fillView.Document!.GetElementById("b")!;
    string F(string property) => fillView.GetAnimatedProperty(fNode.Id, property) ?? "<missing>";
    animClock.Advance(TimeSpan.FromSeconds(30));
    fillView.Relayout(400, 300);
    Check(F("width") == "200px", "116: fill forwards holds the end value after the finish (saw " + F("width") + ")");
    var filled = fillView.GetPageAnimations(fNode.Id, false);
    Check(filled.Count == 1 && filled[0].PlayState == "finished", "116: a forwards-filling finished animation stays listed as finished");

    // delay with backwards fill: the start value shows during the delay.
    using var delayView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var delayClock = new ManualClock();
    delayView.SetAnimationClock(delayClock);
    await delayView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear 5s backwards; width: 50px; }\nbox:b:hi"));
    delayView.Relayout(400, 300);
    var dNode = delayView.Document!.GetElementById("b")!;
    string D(string property) => delayView.GetAnimatedProperty(dNode.Id, property) ?? "<missing>";
    Check(D("width") == "100px" && delayView.GetPageAnimations(dNode.Id, false).Count == 1,
        "116: backwards fill applies the start value during the delay (saw " + D("width") + ")");
    delayClock.Advance(TimeSpan.FromSeconds(10));
    delayView.Relayout(400, 300);
    Check(D("width") == "150px", "116: five seconds into the active phase the delay-shifted animation interpolates");

    // direction alternate, iterations, and play-state.
    using var altView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var altClock = new ManualClock();
    altView.SetAnimationClock(altClock);
    await altView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear infinite alternate; width: 50px; }\nbox:b:hi"));
    altView.Relayout(400, 300);
    var aNode = altView.Document!.GetElementById("b")!;
    string A(string property) => altView.GetAnimatedProperty(aNode.Id, property) ?? "<missing>";
    altClock.Advance(TimeSpan.FromSeconds(7.5));
    altView.Relayout(400, 300);
    Check(A("width") == "175px", "116: the first alternate iteration runs forwards (saw " + A("width") + ")");
    altClock.Advance(TimeSpan.FromSeconds(10));
    altView.Relayout(400, 300);
    Check(A("width") == "125px", "116: the second alternate iteration runs backwards (saw " + A("width") + ")");
    altClock.Advance(TimeSpan.FromSeconds(100));
    altView.Relayout(400, 300);
    Check(altView.GetPageAnimations(aNode.Id, false).Count == 1, "116: an infinite animation never finishes");

    // play-state paused freezes the animation on the style clock.
    using var pausedView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var pausedClock = new ManualClock();
    pausedView.SetAnimationClock(pausedClock);
    await pausedView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear; animation-play-state: paused; width: 50px; }\nbox:b:hi"));
    pausedView.Relayout(400, 300);
    var pNode = pausedView.Document!.GetElementById("b")!;
    string P(string property) => pausedView.GetAnimatedProperty(pNode.Id, property) ?? "<missing>";
    pausedClock.Advance(TimeSpan.FromSeconds(9));
    pausedView.Relayout(400, 300);
    Check(P("width") == "100px" && pausedView.GetPageAnimations(pNode.Id, false)[0].PlayState == "paused",
        "116: animation-play-state paused freezes the start value (saw " + P("width") + ")");

    // Script-level control through the view seam: pause/play/cancel/seek.
    using var ctlView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var ctlClock = new ManualClock();
    ctlView.SetAnimationClock(ctlClock);
    await ctlView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear; width: 50px; }\nbox:b:hi"));
    ctlView.Relayout(400, 300);
    var cNode = ctlView.Document!.GetElementById("b")!;
    var ctlId = ctlView.GetPageAnimations(cNode.Id, false)[0].Id;
    Check(ctlView.PausePageAnimation(ctlId), "116: pausing a running animation succeeds");
    ctlClock.Advance(TimeSpan.FromSeconds(4));
    Check(ctlView.GetPageAnimations(cNode.Id, false)[0] is { PlayState: "paused", CurrentTimeMs: 0 },
        "116: a script-paused animation freezes its current time");
    Check(ctlView.PlayPageAnimation(ctlId), "116: resuming a paused animation succeeds");
    ctlClock.Advance(TimeSpan.FromSeconds(4));
    ctlView.Relayout(400, 300);
    Check((ctlView.GetAnimatedProperty(cNode.Id, "width") ?? "") == "140px",
        "116: a resumed animation continues from its frozen time (saw " + ctlView.GetAnimatedProperty(cNode.Id, "width") + ")");
    Check(ctlView.SeekPageAnimation(ctlId, 9000), "116: seeking sets the current time");
    ctlView.Relayout(400, 300);
    Check((ctlView.GetAnimatedProperty(cNode.Id, "width") ?? "") == "190px",
        "116: the seeked time samples immediately (saw " + ctlView.GetAnimatedProperty(cNode.Id, "width") + ")");
    Check(ctlView.CancelPageAnimation(ctlId) && ctlView.GetPageAnimations(cNode.Id, false).Count == 0,
        "116: cancelling drops the animation");
    ctlClock.Advance(TimeSpan.FromSeconds(1));
    ctlView.Relayout(400, 300);
    Check(ctlView.GetPageAnimations(cNode.Id, false).Count == 0,
        "116: a script-cancelled animation stays gone across style passes");
    Check(ctlView.PlayPageAnimation(ctlId) && ctlView.GetPageAnimations(cNode.Id, false).Count == 1,
        "116: play() restarts a cancelled animation");

    // Missing and none names create no animations; a zero-duration
    // forwards animation applies its end value at once.
    using var missView = new BrowserPageView(new BrowserSession(new FakeParser()));
    missView.SetAnimationClock(new ManualClock());
    await missView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { animation: nope 10s; width: 50px; }\nbox:b:hi"));
    missView.Relayout(400, 300);
    var mNode = missView.Document!.GetElementById("b")!;
    Check(missView.GetPageAnimations(mNode.Id, false).Count == 0
        && (missView.GetAnimatedProperty(mNode.Id, "width") ?? "") == "50px",
        "116: an animation naming missing @keyframes has no effect");
    using var noneView = new BrowserPageView(new BrowserSession(new FakeParser()));
    noneView.SetAnimationClock(new ManualClock());
    await noneView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: none 10s; width: 50px; }\nbox:b:hi"));
    noneView.Relayout(400, 300);
    var nNode = noneView.Document!.GetElementById("b")!;
    Check(noneView.GetPageAnimations(nNode.Id, false).Count == 0, "116: animation-name none creates no animations");
    using var zeroView = new BrowserPageView(new BrowserSession(new FakeParser()));
    zeroView.SetAnimationClock(new ManualClock());
    await zeroView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 0s linear forwards; width: 50px; }\nbox:b:hi"));
    zeroView.Relayout(400, 300);
    var zNode = zeroView.Document!.GetElementById("b")!;
    Check((zeroView.GetAnimatedProperty(zNode.Id, "width") ?? "") == "200px",
        "116: a zero-duration forwards animation applies its end value at once");
    Console.WriteLine("Browser CSS animation checks passed");
}

{
    // CSS transitions: trigger on computed-style change,
    // delay/duration/timing, reversing, cancellation.
    var trClock = new ManualClock();
    using var trView = new BrowserPageView(new BrowserSession(new FakeParser()));
    trView.SetAnimationClock(trClock);
    await trView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { width: 100px; transition: width 10s linear; }\nbox:b:hi"));
    trView.Relayout(400, 300);
    var tNode = trView.Document!.GetElementById("b")!;
    string T(string property) => trView.GetAnimatedProperty(tNode.Id, property) ?? "<missing>";
    Check(T("width") == "100px" && trView.GetPageAnimations(tNode.Id, false).Count == 0,
        "116: before any change there is no transition (saw " + T("width") + ")");
    trView.Document.SetAttribute(tNode, "style", "width: 200px");
    trView.Relayout(400, 300);
    Check(T("width") == "100px", "116: a transition starts from the old value (saw " + T("width") + ")");
    var started = trView.GetPageAnimations(tNode.Id, false);
    Check(started.Count == 1 && started[0].Kind == "CSSTransition" && started[0].Name == "width" && started[0].PlayState == "running",
        "116: the transition lists as a running CSSTransition on width");
    trClock.Advance(TimeSpan.FromSeconds(5));
    trView.Relayout(400, 300);
    Check(T("width") == "150px", "116: halfway through, the transition interpolates (saw " + T("width") + ")");

    // Exact reversal mid-flight (back to the running transition's
    // start): the new transition keeps the specified timing but runs
    // only the remaining fraction (10 s * |100-150| / |100-200| = 5 s).
    trView.Document.SetAttribute(tNode, "style", "width: 100px");
    trView.Relayout(400, 300);
    var retargeted = trView.GetPageAnimations(tNode.Id, false);
    Check(retargeted.Count == 1 && retargeted[0].Id != started[0].Id,
        "116: retargeting replaces the transition with a new animation");
    trClock.Advance(TimeSpan.FromSeconds(2.5));
    trView.Relayout(400, 300);
    Check(T("width") == "125px", "116: the reversed transition runs from the mid value on the shortened duration (saw " + T("width") + ")");
    trClock.Advance(TimeSpan.FromSeconds(2.5));
    trView.Relayout(400, 300);
    Check(T("width") == "100px" && trView.GetPageAnimations(tNode.Id, false).Count == 0,
        "116: the reversed transition lands on its start and drops (saw " + T("width") + ")");

    // A non-swap retarget restarts at the full specified duration.
    using var rtView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var rtClock = new ManualClock();
    rtView.SetAnimationClock(rtClock);
    await rtView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { width: 100px; transition: width 10s linear; }\nbox:b:hi"));
    rtView.Relayout(400, 300);
    var rtNode = rtView.Document!.GetElementById("b")!;
    string RT(string property) => rtView.GetAnimatedProperty(rtNode.Id, property) ?? "<missing>";
    rtView.Document.SetAttribute(rtNode, "style", "width: 200px");
    rtView.Relayout(400, 300);
    rtClock.Advance(TimeSpan.FromSeconds(5));
    rtView.Relayout(400, 300);
    rtView.Document.SetAttribute(rtNode, "style", "width: 300px");
    rtView.Relayout(400, 300);
    rtClock.Advance(TimeSpan.FromSeconds(3.75));
    rtView.Relayout(400, 300);
    Check(RT("width") == "206.25px",
        "116: a non-swap retarget restarts at the full duration from the mid value (saw " + RT("width") + ")");

    // Transition delay: the old value holds through the delay.
    using var trdView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var trdClock = new ManualClock();
    trdView.SetAnimationClock(trdClock);
    await trdView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { width: 100px; transition: width 10s linear 5s; }\nbox:b:hi"));
    trdView.Relayout(400, 300);
    var tdNode = trdView.Document!.GetElementById("b")!;
    string TD(string property) => trdView.GetAnimatedProperty(tdNode.Id, property) ?? "<missing>";
    trdView.Document.SetAttribute(tdNode, "style", "width: 200px");
    trdView.Relayout(400, 300);
    trdClock.Advance(TimeSpan.FromSeconds(4));
    trdView.Relayout(400, 300);
    Check(TD("width") == "100px", "116: during the transition delay the old value holds (saw " + TD("width") + ")");
    trdClock.Advance(TimeSpan.FromSeconds(11));
    trdView.Relayout(400, 300);
    Check(TD("width") == "200px" && trdView.GetPageAnimations(tdNode.Id, false).Count == 0,
        "116: delay plus duration lands on the target (saw " + TD("width") + ")");

    // transition-property all covers colors; zero-duration jumps;
    // non-animatable properties and removed transitions cancel.
    using var allView = new BrowserPageView(new BrowserSession(new FakeParser()));
    var allClock = new ManualClock();
    allView.SetAnimationClock(allClock);
    await allView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { background-color: black; width: 100px; }\nbox:b:hi"));
    allView.Relayout(400, 300);
    var alNode = allView.Document!.GetElementById("b")!;
    string AL(string property) => allView.GetAnimatedProperty(alNode.Id, property) ?? "<missing>";
    allView.Document.SetAttribute(alNode, "style", "background-color: white; width: 200px; transition: all 10s linear");
    allView.Relayout(400, 300);
    allClock.Advance(TimeSpan.FromSeconds(5));
    allView.Relayout(400, 300);
    Check(AL("background-color") == "rgba(128, 128, 128, 1)" && AL("width") == "150px",
        "116: transition-property all animates colors and lengths (saw " + AL("background-color") + " / " + AL("width") + ")");
    var both = allView.GetPageAnimations(alNode.Id, false);
    Check(both.Count == 2 && both[0].Kind == "CSSTransition",
        "116: one transition runs per changed property (saw " + both.Count + ")");
    allView.Document.SetAttribute(alNode, "style", "background-color: white; width: 200px");
    allView.Relayout(400, 300);
    Check(allView.GetPageAnimations(alNode.Id, false).Count == 0 && AL("width") == "200px",
        "116: removing the transition list cancels the running transitions");
    using var zeroTView = new BrowserPageView(new BrowserSession(new FakeParser()));
    zeroTView.SetAnimationClock(new ManualClock());
    await zeroTView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { width: 100px; transition: width 0s; }\nbox:b:hi"));
    zeroTView.Relayout(400, 300);
    var ztNode = zeroTView.Document!.GetElementById("b")!;
    zeroTView.Document.SetAttribute(ztNode, "style", "width: 200px");
    zeroTView.Relayout(400, 300);
    Check(zeroTView.GetPageAnimations(ztNode.Id, false).Count == 0
        && (zeroTView.GetAnimatedProperty(ztNode.Id, "width") ?? "") == "200px",
        "116: a zero-duration transition jumps to the target with no entry");
    using var dispView = new BrowserPageView(new BrowserSession(new FakeParser()));
    dispView.SetAnimationClock(new ManualClock());
    await dispView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "css:#b { display: block; transition: display 10s linear; }\nbox:b:hi"));
    dispView.Relayout(400, 300);
    var dpNode = dispView.Document!.GetElementById("b")!;
    dispView.Document.SetAttribute(dpNode, "style", "display: none");
    dispView.Relayout(400, 300);
    Check(dispView.GetPageAnimations(dpNode.Id, false).Count == 0,
        "116: a non-animatable property change creates no transition");
    Console.WriteLine("Browser CSS transition checks passed");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable)
{
    // The same clock through real HTML: @keyframes in a head style
    // element and an inline animation drive the overlay.
    using var lexView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var lexClock = new ManualClock();
    lexView.SetAnimationClock(lexClock);
    await lexView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear; width: 50px; }</style></head><body><div id=\"b\">hi</div></body></html>"));
    lexView.Relayout(400, 300);
    var lbNode = lexView.Document!.GetElementById("b")!;
    lexClock.Advance(TimeSpan.FromSeconds(5));
    lexView.Relayout(400, 300);
    Check((lexView.GetAnimatedProperty(lbNode.Id, "width") ?? "") == "150px",
        "116: the animation overlay applies through the real parser (saw " + lexView.GetAnimatedProperty(lbNode.Id, "width") + ")");
    Check(lexView.GetPageAnimations(lbNode.Id, false).Count == 1, "116: the real-parser animation is listed");
    lexView.Dispose();
}
else Console.WriteLine("116: skipped (no Lexbor - real-parser animation checks not run)");

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // The script surface: getComputedStyle, getAnimations, play
    // state, currentTime, pause/play/cancel/seek — all deterministic
    // off the injected view clock.
    using var jsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var jsClock = new ManualClock();
    jsView.SetAnimationClock(jsClock);
    await jsView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>@keyframes grow { from { width: 100px; } to { width: 200px; } } #b { animation: grow 10s linear; width: 50px; transition: opacity 10s linear; opacity: 0; }</style></head><body><div id=\"b\">hi</div></body></html>"));
    await jsView.RunScriptsAsync();
    jsView.Relayout(400, 300);
    string JEv(string script) => jsView.Evaluate(script) as string ?? "";
    double JNum(string script) => (double?)jsView.Evaluate(script) ?? double.NaN;
    Check(JEv("getComputedStyle(document.getElementById('b')).width") == "100px",
        "116: getComputedStyle reads the animated value (saw " + JEv("getComputedStyle(document.getElementById('b')).width") + ")");
    Check(JEv("getComputedStyle(document.getElementById('b')).getPropertyValue('width')") == "100px",
        "116: getPropertyValue reads the animated value");
    Check(JNum("document.getElementById('b').getAnimations().length") == 1
        && JEv("document.getElementById('b').getAnimations()[0].playState") == "running"
        && JEv("document.getElementById('b').getAnimations()[0].animationName") == "grow",
        "116: getAnimations lists the CSS animation as running");
    Check(JNum("document.getAnimations().length") == 1, "116: document.getAnimations aggregates the page");
    jsClock.Advance(TimeSpan.FromSeconds(5));
    Check(JNum("document.getElementById('b').getAnimations()[0].currentTime") == 5000,
        "116: currentTime follows the page clock (saw " + JNum("document.getElementById('b').getAnimations()[0].currentTime") + ")");
    jsView.Evaluate("document.getElementById('b').getAnimations()[0].pause()");
    jsClock.Advance(TimeSpan.FromSeconds(5));
    Check(JNum("document.getElementById('b').getAnimations()[0].currentTime") == 5000
        && JEv("document.getElementById('b').getAnimations()[0].playState") == "paused",
        "116: pause() freezes currentTime");
    jsView.Evaluate("document.getElementById('b').getAnimations()[0].play()");
    jsClock.Advance(TimeSpan.FromSeconds(2));
    Check(JNum("document.getElementById('b').getAnimations()[0].currentTime") == 7000,
        "116: play() resumes from the frozen time");
    jsView.Evaluate("document.getElementById('b').getAnimations()[0].currentTime = 1000");
    Check(JNum("document.getElementById('b').getAnimations()[0].currentTime") == 1000,
        "116: currentTime is seekable from script");
    jsView.Evaluate("document.getElementById('b').getAnimations()[0].cancel()");
    Check(JNum("document.getElementById('b').getAnimations().length") == 0,
        "116: cancel() drops the animation");
    jsClock.Advance(TimeSpan.FromSeconds(1));
    jsView.Relayout(400, 300);
    Check(JNum("document.getElementById('b').getAnimations().length") == 0,
        "116: a cancelled animation stays gone across style passes");
    jsView.Evaluate("document.getElementById('b').style.opacity = '1'");
    jsView.Relayout(400, 300);
    Check(JNum("document.getElementById('b').getAnimations().length") == 1
        && JEv("document.getElementById('b').getAnimations()[0].transitionProperty") == "opacity",
        "116: a style change starts a CSSTransition visible to script");
    jsView.Dispose();
    Console.WriteLine("Browser animation script-surface checks passed");
}
else Console.WriteLine("116: skipped (no Lexbor/JSC - animation script-surface checks not run)");

// ---- 117. CSS Color 4/5 forms (Tier-3 slice A): hsl()/hsla() in
// both syntaxes, modern rgb(), lab()/lch(), oklab()/oklch(),
// color-mix() and #rgba. Report 4's rendered-content endpoint found
// hsl() colours painting NOTHING (CssColor knew no hsl at all, so
// the value fell out of the cascade as invalid); the end-to-end
// checks below pin the painted pixels, not just the parser.
{
    bool Near(Nct.Layout.Browser.CssColor c, double r, double g, double b, double a = 1, double tol = 0.01) =>
        Math.Abs(c.R - r) < tol && Math.Abs(c.G - g) < tol && Math.Abs(c.B - b) < tol && Math.Abs(c.A - a) < tol;
    Check(Near(Nct.Layout.Browser.CssColor.Parse("hsl(120, 100%, 50%)"), 0, 1, 0), "117: hsl legacy comma syntax");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("hsl(240 100% 50% / 0.5)"), 0, 0, 1, 0.5), "117: hsl modern space/slash syntax");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("lab(100% 0 0)"), 1, 1, 1), "117: lab white");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("oklch(0% 0 0)"), 0, 0, 0), "117: oklch black");
    Check(Near(Nct.Layout.Browser.CssColor.Parse("color-mix(in srgb, red, blue)"), 0.5, 0, 0.5), "117: color-mix srgb midpoint");
    Check(Nct.Layout.Browser.CssColor.TryParse("hsl(120, 100%, 50%)", out _), "117: hsl is a valid colour for shorthand classification");
}
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var colorFetch = new ColorFormsFetcher();
    using var colorView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), colorFetch), colorFetch, networkGrant);
    await colorView.NavigateAsync(new Uri("https://color.test/"));
    (int R, int G, int B) SampleColor(string id)
    {
        colorView.Relayout(800, 600);
        var node = colorView.Document!.Descendants(colorView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = colorView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
        colorView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        var px = bitmap.GetPixel((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2));
        return (px.Red, px.Green, px.Blue);
    }
    var hslPx = SampleColor("hslbox");
    Check(hslPx.G > 200 && hslPx.R < 60 && hslPx.B < 60, $"117: hsl() background paints (pixel {hslPx})");
    var modernPx = SampleColor("modernbox");
    Check(modernPx.B > 200 && modernPx.R < 60 && modernPx.G < 60, $"117: modern hsl space syntax paints (pixel {modernPx})");
    var alphaPx = SampleColor("alphabox");
    Check(alphaPx.R > 240 && alphaPx.G > 100 && alphaPx.G < 160 && alphaPx.B > 100 && alphaPx.B < 160, $"117: hsla() blends over the page (pixel {alphaPx})");
    var mixPx = SampleColor("mixbox");
    Check(Math.Abs(mixPx.R - 128) <= 4 && mixPx.G < 10 && Math.Abs(mixPx.B - 128) <= 4, $"117: color-mix() background paints (pixel {mixPx})");
    var okPx = SampleColor("okbox");
    Check(okPx.R > 240 && okPx.G > 240 && okPx.B > 240, $"117: oklch() background paints (pixel {okPx})");
    var shortPx = SampleColor("shortbox");
    Check(shortPx.R > 200 && shortPx.G > 200 && shortPx.B < 60, $"117: background shorthand with hsl() paints (pixel {shortPx})");
    Console.WriteLine("Browser CSS color checks passed");
}
else Console.WriteLine("117: skipped (no Lexbor/JSC - color paint checks not run)");


// ---- 102. Snapshot paint prototype (scrolling programme, Report 2):
// with the engine gate held by a long evaluation on another thread, a
// gated paint blocks (the baseline), while a snapshot paint renders
// the last committed state immediately and identically; after the
// gate releases, the gated paint recovers with the same pixels.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot102 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    using var snapView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await snapView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#336699;width:300px;height:120px\"></div><p>snapshot probe</p>"));
    await snapView.RunScriptsAsync();
    snapView.Relayout(800, 600);
    SkiaSharp.SKColor PixelAt(BrowserPageView v)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200));
        v.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(20, 20);
    }
    var gatedPixel = PixelAt(snapView);
    Check(Math.Abs(gatedPixel.Red - 0x33) <= 10 && Math.Abs(gatedPixel.Green - 0x66) <= 10 && Math.Abs(gatedPixel.Blue - 0x99) <= 10,
        "102: the gated paint renders the probe div");
    var hold = Task.Run(() => snapView.Evaluate("var __e = Date.now() + 2500; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
    await Task.Delay(400);
    BrowserPageView.SnapshotPaintEnabled = false;
    var blockedPaint = Task.Run(() => PixelAt(snapView));
    Check(!blockedPaint.Wait(TimeSpan.FromMilliseconds(700)),
        "102: with the gate held, the gated paint blocks (the baseline the prototype removes)");
    BrowserPageView.SnapshotPaintEnabled = true;
    var snapWatch = System.Diagnostics.Stopwatch.StartNew();
    var snapPixel = PixelAt(snapView);
    Check(snapWatch.ElapsedMilliseconds < 700 && snapPixel == gatedPixel,
        "102: the snapshot paint renders the committed state promptly, without the gate, with identical pixels");
    BrowserPageView.SnapshotPaintEnabled = false;
    await hold;
    Check(blockedPaint.Result == gatedPixel,
        "102: the blocked gated paint recovers with the same pixels once the gate releases");
    Console.WriteLine("Browser snapshot-paint checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot102; }
}
else Console.WriteLine("102: skipped (no Lexbor/JSC)");

// ---- 103. (Removed 2026-12-03) The cascade subproblem memo was
// prototyped in this section and in the layout engine; the measured
// evidence showed no benefit (full-pass match cost rose; drag-layout
// match was unchanged), so per the advisor's disposition it was
// removed rather than landed. Evidence: tasks-lists/
// scrolling-and-paint-performance.md, Report 2 completion record.
// Section number retired, not reused.

// ---- 104. Heavy-document layout regression (scrolling programme,
// Report 3): a layout must complete promptly on a large document with
// the snapshot prototype DISABLED. The Report-2 committed-state
// capture originally derived fieldset legend gaps by walking the
// whole document per fragment (O(fragments x nodes)); at 73k
// fragments a single layout never finished, so heavy pages never
// settled. The capture is now flag-gated and the derivation is O(N).
// This section times a ~45k-fragment layout on the production path,
// and verifies end-to-end that the snapshot paint of a fieldset page
// (which reads the captured legend gaps) matches the gated paint
// (which derives them live) pixel for pixel.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot104 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    BrowserPageView.SnapshotPaintEnabled = false;
    using var heavyView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var heavy = new StringBuilder();
    heavy.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    for (int i = 0; i < 6500; i++)
        heavy.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await heavyView.LoadBytesAsync(Encoding.UTF8.GetBytes(heavy.ToString()));
    await heavyView.RunScriptsAsync();
    var heavyWatch = System.Diagnostics.Stopwatch.StartNew();
    var heavyLayout = heavyView.Relayout(1084, 768);
    heavyWatch.Stop();
    Check(heavyLayout is not null && heavyLayout.Fragments.Count > 40000,
        "104: heavy document lays out (fragment count)");
    Check(heavyWatch.ElapsedMilliseconds < 30000,
        $"104: heavy layout completes promptly with snapshot paint disabled ({heavyWatch.ElapsedMilliseconds}ms < 30000ms; the O(fragments x nodes) derivation took minutes)");

    using var fsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await fsView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff} fieldset{border:4px solid #cc0000}</style><fieldset><legend>Legend</legend><p>inside the fieldset</p></fieldset>"));
    await fsView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    fsView.Relayout(800, 600);
    SkiaSharp.SKBitmap RenderFs(BrowserPageView v)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200));
        v.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    using var gatedBmp = RenderFs(fsView);
    var fsHold = Task.Run(() => fsView.Evaluate("var __e2 = Date.now() + 2000; var __y = 0; while (Date.now() < __e2) { __y += Math.sqrt(__y + 1); } __y"));
    await Task.Delay(350);
    using var snapBmp = RenderFs(fsView);
    await fsHold;
    BrowserPageView.SnapshotPaintEnabled = false;
    var fsEqual = gatedBmp.Width == snapBmp.Width && gatedBmp.Height == snapBmp.Height;
    if (fsEqual)
        for (int y = 0; y < gatedBmp.Height && fsEqual; y += 3)
            for (int x = 0; x < gatedBmp.Width; x += 3)
                if (gatedBmp.GetPixel(x, y) != snapBmp.GetPixel(x, y)) { fsEqual = false; break; }
    Check(fsEqual, "104: snapshot paint of a fieldset page matches the gated paint (captured legend gaps equivalent)");
    Console.WriteLine("Heavy-document layout regression checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot104; }
}
else Console.WriteLine("104: skipped (no Lexbor/JSC)");

// ---- 105. Snapshot coverage tranche 1 (scrolling programme,
// Report 3): the advisor's P0 invariants at Checks level.
// (a) Navigation isolation: retiring a document while its committed
//     snapshot exists must never let the old document's pixels reach
//     the replacement — snapshot paints after navigation render the
//     NEW committed state.
// (b) Resource lifetime: replacing an image's bytes while snapshot
//     painting is enabled must surface the new image in both gated
//     and snapshot paints, with no disposed-resource failure (the
//     paint lease defers the retired context's teardown until
//     paints drain).
// (c) Resize during an outstanding evaluation: a snapshot paint at
//     a new width while the gate is held renders the committed state
//     without blocking; after release, the gated relayout records
//     the new width exactly.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot105 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    SkiaSharp.SKColor PaintPixel105(BrowserPageView v, int width, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, 200));
        v.Paint(surface.Canvas, width);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    // (a) navigation isolation
    using var navView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await navView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#cc0000;width:300px;height:120px\"></div>"));
    await navView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    navView.Relayout(800, 600);
    var redPixel = PaintPixel105(navView, 800, 20, 20);
    Check(Math.Abs(redPixel.Red - 0xCC) <= 10 && redPixel.Green <= 40,
        "105a: page A committed state paints red");
    var navHold = Task.Run(() => navView.Evaluate("var __e3 = Date.now() + 2500; var __z = 0; while (Date.now() < __e3) { __z += Math.sqrt(__z + 1); } __z"));
    await Task.Delay(350);
    var snapDuringHold = PaintPixel105(navView, 800, 20, 20);
    Check(snapDuringHold == redPixel,
        "105a: snapshot paint during the gate hold renders page A's committed state");
    await navView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#0033cc;width:300px;height:120px\"></div>"));
    await navView.RunScriptsAsync();
    await navHold;
    navView.Relayout(800, 600);
    var bluePixel = PaintPixel105(navView, 800, 20, 20);
    Check(Math.Abs(bluePixel.Blue - 0xCC) <= 10 && bluePixel.Red <= 40,
        "105a: after navigation, paints render page B (no retired-document pixels)");
    var navHold2 = Task.Run(() => navView.Evaluate("var __e4 = Date.now() + 2000; var __w = 0; while (Date.now() < __e4) { __w += Math.sqrt(__w + 1); } __w"));
    await Task.Delay(350);
    var snapB = PaintPixel105(navView, 800, 20, 20);
    Check(snapB == bluePixel,
        "105a: snapshot paint after navigation renders page B's committed state, not the retired page's");
    await navHold2;
    // (c) resize during an outstanding evaluation
    var resizeHold = Task.Run(() => navView.Evaluate("var __e5 = Date.now() + 2000; var __v = 0; while (Date.now() < __e5) { __v += Math.sqrt(__v + 1); } __v"));
    await Task.Delay(350);
    var resizeWatch = System.Diagnostics.Stopwatch.StartNew();
    var narrowPixel = PaintPixel105(navView, 400, 20, 20);
    Check(resizeWatch.ElapsedMilliseconds < 700 && narrowPixel == bluePixel,
        "105c: snapshot paint at a new width during a gate hold does not block and renders the committed state");
    await resizeHold;
    navView.Relayout(400, 600);
    Check(Math.Abs(navView.LastViewportWidth - 400) < 0.5,
        "105c: gated relayout after release records the new width exactly");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (b) image replacement against a live snapshot
    var swapFetch = new SwappableImageFetcher();
    using var imgView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), swapFetch), swapFetch, networkGrant);
    await imgView.NavigateAsync(new Uri("https://img2.test/"));
    await imgView.RunScriptsAsync();
    for (int i = 0; i < 100 && (imgView.GetSnapshot()?.ImageRevision ?? 0) < 1; i++) await Task.Delay(20);
    BrowserPageView.SnapshotPaintEnabled = true;
    imgView.Relayout(400, 300);
    var imgNode = imgView.Document!.Descendants(imgView.Document.DocumentNode).First(nd => nd.Kind == BrowserNodeKind.Element && nd.Name == "img");
    var imgFrag = imgView.Layout!.Fragments.First(f => f.SourceNodeId == imgNode.Id);
    int imgX = (int)(imgFrag.BorderBox.X + imgFrag.BorderBox.Width / 2);
    int imgY = (int)(imgFrag.BorderBox.Y + imgFrag.BorderBox.Height / 2);
    var imgRed = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgRed.Red > 150 && imgRed.Blue < 90,
        $"105b: initial image paints red (got {imgRed})");
    var imgHold = Task.Run(() => imgView.Evaluate("var __e6 = Date.now() + 2000; var __u = 0; while (Date.now() < __e6) { __u += Math.sqrt(__u + 1); } __u"));
    await Task.Delay(350);
    var imgSnapRed = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgSnapRed == imgRed,
        "105b: snapshot paint during a gate hold renders the referenced image (lease keeps it alive)");
    await imgHold;
    var revBefore = imgView.GetSnapshot()?.ImageRevision ?? 0;
    swapFetch.SwapToBlue();
    imgView.Evaluate("document.querySelector('img').src = 'https://img2.test/pic.png?v=2'");
    for (int i = 0; i < 200 && (imgView.GetSnapshot()?.ImageRevision ?? 0) <= revBefore; i++)
    { await Task.Delay(20); if (i % 5 == 4) { imgView.PumpScriptTasks(); imgView.Relayout(400, 300); } }
    Check((imgView.GetSnapshot()?.ImageRevision ?? 0) > revBefore,
        $"105b: replacing the image source lands as a new image revision (src now {imgView.Evaluate("document.querySelector('img').src")}; image diagnostics: {string.Join(" | ", imgView.ImageDiagnostics)})");
    imgView.Relayout(400, 300);
    var imgBlue = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgBlue.Blue > 120 && imgBlue.Red < 90,
        $"105b: gated paint after replacement renders the new image (got {imgBlue})");
    var imgHold2 = Task.Run(() => imgView.Evaluate("var __e7 = Date.now() + 2000; var __t = 0; while (Date.now() < __e7) { __t += Math.sqrt(__t + 1); } __t"));
    await Task.Delay(350);
    var imgSnapBlue = PaintPixel105(imgView, 400, imgX, imgY);
    Check(imgSnapBlue == imgBlue,
        "105b: snapshot paint after replacement renders the new image, not the retired bytes");
    await imgHold2;
    BrowserPageView.SnapshotPaintEnabled = false;
    Console.WriteLine("Snapshot coverage tranche-1 checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot105; }
}
else Console.WriteLine("105: skipped (no Lexbor/JSC)");


// ---- 106. Snapshot coverage tranche 2 (scrolling programme,
// Report 4): the remaining advisor invariants at Checks level.
// (a) Committed-state immutability + invalidation recovery: the
//     live document mutates DURING a gate hold (the mutation runs
//     inside the holding evaluation itself); snapshot paints must
//     keep rendering the committed generation, and the first gated
//     paint after release must render the mutated state.
// (b) Hit testing against committed geometry: during the same
//     hold, hit tests answer from the committed (laid-out)
//     geometry, not the live document's new positions.
// (c) Newly exposed content: a snapshot paint of a band far below
//     the initially painted viewport renders committed content
//     that was never in the first band.
// (d) Bounded memory: repeated committed generations (mutate,
//     relayout, snapshot paint under a hold) do not accumulate
//     managed memory beyond a bounded allowance.
// (e) Font-resource lifetime: a snapshot referencing a fetched
//     @font-face typeface renders identically during a gate hold;
//     a second context registering the same family from different
//     bytes does not disturb the first context's committed
//     rendering (the registry is process-global per family —
//     first registration wins while both owners live, documented
//     in FontResolver) and takes over only when the first owner
//     retires.
// Fixed/sticky positioning is NOT covered: the engine has no
// consumer of the position property's fixed/sticky values at all
// (platform gap, recorded in the programme list), so there is no
// fixed/sticky behaviour for a snapshot paint to preserve.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedSnapshot106 = BrowserPageView.SnapshotPaintEnabled;
    try
    {
    SkiaSharp.SKColor PaintPixel106(BrowserPageView v, int width, int x, int y, double translateY = 0, SkiaSharp.SKRect? visible = null)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, 400));
        if (translateY != 0) surface.Canvas.Translate(0, (float)-translateY);
        v.Paint(surface.Canvas, width, visible);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    string BusyMutate106(int ms) =>
        $"var __e = Date.now() + {ms}; var __x = 0; var __m = false; while (Date.now() < __e) {{ __x += Math.sqrt(__x + 1); if (!__m && Date.now() > __e - {ms * 3 / 5}) {{ var a = document.getElementById('lnk'); a.setAttribute('style', 'display:block;background:#00cc00;width:300px;height:120px;margin-top:300px'); __m = true; }} }} __x";

    // (a) + (b): immutability, hit testing, recovery
    using var mutView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await mutView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><a id=\"lnk\" href=\"https://example.com/target\" style=\"display:block;background:#cc0000;width:300px;height:120px\">go</a><p>filler</p>"));
    await mutView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    mutView.Relayout(800, 600);
    var committedRed = PaintPixel106(mutView, 800, 20, 20);
    Check(Math.Abs(committedRed.Red - 0xCC) <= 10 && committedRed.Green <= 40,
        "106a: committed state paints the link red at its laid-out position");
    Check(mutView.HitTestLink(20, 20) == "https://example.com/target",
        "106b: hit test at the committed position finds the link before the hold");
    var mutHold = Task.Run(() => mutView.Evaluate(BusyMutate106(3000)));
    await Task.Delay(1900); // the in-evaluation mutation fires at ~1.2s
    var snapDuring = PaintPixel106(mutView, 800, 20, 20);
    Check(snapDuring == committedRed,
        "106a: snapshot paint during the hold still renders the committed generation (live mutation invisible)");
    Check(mutView.HitTestLink(20, 20) == "https://example.com/target" && mutView.HitTestLink(20, 320) is null,
        "106b: hit testing during the hold answers from committed geometry, not the mutated live positions");
    await mutHold;
    mutView.Relayout(800, 600);
    var recoveredTop = PaintPixel106(mutView, 800, 20, 20);
    var recoveredMoved = PaintPixel106(mutView, 800, 20, 320);
    Check(recoveredTop.Red > 240 && recoveredTop.Green > 240 && Math.Abs(recoveredMoved.Green - 0xCC) <= 10 && recoveredMoved.Red <= 40,
        "106a: after release, the gated paint renders the mutated state (invalidation recovery)");
    Check(mutView.HitTestLink(20, 320) == "https://example.com/target" && mutView.HitTestLink(20, 20) is null,
        "106b: after relayout, hit testing answers from the new geometry");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (c): newly exposed content below the first band
    using var tallView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await tallView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style><div style=\"background:#336699;height:800px\"></div><div style=\"background:#cc6600;height:400px\"></div>"));
    await tallView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    tallView.Relayout(800, 600);
    var firstBand = PaintPixel106(tallView, 800, 20, 20, 0, new SkiaSharp.SKRect(0, 0, 800, 400));
    Check(Math.Abs(firstBand.Red - 0x33) <= 10 && Math.Abs(firstBand.Blue - 0x99) <= 10,
        "106c: the first band paints the top block");
    var tallHold = Task.Run(() => tallView.Evaluate("var __e2 = Date.now() + 2500; var __y = 0; while (Date.now() < __e2) { __y += Math.sqrt(__y + 1); } __y"));
    await Task.Delay(400);
    tallView.SetScrollOffset(0, 900);
    var exposed = PaintPixel106(tallView, 800, 20, 50, 900, new SkiaSharp.SKRect(0, 900, 800, 1300));
    Check(Math.Abs(exposed.Red - 0xCC) <= 10 && Math.Abs(exposed.Green - 0x66) <= 10 && exposed.Blue <= 40,
        "106c: snapshot paint during a hold renders committed content in a band never painted before (scroll offset 900)");
    await tallHold;
    var exposedGated = PaintPixel106(tallView, 800, 20, 50, 900, new SkiaSharp.SKRect(0, 900, 800, 1300));
    Check(exposedGated == exposed,
        "106c: the gated paint of the same band after release matches the snapshot paint");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (d): bounded memory across committed generations
    using var memView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var memHtml = new StringBuilder();
    memHtml.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style><div id=\"cap\" style=\"background:#111111;width:200px;height:60px\"></div>");
    for (int i = 0; i < 300; i++)
        memHtml.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await memView.LoadBytesAsync(Encoding.UTF8.GetBytes(memHtml.ToString()));
    await memView.RunScriptsAsync();
    BrowserPageView.SnapshotPaintEnabled = true;
    async Task Generation106(int i)
    {
        memView.Evaluate($"document.getElementById('cap').setAttribute('style', 'background:#{(i * 20 % 200 + 30):x2}3030;width:200px;height:60px')");
        memView.Relayout(800, 600);
        var h = Task.Run(() => memView.Evaluate("var __e3 = Date.now() + 450; var __z = 0; while (Date.now() < __e3) { __z += Math.sqrt(__z + 1); } __z"));
        await Task.Delay(120);
        _ = PaintPixel106(memView, 800, 20, 20);
        await h;
    }
    for (int i = 0; i < 3; i++) await Generation106(i);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var memBefore = GC.GetTotalMemory(true);
    for (int i = 3; i < 15; i++) await Generation106(i);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var memAfter = GC.GetTotalMemory(true);
    Check(memAfter - memBefore < 20_000_000,
        $"106d: managed memory stays bounded across 12 committed generations (delta {(memAfter - memBefore) / 1048576.0:F1} MB < 20 MB)");
    BrowserPageView.SnapshotPaintEnabled = false;

    // (e): font-resource lifetime (system-font fixtures, as in section 55)
    if (File.Exists(@"C:\Windows\Fonts\arial.ttf") && File.Exists(@"C:\Windows\Fonts\times.ttf"))
    {
        long BandChecksum106(BrowserPageView v, int y0)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(600, 200));
            v.Paint(surface.Canvas, 600);
            using var img = surface.Snapshot();
            using var bmp = SkiaSharp.SKBitmap.FromImage(img);
            long sum = 0;
            for (int y = y0; y < y0 + 40; y += 2)
                for (int x = 0; x < 200; x += 2)
                { var p = bmp.GetPixel(x, y); sum += p.Red + p.Green * 3 + p.Blue * 7; }
            return sum;
        }
        double WebWidth106(BrowserPageView v)
        {
            var layout106 = v.Relayout(600, 300)!;
            var p = v.Document!.Descendants(v.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
            var tid = p.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            return layout106.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
        }
        var fontFetchA = new FontFace106Fetcher(@"C:\Windows\Fonts\arial.ttf");
        using var fontViewA = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetchA), fontFetchA, networkGrant);
        await fontViewA.NavigateAsync(new Uri("https://font106.test/"));
        double arialWidth = 0, timesWidth = 0;
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewA);
            var ps = fontViewA.Document!.Descendants(fontViewA.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
            var layout106 = fontViewA.Layout!;
            double W(int idx) { var tid = ps[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id; return layout106.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width; }
            arialWidth = W(1); timesWidth = W(2);
            if (Math.Abs(w - arialWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewA) - arialWidth) < 0.01,
            "106e: the first context's web font measures like its Arial bytes");
        BrowserPageView.SnapshotPaintEnabled = true;
        fontViewA.Relayout(600, 300);
        var fontBandY = 0;
        {
            var p0 = fontViewA.Document!.Descendants(fontViewA.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.Name == "p");
            var tid0 = p0.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            fontBandY = (int)fontViewA.Layout!.Fragments.First(f => f.SourceNodeId == tid0).BorderBox.Y;
        }
        var gatedChecksum = BandChecksum106(fontViewA, fontBandY);
        Check(gatedChecksum != 0, "106e: the web-font text band renders ink in the gated paint");
        var fontHold = Task.Run(() => fontViewA.Evaluate("var __e4 = Date.now() + 2000; var __w = 0; while (Date.now() < __e4) { __w += Math.sqrt(__w + 1); } __w"));
        await Task.Delay(350);
        var snapChecksum = BandChecksum106(fontViewA, fontBandY);
        Check(snapChecksum == gatedChecksum,
            "106e: snapshot paint during a hold renders the fetched typeface identically (resource alive under the lease)");
        await fontHold;
        // A second context registers the same family from different bytes.
        var fontFetchB = new FontFace106Fetcher(@"C:\Windows\Fonts\times.ttf");
        using var fontViewB = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetchB), fontFetchB, networkGrant);
        await fontViewB.NavigateAsync(new Uri("https://font106.test/"));
        // Documented registry semantics (FontResolver): the web-font
        // registry is process-global per family — two live contexts
        // registering the same family share the FIRST registration.
        // So while A lives, B measures with A's Arial bytes, not its
        // own Times bytes; the lifetime invariant that matters for
        // snapshots is that B's registration cannot disturb A's
        // committed rendering, and that B's registration takes over
        // only when A's registration retires with its owner.
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewB);
            if (Math.Abs(w - arialWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewB) - arialWidth) < 0.01,
            "106e: while both contexts live, the second context shares the first registration (documented registry limit)");
        var fontHold2 = Task.Run(() => fontViewA.Evaluate("var __e5 = Date.now() + 2000; var __v = 0; while (Date.now() < __e5) { __v += Math.sqrt(__v + 1); } __v"));
        await Task.Delay(350);
        var snapChecksum2 = BandChecksum106(fontViewA, fontBandY);
        Check(snapChecksum2 == gatedChecksum,
            "106e: the first context's committed rendering is undisturbed by the second context's font registration");
        await fontHold2;
        BrowserPageView.SnapshotPaintEnabled = false;
        fontViewA.Dispose();
        // A fresh navigation forces a fresh layout in B (its cached
        // layout cannot observe A's retirement on its own — no
        // revision in B changes when another context is disposed).
        await fontViewB.NavigateAsync(new Uri("https://font106.test/"));
        for (int i = 0; i < 100; i++)
        {
            var w = WebWidth106(fontViewB);
            if (Math.Abs(w - timesWidth) < 0.01) break;
            await Task.Delay(50);
        }
        Check(Math.Abs(WebWidth106(fontViewB) - timesWidth) < 0.01 && Math.Abs(WebWidth106(fontViewB) - arialWidth) > 0.5,
            "106e: once the first owner retires, the surviving context's registration takes over (replacement lands at owner lifetime, not before)");
        Console.WriteLine("Snapshot coverage tranche-2 checks passed");
    }
    else Console.WriteLine("106e: skipped (no system font fixtures)");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot106; }
}
else Console.WriteLine("106: skipped (no Lexbor/JSC)");

// ---- 118. Custom Elements + Shadow DOM: define/upgrade (parser,
// createElement), constructor invocation and prototype adoption,
// connected/disconnected/attributeChanged callbacks,
// customElements.get/whenDefined, name validation, attachShadow
// open/closed, shadow rendering, scoped shadow styles and shadow
// innerHTML. The fixture carries a parser-created custom element
// (upgraded at define), a closed host and light controls; all
// behaviour is driven through Evaluate and layout is re-resolved
// explicitly.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var shadowFetch = new ShadowDomFetcher();
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), shadowFetch), shadowFetch, networkGrant);
    await sView.NavigateAsync(new Uri("https://shadow.test/"));
    sView.Evaluate("window.__log = []; window.__constructed = 0; window.MyPanel = class extends HTMLElement { constructor() { super(); window.__constructed++; var root = this.attachShadow({mode: 'open'}); var style = document.createElement('style'); style.textContent = '.tint { color: #ff0000; }'; root.appendChild(style); var s = document.createElement('span'); s.setAttribute('class', 'tint'); s.setAttribute('id', 'shadows1'); s.textContent = 'shadow-hi'; root.appendChild(s); } myMethod() { return 'proto-ok'; } connectedCallback() { window.__log.push('connected:' + this.id); } disconnectedCallback() { window.__log.push('disconnected:' + this.id); } attributeChangedCallback(n,o,v) { window.__log.push('attr:' + this.id + ':' + n + ':' + o + ':' + v); } }; window.MyPanel.observedAttributes = ['data-level']; customElements.define('x-panel', window.MyPanel);");
    Check((double?)sView.Evaluate("window.__constructed") == 1, "118: define upgrades the parser-created element (constructor ran)");
    Check((string?)sView.Evaluate("document.getElementById('p1').myMethod()") == "proto-ok", "118: the upgraded wrapper gains the constructor prototype (custom method callable)");
    Check((bool?)sView.Evaluate("document.getElementById('p1') instanceof window.MyPanel") == true, "118: the upgraded wrapper passes instanceof against the constructor");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("connected:p1") == true, "118: connectedCallback fires on upgrade while connected");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:null:3") == true, "118: observed attributes present at upgrade replay attributeChangedCallback");
    sView.Evaluate("document.getElementById('p1').setAttribute('data-level', '4');");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:3:4") == true, "118: setAttribute fires attributeChangedCallback for an observed attribute");
    sView.Evaluate("document.getElementById('p1').removeAttribute('data-level');");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("attr:p1:data-level:4:null") == true, "118: removeAttribute fires attributeChangedCallback with null");
    sView.Evaluate("window.__el2 = document.createElement('x-panel'); window.__el2.id = 'p2'; document.body.appendChild(window.__el2);");
    Check((double?)sView.Evaluate("window.__constructed") == 2, "118: createElement after define upgrades the new element");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("connected:p2") == true, "118: connectedCallback fires when a customized element is inserted into the connected tree");
    sView.Evaluate("document.body.removeChild(window.__el2);");
    Check(((string?)sView.Evaluate("window.__log.join(',')"))?.Contains("disconnected:p2") == true, "118: disconnectedCallback fires on removal from the connected tree");
    sView.Evaluate("document.getElementById('p1').appendChild(document.createElement('b'));");
    Check((bool?)sView.Evaluate("document.getElementById('p1').querySelector('b') !== null") == true, "118: element statics survive prototype adoption (appendChild/querySelector on the upgraded wrapper)");
    Check((bool?)sView.Evaluate("customElements.get('x-panel') === window.MyPanel") == true, "118: customElements.get returns the constructor");
    Check((bool?)sView.Evaluate("customElements.get('x-nope') === undefined") == true, "118: customElements.get is undefined for an unknown name");
    Check((bool?)sView.Evaluate("customElements.whenDefined('x-panel') instanceof Promise") == true, "118: whenDefined returns a Promise, resolved immediately when already defined");
    sView.Evaluate("window.__wdSettled = false; customElements.whenDefined('x-late').then(function(){ window.__wdSettled = true; });");
    Check((bool?)sView.Evaluate("customElements.whenDefined('x-late') instanceof Promise") == true, "118: whenDefined returns a Promise before the definition exists");
    sView.Evaluate("window.LateCtor = class extends HTMLElement {}; customElements.define('x-late', window.LateCtor);");
    var wdSettled = false;
    for (int i = 0; i < 20 && !wdSettled; i++) wdSettled = (bool?)sView.Evaluate("window.__wdSettled") == true;
    Check(wdSettled, "118: whenDefined resolves when the name is defined");
    sView.Evaluate("window.__rejName = null; customElements.whenDefined('novalidname').then(function(){ window.__rejName = 'resolved'; }, function(e){ window.__rejName = e.name; });");
    string? rejName = null;
    for (int i = 0; i < 20 && rejName is null; i++) rejName = sView.Evaluate("window.__rejName") as string;
    Check(rejName == "SyntaxError", "118: whenDefined rejects with SyntaxError for an invalid name (got " + rejName + ")");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('foo', class extends HTMLElement {}); return 'none'; } catch (e) { return e.name; } })()") == "SyntaxError", "118: defining an invalid name throws SyntaxError");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('x-panel', class extends HTMLElement {}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: redefining a name throws NotSupportedError");
    Check((string?)sView.Evaluate("(function(){ try { customElements.define('x-other', window.MyPanel); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: reusing a constructor throws NotSupportedError");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot !== null") == true, "118: an open shadow root is visible via .shadowRoot");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.host === document.getElementById('p1')") == true, "118: shadowRoot.host reaches the host element");
    sView.Evaluate("window.__closedBuilt = 0; window.ClosedCtor = class extends HTMLElement { constructor() { super(); window.__closedBuilt++; var r = this.attachShadow({mode: 'closed'}); var s = document.createElement('span'); s.textContent = 'closed-hi'; r.appendChild(s); } }; customElements.define('x-closed', window.ClosedCtor);");
    Check((double?)sView.Evaluate("window.__closedBuilt") == 1, "118: a closed host upgrades (constructor ran)");
    Check((bool?)sView.Evaluate("document.getElementById('c1').shadowRoot === null") == true, "118: a closed shadow root reads as null from script");
    Check((string?)sView.Evaluate("(function(){ try { document.getElementById('p1').attachShadow({mode: 'open'}); return 'none'; } catch (e) { return e.name; } })()") == "NotSupportedError", "118: a second attachShadow throws NotSupportedError");
    sView.Evaluate("window.BadCtor = class extends HTMLElement { constructor() { super(); throw new Error('boom'); } }; customElements.define('x-bad', window.BadCtor);");
    Check((bool?)sView.Evaluate("document.createElement('x-bad') instanceof window.BadCtor") == false, "118: a throwing constructor leaves the element uncustomized");
    sView.Relayout(800, 600);
    var sDoc = sView.Document!;
    var p1Host = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "p1");
    var p1Shadow = sDoc.ShadowRootOf(p1Host);
    Check(p1Shadow is not null, "118: the engine holds the shadow root for the upgraded host");
    var shadowTextId = sDoc.Descendants(p1Shadow!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "shadow-hi").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == shadowTextId), "118: shadow content renders (layout fragment exists for the shadow child)");
    var lightTextId = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "light").Id;
    Check(!sView.Layout!.Fragments.Any(f => f.SourceNodeId == lightTextId), "118: a light child without a slot produces no fragment");
    Check(string.Equals(sView.Layout!.Fragments.First(f => f.SourceNodeId == shadowTextId).Color, "#ff0000", StringComparison.OrdinalIgnoreCase), "118: a shadow <style> styles the shadow child");
    var lightTintId = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "light-tint").Id;
    Check(string.Equals(sView.Layout!.Fragments.First(f => f.SourceNodeId == lightTintId).Color, "#0000ff", StringComparison.OrdinalIgnoreCase), "118: the same document-level rule still styles light content (and does not reach the shadow child)");
    var c1Host = sDoc.Descendants(sDoc.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "c1");
    var closedTextId = sDoc.Descendants(sDoc.ShadowRootOf(c1Host)!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "closed-hi").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == closedTextId), "118: closed shadow content renders (mode gates script visibility, not rendering)");
    Check((bool?)sView.Evaluate("document.querySelector('#shadows1') === null") == true, "118: document.querySelector does not find shadow content");
    Check((bool?)sView.Evaluate("document.querySelector('.tint').id === 'lighttint'") == true, "118: document selectors match light content only");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.querySelector('#shadows1') !== null") == true, "118: shadowRoot.querySelector finds shadow content");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.getElementById('shadows1') !== null") == true, "118: shadowRoot.getElementById finds shadow content");
    Check((bool?)sView.Evaluate("document.getElementById('shadows1') === null") == true, "118: document.getElementById does not find shadow content");
    sView.Evaluate("document.getElementById('p1').shadowRoot.innerHTML = '<b id=\"innerb\">bold</b>';");
    Check((bool?)sView.Evaluate("document.getElementById('p1').shadowRoot.querySelector('#innerb') !== null") == true, "118: innerHTML on a shadow root replaces its children");
    Check(((string?)sView.Evaluate("document.getElementById('p1').shadowRoot.innerHTML"))?.Contains("innerb") == true, "118: shadowRoot.innerHTML serializes its children");
    sView.Relayout(800, 600);
    var innerTextId = sDoc.Descendants(p1Shadow!).First(n => n.Kind == BrowserNodeKind.Text && n.Text == "bold").Id;
    Check(sView.Layout!.Fragments.Any(f => f.SourceNodeId == innerTextId), "118: shadow innerHTML content renders");
    Console.WriteLine("Browser shadow-dom checks passed");
}

// ---- 119. Font Loading API: FontFace + document.fonts. The
// per-context set is seeded from @font-face rules at style
// collection and settled by the same completion the background
// fetch uses; script faces load through the checked script
// transport (FetchForScriptAsync) or from ArrayBuffer bytes and
// register with FontResolver under the context owner. No network:
// the fixture serves the page and the font bytes (a system font
// standing in for a redistributable test font, the §55 pattern).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable && File.Exists(@"C:\Windows\Fonts\arial.ttf"))
{
    var font110Fetch = new FontFace119Fetcher(@"C:\Windows\Fonts\arial.ttf");
    using var f110View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), font110Fetch), font110Fetch, networkGrant);
    await f110View.NavigateAsync(new Uri("https://font110.test/"));
    double FNum(string script) => (double?)f110View.Evaluate(script) ?? double.NaN;
    async Task<bool> PBool(string expr, bool want, int tries = 200)
    {
        for (int i = 0; i < tries; i++)
        {
            f110View.PumpScriptTasks();
            if (f110View.Evaluate(expr) is bool b && b == want) return true;
            await Task.Delay(25);
        }
        return false;
    }
    async Task<string?> PStr(string expr, int tries = 200)
    {
        for (int i = 0; i < tries; i++)
        {
            f110View.PumpScriptTasks();
            if (f110View.Evaluate(expr) is string s) return s;
            await Task.Delay(25);
        }
        return null;
    }
    Check((string?)f110View.Evaluate("typeof document.fonts") == "object"
        && (string?)f110View.Evaluate("typeof document.fonts.add") == "function"
        && (string?)f110View.Evaluate("typeof document.fonts.load") == "function"
        && (string?)f110View.Evaluate("typeof document.fonts.check") == "function"
        && (string?)f110View.Evaluate("(function(){ try { new FontFace(); return 'none'; } catch (e) { return e.name; } })()") == "TypeError",
        "119: document.fonts and the FontFace constructor exist");
    Check(FNum("document.fonts.size") == 1,
        "119: the page @font-face rule appears in document.fonts (size 1)");
    Check((bool?)f110View.Evaluate("document.fonts.ready instanceof Promise") == true
        && (bool?)f110View.Evaluate("document.fonts.ready !== document.fonts.ready") == true,
        "119: ready is a fresh Promise every access");
    Check((bool?)f110View.Evaluate("window.__readyEarly") == false,
        "119: the inline script's ready promise was still pending before the font landed (scripts gate on it)");
    Check(await PBool("window.__readyFired", true),
        "119: document.fonts.ready resolves after the page @font-face font lands");
    f110View.Evaluate("window.__seen = ''; document.fonts.forEach(function(f){ window.__seen += f.family + ':' + f.status + ';'; });");
    Check(await PStr("window.__seen") == "TestFace110:loaded;",
        "119: the @font-face entry reaches status loaded");
    Check((bool?)f110View.Evaluate("document.fonts.check('16px TestFace110')") == true,
        "119: check() is true for the loaded @font-face family");
    // add/delete/has/size on a script-constructed face.
    f110View.Evaluate("window.__buf = new FontFace('BufFace110', 'bufsrc.ttf');");
    Check(FNum("document.fonts.size") == 2
        && (bool?)f110View.Evaluate("document.fonts.has(window.__buf)") == true
        && (string?)f110View.Evaluate("window.__buf.status") == "unloaded"
        && (string?)f110View.Evaluate("window.__buf.family") == "BufFace110"
        && (string?)f110View.Evaluate("window.__buf.weight") == "400"
        && (string?)f110View.Evaluate("window.__buf.style") == "normal",
        "119: new FontFace adds to the set with descriptor defaults");
    Check((bool?)f110View.Evaluate("document.fonts.check('16px BufFace110')") == false,
        "119: check() is false before the script face loads");
    Check((bool?)f110View.Evaluate("document.fonts.delete(window.__buf)") == true
        && FNum("document.fonts.size") == 1,
        "119: delete() removes the face");
    Check((bool?)f110View.Evaluate("document.fonts.has(window.__buf)") == false
        && (bool?)f110View.Evaluate("document.fonts.add(window.__buf) === document.fonts") == true
        && FNum("document.fonts.size") == 2,
        "119: add() returns the set and restores membership");
    f110View.Evaluate("window.__loadLen = -1; window.__bufLoaded = null; window.__buf.load().then(function(f){ window.__bufLoaded = f.status; }); window.__ready2 = false; document.fonts.ready.then(function(){ window.__ready2 = true; }); document.fonts.load('16px BufFace110').then(function(a){ window.__loadLen = a.length; });");
    Check(await PStr("window.__bufLoaded") == "loaded",
        "119: FontFace.load() fetches through the checked path and settles loaded with the face");
    Check(font110Fetch.Requests.Contains("/bufsrc.ttf"),
        "119: the script load arrived as a checked script-transport request");
    Check(await PBool("window.__ready2", true),
        "119: a ready captured while a script load is pending resolves when it lands");
    Check((bool?)f110View.Evaluate("document.fonts.check('16px BufFace110')") == true
        && FNum("window.__loadLen") == 1,
        "119: fonts.load('16px <family>') resolves with the loaded faces and check() flips true");
    // url() source form plus descriptor echo, from an ArrayBuffer.
    f110View.Evaluate("window.__abState = null; window.__wWeight = null; fetch('bufsrc.ttf').then(function(r){ return r.arrayBuffer(); }).then(function(buf){ window.__ab = new FontFace('AbFace110', buf, { weight: '100 900', style: 'italic', display: 'swap', stretch: 'condensed' }); window.__wWeight = window.__ab.weight + '|' + window.__ab.style + '|' + window.__ab.display + '|' + window.__ab.stretch; return window.__ab.load(); }).then(function(f){ window.__abState = f.status; }, function(e){ window.__abState = 'rejected:' + e.name; });");
    Check(await PStr("window.__abState") == "loaded", "119: an ArrayBuffer-sourced FontFace loads and registers");
    Check(await PStr("window.__wWeight") == "100 900|italic|swap|condensed",
        "119: weight/style/display/stretch echo the descriptors");
    Check((bool?)f110View.Evaluate("document.fonts.check('italic 16px AbFace110')") == true,
        "119: check() covers the ArrayBuffer face");
    f110View.Evaluate("window.__urlState = null; window.__url = new FontFace('UrlForm110', 'url(bufsrc.ttf)'); window.__url.load().then(function(f){ window.__urlState = f.status; }, function(e){ window.__urlState = 'rejected:' + e.name; });");
    Check(await PStr("window.__urlState") == "loaded", "119: the CSS url(...) source form loads");
    // Error paths: a missing URL rejects with NetworkError; a
    // non-string non-buffer source throws a TypeError.
    f110View.Evaluate("window.__missState = null; window.__miss = new FontFace('Missing110', 'nope.ttf'); window.__miss.load().then(function(){ window.__missState = 'resolved'; }, function(e){ window.__missState = 'rejected:' + e.name + ':' + window.__miss.status; });");
    Check(await PStr("window.__missState") == "rejected:NetworkError:error",
        "119: a 404 font rejects load() with NetworkError and status error");
    Check((bool?)f110View.Evaluate("document.fonts.check('16px Missing110')") == false,
        "119: check() is false for the failed face");
    Check((string?)f110View.Evaluate("(function(){ try { new FontFace('Bad110', 123); return 'none'; } catch (e) { return e.name; } })()") == "TypeError",
        "119: a non-string non-buffer source throws TypeError");
    // Set iteration: keys/values/entries plus for..of over the set.
    Check((string?)f110View.Evaluate("document.fonts.values().next().value.family") == "TestFace110"
        && (string?)f110View.Evaluate("document.fonts.keys().next().value.family") == "TestFace110"
        && (string?)f110View.Evaluate("document.fonts.entries().next().value[0].family") == "TestFace110",
        "119: keys/values/entries iterate faces in insertion order");
    f110View.Evaluate("window.__ofCount = 0; for (var f of document.fonts) window.__ofCount++;");
    Check(FNum("window.__ofCount") == FNum("document.fonts.size") && FNum("document.fonts.size") == 5,
        "119: for..of walks the whole set");
    // The loaded face resolves through FontResolver: text set in
    // BufFace110 measures like its Arial bytes (the §55 QQ probe).
    double WebWidth110(int idx)
    {
        var layout = f110View.Relayout(600, 300)!;
        var ps = f110View.Document!.Descendants(f110View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
        var textId = ps[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return layout.Fragments.First(f => f.SourceNodeId == textId).BorderBox.Width;
    }
    for (int i = 0; i < 100 && Math.Abs(WebWidth110(2) - WebWidth110(1)) >= 0.01; i++)
    {
        await Task.Delay(50);
        f110View.PumpScriptTasks();
    }
    Check(Math.Abs(WebWidth110(2) - WebWidth110(1)) < 0.01,
        $"119: text in the script-loaded face measures like its source typeface (web {WebWidth110(2)} vs Arial {WebWidth110(1)})");
    Check(!f110View.StyleDiagnostics.Any(d => d.Contains("@font-face")),
        "119: no font diagnostics on the happy path");
    Console.WriteLine("Browser font-loading checks passed");
}
else Console.WriteLine("119: skipped (no Lexbor/JSC or no system font fixture)");

// ---- 120. CSS Geometry Interfaces: DOMPoint/DOMRect/DOMQuad/DOMMatrix.
// The script-visible geometry types (Geometry Interfaces spec): the
// constructors live as real JS classes installed by the bindings'
// evaluated setup code, so prototype/constructor names and instanceof
// work natively; getBoundingClientRect/getClientRects build their
// answers through the captured DOMRect original. Hand-computed
// values below pin the 2D composition order (post-multiply:
// translate-then-scale scales the translation) and the derived-edge
// rules; 3D paths are pinned through storage/multiplication and a
// rotate3d/round-trip pair.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var geo111Fetch = new GeometryFetcher();
    using var geo111View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), geo111Fetch), geo111Fetch, pageCapabilities: networkGrant);
    await geo111View.NavigateAsync(new Uri("https://geo111.test/"));
    geo111View.Relayout(1024, 768);
    string E111(string script) => geo111View.Evaluate(script) as string ?? "";
    bool B111(string script) => E111(script) == "yes";
    string Probe111(string expr) => E111("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()");
    Check(B111("(function(){ return ['DOMPoint','DOMPointReadOnly','DOMRect','DOMRectReadOnly','DOMQuad','DOMMatrix','DOMMatrixReadOnly'].every(function(n){ return typeof window[n] === 'function' && window[n] === globalThis[n]; }) ? 'yes' : 'no'; })()"),
        "120: window exposes all seven geometry constructors as globals");
    Check(Probe111("DOMPoint.name + '|' + DOMRect.name + '|' + DOMQuad.name + '|' + DOMMatrix.name") == "DOMPoint|DOMRect|DOMQuad|DOMMatrix",
        "120: the constructor functions carry the spec names");
    Check(B111("(function(){ return (new DOMPoint() instanceof DOMPoint) && (new DOMPoint() instanceof DOMPointReadOnly) && !(new DOMPointReadOnly() instanceof DOMPoint) && (new DOMRect() instanceof DOMRectReadOnly) && !(new DOMRectReadOnly() instanceof DOMRect) && (new DOMMatrix() instanceof DOMMatrixReadOnly) ? 'yes' : 'no'; })()"),
        "120: mutable/readonly pairs chain by prototype with no upcast");
    Check(Probe111("Object.prototype.toString.call(new DOMPoint()) + '|' + Object.prototype.toString.call(new DOMRect()) + '|' + Object.prototype.toString.call(new DOMQuad()) + '|' + Object.prototype.toString.call(new DOMMatrix())") == "[object DOMPoint]|[object DOMRect]|[object DOMQuad]|[object DOMMatrix]",
        "120: instances report the spec tag strings");
    Check(Probe111("[new DOMPoint().x, new DOMPoint().y, new DOMPoint().z, new DOMPoint().w].join(',')") == "0,0,0,1"
        && Probe111("[new DOMRect().x, new DOMRect().y, new DOMRect().width, new DOMRect().height, new DOMRect().top, new DOMRect().right, new DOMRect().bottom, new DOMRect().left].join(',')") == "0,0,0,0,0,0,0,0"
        && Probe111("new DOMMatrix().toString()") == "matrix(1, 0, 0, 1, 0, 0)",
        "120: constructor defaults are zero (w 1, identity matrix)");
    Check(Probe111("(function(){ var q = new DOMQuad(); return [q.p1.x, q.p1.y, q.p1.z, q.p1.w, q.p4.x, q.p4.y, q.p4.z, q.p4.w].join(','); })()") == "0,0,0,1,0,0,0,1",
        "120: a default DOMQuad carries four default points");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2, 3, 4).toJSON())") == "{\"x\":1,\"y\":2,\"z\":3,\"w\":4}",
        "120: DOMPoint keeps its four components and serialises them");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2).toJSON())") == "{\"x\":1,\"y\":2,\"z\":0,\"w\":1}",
        "120: DOMPoint fills missing z with 0 and w with 1");
    Check(B111("(function(){ var p = new DOMPoint(); p.x = 5; p.w = 6; return (p.x === 5 && p.w === 6) ? 'yes' : 'no'; })()"),
        "120: DOMPoint components are settable");
    Check(Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMPointReadOnly.prototype, 'x'); return (d.get && !d.set) ? 'getonly' : 'other'; })()") == "getonly"
        && Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMMatrixReadOnly.prototype, 'a'); return (d.get && !d.set) ? 'getonly' : 'other'; })()") == "getonly"
        && Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMRect.prototype, 'x'); return (d.get && d.set) ? 'both' : 'other'; })()") == "both",
        "120: readonly components expose getters only; mutable ones add setters");
    Check(Probe111("JSON.stringify(DOMPoint.fromPoint({ x: 1, y: 2 }).toJSON())") == "{\"x\":1,\"y\":2,\"z\":0,\"w\":1}"
        && Probe111("JSON.stringify(DOMPoint.fromPoint().toJSON())") == "{\"x\":0,\"y\":0,\"z\":0,\"w\":1}"
        && Probe111("(function(){ var p = DOMPoint.fromPoint(new DOMPoint(1, 2, 3, 4)); return (p instanceof DOMPoint) && p.w === 4 ? 'yes' : 'no'; })()") == "yes",
        "120: DOMPoint.fromPoint copies dicts and points with defaults");
    Check(Probe111("JSON.stringify(new DOMRect(10, 20, 30, 40).toJSON())") == "{\"x\":10,\"y\":20,\"width\":30,\"height\":40,\"top\":20,\"right\":40,\"bottom\":60,\"left\":10}",
        "120: DOMRect derives its edges from x/y/width/height");
    Check(Probe111("JSON.stringify(new DOMRect(10, 20, -30, -40).toJSON())") == "{\"x\":10,\"y\":20,\"width\":-30,\"height\":-40,\"top\":-20,\"right\":10,\"bottom\":20,\"left\":-20}",
        "120: negative sizes flip the derived edges by the min/max rules");
    Check(Probe111("(function(){ var r = new DOMRect(10, 20, 30, 40); r.x = 0; r.width = 100; return JSON.stringify(r.toJSON()); })()") == "{\"x\":0,\"y\":20,\"width\":100,\"height\":40,\"top\":20,\"right\":100,\"bottom\":60,\"left\":0}",
        "120: DOMRect setters move the box while the edges stay derived");
    Check(Probe111("(function(){ var r = DOMRect.fromRect({ x: 1, y: 2, width: 3, height: 4 }); return (r instanceof DOMRect) + '|' + JSON.stringify(r.toJSON()); })()") == "true|{\"x\":1,\"y\":2,\"width\":3,\"height\":4,\"top\":2,\"right\":4,\"bottom\":6,\"left\":1}"
        && Probe111("(function(){ var r = DOMRectReadOnly.fromRect(); return (r instanceof DOMRectReadOnly) + '|' + (r instanceof DOMRect) + '|' + r.x + ',' + r.width; })()") == "true|false|0,0",
        "120: fromRect builds each flavour with zero defaults");
    Check(B111("(function(){ var r = document.getElementById('vis').getBoundingClientRect(); return (r instanceof DOMRect) && (r instanceof DOMRectReadOnly) && r.constructor === DOMRect && r.x === 0 && r.y === 0 && r.width === 120 && r.height === 40 && r.top === 0 && r.left === 0 && r.right === 120 && r.bottom === 40 ? 'yes' : 'no'; })()"),
        "120: getBoundingClientRect returns a DOMRect with the laid-out border box");
    Check(Probe111("JSON.stringify(document.getElementById('vis').getBoundingClientRect().toJSON())") == "{\"x\":0,\"y\":0,\"width\":120,\"height\":40,\"top\":0,\"right\":120,\"bottom\":40,\"left\":0}",
        "120: the fixture rect serialises with all eight properties");
    Check(B111("(function(){ var rs = document.getElementById('vis').getClientRects(); return rs.length === 1 && (rs[0] instanceof DOMRect) && rs[0].width === 120 && document.getElementById('hidden').getClientRects().length === 0 ? 'yes' : 'no'; })()"),
        "120: getClientRects returns one DOMRect per box, none for display:none");
    Check(B111("document.getElementById('far').getBoundingClientRect().y === 2040 ? 'yes' : 'no'"),
        "120: rects keep reporting document-space positions below the fold");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2, 3).matrixTransform(new DOMMatrix().translate(10, 20)).toJSON())") == "{\"x\":11,\"y\":22,\"z\":3,\"w\":1}"
        && Probe111("JSON.stringify(new DOMPoint(1, 2, 3, 4).matrixTransform(new DOMMatrix().translate(10, 20)).toJSON())") == "{\"x\":10.25,\"y\":20.5,\"z\":0.75,\"w\":4}",
        "120: DOMPoint.matrixTransform applies the matrix (homogeneous w divides)");
    Check(Probe111("new DOMPoint().matrixTransform({})") == "ERR:TypeError"
        && Probe111("new DOMMatrix().multiply({})") == "ERR:TypeError"
        && Probe111("new DOMMatrix(5)") == "ERR:TypeError"
        && Probe111("new DOMMatrix('bogus')") == "ERR:TypeError"
        && Probe111("new DOMMatrix([1, 2, 3])") == "ERR:TypeError"
        && Probe111("new DOMQuad(5)") == "ERR:TypeError"
        && Probe111("DOMPoint.fromPoint(null)") == "ERR:TypeError"
        && Probe111("DOMMatrix.fromFloat32Array(new Float32Array(3))") == "ERR:TypeError",
        "120: invalid geometry arguments throw TypeErrors");
    Check(Probe111("new DOMMatrix().translate(10, 20).scale(2, 3).toString()") == "matrix(2, 0, 0, 3, 20, 60)"
        && Probe111("new DOMMatrix().scale(2).toString()") == "matrix(2, 0, 0, 2, 0, 0)",
        "120: translate-then-scale post-multiplies (the translation scales too)");
    Check(Probe111("(function(){ var a = new DOMMatrix().translate(1, 2); var b = new DOMMatrix().scale(2, 3); return a.multiply(b).toString() + '|' + b.multiply(a).toString(); })()") == "matrix(2, 0, 0, 3, 2, 6)|matrix(2, 0, 0, 3, 1, 2)",
        "120: multiply composes in order (the operands do not commute)");
    Check(B111("(function(){ var m = new DOMMatrix().rotate(90); return Math.abs(m.a) < 1e-9 && Math.abs(m.b - 1) < 1e-9 && Math.abs(m.c + 1) < 1e-9 && Math.abs(m.d) < 1e-9 && m.e === 0 && m.f === 0 ? 'yes' : 'no'; })()"),
        "120: rotate(90) matches the hand-computed quarter turn");
    Check(Probe111("new DOMMatrix().translate(5, 0).flipX().toString()") == "matrix(-1, 0, 0, 1, -5, 0)"
        && Probe111("new DOMMatrix().flipY().toString()") == "matrix(1, 0, 0, -1, 0, 0)",
        "120: flipX/flipY mirror the axes (a translated flip moves the translation)");
    Check(B111("(function(){ var m = new DOMMatrix().skewX(45); var n = new DOMMatrix().skewY(45); return Math.abs(m.c - 1) < 1e-12 && Math.abs(n.b - 1) < 1e-12 ? 'yes' : 'no'; })()"),
        "120: skewX/skewY shear by the tangent of the angle");
    Check(Probe111("new DOMMatrix().scale(2, 2, 1, 5, 5, 0).toString()") == "matrix(2, 0, 0, 2, 5, 5)",
        "120: scale about an origin keeps the origin fixed");
    Check(Probe111("JSON.stringify(new DOMMatrix([1, 0, 0, 1, 10, 20]).transformPoint({ x: 1, y: 2 }).toJSON())") == "{\"x\":11,\"y\":22,\"z\":0,\"w\":1}",
        "120: transformPoint maps a point through the matrix");
    Check(B111("(function(){ var m = new DOMMatrix().translate(5, -3).rotate(30).scale(2); var q = m.transformPoint(new DOMPoint(7, 11)); var r = m.inverse().transformPoint(q); return Math.abs(r.x - 7) < 1e-9 && Math.abs(r.y - 11) < 1e-9 && Math.abs(r.z) < 1e-9 && r.w === 1 ? 'yes' : 'no'; })()"),
        "120: transformPoint round-trips through the inverse");
    Check(B111("(function(){ var m = new DOMMatrix().translate(5, -3).rotate(30).scale(2); var p = m.multiply(m.inverse()); var d = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]; var a = Array.from(p.toFloat64Array()); for (var i = 0; i < 16; i++) if (Math.abs(a[i] - d[i]) > 1e-9) return 'no'; return 'yes'; })()"),
        "120: a matrix times its inverse is the identity (full 4x4 multiply)");
    Check(B111("(function(){ var m = new DOMMatrix().scale(0); var i = m.inverse(); return isNaN(i.a) && !i.isIdentity ? 'yes' : 'no'; })()"),
        "120: a singular matrix inverts to NaN components");
    Check(B111("(function(){ var m = new DOMMatrix(); var i = m.inverse(); return (i !== m && m.isIdentity && i.isIdentity) ? 'yes' : 'no'; })()")
        && B111("(function(){ var m = new DOMMatrix().translate(10, 20); var n = m.invertSelf(); return (n === m && m.e === -10 && m.f === -20) ? 'yes' : 'no'; })()"),
        "120: inverse returns a new matrix; invertSelf rewrites in place");
    Check(Probe111("(function(){ var m = new DOMMatrix(); return m.isIdentity + '|' + m.is2D; })()") == "true|true"
        && Probe111("(function(){ var m = new DOMMatrix().translate(0, 0, 5); return m.isIdentity + '|' + m.is2D + '|' + m.toString().slice(0, 9); })()") == "false|false|matrix3d("
        && Probe111("(function(){ var m = new DOMMatrix(); m.e = 5; m.m11 = 2; return m.e + ',' + m.a; })()") == "5,2",
        "120: isIdentity/is2D track the components; a..f and m11..m44 are settable");
    Check(B111("(function(){ var m = new DOMMatrix(); return (m.translateSelf(1, 2) === m && m.e === 1 && m.f === 2 && m.multiplySelf(new DOMMatrix().scale(2)) === m && m.a === 2 && m.e === 2) ? 'yes' : 'no'; })()")
        && B111("(function(){ var m = new DOMMatrix(); var n = m.skewXSelf(45); var o = new DOMMatrix().rotateSelf(90); return (n === m && Math.abs(m.c - 1) < 1e-12 && Math.abs(o.b - 1) < 1e-9) ? 'yes' : 'no'; })()"),
        "120: the Self variants mutate in place and return the same matrix");
    Check(Probe111("new DOMMatrix([1, 2, 3, 4, 5, 6]).toString()") == "matrix(1, 2, 3, 4, 5, 6)"
        && Probe111("new DOMMatrix([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1]).toString()") == "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1)"
        && Probe111("new DOMMatrix('translate(10px, 20px)').toString()") == "matrix(1, 0, 0, 1, 10, 20)"
        && Probe111("new DOMMatrix('translateX(10px) scale(2)').toString()") == "matrix(2, 0, 0, 2, 20, 0)"
        && Probe111("new DOMMatrix('none').toString()") == "matrix(1, 0, 0, 1, 0, 0)",
        "120: the constructor reads 6/16-sequences and transform strings");
    Check(Probe111("(function(){ var c = new DOMMatrix().translate(1, 2); var d = new DOMMatrix(c); return (d instanceof DOMMatrix) + '|' + (d.toString() === c.toString()) + '|' + new DOMMatrix({ a: 2, e: 5 }).toString(); })()") == "true|true|matrix(2, 0, 0, 1, 5, 0)"
        && Probe111("DOMMatrix.fromMatrix({ a: 3 }).toString()") == "matrix(3, 0, 0, 1, 0, 0)",
        "120: the constructor and fromMatrix copy matrices and read dicts");
    Check(Probe111("Array.from(new DOMMatrix().translate(10, 20).toFloat64Array()).join(',')") == "1,0,0,0,0,1,0,0,0,0,1,0,10,20,0,1"
        && Probe111("(function(){ var t = new DOMMatrix().translate(10, 20); return (t.toFloat32Array() instanceof Float32Array) + '|' + t.toFloat32Array().length + '|' + DOMMatrix.fromFloat64Array(t.toFloat64Array()).toString(); })()") == "true|16|matrix(1, 0, 0, 1, 10, 20)",
        "120: float arrays serialise column-major and fromFloat*Array restores them");
    Check(Probe111("(function(){ var q = DOMQuad.fromRect({ x: 10, y: 20, width: 30, height: 40 }); return JSON.stringify(q.bounds.toJSON()) + '|' + (q.bounds instanceof DOMRectReadOnly) + '|' + (q.bounds instanceof DOMRect) + '|' + (typeof q.getBounds === 'function'); })()") == "{\"x\":10,\"y\":20,\"width\":30,\"height\":40,\"top\":20,\"right\":40,\"bottom\":60,\"left\":10}|true|false|true",
        "120: DOMQuad.fromRect spans the rect; bounds is a DOMRectReadOnly (getBounds alias kept)");
    Check(Probe111("(function(){ var q = DOMQuad.fromRect({ x: 10, y: 20, width: 30, height: 40 }); return [q.p1.x, q.p1.y, q.p3.x, q.p3.y].join(',') + '|' + (q.p1 instanceof DOMPoint) + '|' + (q.p1 !== q.p1); })()") == "10,20,40,60|true|true",
        "120: quad corners read as fresh DOMPoint instances");
    Check(Probe111("(function(){ var b = DOMQuad.fromQuad(DOMQuad.fromRect({ x: 1, y: 2, width: 3, height: 4 })).bounds; return JSON.stringify(b.toJSON()); })()") == "{\"x\":1,\"y\":2,\"width\":3,\"height\":4,\"top\":2,\"right\":4,\"bottom\":6,\"left\":1}"
        && Probe111("JSON.stringify(new DOMQuad().toJSON())") == "{\"p1\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p2\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p3\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p4\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1}}",
        "120: fromQuad round-trips through bounds; quads serialise per point");
    Console.WriteLine("Browser geometry checks passed");
}
else Console.WriteLine("120: skipped (no Lexbor/JSC)");

// ---- 121. Visual effects: css-masking, css-filter-effects,
// content-visibility (Tier-3 slice E). Filters paint through a
// per-element saveLayer group (never per-fragment); clip-path clips
// at paint and excludes hit-testing; content-visibility:hidden
// paints and hit-tests nothing while keeping its layout box;
// auto renders normally. Recorded NOT BUILT: backdrop-filter,
// clip-path:url(), non-gradient masks (see the slice record).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fxFetch = new VisualEffects121Fetcher();
    using var fxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fxFetch), fxFetch, networkGrant);
    await fxView.NavigateAsync(new Uri("https://fx121.test/"));
    fxView.Relayout(800, 600);
    var fxLayout = fxView.Layout!;
    Nct.Layout.Rect BoxOf(string id)
    {
        var nodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == id).Id;
        return fxLayout.Fragments.First(f => f.SourceNodeId == nodeId && f.Text is null).BorderBox;
    }
    int fxHeight = Math.Max(600, (int)Math.Ceiling(fxLayout.ContentHeight) + 20);
    SkiaSharp.SKColor PixelAt(double x, double y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, fxHeight));
        fxView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        return bitmap.GetPixel((int)x, (int)y);
    }
    SkiaSharp.SKColor Centre(string id)
    {
        var b = BoxOf(id);
        return PixelAt(b.X + b.Width / 2, b.Y + b.Height / 2);
    }
    var brightPx = Centre("bright");
    Check(brightPx.Red < 30 && brightPx.Green < 30 && brightPx.Blue < 30, $"121: filter brightness(0) paints black (pixel {brightPx})");
    var invertPx = Centre("invert");
    Check(Math.Abs(invertPx.Red - 204) <= 6 && Math.Abs(invertPx.Green - 153) <= 6 && Math.Abs(invertPx.Blue - 102) <= 6, $"121: filter invert() complements #336699 (pixel {invertPx})");
    var grayPx = Centre("gray");
    Check(grayPx.Red is >= 40 and <= 70 && grayPx.Green is >= 40 and <= 70 && grayPx.Blue is >= 40 and <= 70
        && Math.Max(grayPx.Red, Math.Max(grayPx.Green, grayPx.Blue)) - Math.Min(grayPx.Red, Math.Min(grayPx.Green, grayPx.Blue)) <= 8, $"121: filter grayscale() desaturates red (pixel {grayPx})");
    var fopPx = Centre("fop");
    Check(fopPx.Red > 240 && fopPx.Green is >= 100 and <= 160 && fopPx.Blue is >= 100 and <= 160, $"121: filter opacity() blends red over the page (pixel {fopPx})");
    var huePx = Centre("hue");
    Check(huePx.Red < 30 && huePx.Green is >= 95 and <= 125 && huePx.Blue is >= 95 and <= 125, $"121: filter hue-rotate(180deg) turns red toward teal (pixel {huePx})");
    var sepiaPx = Centre("sepia");
    Check(Math.Abs(sepiaPx.Red - 100) <= 12 && Math.Abs(sepiaPx.Green - 89) <= 12 && Math.Abs(sepiaPx.Blue - 69) <= 12, $"121: filter sepia() warms red (pixel {sepiaPx})");
    var contrastPx = Centre("contrast");
    Check(contrastPx.Red is >= 110 and <= 146 && contrastPx.Green is >= 110 and <= 146 && contrastPx.Blue is >= 110 and <= 146, $"121: filter contrast(0) paints mid grey (pixel {contrastPx})");
    var dropBox = BoxOf("drop");
    var dropPx = Centre("drop");
    var dropShadowPx = PixelAt(dropBox.X + dropBox.Width + 5, dropBox.Y + dropBox.Height / 2);
    Check(dropPx.Red > 200 && dropPx.Green < 80 && dropPx.Blue < 80, $"121: the drop-shadow source keeps its colour (pixel {dropPx})");
    Check(dropShadowPx.Green > 200 && dropShadowPx.Red < 80 && dropShadowPx.Blue < 80, $"121: filter drop-shadow() paints the offset silhouette (pixel {dropShadowPx})");
    var blurPx = Centre("blur");
    Check(blurPx.Red > 200, $"121: filter blur() keeps the group's content (pixel {blurPx})");
    var clipBox = BoxOf("clip25");
    var clipInPx = Centre("clip25");
    var clipOutPx = PixelAt(clipBox.X + 5, clipBox.Y + clipBox.Height / 2);
    Check(clipOutPx.Red > 200 && clipOutPx.Green > 200 && clipOutPx.Blue > 200, $"121: clip-path inset(25%) leaves the outer ring unpainted (pixel {clipOutPx})");
    Check(clipInPx.Green > 140 && clipInPx.Red < 60 && clipInPx.Blue < 60, $"121: clip-path inset(25%) keeps the middle (pixel {clipInPx})");
    var clip50Px = Centre("clip50");
    Check(clip50Px.Red > 200 && clip50Px.Green > 200 && clip50Px.Blue > 200, $"121: clip-path inset(50%) clips the whole box (pixel {clip50Px})");
    var polyBox = BoxOf("poly");
    var polyInPx = PixelAt(polyBox.X + 10, polyBox.Y + 30);
    var polyOutPx = PixelAt(polyBox.X + 90, polyBox.Y + 35);
    Check(polyInPx.Blue > 200 && polyInPx.Red < 60 && polyInPx.Green < 60, $"121: clip-path polygon() keeps the triangle (pixel {polyInPx})");
    Check(polyOutPx.Red > 200 && polyOutPx.Green > 200 && polyOutPx.Blue > 200, $"121: clip-path polygon() cuts outside the triangle (pixel {polyOutPx})");
    var cvHiddenBox = BoxOf("cvhidden");
    var cvHiddenPx = PixelAt(cvHiddenBox.X + cvHiddenBox.Width / 2, cvHiddenBox.Y + cvHiddenBox.Height / 2);
    Check(cvHiddenPx.Red > 200 && cvHiddenPx.Green > 200 && cvHiddenPx.Blue > 200, $"121: content-visibility:hidden paints nothing (pixel {cvHiddenPx})");
    var hiddenNodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == "cvhidden").Id;
    Check(fxLayout.Fragments.Any(f => f.SourceNodeId == hiddenNodeId && f.Text is null), "121: content-visibility:hidden keeps its layout box (layout cost unchanged)");
    var cvAutoPx = Centre("cvauto");
    Check(Math.Abs(cvAutoPx.Red - 0x12) <= 6 && Math.Abs(cvAutoPx.Green - 0x34) <= 6 && Math.Abs(cvAutoPx.Blue - 0x56) <= 6, $"121: content-visibility:auto paints normally (pixel {cvAutoPx})");
    var underBox = BoxOf("under");
    var clipHitBox = BoxOf("cliphit");
    Check(Math.Abs(clipHitBox.X - underBox.X) < 1 && Math.Abs(clipHitBox.Y - underBox.Y) < 1, "121: the clip hit-test overlay overlaps its link");
    Check(fxView.HitTestLink(underBox.X + 25, underBox.Y + 20) is null, "121: hit testing the kept half of a clipped box finds no link");
    Check(fxView.HitTestLink(underBox.X + 75, underBox.Y + 20) == "https://fx121.test/under", "121: hit testing the clipped-away half falls through to the link below");
    var under2Box = BoxOf("under2");
    var cvHitBox = BoxOf("cvhithide");
    Check(Math.Abs(cvHitBox.X - under2Box.X) < 1 && Math.Abs(cvHitBox.Y - under2Box.Y) < 1, "121: the hidden hit-test overlay overlaps its link");
    Check(fxView.HitTestLink(under2Box.X + 50, under2Box.Y + 20) == "https://fx121.test/under2", "121: hit testing a content-visibility:hidden box falls through to the link below");
    var flinkBox = BoxOf("flink");
    Check(fxView.HitTestLink(flinkBox.X + 50, flinkBox.Y + 20) == "https://fx121.test/flink", "121: a filtered link still resolves its target");
    var maskBox = BoxOf("maskbox");
    var maskLeftPx = PixelAt(maskBox.X + 10, maskBox.Y + 20);
    var maskRightPx = PixelAt(maskBox.X + 90, maskBox.Y + 20);
    Check(maskLeftPx.Red > 200 && maskLeftPx.Green < 80 && maskLeftPx.Blue < 80, $"121: mask-image gradient keeps the opaque end (pixel {maskLeftPx})");
    Check(maskRightPx.Red > 200 && maskRightPx.Green > 200 && maskRightPx.Blue > 200, $"121: mask-image gradient clears the transparent end (pixel {maskRightPx})");
    var maskLumBox = BoxOf("masklum");
    var maskLumLeftPx = PixelAt(maskLumBox.X + 10, maskLumBox.Y + 20);
    var maskLumRightPx = PixelAt(maskLumBox.X + 90, maskLumBox.Y + 20);
    Check(maskLumLeftPx.Red > 200 && maskLumLeftPx.Green < 80 && maskLumLeftPx.Blue < 80, $"121: luminance masking keeps the white end (pixel {maskLumLeftPx})");
    Check(maskLumRightPx.Red > 200 && maskLumRightPx.Green > 200 && maskLumRightPx.Blue > 200, $"121: luminance masking clears the black end (pixel {maskLumRightPx})");
    var visNodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == "vishide").Id;
    Check(fxLayout.Fragments.Any(f => f.SourceNodeId == visNodeId && f.Text is null), "121: visibility:hidden keeps its layout fragment (behaviour unchanged)");
    // Painter equivalence (Tier-3 reconciliation): the same
    // effect-bearing page rendered by the gated paint, the gate-free
    // snapshot paint (which reads the committed generation's plan)
    // and the culled paint must agree pixel for pixel. The page is
    // generated to clear the band-index fragment threshold, with a
    // filtered, a clipped, a masked and a content-visibility:hidden
    // row inside the compared cull region.
    //
    // Tranche-2 correction (Part A diagnosis, 2026-12-04): the
    // presence check used to demand BOTH a committed effects plan
    // AND a band index, so it failed by construction with
    // NCT_FRAG_INDEX=0 - even though the effects plan is built
    // independently of the index (BrowserPageView publishes
    // committedEffects from UsesEffects(styles) alone; verified on
    // the landed binary: with the index off the plan is present,
    // the snapshot path is entered under a proven gate hold, and
    // every pixel assertion passes). The checks below assert what
    // each regime actually means: the effects plan is present
    // whenever effects exist, in every regime; the index is
    // present exactly when enabled and the threshold is met. The
    // snapshot renders are also no longer selected by a fixed
    // delay behind a helper argument nothing used: the gate is
    // held by a busy evaluation and PROVEN held (a gated paint
    // blocks) before the snapshot renders run, so Paint can only
    // take the snapshot path.
    {
        var savedSnapshot121 = BrowserPageView.SnapshotPaintEnabled;
        try
        {
        var eqHtml = new System.Text.StringBuilder();
        eqHtml.Append("<style>body{background:#ffffff} .row{height:25px} .inv{filter:invert(1)} .blur{filter:blur(2px)} .clip{clip-path:inset(50% 0 0 0)} .hid{content-visibility:hidden} .mask{mask-image:linear-gradient(rgba(0,0,0,0) 0%, rgba(0,0,0,1) 100%)}</style>");
        for (var i = 0; i < 200; i++)
        {
            var cls = i == 100 ? "row blur" : i == 105 ? "row mask"
                : i % 10 == 3 ? "row inv" : i % 10 == 5 ? "row clip" : i % 10 == 7 ? "row hid" : "row";
            eqHtml.Append($"<div class=\"{cls}\" style=\"background:#336699\"><span>a</span><span>b</span><span>c{i}</span></div>");
        }
        using var eqView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await eqView.LoadBytesAsync(Encoding.UTF8.GetBytes(eqHtml.ToString()));
        await eqView.RunScriptsAsync();
        var eqLayout = eqView.Relayout(800, 600)!;
        var eqCapture = eqView.LayoutCaptureSnapshot;
        Check(eqLayout.Fragments.Count >= 1000 && eqCapture is { } eqCapFx && eqCapFx.Committed.Effects is not null,
            $"121: the equivalence page commits an effects plan ({eqLayout.Fragments.Count} fragments)");
        if (BrowserPageView.FragmentIndexEnabled)
            Check(eqCapture is { } eqCapIx && eqCapIx.Committed.FragmentIndex is not null,
                "121: the equivalence page commits a band index when the index is enabled");
        else
            Check(eqCapture is { } eqCapNoIx && eqCapNoIx.Committed.FragmentIndex is null,
                "121: the equivalence page commits no band index when the index is opted out (the effects plan above is unaffected)");
        var eqHeight = (int)Math.Ceiling(eqLayout.ContentHeight) + 20;
        SkiaSharp.SKBitmap RenderEq(SkiaSharp.SKRect? cull)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, eqHeight));
            eqView.Paint(surface.Canvas, 800, cull);
            using var img = surface.Snapshot();
            return SkiaSharp.SKBitmap.FromImage(img);
        }
        bool SameBitmap(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b) =>
            a.Width == b.Width && a.Height == b.Height && a.Bytes.SequenceEqual(b.Bytes);
        bool SameRegion(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b, int y0, int y1)
        {
            for (var y = y0; y < y1; y++)
                for (var x = 0; x < a.Width; x++)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
            return true;
        }
        using var eqOrdinary = RenderEq(null);
        BrowserPageView.SnapshotPaintEnabled = false;
        var eqHold = Task.Run(() => eqView.Evaluate("var __e = Date.now() + 5000; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
        var eqViewHoldEstablished = false;
        for (var attempt = 0; attempt < 40 && !eqViewHoldEstablished; attempt++)
        {
            var probe = Task.Run(() => eqView.Evaluate("1"));
            eqViewHoldEstablished = !probe.Wait(TimeSpan.FromMilliseconds(150));
        }
        Check(eqViewHoldEstablished, "121: the busy evaluation takes the engine gate (a trivial evaluation stops returning)");
        var eqProofPaint = Task.Run(() => RenderEq(null));
        Check(!eqProofPaint.Wait(TimeSpan.FromMilliseconds(600)),
            "121: the gate is verifiably held before the snapshot renders (a gated paint blocks behind the busy evaluation)");
        BrowserPageView.SnapshotPaintEnabled = true;
        var eqSnapWatch = System.Diagnostics.Stopwatch.StartNew();
        using var eqSnapshot = RenderEq(null);
        var eqCull = new SkiaSharp.SKRect(0, 2400, 800, 2700);
        using var eqSnapshotCulled = RenderEq(eqCull);
        eqSnapWatch.Stop();
        Check(eqSnapWatch.ElapsedMilliseconds < 4000,
            $"121: the snapshot renders complete while the gate is still held ({eqSnapWatch.ElapsedMilliseconds}ms), so they cannot have waited for the gate");
        Check(SameBitmap(eqOrdinary, eqSnapshot),
            "121: the snapshot paint renders the committed effects plan identically to the gated paint");
        await eqHold;
        using var eqProofBitmap = await eqProofPaint;
        Check(SameBitmap(eqOrdinary, eqProofBitmap),
            "121: the gated paint blocked by the hold recovers with identical pixels once the gate releases");
        using var eqIndexed = RenderEq(eqCull);
        Check(SameRegion(eqOrdinary, eqIndexed, 2400, 2700),
            "121: the culled paint (band index when enabled) renders effects identically inside the cull region");
        Check(SameRegion(eqOrdinary, eqSnapshotCulled, 2400, 2700),
            "121: the snapshot + culled paint renders effects identically inside the cull region");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot121; }
    }
    // Below-threshold equivalence (tranche 2, Part A): a page far
    // under the band-index fragment threshold commits an effects
    // plan but no index in EVERY regime, and its snapshot paint
    // must still match the gated paint - including a drop-shadow
    // that lands outside its fragment's border box, which the
    // culled paint must conservatively retain.
    {
        var savedSnapshot121b = BrowserPageView.SnapshotPaintEnabled;
        try
        {
        using var smView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await smView.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<style>body{background:#ffffff} .b{filter:blur(3px)} .d{filter:drop-shadow(30px 10px 0 #00cc00)}</style>" +
            "<div style=\"background:#336699;width:200px;height:60px\"></div>" +
            "<div class=\"b\" style=\"background:#cc0000;width:200px;height:60px\"></div>" +
            "<div class=\"d\" style=\"background:#0000cc;width:100px;height:60px\"></div><p>small effects page</p>"));
        await smView.RunScriptsAsync();
        var smLayout = smView.Relayout(800, 600)!;
        var smCapture = smView.LayoutCaptureSnapshot;
        Check(smLayout.Fragments.Count < 1000 && smCapture is { } smCapFx && smCapFx.Committed.Effects is not null,
            $"121: the below-threshold page commits an effects plan ({smLayout.Fragments.Count} fragments)");
        Check(smCapture is { } smCapIx && smCapIx.Committed.FragmentIndex is null,
            "121: the below-threshold page commits no band index (threshold not met, in either regime)");
        var smHeight = (int)Math.Ceiling(smLayout.ContentHeight) + 20;
        SkiaSharp.SKBitmap RenderSm(SkiaSharp.SKRect? cull)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, smHeight));
            smView.Paint(surface.Canvas, 800, cull);
            using var img = surface.Snapshot();
            return SkiaSharp.SKBitmap.FromImage(img);
        }
        bool SameSm(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b) =>
            a.Width == b.Width && a.Height == b.Height && a.Bytes.SequenceEqual(b.Bytes);
        using var smOrdinary = RenderSm(null);
        BrowserPageView.SnapshotPaintEnabled = false;
        var smHold = Task.Run(() => smView.Evaluate("var __e = Date.now() + 4000; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
        var smViewHoldEstablished = false;
        for (var attempt = 0; attempt < 40 && !smViewHoldEstablished; attempt++)
        {
            var probe = Task.Run(() => smView.Evaluate("1"));
            smViewHoldEstablished = !probe.Wait(TimeSpan.FromMilliseconds(150));
        }
        Check(smViewHoldEstablished, "121: the busy evaluation takes the engine gate (a trivial evaluation stops returning)");
        var smProof = Task.Run(() => RenderSm(null));
        Check(!smProof.Wait(TimeSpan.FromMilliseconds(600)),
            "121: the gate is verifiably held before the below-threshold snapshot render (a gated paint blocks)");
        BrowserPageView.SnapshotPaintEnabled = true;
        using var smSnapshot = RenderSm(null);
        var smCull = new SkiaSharp.SKRect(0, 125, 800, 195);
        using var smSnapshotCulled = RenderSm(smCull);
        Check(SameSm(smOrdinary, smSnapshot),
            "121: the below-threshold snapshot paint renders the effects plan identically to the gated paint");
        await smHold;
        using var smProofBitmap = await smProof;
        Check(SameSm(smOrdinary, smProofBitmap),
            "121: the below-threshold gated paint blocked by the hold recovers with identical pixels");
        var smShadowOrd = smOrdinary.GetPixel(120, 150);
        var smShadowSnap = smSnapshotCulled.GetPixel(120, 150);
        Check(smShadowOrd.Green > 180 && smShadowOrd.Red < 80 && smShadowOrd.Blue < 80,
            $"121: the drop-shadow paints beyond the border box in the gated paint (pixel {smShadowOrd})");
        Check(smShadowSnap.Green > 180 && smShadowSnap.Red < 80 && smShadowSnap.Blue < 80,
            $"121: the drop-shadow beyond the border box survives the culled snapshot paint (pixel {smShadowSnap})");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot121b; }
    }
    Console.WriteLine("Browser visual-effects checks passed");
}
else Console.WriteLine("121: skipped (no Lexbor/JSC)");

// ---- 122. requestAnimationFrame / cancelAnimationFrame
// (YouTube parity programme, phase 8, DOM-bindings cluster).
// Callbacks are page tasks on the execution owner; the frame
// clock is the view's animation clock (the same injectable
// TimeProvider that samples CSS/WAAPI animations), and a frame
// is driven by the view's presentation pulse - in checks the
// pulse is fired explicitly (PulseAnimationFrame) after the
// ManualClock advances, so no real time is involved.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var rafFetch = new Dom8Fetcher();
    using var rafView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), rafFetch), rafFetch, pageCapabilities: networkGrant);
    var rafClock = new ManualClock();
    rafView.SetAnimationClock(rafClock);
    await rafView.NavigateAsync(new Uri("https://dom8.test/raf"));
    await rafView.RunScriptsAsync();
    string REv(string s) => rafView.Evaluate(s) as string ?? "";
    bool RB(string s) => REv(s) == "yes";
    string RProbe(string expr) => REv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");
    async Task<bool> RUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)rafView.Evaluate(expr) == true) return true; } catch { }
            rafView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    Check(RB("typeof requestAnimationFrame === 'function' && typeof cancelAnimationFrame === 'function' ? 'yes' : 'no'"), "122: requestAnimationFrame and cancelAnimationFrame exist");
    rafView.Evaluate("window.__raf = []; window.__ts = []; window.__id1 = requestAnimationFrame(function (t) { __raf.push('a'); __ts.push(t); }); window.__id2 = requestAnimationFrame(function (t) { __raf.push('b'); __ts.push(t); }); 'ok'");
    Check(RB("typeof __id1 === 'number' && __id1 > 0 && __id2 > __id1 ? 'yes' : 'no'"), "122: rAF returns increasing numeric ids");
    Check(RB("__raf.length === 0 ? 'yes' : 'no'"), "122: callbacks do not run synchronously or without a frame");
    rafClock.Advance(TimeSpan.FromMilliseconds(50));
    rafView.PulseAnimationFrame();
    Check(await RUntil("__raf.length === 2"), "122: callbacks run when the frame pulses");
    Check(RB("__raf.join(',') === 'a,b' ? 'yes' : 'no'"), "122: callbacks run in registration order");
    Check(RB("__ts.length === 2 && __ts[0] === 50 && __ts[1] === 50 ? 'yes' : 'no'"), "122: one frame shares one timestamp, taken from the animation clock");
    rafView.Evaluate("window.__ts2 = 0; requestAnimationFrame(function (t) { __ts2 = t; __raf.push('c'); }); 'ok'");
    rafClock.Advance(TimeSpan.FromMilliseconds(30));
    rafView.PulseAnimationFrame();
    Check(await RUntil("__raf.length === 3") && RB("__ts2 === 80 ? 'yes' : 'no'"), "122: frame timestamps are monotonic with the animation clock");
    rafView.Evaluate("window.__defer = []; requestAnimationFrame(function () { __defer.push('outer'); requestAnimationFrame(function () { __defer.push('inner'); }); }); 'ok'");
    rafView.PulseAnimationFrame();
    Check(await RUntil("__defer.length === 1") && RB("__defer.join(',') === 'outer' ? 'yes' : 'no'"), "122: a callback registered during a frame defers to the next frame");
    rafView.PulseAnimationFrame();
    Check(await RUntil("__defer.length === 2"), "122: the deferred callback runs on the next frame");
    rafView.Evaluate("window.__cx = []; window.__cxId = requestAnimationFrame(function () { __cx.push('x'); }); cancelAnimationFrame(__cxId); requestAnimationFrame(function () { __cx.push('y'); }); 'ok'");
    rafView.PulseAnimationFrame();
    Check(await RUntil("__cx.length === 1") && RB("__cx[0] === 'y' ? 'yes' : 'no'"), "122: a cancelled callback never runs");
    Check(RProbe("cancelAnimationFrame(999999)") != "ERR:TypeError" && RProbe("cancelAnimationFrame(__id1)") != "ERR:TypeError", "122: cancelling an unknown or spent id is a no-op");
    // Retirement: a callback registered by a document that is then
    // replaced must never fire, and delivery must not crash.
    rafView.Evaluate("localStorage.removeItem('rafRetired'); requestAnimationFrame(function () { localStorage.setItem('rafRetired', 'fired'); }); 'ok'");
    await rafView.NavigateAsync(new Uri("https://dom8.test/raf-b"));
    await rafView.RunScriptsAsync();
    rafView.PulseAnimationFrame();
    for (var i = 0; i < 30; i++) { rafView.PumpScriptTasks(); await Task.Delay(10); }
    Check(REv("localStorage.getItem('rafRetired')") is var retired && retired is null or "", "122: no delivery to a retired document (and no crash)");
}
else Console.WriteLine("122: skipped (no Lexbor/JSC)");

// ---- 123. NodeFilter, document.createTreeWalker and
// document.createNodeIterator (phase 8). Implemented over the
// live DOM surface, so traversal observes mutations as they
// happen; the walker's REJECT prunes a subtree while the
// iterator's REJECT only skips the node (the spec difference).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var twFetch = new Dom8Fetcher();
    using var twView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), twFetch), twFetch, pageCapabilities: networkGrant);
    await twView.NavigateAsync(new Uri("https://dom8.test/walk"));
    await twView.RunScriptsAsync();
    string TEv(string s) => twView.Evaluate(s) as string ?? "";
    bool TB(string s) => TEv(s) == "yes";
    Check(TB("typeof NodeFilter === 'object' && NodeFilter.FILTER_ACCEPT === 1 && NodeFilter.FILTER_REJECT === 2 && NodeFilter.FILTER_SKIP === 3 ? 'yes' : 'no'"), "123: NodeFilter result constants");
    Check(TB("NodeFilter.SHOW_ELEMENT === 1 && NodeFilter.SHOW_ATTRIBUTE === 2 && NodeFilter.SHOW_TEXT === 4 && NodeFilter.SHOW_COMMENT === 128 && NodeFilter.SHOW_DOCUMENT === 256 && NodeFilter.SHOW_DOCUMENT_FRAGMENT === 1024 && NodeFilter.SHOW_ALL === 4294967295 ? 'yes' : 'no'"), "123: NodeFilter SHOW_* constants");
    Check(TB("typeof document.createTreeWalker === 'function' && typeof document.createNodeIterator === 'function' ? 'yes' : 'no'"), "123: createTreeWalker and createNodeIterator exist");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,b,c,d' ? 'yes' : 'no'; })()"), "123: walker visits elements in document order, root included");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ALL); var names = []; var n; while ((n = w.nextNode())) names.push(n.nodeName); return names.join(',') === 'DIV,P,#text,B,#text,#text,#comment,P,#text,SPAN' ? 'yes' : 'no'; })()"), "123: SHOW_ALL walker visits text and comment nodes in order");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_TEXT); var texts = []; var n; while ((n = w.nextNode())) texts.push(n.data); return texts.join(',') === 'one,bold,two,three' ? 'yes' : 'no'; })()"), "123: whatToShow masks node types (SHOW_TEXT)");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, function (n) { return n.id === 'a' ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT; }); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,c,d' ? 'yes' : 'no'; })()"), "123: a function filter's FILTER_REJECT prunes the subtree");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, { acceptNode: function (n) { return n.id === 'b' ? NodeFilter.FILTER_SKIP : NodeFilter.FILTER_ACCEPT; } }); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,c,d' ? 'yes' : 'no'; })()"), "123: an {acceptNode} object filter's FILTER_SKIP skips one node");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var first = w.nextNode(); var a = w.nextNode(); var fc = w.firstChild(); var back = w.parentNode(); return first.id === 'root' && a.id === 'a' && fc.id === 'b' && back.id === 'a' && w.currentNode.id === 'a' ? 'yes' : 'no'; })()"), "123: walker firstChild/parentNode navigation and currentNode");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var n; while ((n = w.nextNode())) {} var prev = w.previousNode(); var prev2 = w.previousNode(); return prev.id === 'c' && prev2.id === 'b' ? 'yes' : 'no'; })()"), "123: walker previousNode walks back from the end");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var ids = []; var n; while ((n = it.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,b,c,d' ? 'yes' : 'no'; })()"), "123: NodeIterator visits elements in document order");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, function (n) { return n.id === 'a' ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT; }); var ids = []; var n; while ((n = it.nextNode())) ids.push(n.id); return ids.join(',') === 'root,b,c,d' ? 'yes' : 'no'; })()"), "123: NodeIterator FILTER_REJECT skips the node only, not its subtree");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); it.nextNode(); it.nextNode(); var back = it.previousNode(); return back.id === 'root' && it.referenceNode.id === 'root' ? 'yes' : 'no'; })()"), "123: NodeIterator previousNode and referenceNode");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); w.nextNode(); w.nextNode(); var extra = document.createElement('i'); extra.id = 'e'; document.getElementById('root').appendChild(extra); document.getElementById('c').remove(); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'b,d,e' ? 'yes' : 'no'; })()"), "123: walker is live against DOM mutation (append seen, removal skipped)");
}
else Console.WriteLine("123: skipped (no Lexbor/JSC)");

// ---- 124. performance.timing (phase 8; the performance object
// itself is section 83's). The legacy PerformanceTiming fields
// are populated from the navigation pipeline's real stage
// milestones (fetch start/end, parse start/end, scripts end);
// milestones the pipeline does not produce (redirect, DNS,
// connect, request start, response start, unload) read 0 - see
// the phase-8 ledger record. Epoch milliseconds, integers.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ptFetch = new Dom8Fetcher();
    using var ptView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ptFetch), ptFetch, pageCapabilities: networkGrant);
    await ptView.NavigateAsync(new Uri("https://dom8.test/timing"));
    await ptView.RunScriptsAsync();
    string PEv(string s) => ptView.Evaluate(s) as string ?? "";
    bool PB(string s) => PEv(s) == "yes";
    Check(PB("typeof performance.timing === 'object' && performance.timing !== null ? 'yes' : 'no'"), "124: performance.timing exists");
    Check(PB("performance.timing.navigationStart > 0 && performance.timing.navigationStart === performance.timeOrigin ? 'yes' : 'no'"), "124: navigationStart is the epoch timeOrigin");
    Check(PB("performance.timing.fetchStart >= performance.timing.navigationStart && performance.timing.responseEnd >= performance.timing.fetchStart ? 'yes' : 'no'"), "124: fetch milestones are ordered and populated");
    Check(PB("performance.timing.domLoading >= performance.timing.responseEnd && performance.timing.domInteractive >= performance.timing.domLoading && performance.timing.domComplete >= performance.timing.domInteractive ? 'yes' : 'no'"), "124: DOM milestones are ordered and populated");
    Check(PB("performance.timing.loadEventStart >= performance.timing.domComplete && performance.timing.loadEventEnd >= performance.timing.loadEventStart && performance.timing.loadEventEnd > 0 ? 'yes' : 'no'"), "124: load-event milestones close the chain");
    Check(PB("performance.timing.redirectStart === 0 && performance.timing.redirectEnd === 0 && performance.timing.domainLookupStart === 0 && performance.timing.domainLookupEnd === 0 && performance.timing.connectStart === 0 && performance.timing.connectEnd === 0 && performance.timing.secureConnectionStart === 0 && performance.timing.requestStart === 0 && performance.timing.responseStart === 0 && performance.timing.unloadEventStart === 0 && performance.timing.unloadEventEnd === 0 ? 'yes' : 'no'"), "124: milestones the pipeline does not produce read 0 (no fabricated values)");
    Check(PB("(function(){ var t = performance.timing; var f = ['navigationStart','fetchStart','responseEnd','domLoading','domInteractive','domComplete','loadEventStart','loadEventEnd']; return f.every(function (k) { return Number.isInteger(t[k]); }) ? 'yes' : 'no'; })()"), "124: timing values are integer epoch milliseconds");
}
else Console.WriteLine("124: skipped (no Lexbor/JSC)");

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

// ---- 126. WOFF2 webfont decoding (YouTube parity programme,
// phase 8, item 5). This Skia build's SKTypeface.FromData decodes
// neither WOFF2 nor WOFF1 (phase 5: every @font-face fetch on
// youtube.com failed "the font data did not decode" - Roboto and
// YouTube Sans, 135 failure lines), so WebFontDecode converts
// both to sfnt first (Woff2Decoder: full glyf/loca triplet
// reconstruction + hmtx transform; Woff1Decoder: per-table
// zlib), detected by signature, at both decode sites (the
// @font-face collection in BrowserPageView and PageFontBridge
// for the Font Loading API). Fixtures are REAL fonts in the
// Checks project's Fonts folder: Ahem (WOFF2 2188 bytes, WOFF1,
// TTF - Ahem's metric is definitional: every glyph advances
// exactly 1em) and Roboto latin (WOFF2 from fonts.gstatic.com
// plus the same family's full TTF, whose measurements the
// decoded WOFF2 must match exactly).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var w2Fetch = new Woff2126Fetcher();
    using var w2View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), w2Fetch), w2Fetch, networkGrant);
    await w2View.NavigateAsync(new Uri("https://woff2.test/"));
    await w2View.RunScriptsAsync();
    async Task<bool> WUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)w2View.Evaluate(expr) == true) return true; } catch { }
            w2View.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    async Task<string?> WStr(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            w2View.PumpScriptTasks();
            if (w2View.Evaluate(expr) is string s) return s;
            await Task.Delay(10);
        }
        return null;
    }
    // The CSS @font-face faces land in the background: wait
    // until document.fonts reports the WOFF2 faces loaded BEFORE
    // measuring (both paragraphs of a pair share the same
    // fallback face until then, so width convergence alone
    // cannot prove registration).
    var w2Landed = await WUntil("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['AhemW2'] === 'loaded' && m['RobotoW2'] === 'loaded' && m['MisW2'] === 'loaded'; })()");
    var w2Layout = w2View.Relayout(600, 300)!;
    double WWidth(int idx)
    {
        var ps = w2View.Document!.Descendants(w2View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
        var tid = ps[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return w2Layout.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
    }
    Check(Math.Abs(WWidth(0) - WWidth(1)) < 0.01, $"126: a WOFF2-only @font-face registers through the CSS path and measures like its TTF twin (woff2 {WWidth(0)} vs ttf {WWidth(1)})");
    Check(Math.Abs(WWidth(0) - 32) < 0.01, $"126: the decoded Ahem face keeps its known metric - 'XX' at 16px measures exactly 32 (got {WWidth(0)})");
    Check(Math.Abs(WWidth(2) - WWidth(3)) < 0.01, $"126: decoded Roboto (WOFF2) measures exactly like the same family's TTF (woff2 {WWidth(2)} vs ttf {WWidth(3)})");
    Check(w2Landed,
        "126: document.fonts reports the WOFF2 faces loaded, including one whose format() label lies (signature detection)");
    Check((bool?)w2View.Evaluate("document.fonts.check('16px RobotoW2')") == true, "126: document.fonts.check() is true for the decoded Roboto face");
    Check(!w2View.StyleDiagnostics.Any(d => d.Contains("@font-face") && (d.Contains("AhemW2") || d.Contains("RobotoW2") || d.Contains("MisW2"))),
        "126: no @font-face diagnostics for the decodable WOFF2 faces");
    Check(w2View.StyleDiagnostics.Any(d => d.Contains("BrokenW2") && d.Contains("did not decode")),
        "126: a truncated WOFF2 @font-face produces the honest 'did not decode' diagnostic");
    Check(await WUntil("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['BrokenW2'] === 'error'; })()"),
        "126: the truncated WOFF2 face settles to status error (no crash, page intact)");
    // Font Loading API paths (PageFontBridge decode site).
    w2View.Evaluate("window.__api = {}; fetch('ahem.woff2').then(function(r){ return r.arrayBuffer(); }).then(function(buf){ var f = new FontFace('ApiW2', buf); document.fonts.add(f); return f.load(); }).then(function(f){ window.__api.w2 = f.status; }, function(e){ window.__api.w2 = 'rejected:' + e.name; }); fetch('ahem.woff').then(function(r){ return r.arrayBuffer(); }).then(function(buf){ var f = new FontFace('ApiW1', buf); document.fonts.add(f); return f.load(); }).then(function(f){ window.__api.w1 = f.status; }, function(e){ window.__api.w1 = 'rejected:' + e.name; }); fetch('ahem.ttf').then(function(r){ return r.arrayBuffer(); }).then(function(buf){ var f = new FontFace('ApiTtf', buf); document.fonts.add(f); return f.load(); }).then(function(f){ window.__api.ttf = f.status; }, function(e){ window.__api.ttf = 'rejected:' + e.name; }); 'ok'");
    Check(await WStr("window.__api.w2") == "loaded", "126: a FontFace built from WOFF2 bytes reaches status loaded via the Font Loading API");
    Check((bool?)w2View.Evaluate("document.fonts.check('16px ApiW2')") == true, "126: check() is true for the API-loaded WOFF2 face");
    Check(await WStr("window.__api.w1") == "loaded", "126: a FontFace built from WOFF1 bytes loads (WOFF1 converts too - this Skia build decodes neither natively)");
    Check(await WStr("window.__api.ttf") == "loaded", "126: a FontFace built from plain TTF bytes still loads (existing path unregressed)");
    w2View.Evaluate("window.__bad = {}; fetch('corrupt.woff2').then(function(r){ return r.arrayBuffer(); }).then(function(buf){ var f = new FontFace('ApiBad', buf); document.fonts.add(f); return f.load(); }).then(function(f){ window.__bad.trunc = f.status; }, function(e){ window.__bad.trunc = 'rejected'; }); var junk = new FontFace('ApiJunk', new ArrayBuffer(16)); document.fonts.add(junk); junk.load().then(function(f){ window.__bad.junk = f.status; }, function(e){ window.__bad.junk = 'settled'; }); 'ok'");
    Check(await WUntil("window.__bad.trunc !== undefined && window.__bad.junk !== undefined"), "126: corrupt WOFF2 and garbage font bytes settle their load() promises (no hang, no crash)");
    Check(await WUntil("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['ApiBad'] === 'error' && m['ApiJunk'] === 'error'; })()"),
        "126: corrupt WOFF2 and garbage faces end at status error, not loaded");
}
else Console.WriteLine("126: skipped (no Lexbor/JSC)");
// ---- 127. Non-finite CSS lengths never reach layout (YouTube
// parity programme, phase 8, item 6; blocker 7). The watch page
// crashed layout with ArgumentException "Available width must be
// finite and nonnegative" from IntrinsicWidths.FitContent: the
// player script writes inline styles from measurements it takes
// (div#player-api carries style="width: NaNpx; height: NaNpx" and
// the <video> carries top: NaNpx) and NCT's length parser accepted
// them, because CssLength.Parse used double.TryParse, which parses
// the .NET spellings "NaN"/"Infinity" (and overflow literals like
// 1e999) that the CSS number grammar does not have. The NaN width
// poisoned the subtree (a width:100% child, a position:relative
// wrapper) until a positioned descendant's shrink-to-fit called
// FitContent(NaN). The fix is at the value boundary in CssValues:
// non-finite numbers are invalid lengths (the declaration is
// dropped, per CSS error handling) and a resolution that overflows
// to a non-finite result is unresolvable (null = property unset).
// The fixture below is the reduction of the watch-page chain.
if (LexborHtmlParser.IsAvailable)
{
    using var nanView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await nanView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width: 800px\">"
        + "<div id=\"bad\" style=\"width: NaNpx; height: NaNpx; margin-left: NaNpx\">"
        + "<div style=\"width: 100%\">"
        + "<div style=\"position: relative\">"
        + "<div id=\"abs\" style=\"position: absolute\">hello</div>"
        + "</div></div></div>"
        + "<div id=\"huge\" style=\"width: 1e999px\"></div>"
        + "</div>"));
    Nct.Layout.Browser.LayoutResult? nanLayout = null;
    Exception? nanError = null;
    try { nanLayout = nanView.Relayout(1280, 800); } catch (Exception ex) { nanError = ex; }
    Check(nanError is null && nanLayout is not null,
        "127: the NaN-width reduction fixture lays out without throwing (was: ArgumentException from FitContent)");
    var nanDoc = nanView.Document!;
    double NanWidth(string id)
    {
        var node = nanDoc.Descendants(nanDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
        return nanLayout!.Fragments.First(f => f.SourceNodeId == node.Id).BorderBox.Width;
    }
    Check(Math.Abs(NanWidth("bad") - 800) < 0.01,
        "127: width: NaNpx is dropped as an invalid declaration - the box takes its auto width (fills the 800px containing block, NaN margin dropped to 0)");
    var absWidth = NanWidth("abs");
    Check(double.IsFinite(absWidth) && absWidth > 0,
        "127: the positioned descendant of the NaN subtree shrink-wraps to a finite fit-content width instead of throwing");
    Check(Math.Abs(NanWidth("huge") - 800) < 0.01,
        "127: width: 1e999px (a literal that overflows double) is likewise invalid - the box takes its auto width");
    Check(!CssLength.TryParse("NaNpx", out _) && !CssLength.TryParse("Infinitypx", out _) && !CssLength.TryParse("-Infinitypx", out _),
        "127: CssLength rejects the NaN/Infinity spellings outright");
    Check(!CssCalc.TryParse("calc(1e999px * 2)", out _) && !CssCalc.TryParse("NaNpx", out _),
        "127: CssCalc rejects overflow literals inside calc and NaN lengths");
    Check(CssLength.TryParse("50%", out var pct127) && pct127.Resolve(new CssLengthContext(16, 16, double.PositiveInfinity, 1280, 800)) is null
        && CssLength.TryParse("10px", out var ten127) && ten127.Resolve(new CssLengthContext(16, 16, 800, 1280, 800)) == 10,
        "127: a percentage resolved against a non-finite base is unresolvable rather than non-finite; ordinary lengths still resolve");
}
else Console.WriteLine("127: skipped (no Lexbor)");

// ---- 128. @supports evaluation (YouTube parity programme,
// phase 8, item 7; blocker 8, supports half). @supports blocks
// used to fall into the skipped at-rule path, so their rules never
// entered the cascade at all. Now the condition is evaluated once
// at parse time against the engine's own implementation registry
// (CssSupports: the census of properties and value forms the
// consumers actually implement) and recorded on each rule
// (CssRule.Supports); the cascade applies a supports-conditioned
// rule only when the recorded verdict is satisfied, composing with
// @media exactly the way @media nesting composes. @container stays
// OUT of scope and degrades exactly as before (skipped with its
// diagnostic), pinned below.
{
    static (BrowserDocument Doc, string DivId) SupportsDoc()
    {
        var doc = new BrowserDocument();
        var body = doc.CreateElement("body");
        doc.Insert(doc.DocumentNode, body);
        var div = doc.CreateElement("div");
        doc.Insert(body, div);
        return (doc, div.Id);
    }
    static string? SupportsWidth(string css)
    {
        var (doc, divId) = SupportsDoc();
        var sheet = CssStylesheetParser.Parse(css);
        var styles = Cascade.Compute(doc, sheet);
        return styles[divId].Get("width");
    }
    Check(SupportsWidth("@supports (display: flex) { div { width: 111px } }") == "111px",
        "128: @supports with a supported property+value applies its rules");
    Check(SupportsWidth("@supports (display: flow-root) { div { width: 111px } }") is null,
        "128: a display value the engine does not implement (flow-root) does not apply - the value form decides, not just the property");
    Check(SupportsWidth("@supports (position: sticky) { div { width: 111px } }") is null
        && SupportsWidth("@supports (position: fixed) { div { width: 111px } }") == "111px",
        "128: position: sticky (parsed but never positioned) is unsupported while position: fixed applies");
    Check(SupportsWidth("@supports (unknown-prop-xyz: 1) { div { width: 111px } }") is null,
        "128: an unknown property does not apply");
    Check(SupportsWidth("@supports (-webkit-line-clamp: 2) { div { width: 111px } }") is null,
        "128: -webkit-line-clamp (queried by YouTube's CSS) is not implemented and does not apply");
    Check(SupportsWidth("@supports (width: NaNpx) { div { width: 111px } }") is null
        && SupportsWidth("@supports (width: calc(100% - 10px)) { div { width: 111px } }") == "111px",
        "128: a length value form the parser rejects (NaNpx) is unsupported; a calc() length is supported");
    Check(SupportsWidth("@supports not (display: flex) { div { width: 111px } }") is null
        && SupportsWidth("@supports not (unknown-prop-xyz: 1) { div { width: 111px } }") == "111px",
        "128: not negates the term");
    Check(SupportsWidth("@supports (display: flex) and (width: 10px) { div { width: 111px } }") == "111px"
        && SupportsWidth("@supports (display: flex) and (unknown-prop-xyz: 1) { div { width: 111px } }") is null,
        "128: and requires every term");
    Check(SupportsWidth("@supports (unknown-prop-xyz: 1) or (display: flex) { div { width: 111px } }") == "111px",
        "128: or requires only one term");
    Check(SupportsWidth("@supports selector(.a > .b) { div { width: 111px } }") == "111px"
        && SupportsWidth("@supports selector(div >> p) { div { width: 111px } }") is null,
        "128: selector(...) is answered by the selector parser's actual support");
    Check(SupportsWidth("@supports (display: flex) { @supports (position: fixed) { div { width: 111px } } }") == "111px"
        && SupportsWidth("@supports (display: flex) { @supports (position: sticky) { div { width: 111px } } }") is null,
        "128: nested @supports AND-composes");
    Check(SupportsWidth("@media screen { @supports (display: flex) { div { width: 111px } } }") == "111px"
        && SupportsWidth("@media (max-width: 10px) { @supports (display: flex) { div { width: 111px } } }") is null
        && SupportsWidth("@supports (display: flex) { @media (max-width: 10px) { div { width: 111px } } }") is null
        && SupportsWidth("@supports (display: flex) { @media screen { div { width: 111px } } }") == "111px",
        "128: @supports inside @media and @media inside @supports compose (both conditions must hold)");
    var recorded = CssStylesheetParser.Parse("@supports (display: flex) { div { width: 1px } } @supports (unknown-x: 1) { div { width: 2px } }");
    Check(recorded.Rules.Count == 2 && recorded.Rules[0].Supports is { Satisfied: true } && recorded.Rules[1].Supports is { Satisfied: false }
        && recorded.Rules[0].Supports!.Text.Contains("display"),
        "128: the condition text and verdict are recorded on each rule for inspection");
    Check(recorded.Diagnostics.Any(d => d.Contains("@supports condition not satisfied")),
        "128: an unsatisfied @supports leaves a diagnostic on the sheet");
    var containerSheet = CssStylesheetParser.Parse("@container (min-width: 100px) { div { width: 55px } } div { width: 66px }");
    var (cDoc, cDivId) = SupportsDoc();
    Check(containerSheet.Rules.Count == 1 && Cascade.Compute(cDoc, containerSheet)[cDivId].Get("width") == "66px"
        && containerSheet.Diagnostics.Any(d => d.Contains("@container") && d.Contains("not evaluated")),
        "128: @container still degrades exactly as before - block skipped with its diagnostic, no rules, no misparsing of what follows");
}



// ---- 129. HTMLTemplateElement, document.implementation /
// createHTMLDocument, importNode/adoptNode (tranche 2, Part B).
// Template contents live in the facade store as an inert
// fragment that is never a child of the template element, so
// parsing, script execution, layout and custom-element upgrade
// all skip them until the content is cloned or stamped into the
// tree. Detached documents are independent documents over the
// same store with JS-level ownership (DomBindings).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tplFetch = new Tpl129Fetcher();
    using var tplView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tplFetch), tplFetch, pageCapabilities: networkGrant);
    await tplView.NavigateAsync(new Uri("https://tpl129.test/page"));
    await tplView.RunScriptsAsync();
    string TEv129(string s) => tplView.Evaluate(s) as string ?? "";
    bool TB129(string s) => TEv129(s) == "yes";
    Check(TB129("typeof HTMLTemplateElement === 'function' && typeof DocumentFragment === 'function' && document.createElement('template') instanceof HTMLTemplateElement && (document.createElement('div') instanceof HTMLTemplateElement) === false ? 'yes' : 'no'"),
        "129: HTMLTemplateElement and DocumentFragment are real interfaces (instanceof identity)");
    Check(TB129("(function(){ var tpl = document.getElementById('tpl'); return tpl instanceof HTMLTemplateElement && tpl.content instanceof DocumentFragment && tpl.content.nodeType === 11 && tpl.content === tpl.content ? 'yes' : 'no'; })()"),
        "129: a parsed template's content is a stable DocumentFragment (nodeType 11)");
    Check(TB129("(function(){ var tpl = document.getElementById('tpl'); return tpl.childNodes.length === 0 && tpl.content.childNodes.length === 3 && tpl.content.querySelector('.in').textContent === 'hello' && document.querySelector('.in') === null ? 'yes' : 'no'; })()"),
        "129: parsed template contents are content, not children (unreachable from the document, reachable from content)");
    Check(TB129("typeof window.__tplScriptRan === 'undefined' ? 'yes' : 'no'"),
        "129: a script inside template content does not execute");
    var tplLayout = tplView.Relayout(800, 600)!;
    Check(!tplLayout.Fragments.Any(f => f.Text is not null && f.Text.Contains("hello")),
        "129: template content produces no layout fragments (not rendered)");
    Check(tplLayout.Fragments.Any(f => f.Text is not null && f.Text.Contains("after")),
        "129: the ordinary sibling after the templates renders normally");
    tplView.Evaluate("window.__ctor = 0; window.__conn = 0; window.XTpl = class extends HTMLElement { constructor() { super(); window.__ctor++; } connectedCallback() { window.__conn++; } }; customElements.define('x-tpl', window.XTpl);");
    Check(TB129("(function(){ var n = document.getElementById('tpl').content.childNodes.length; return n === 3 && window.__ctor === 0 && window.__conn === 0 ? 'yes' : 'no'; })()"),
        "129: wrapping template content does not upgrade its custom elements (no constructor, no callbacks while inert)");
    tplView.Evaluate("document.getElementById('host').appendChild(document.getElementById('tpl').content); 'stamped'");
    Check(TB129("(function(){ var stamped = document.getElementById('host').querySelector('.in'); return stamped !== null && stamped.textContent === 'hello' ? 'yes' : 'no'; })()"),
        "129: stamping content inserts its children into the host");
    Check(TB129("document.getElementById('tpl').content.childNodes.length === 0 ? 'yes' : 'no'"),
        "129: stamping empties the template content");
    Check(TB129("window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'"),
        "129: the stamped custom element upgrades and connects exactly once, at stamping time");
    Check(TB129("typeof window.__tplScriptRan === 'undefined' ? 'yes' : 'no'"),
        "129: the stamped content's script does not run");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var deep = t.cloneNode(true); var shallow = t.cloneNode(false); return deep !== t && deep.content !== t.content && deep.content.querySelector('#p2').textContent === 'second' && shallow.content.childNodes.length === 0 && t.content.childNodes.length === 1 ? 'yes' : 'no'; })()"),
        "129: cloneNode(true) clones template contents into the clone's own fragment; cloneNode(false) leaves them empty");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var before = t.innerHTML.indexOf('second') >= 0 && t.textContent === 'second' && t.childNodes.length === 0; t.innerHTML = '<b id=\"nb\">new</b>'; return before && t.content.querySelector('#nb') !== null && t.content.childNodes.length === 1 && t.textContent === 'new' && t.childNodes.length === 0 ? 'yes' : 'no'; })()"),
        "129: a template's innerHTML and textContent operate on its contents");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var i = document.createElement('i'); i.id = 'appended-i'; t.appendChild(i); return t.childNodes.length === 0 && t.content.querySelector('#appended-i') === i ? 'yes' : 'no'; })()"),
        "129: appendChild on a template inserts into its contents");
    Check(TB129("document.body.ownerDocument === document && document.getElementById('tpl2').content.ownerDocument === document && document.ownerDocument === null ? 'yes' : 'no'"),
        "129: ownerDocument resolves to the page document (and null for the document itself)");
    Check(TB129("document.implementation === document.implementation && typeof document.implementation.createHTMLDocument === 'function' && document.implementation.hasFeature('HTML', '1.0') === true && document.implementation.hasFeature() === true ? 'yes' : 'no'"),
        "129: document.implementation is a stable document-associated object; hasFeature returns true (modern spec)");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument('My Title'); window.__d129 = d; return d !== document && d.nodeType === 9 && d instanceof Document && d.documentElement.nodeName === 'HTML' && d.head.nodeName === 'HEAD' && d.body.nodeName === 'BODY' && d.title === 'My Title' && d.head.querySelector('title').textContent === 'My Title' && d.ownerDocument === null && d.doctype === null && d.implementation !== document.implementation && d.implementation === d.implementation ? 'yes' : 'no'; })()"),
        "129: createHTMLDocument returns an independent detached document with html/head/title/body structure");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument(); return d.title === '' && d.head.querySelector('title') === null && d.body !== null ? 'yes' : 'no'; })()"),
        "129: createHTMLDocument() without a title has no title element");
    Check(TB129("(function(){ var d = window.__d129; var el = d.createElement('div'); el.id = 'dd129'; d.body.appendChild(el); var before = document.getElementById('dd129') === null && d.getElementById('dd129') === el && el.ownerDocument === d; d.title = 'Retitled'; return before && d.title === 'Retitled' ? 'yes' : 'no'; })()"),
        "129: a detached document is independent (its ids are invisible to the page document) and its title is settable");
    Check(TB129("(function(){ var dt = document.implementation.createDocumentType('html', '-//W3C//DTD HTML 4.01//EN', 'http://www.w3.org/TR/html4/strict.dtd'); return dt.name === 'html' && dt.publicId === '-//W3C//DTD HTML 4.01//EN' && dt.systemId === 'http://www.w3.org/TR/html4/strict.dtd' && dt.nodeType === 10 && dt instanceof DocumentType && dt.ownerDocument === document ? 'yes' : 'no'; })()"),
        "129: createDocumentType returns a DocumentType with name/publicId/systemId (nodeType 10)");
    Check(TB129("(function(){ var src = document.getElementById('after'); var deep = document.importNode(src, true); var shallow = document.importNode(src, false); return deep !== src && deep.textContent === 'after' && deep.childNodes.length === 1 && shallow.childNodes.length === 0 && deep.ownerDocument === document && src.parentNode === document.body ? 'yes' : 'no'; })()"),
        "129: importNode clones (deep and shallow) without moving the source");
    Check(TB129("(function(){ var t = document.getElementById('tpl2'); var imp = document.importNode(t, true); return imp instanceof HTMLTemplateElement && imp.content !== t.content && imp.content.childNodes.length === t.content.childNodes.length && imp.content.querySelector('#nb') !== null ? 'yes' : 'no'; })()"),
        "129: importNode of a template clones its contents too");
    Check(TB129("(function(){ var d = window.__d129; var ad = d.adoptNode(document.getElementById('after')); var gone = document.getElementById('after') === null && ad.ownerDocument === d; d.body.appendChild(ad); var there = d.getElementById('after') === ad; var back = document.adoptNode(ad); return gone && there && back.ownerDocument === document && d.getElementById('after') === null ? 'yes' : 'no'; })()"),
        "129: adoptNode moves a node between documents and re-owns it (both directions)");
    Check(TB129("(function(){ var d = document.implementation.createHTMLDocument('holder'); window.__d129b = d; var t = d.createElement('template'); t.innerHTML = '<x-tpl id=\"xt3\">D</x-tpl><span id=\"sp3\">detached-span</span>'; window.__t129 = t; return t.ownerDocument === d && t.content.ownerDocument === d && t.content.childNodes.length === 2 && window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'; })()"),
        "129: a template built in a detached document holds its contents inert, owned by that document (no constructor, no connectedCallback)");
    Check(TB129("(function(){ var imported = document.importNode(window.__t129, true); window.__t129i = imported; return imported.ownerDocument === document && imported.content.childNodes.length === 2 && window.__ctor === 1 && window.__conn === 1 ? 'yes' : 'no'; })()"),
        "129: importing the detached template into the active document clones its contents, still without lifecycle callbacks");
    tplView.Evaluate("document.body.appendChild(window.__t129i.content); 'stamped'");
    Check(TB129("(function(){ var sp = document.getElementById('sp3'); return sp !== null && sp.textContent === 'detached-span' && window.__ctor === 2 && window.__conn === 2 && window.__t129i.content.childNodes.length === 0 ? 'yes' : 'no'; })()"),
        "129: stamping the imported template's content into the active document fires the lifecycle exactly then");
    var tplLayout2 = tplView.Relayout(800, 600)!;
    Check(tplLayout2.Fragments.Any(f => f.Text is not null && f.Text.Contains("detached-span")),
        "129: the stamped detached-template content renders in the active document");
    Check(TB129("(function(){ var d = window.__d129b; var t = d.createElement('template'); t.innerHTML = '<span id=\"sp4\">adopted-span</span>'; var adopted = document.adoptNode(t); var owned = adopted.ownerDocument === document && adopted.content.ownerDocument === document; document.body.appendChild(adopted); document.body.appendChild(adopted.content); var sp = document.getElementById('sp4'); return owned && sp !== null && sp.textContent === 'adopted-span' ? 'yes' : 'no'; })()"),
        "129: adoptNode moves a detached document's template (contents included) into the active document, where it stamps normally");
    Console.WriteLine("Browser template/detached-document checks passed");
}
else Console.WriteLine("129: skipped (no Lexbor/JSC)");

// ---- 130. UI event constructors (YouTube parity programme,
// tranche 3, item 1). Event/CustomEvent existed; MouseEvent was
// the homepage polyfill bundle's abort. The family is built as
// real interfaces over the existing event machinery: per-kind
// host classes share EventState, construction flows through
// __nctConstructEvent with a kind tag, and constructed events
// dispatch through the same DispatchEventObject path as
// host-created ones. Prototype chains are the interfaces'
// prototype objects (MouseEvent -> UIEvent -> Event), and
// instanceof is answered by the constructors' Symbol.hasInstance
// from the event's kind.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var evFetch = new Dom8Fetcher();
    using var evView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), evFetch), evFetch, pageCapabilities: networkGrant);
    await evView.NavigateAsync(new Uri("https://dom8.test/events"));
    await evView.RunScriptsAsync();
    string EEv(string s) => evView.Evaluate(s) as string ?? "";
    bool EB(string s) => EEv(s) == "yes";
    Check(EB("typeof UIEvent === 'function' && typeof MouseEvent === 'function' && typeof KeyboardEvent === 'function' && typeof WheelEvent === 'function' && typeof FocusEvent === 'function' && typeof PointerEvent === 'function' && typeof InputEvent === 'function' && typeof CompositionEvent === 'function' ? 'yes' : 'no'"), "130: the UI event constructor family exists");
    Check(EB("(function(){ var e = new MouseEvent('click'); return e instanceof MouseEvent && e instanceof UIEvent && e instanceof Event && !(e instanceof KeyboardEvent) && !(e instanceof CustomEvent) ? 'yes' : 'no'; })()"), "130: MouseEvent instanceof follows the UIEvent -> Event chain");
    Check(EB("(function(){ var k = new KeyboardEvent('keydown'); var w = new WheelEvent('wheel'); var p = new PointerEvent('pointerdown'); return k instanceof UIEvent && !(k instanceof MouseEvent) && w instanceof MouseEvent && p instanceof MouseEvent && !(p instanceof WheelEvent) ? 'yes' : 'no'; })()"), "130: KeyboardEvent/WheelEvent/PointerEvent instanceof shapes are distinct and correct");
    Check(EB("Object.getPrototypeOf(MouseEvent.prototype) === UIEvent.prototype && Object.getPrototypeOf(UIEvent.prototype) === Event.prototype && Object.getPrototypeOf(WheelEvent.prototype) === MouseEvent.prototype && Object.getPrototypeOf(PointerEvent.prototype) === MouseEvent.prototype && Object.getPrototypeOf(KeyboardEvent.prototype) === UIEvent.prototype && Object.getPrototypeOf(FocusEvent.prototype) === UIEvent.prototype ? 'yes' : 'no'"), "130: interface prototype objects chain MouseEvent -> UIEvent -> Event");
    Check(EB("(function(){ var e = new MouseEvent('click', { clientX: 10, clientY: 20, screenX: 1, screenY: 2, button: 1, buttons: 3, ctrlKey: true, shiftKey: true }); return e.clientX === 10 && e.clientY === 20 && e.screenX === 1 && e.screenY === 2 && e.button === 1 && e.buttons === 3 && e.ctrlKey === true && e.shiftKey === true && e.altKey === false && e.metaKey === false ? 'yes' : 'no'; })()"), "130: MouseEvent init dictionary fields read back");
    Check(EB("(function(){ var e = new MouseEvent('x'); return e.clientX === 0 && e.clientY === 0 && e.button === 0 && e.buttons === 0 && e.bubbles === false && e.cancelable === false && e.detail === 0 && e.relatedTarget === null ? 'yes' : 'no'; })()"), "130: MouseEvent defaults (0 coordinates, no buttons, Event init defaults)");
    Check(EB("(function(){ var e = new MouseEvent('click', { ctrlKey: true, shiftKey: true }); return e.getModifierState('Control') === true && e.getModifierState('Shift') === true && e.getModifierState('Alt') === false && e.getModifierState('Meta') === false ? 'yes' : 'no'; })()"), "130: getModifierState reflects the init modifier keys");
    Check(EB("(function(){ var e = new MouseEvent('mouseout', { relatedTarget: document.getElementById('second') }); return e.relatedTarget !== null && e.relatedTarget.id === 'second' ? 'yes' : 'no'; })()"), "130: MouseEvent relatedTarget carries the given target");
    Check(EB("(function(){ var seen = []; var a = document.getElementById('a'); a.addEventListener('click', function (ev) { seen.push(ev.type + ':' + ev.clientX + ':' + (ev.target === a) + ':' + (ev instanceof MouseEvent)); }); a.dispatchEvent(new MouseEvent('click', { clientX: 42 })); return seen.join(',') === 'click:42:true:true' ? 'yes' : 'no'; })()"), "130: a constructed MouseEvent dispatches through the existing path with its fields");
    Check(EB("(function(){ var hits = []; document.getElementById('root').addEventListener('click', function () { hits.push('root'); }); var a = document.getElementById('a'); a.dispatchEvent(new MouseEvent('click', { bubbles: false })); var n = hits.length; a.dispatchEvent(new MouseEvent('click', { bubbles: true })); return n === 0 && hits.length === 1 ? 'yes' : 'no'; })()"), "130: constructed events honour the bubbles flag in dispatch");
    Check(EB("(function(){ var e = new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', location: 1, repeat: true, altKey: true }); return e.key === 'Enter' && e.code === 'Enter' && e.location === 1 && e.repeat === true && e.isComposing === false && e.altKey === true && e.getModifierState('Alt') === true && e.getModifierState('Control') === false ? 'yes' : 'no'; })()"), "130: KeyboardEvent init fields and modifiers");
    Check(EB("(function(){ var e = new WheelEvent('wheel', { deltaX: 0, deltaY: 120, deltaZ: 0, deltaMode: 1, clientX: 5 }); return e.deltaX === 0 && e.deltaY === 120 && e.deltaMode === 1 && e.clientX === 5 ? 'yes' : 'no'; })()"), "130: WheelEvent delta fields (construction only; dispatch integration is the DOM-events programme's)");
    Check(EB("(function(){ var e = new FocusEvent('focus', { relatedTarget: document.getElementById('second') }); return e instanceof UIEvent && !(e instanceof MouseEvent) && e.relatedTarget !== null && e.relatedTarget.id === 'second' ? 'yes' : 'no'; })()"), "130: FocusEvent relatedTarget and chain");
    Check(EB("(function(){ var e = new PointerEvent('pointerdown', { pointerId: 7, pointerType: 'pen', isPrimary: true, pressure: 0.5, clientX: 3 }); return e.pointerId === 7 && e.pointerType === 'pen' && e.isPrimary === true && e.pressure === 0.5 && e.clientX === 3 && e.width === 1 && e.height === 1 ? 'yes' : 'no'; })()"), "130: PointerEvent fields over the MouseEvent shape");
    Check(EB("(function(){ var e = new InputEvent('input', { data: 'x', inputType: 'insertText', isComposing: false }); return e.data === 'x' && e.inputType === 'insertText' && e.isComposing === false && e instanceof UIEvent ? 'yes' : 'no'; })()"), "130: InputEvent fields");
    Check(EB("(function(){ var e = new CompositionEvent('compositionstart', { data: 'abc' }); return e.data === 'abc' && e instanceof UIEvent ? 'yes' : 'no'; })()"), "130: CompositionEvent data");
    Check(EB("(function(){ var e = new UIEvent('scroll', { detail: 3 }); return e.detail === 3 && e.view === window && e instanceof Event && !(e instanceof MouseEvent) ? 'yes' : 'no'; })()"), "130: UIEvent detail and view (the realm window)");
    Check(EB("(function(){ var e = new MouseEvent('click', { cancelable: true }); e.preventDefault(); return e.defaultPrevented === true ? 'yes' : 'no'; })()"), "130: constructed events carry the working preventDefault state");
}
else Console.WriteLine("130: skipped (no Lexbor/JSC)");

// ---- 131. window.matchMedia (tranche 3, item 2). One media
// evaluator, two consumers: matchMedia parses with the engine's
// CssStylesheetParser.TryParseMediaCondition and evaluates with
// CssMediaContext against the live viewport - the same code the
// cascade's @media uses. Change events are delivered from
// NotifyLayoutChanged (the view queues one after each layout),
// only on an actual flip, to listeners registered at flip time.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mmFetch = new Dom8Fetcher();
    using var mmView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mmFetch), mmFetch, pageCapabilities: networkGrant);
    await mmView.NavigateAsync(new Uri("https://dom8.test/matchmedia"));
    await mmView.RunScriptsAsync();
    string MEv(string s) => mmView.Evaluate(s) as string ?? "";
    bool MB(string s) => MEv(s) == "yes";
    async Task<bool> MUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)mmView.Evaluate(expr) == true) return true; } catch { }
            mmView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    mmView.Relayout(1024, 768);
    Check(MB("typeof window.matchMedia === 'function' && typeof MediaQueryList === 'function' ? 'yes' : 'no'"), "131: matchMedia and MediaQueryList exist");
    Check(MB("(function(){ var m = window.matchMedia('(min-width: 800px)'); return m.media === '(min-width: 800px)' && m.matches === true && (m instanceof MediaQueryList) && (m instanceof EventTarget) ? 'yes' : 'no'; })()"), "131: a min-width query matches at 1024 and the result is a MediaQueryList");
    Check(MB("window.matchMedia('(max-width: 800px)').matches === false && window.matchMedia('(min-width: 800px) and (max-width: 1200px)').matches === true && window.matchMedia('screen').matches === true && window.matchMedia('print').matches === false ? 'yes' : 'no'"), "131: max-width, and-chains and media types evaluate against the live viewport");
    Check(MB("window.matchMedia('(max-width: 100px), (min-width: 800px)').matches === true && window.matchMedia('not screen and (min-width: 800px)').matches === false ? 'yes' : 'no'"), "131: comma alternatives OR and 'not' negates");
    Check(MB("(function(){ try { var m = window.matchMedia('((('); return m.matches === false ? 'yes' : 'no'; } catch (e) { return 'threw'; } })()"), "131: an unparseable query matches nothing and does not throw");
    mmView.Evaluate("window.__mq = []; window.__mql = window.matchMedia('(min-width: 800px)'); window.__mqFn = function (e) { window.__mq.push(e.matches + ':' + e.media + ':' + (e instanceof MediaQueryListEvent)); }; window.__mql.addEventListener('change', window.__mqFn); 'ok'");
    mmView.Relayout(500, 768);
    Check(await MUntil("window.__mq.length === 1") && MB("window.__mq[0] === 'false:(min-width: 800px):true' && window.__mql.matches === false ? 'yes' : 'no'"), "131: crossing the boundary fires exactly one change event carrying the new state");
    mmView.Relayout(400, 768);
    for (var i = 0; i < 30; i++) { mmView.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB("window.__mq.length === 1 ? 'yes' : 'no'"), "131: a resize that does not cross the boundary fires nothing");
    mmView.Evaluate("window.__mql.removeEventListener('change', window.__mqFn); 'ok'");
    mmView.Relayout(1024, 768);
    for (var i = 0; i < 30; i++) { mmView.PumpScriptTasks(); await Task.Delay(10); }
    Check(MB("window.__mq.length === 1 && window.__mql.matches === true ? 'yes' : 'no'"), "131: a removed listener receives nothing (matches still tracks the viewport)");
    mmView.Evaluate("window.__mq2 = []; window.__mql2 = window.matchMedia('(max-width: 600px)'); window.__mql2.onchange = function (e) { window.__mq2.push(e.matches); }; window.__mql2.addListener(function (e) { window.__mq2.push('legacy'); }); 'ok'");
    mmView.Relayout(500, 768);
    Check(await MUntil("window.__mq2.length === 2") && MB("window.__mq2[0] === true && window.__mq2[1] === 'legacy' ? 'yes' : 'no'"), "131: onchange and the legacy addListener both fire on a flip");
}
else Console.WriteLine("131: skipped (no Lexbor/JSC)");

// ---- 132. Namespace attribute surface (tranche 3, item 3;
// the watch player bundle's blocker). The engine store keeps
// plain attributes under their qualified name and namespaced
// ones under a control-character key encoding
// (namespace, localName, prefix), so the two never collide;
// plain getAttribute(qualifiedName) still finds a namespaced
// attribute (the SVG painter's xlink:href lookup depends on
// it). Element namespaceURI/prefix/localName read from the
// node's store namespace and name.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nsFetch = new Svg132Fetcher();
    using var nsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nsFetch), nsFetch, pageCapabilities: networkGrant);
    await nsView.NavigateAsync(new Uri("https://ns132.test/page"));
    await nsView.RunScriptsAsync();
    string NEv(string s) => nsView.Evaluate(s) as string ?? "";
    bool NB(string s) => NEv(s) == "yes";
    string NProbe(string expr) => NEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");
    Check(NB("(function(){ var el = document.getElementById('plain'); return ['setAttributeNS','getAttributeNS','hasAttributeNS','removeAttributeNS','getAttributeNodeNS','setAttributeNodeNS','getAttributeNode','setAttributeNode'].every(function (k) { return typeof el[k] === 'function'; }) ? 'yes' : 'no'; })()"), "132: the namespace attribute surface exists on Element");
    Check(NB("(function(){ var svg = document.getElementById('s'); var rect = document.getElementById('shape'); return svg.namespaceURI === 'http://www.w3.org/2000/svg' && svg.localName === 'svg' && svg.prefix === null && rect.namespaceURI === 'http://www.w3.org/2000/svg' && rect.localName === 'rect' ? 'yes' : 'no'; })()"), "132: parsed SVG elements carry their namespace, localName and null prefix");
    Check(NB("(function(){ var d = document.getElementById('plain'); return d.namespaceURI === 'http://www.w3.org/1999/xhtml' && d.localName === 'div' && d.prefix === null ? 'yes' : 'no'; })()"), "132: parsed HTML elements read the XHTML namespace");
    Check(NB("(function(){ var u = document.createElementNS('http://www.w3.org/2000/svg', 'use'); return u.namespaceURI === 'http://www.w3.org/2000/svg' && u.localName === 'use' ? 'yes' : 'no'; })()"), "132: createElementNS elements carry their namespace and local name");
    Check(NB("(function(){ var u = document.getElementById('u'); u.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#shape'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'href') === '#shape' && u.getAttribute('xlink:href') === '#shape' && u.hasAttributeNS('http://www.w3.org/1999/xlink', 'href') === true && u.hasAttribute('xlink:href') === true ? 'yes' : 'no'; })()"), "132: setAttributeNS is readable through getAttributeNS and plain getAttribute(qualifiedName)");
    Check(NB("(function(){ var u = document.getElementById('u'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'title') === null && u.getAttributeNS('urn:other', 'href') === null && u.hasAttributeNS('urn:other', 'href') === false ? 'yes' : 'no'; })()"), "132: absent (namespace, localName) pairs read null / false");
    Check(NB("(function(){ var u = document.getElementById('u'); var a = u.getAttributeNodeNS('http://www.w3.org/1999/xlink', 'href'); return a !== null && a.value === '#shape' && a.name === 'xlink:href' && a.localName === 'href' && a.prefix === 'xlink' && a.namespaceURI === 'http://www.w3.org/1999/xlink' && a.ownerElement === u && a.specified === true ? 'yes' : 'no'; })()"), "132: getAttributeNodeNS returns an Attr with the full namespace identity");
    Check(NB("(function(){ var u = document.getElementById('u'); u.removeAttributeNS('http://www.w3.org/1999/xlink', 'href'); return u.getAttributeNS('http://www.w3.org/1999/xlink', 'href') === null && u.getAttribute('xlink:href') === null ? 'yes' : 'no'; })()"), "132: removeAttributeNS removes it from both lookup paths");
    Check(NB("(function(){ var el = document.getElementById('plain'); var at = document.createAttributeNS('urn:test', 't:flag'); at.value = 'on'; var old = el.setAttributeNodeNS(at); return old === null && el.getAttributeNS('urn:test', 'flag') === 'on' && at.ownerElement === el ? 'yes' : 'no'; })()"), "132: setAttributeNodeNS attaches a created Attr and reports no replaced node");
    Check(NB("(function(){ var el = document.getElementById('plain'); el.setAttributeNS(null, 'data-ns', 'v'); return el.getAttribute('data-ns') === 'v' && el.getAttributeNS(null, 'data-ns') === 'v' && el.getAttributeNS('', 'data-ns') === 'v' ? 'yes' : 'no'; })()"), "132: a null namespace is the empty namespace (plain attribute semantics)");
    Check(NProbe("(function(){ var el = document.getElementById('plain'); el.setAttributeNS(null, 'p:bad', 'v'); return 'no-throw'; })()").StartsWith("ERR"), "132: a prefixed qualified name with a null namespace throws");
    Check(NProbe("(function(){ var el = document.getElementById('plain'); el.setAttributeNS('http://www.w3.org/2000/xmlns/', 'xmlns:foo', 'urn:x'); return el.getAttributeNS('http://www.w3.org/2000/xmlns/', 'foo'); })()") == "urn:x", "132: the XMLNS namespace accepts xmlns-prefixed declarations");
    // End to end: an SVG <use> built entirely through the NS
    // surface joins the document, lays out as the svg replaced
    // leaf, and its xlink:href resolves through the painter's
    // plain-name lookup at the engine level.
    var before132 = nsView.Layout!.Fragments.Count;
    nsView.Evaluate("(function(){ var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('width', '120'); svg.setAttribute('height', '120'); var use = document.createElementNS('http://www.w3.org/2000/svg', 'use'); use.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#shape'); svg.appendChild(use); document.body.appendChild(svg); return 'ok'; })()");
    nsView.Relayout(1024, 768);
    var useNode = nsView.Document!.Descendants(nsView.Document.DocumentNode).FirstOrDefault(n => n.Name == "use" && n.GetAttribute("xlink:href") == "#shape");
    Check(useNode is not null && nsView.Layout!.Fragments.Count > before132, "132: an NS-built svg <use> joins the tree, lays out, and its xlink:href resolves by plain name");
}
else Console.WriteLine("132: skipped (no Lexbor/JSC)");

// ---- 133. Missing-interface census exposure (tranche 4).
// The interfaces the served YouTube bundles reference that
// the bindings did not expose: the ShadyDOM patch table's
// CDATASection / ProcessingInstruction / Window /
// HTMLSlotElement, the CustomElementRegistry identity, the
// HTML*Element family the kevlar build names in decorator
// metadata, a constructible DOMException, and the CSS
// namespace object. Exposure depth follows the census:
// real tag-backed instanceof for element kinds the engine
// creates, honest empty slot assignment (no distribution),
// shells where a bundle only patches or names the global.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iFetch = new Iface133Fetcher();
    using var iView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iFetch), iFetch, pageCapabilities: networkGrant);
    await iView.NavigateAsync(new Uri("https://iface133.test/page"));
    await iView.RunScriptsAsync();
    string IEv(string s) => iView.Evaluate(s) as string ?? "";
    bool IB(string s) => IEv(s) == "yes";
    Check(IB("['CDATASection','ProcessingInstruction','Window','CustomElementRegistry','DOMException','HTMLSlotElement','HTMLDivElement','HTMLMediaElement','HTMLVideoElement','HTMLUnknownElement','HTMLFencedFrameElement'].every(function (k) { return typeof window[k] === 'function'; }) && typeof CSS === 'object' ? 'yes' : 'no'"), "133: the census interfaces exist as constructor globals (and CSS as a namespace object)");
    Check(IB("Object.getPrototypeOf(HTMLSlotElement.prototype) === HTMLElement.prototype && Object.getPrototypeOf(HTMLDivElement.prototype) === HTMLElement.prototype && Object.getPrototypeOf(HTMLHeadingElement.prototype) === HTMLElement.prototype ? 'yes' : 'no'"), "133: element interface prototypes chain to HTMLElement.prototype");
    Check(IB("Object.getPrototypeOf(HTMLVideoElement.prototype) === HTMLMediaElement.prototype && Object.getPrototypeOf(HTMLAudioElement.prototype) === HTMLMediaElement.prototype && Object.getPrototypeOf(HTMLMediaElement.prototype) === HTMLElement.prototype ? 'yes' : 'no'"), "133: the media interfaces chain through HTMLMediaElement");
    Check(IB("Object.getPrototypeOf(CDATASection.prototype) === Text.prototype && Object.getPrototypeOf(ProcessingInstruction.prototype) === CharacterData.prototype && Object.getPrototypeOf(Window.prototype) === EventTarget.prototype && Object.getPrototypeOf(DOMException.prototype) === Error.prototype ? 'yes' : 'no'"), "133: CDATASection, ProcessingInstruction, Window and DOMException prototypes chain per spec");
    Check(IB("Object.getPrototypeOf(customElements) === CustomElementRegistry.prototype && (customElements instanceof CustomElementRegistry) ? 'yes' : 'no'"), "133: the customElements object's prototype is CustomElementRegistry.prototype");
    Check(IB("(function(){ var d = document.getElementById('d'); return (d instanceof HTMLDivElement) && !(d instanceof HTMLSpanElement) && (d instanceof HTMLElement) && (d instanceof Element) ? 'yes' : 'no'; })()"), "133: a div resolves to HTMLDivElement and not to sibling interfaces");
    Check(IB("(function(){ var s = document.getElementById('sl'); var v = document.getElementById('v'); var td = document.getElementById('td'); var h = document.getElementById('h'); return (s instanceof HTMLSlotElement) && (v instanceof HTMLVideoElement) && (v instanceof HTMLMediaElement) && !(v instanceof HTMLAudioElement) && (td instanceof HTMLTableCellElement) && (h instanceof HTMLHeadingElement) ? 'yes' : 'no'; })()"), "133: slot, video, table-cell and heading elements resolve to their interfaces");
    Check(IB("(function(){ var f = document.getElementById('ff'); var w = document.createElement('wibble'); var c = document.createElement('x-t4'); return (f instanceof HTMLUnknownElement) && !(f instanceof HTMLFencedFrameElement) && (w instanceof HTMLUnknownElement) && (c instanceof HTMLElement) && !(c instanceof HTMLUnknownElement) ? 'yes' : 'no'; })()"), "133: unknown tags (incl. fencedframe) resolve to HTMLUnknownElement; custom names resolve to HTMLElement");
    Check(IB("(function(){ var t = document.createTextNode('x'); return !(t instanceof CDATASection) && (t instanceof Text) && (window instanceof Window) && (window instanceof EventTarget) ? 'yes' : 'no'; })()"), "133: text nodes are not CDATASection; the global object resolves as Window and EventTarget");
    Check(IB("(function(){ var names = ['HTMLDivElement','HTMLSlotElement','Window','CDATASection','ProcessingInstruction','CustomElementRegistry']; return names.every(function (n) { try { new window[n](); return false; } catch (e) { return e instanceof TypeError; } }) ? 'yes' : 'no'; })()"), "133: the illegal constructors throw TypeError");
    Check(IB("(function(){ var f = function () { return 'wrapped'; }; HTMLDivElement.prototype.__t4mark = f; var ok = HTMLDivElement.prototype.__t4mark === f && HTMLDivElement.prototype.__t4mark() === 'wrapped'; delete HTMLDivElement.prototype.__t4mark; return ok ? 'yes' : 'no'; })()"), "133: patch tolerance - a script-assigned prototype member is stored and invoked through the prototype");
    Check(IB("(function(){ Object.defineProperty(Window.prototype, '__t4probe', { value: 42, configurable: true }); var ok = Window.prototype.__t4probe === 42; delete Window.prototype.__t4probe; return ok ? 'yes' : 'no'; })()"), "133: patch tolerance - defineProperty on Window.prototype stores the value on the prototype object");
    Check(IB("(function(){ var s = document.getElementById('sl'); return s.name === 'hdr' ? 'yes' : 'no'; })()"), "133: slot.name reflects the name attribute");
    Check(IB("(function(){ var s = document.getElementById('sl'); s.name = 'zz'; var ok = s.getAttribute('name') === 'zz' && s.name === 'zz'; s.name = 'hdr'; return ok && document.createElement('slot').name === '' ? 'yes' : 'no'; })()"), "133: slot.name writes through to the attribute; an unnamed slot reads empty");
    Check(IB("(function(){ var s = document.getElementById('sl'); var a = s.assignedNodes(); var b = s.assignedElements(); var c = s.assignedNodes({ flatten: true }); return Array.isArray(a) && a.length === 0 && Array.isArray(b) && b.length === 0 && c.length === 0 ? 'yes' : 'no'; })()"), "133: assignedNodes / assignedElements return the honest empty state (no distribution is implemented)");
    Check(IB("(function(){ var s = document.getElementById('sl'); var d = document.getElementById('d'); var t = document.createTextNode('x'); return s.assignedSlot === null && d.assignedSlot === null && t.assignedSlot === null ? 'yes' : 'no'; })()"), "133: assignedSlot is null for elements and text (nothing is distributed)");
    Check(IB("(function(){ var e = new DOMException('m', 'AbortError'); return e.name === 'AbortError' && e.message === 'm' && e.code === 20 && (e instanceof DOMException) && (e instanceof Error) ? 'yes' : 'no'; })()"), "133: DOMException constructs with name, message and legacy code, and resolves as an Error");
    Check(IB("(function(){ var e = new DOMException(); return e.name === 'Error' && e.message === '' && e.code === 0 && DOMException.ABORT_ERR === 20 && DOMException.prototype.QUOTA_EXCEEDED_ERR === 22 ? 'yes' : 'no'; })()"), "133: DOMException defaults and the legacy code constants on constructor and prototype");
    Check(IB("CSS.escape('a b') === 'a\\\\ b' && CSS.escape('1a') === '\\\\31 a' && CSS.escape('-') === '\\\\-' && CSS.escape('a_b-c') === 'a_b-c' && typeof CSS.supports === 'undefined' ? 'yes' : 'no'"), "133: CSS.escape implements the spec algorithm; CSS.supports stays absent (the guards' handled case)");
    Check(IB("(function(){ window.__t4ctor = 0; class T4El extends HTMLElement { constructor() { super(); window.__t4ctor++; } } customElements.define('x-t4', T4El); var el = document.createElement('x-t4'); return window.__t4ctor === 1 && customElements.get('x-t4') === T4El && (el instanceof HTMLElement) ? 'yes' : 'no'; })()"), "133: the registry still defines and upgrades after the CustomElementRegistry binding");
    Check(IB("typeof Range === 'function' && typeof AbstractRange === 'function' && Object.getPrototypeOf(Range.prototype) === AbstractRange.prototype ? 'yes' : 'no'"), "133: the Range shell exists on its AbstractRange chain (kevlar-referenced; no range machinery behind it)");
    Check(IB("(function(){ var e = new AnimationEvent('animationend', { animationName: 'spin', elapsedTime: 0.5, pseudoElement: '::before' }); return e.animationName === 'spin' && e.elapsedTime === 0.5 && e.pseudoElement === '::before' && (e instanceof AnimationEvent) && (e instanceof Event) && !(e instanceof UIEvent) && Object.getPrototypeOf(AnimationEvent.prototype) === Event.prototype ? 'yes' : 'no'; })()"), "133: AnimationEvent constructs with its init dictionary on the Event chain (kevlar metadata reference)");
}
else Console.WriteLine("133: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("before section 107");

// ---- 107. Document-execution owner prototype (scrolling
// programme, Report 5, WS1): the FIRST ACCEPTANCE GATE — exclusive
// ownership + idle liveness — proven before any responsiveness
// measurement. Engine level first (attribution is exact there),
// then view level (navigation while the owner is busy).
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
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

    // ---- 107i/j. Late-creation regression (Report 8, WS2): the
    // Report 7 WS5 defect - a settle that ran before the owner
    // existed was never replayed (1 of 7 contexts ever claimed).
    var savedOwner107ij = BrowserPageView.OwnerPumpEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    try
    {
        // 107i: settle BEFORE any engine/owner exists. A scriptless
        // page never creates an engine during its pipeline, so its
        // settle must be recorded as PendingTransfer, not complete.
        using var view107i = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await view107i.LoadBytesAsync(Encoding.UTF8.GetBytes("<p>scriptless</p>"));
        var ctx107i = view107i.CurrentContext!;
        Check(ctx107i.ExecutionOwner is null && ctx107i.OwnerSettleRequested
            && ctx107i.OwnerState == OwnerLifecycleState.PendingTransfer,
            "107i: a settle with no owner yet records PendingTransfer, not completion");
        // Late creation: the first engine use AFTER the settle.
        view107i.Evaluate("globalThis.__lateCount = 0; setTimeout(() => { __lateCount++; }, 150);");
        for (var i = 0; i < 200 && ctx107i.OwnerState != OwnerLifecycleState.Claimed; i++) await Task.Delay(10);
        Check(ctx107i.OwnerState == OwnerLifecycleState.Claimed && ctx107i.ExecutionOwner is { HasClaimed: true },
            "107i: the transfer replays to a late-created owner and the context reaches Claimed");
        for (var i = 0; i < 200 && (double)view107i.Evaluate("__lateCount") == 0; i++) await Task.Delay(10);
        await Task.Delay(400);
        Check((double)view107i.Evaluate("__lateCount") == 1,
            "107i: a timer due on a late-created owner executes exactly once, on that owner, with no external pumping");
        // A posted host task wakes the late-created owner.
        var hostLate107 = new TaskCompletionSource<int>();
        ctx107i.ExecutionOwner!.PostHostWork(() => hostLate107.TrySetResult(Environment.CurrentManagedThreadId));
        var hostLateDone107 = await Task.WhenAny(hostLate107.Task, Task.Delay(3000)) == hostLate107.Task;
        Check(hostLateDone107 && hostLate107.Task.Result != 0,
            "107i: a posted host task wakes a late-created owner");
        // Idempotence: repeated transfers in Claimed are no-ops.
        ctx107i.ExecutionOwner!.TransferToSettled();
        ctx107i.ExecutionOwner!.TransferToSettled();
        Check(ctx107i.OwnerState == OwnerLifecycleState.Claimed,
            "107i: repeated transfers are no-ops in the Claimed state");

        // 107j: coverage across a rapid-navigation cycle set (the
        // Report 7 1-of-7 reproduction shape): alternate scripted
        // pages (navigation-time creation) and scriptless pages
        // completed by a late Evaluate (late creation). EVERY
        // settled context must reach Claimed and fire its timer.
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
}
else Console.WriteLine("107: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("before section 108");

// ---- 108. Spatial fragment index prototype (scrolling programme,
// Report 5, WS2): candidates in paint order, pixel equality against
// the un-indexed painter (the gate), visited-count reduction,
// construction cost and spanning behaviour.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var idxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var heavy108 = new StringBuilder();
    heavy108.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    for (int i = 0; i < 6500; i++)
        heavy108.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    await idxView.LoadBytesAsync(Encoding.UTF8.GetBytes(heavy108.ToString()));
    await idxView.RunScriptsAsync();
    var layoutWatch108 = System.Diagnostics.Stopwatch.StartNew();
    var idxLayout = idxView.Relayout(1084, 768)!;
    layoutWatch108.Stop();
    var idxStyles = idxView.Styles!;
    var index108 = FragmentBandIndex.Build(idxLayout, idxStyles, null, FragmentPainter.ComputeShadowNodes(idxStyles));
    Check(idxLayout.Fragments.Count > 40000, "108: heavy document lays out (fragment count)");
    Check(index108.BuildMilliseconds < layoutWatch108.ElapsedMilliseconds,
        $"108: index construction ({index108.BuildMilliseconds}ms) is small relative to layout ({layoutWatch108.ElapsedMilliseconds}ms)");
    Check(index108.IndexedEntries < idxLayout.Fragments.Count * 3,
        $"108: spanning duplication is bounded (entries={index108.IndexedEntries} for {idxLayout.Fragments.Count} fragments)");
    var band108 = new SkiaSharp.SKRect(0, 20000, 1084, 20768);
    var candidates108 = index108.Candidates(band108);
    Check(candidates108.Count * 10 < idxLayout.Fragments.Count,
        $"108: a viewport band visits {candidates108.Count} of {idxLayout.Fragments.Count} fragments (>90% reduction)");
    var ascending108 = true;
    for (int i = 1; i < candidates108.Count; i++) if (candidates108[i] <= candidates108[i - 1]) ascending108 = false;
    Check(ascending108, "108: candidates are in original paint order, deduplicated");
    // Pixel equality, three bands, indexed vs traversal painter.
    SkiaSharp.SKBitmap Paint108(SkiaSharp.SKRect cull, bool useIndex)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
        surface.Canvas.Translate(0, -cull.Top);
        FragmentPainter.Paint(surface.Canvas, idxLayout, idxStyles, cullRect: cull, bandIndex: useIndex ? index108 : null);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    foreach (var top108 in new[] { 0f, 20000f, 60000f })
    {
        using var plain108 = Paint108(new SkiaSharp.SKRect(0, top108, 1084, top108 + 768), false);
        using var indexed108 = Paint108(new SkiaSharp.SKRect(0, top108, 1084, top108 + 768), true);
        var equal108 = plain108.Width == indexed108.Width && plain108.Height == indexed108.Height;
        if (equal108)
            for (int y = 0; y < plain108.Height && equal108; y++)
                for (int x = 0; x < plain108.Width; x++)
                    if (plain108.GetPixel(x, y) != indexed108.GetPixel(x, y)) { equal108 = false; break; }
        Check(equal108, $"108: indexed paint is pixel-identical to traversal paint at band y={top108}");
    }
    // Exclusive paint duration, same band, median of 5.
    long TimePaint108(bool useIndex)
    {
        var times = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
            surface.Canvas.Translate(0, -20000);
            var w = System.Diagnostics.Stopwatch.StartNew();
            FragmentPainter.Paint(surface.Canvas, idxLayout, idxStyles, cullRect: band108, bandIndex: useIndex ? index108 : null);
            w.Stop();
            times.Add(w.ElapsedMilliseconds);
        }
        times.Sort();
        return times[2];
    }
    var traversalMs108 = TimePaint108(false);
    var indexedMs108 = TimePaint108(true);
    Check(indexedMs108 <= traversalMs108,
        $"108: indexed exclusive paint ({indexedMs108}ms) does not lose to traversal ({traversalMs108}ms) on the heavy fixture");
    Console.WriteLine($"108 measurements: fragments={idxLayout.Fragments.Count} candidates={candidates108.Count} buildMs={index108.BuildMilliseconds} layoutMs={layoutWatch108.ElapsedMilliseconds} traversalPaintMs={traversalMs108} indexedPaintMs={indexedMs108} entries={index108.IndexedEntries} always={index108.AlwaysCount}");
    Console.WriteLine("Spatial fragment index checks passed");
}
else Console.WriteLine("108: skipped (no Lexbor/JSC)");

// ---- 109. hsl() correctness (Report 5, WS4) and the horizontal
// scrolling slice (WS3): the shared CSS colour parser gains hsl in
// both grammars; layout exposes a scrollable-overflow rect that ink
// overflow cannot enlarge; a wide page paints and hit-tests
// correctly at a horizontal offset.
{
    static bool Near109(CssColor c, double r, double g, double b, double a = 1) =>
        Math.Abs(c.R - r) < 0.01 && Math.Abs(c.G - g) < 0.01 && Math.Abs(c.B - b) < 0.01 && Math.Abs(c.A - a) < 0.01;
    Check(Near109(CssColor.Parse("hsl(120, 100%, 25%)"), 0, 0.5, 0), "109: hsl legacy comma syntax");
    Check(Near109(CssColor.Parse("hsl(120 100% 25%)"), 0, 0.5, 0), "109: hsl modern space syntax");
    Check(Near109(CssColor.Parse("hsla(240, 100%, 50%, 0.5)"), 0, 0, 1, 0.5), "109: hsla legacy alpha");
    Check(Near109(CssColor.Parse("hsl(240 100% 50% / 50%)"), 0, 0, 1, 0.5), "109: hsl modern alpha (slash, percentage)");
    Check(Near109(CssColor.Parse("hsl(480, 100%, 50%)"), 0, 1, 0) && Near109(CssColor.Parse("hsl(-120, 100%, 50%)"), 0, 0, 1),
        "109: hue normalisation wraps past 360 and below 0");
    Check(Near109(CssColor.Parse("hsl(0.5turn 100% 50%)"), 0, 1, 1), "109: hue angle units (turn)");
    Check(Throws<FormatException>(() => CssColor.Parse("hsl(120, 100, 50)")) && Throws<FormatException>(() => CssColor.Parse("hsl(abc, 100%, 50%)")) && !CssColor.TryParse("hsl(1, 2, 3)", out _),
        "109: invalid hsl values are rejected (missing %, non-numeric hue)");
}
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var hslView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await hslView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style>" +
        "<div style=\"background:hsl(120, 100%, 25%);width:200px;height:100px\"></div>" +
        "<div style=\"background:hsl(240 100% 50%);width:200px;height:100px\"></div>" +
        "<p style=\"color:hsl(0, 100%, 50%)\">red text</p>"));
    await hslView.RunScriptsAsync();
    SkiaSharp.SKColor HslPixel(int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        hslView.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var hslBg = HslPixel(100, 50);
    Check(Math.Abs(hslBg.Green - 128) <= 12 && hslBg.Red <= 30 && hslBg.Blue <= 30,
        "109: hsl() background paints (legacy syntax, pixel-verified)");
    var hslBg2 = HslPixel(100, 150);
    Check(hslBg2.Blue >= 240 && hslBg2.Red <= 30 && hslBg2.Green <= 30,
        "109: hsl() background paints (modern syntax, pixel-verified)");
    // Foreground: the hsl-coloured text must actually render red
    // glyphs in its row (scan the text band for a red-dominant
    // pixel — antialiasing keeps some channel headroom).
    var hslTextFound = false;
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        hslView.Paint(surface.Canvas, 800);
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        for (int y = 195; y < 240 && !hslTextFound; y++)
            for (int x = 0; x < 300; x++)
            {
                var px = bmp.GetPixel(x, y);
                if (px.Red >= 170 && px.Green <= 110 && px.Blue <= 110) { hslTextFound = true; break; }
            }
    }
    Check(hslTextFound, "109: hsl() foreground (text colour) paints (pixel-verified)");

    // WS3: the wide fixture.
    using var wideView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await wideView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>body{background:#ffffff}</style>" +
        "<div style=\"width:2400px;height:60px;background:#336699\"></div>" +
        "<a href=\"https://example.com/wide\" style=\"display:block;width:200px;height:50px;background:#cc0000;margin-left:1800px\">wide link</a>"));
    await wideView.RunScriptsAsync();
    var wideLayout = wideView.Relayout(800, 600)!;
    Check(wideLayout.ScrollableOverflow.Width >= 2400,
        $"109: layout exposes the scrollable-overflow width ({wideLayout.ScrollableOverflow.Width:0} >= 2400) independently of the 800px layout width");
    Check(wideView.HitTestLink(1900, 80) == "https://example.com/wide",
        "109: hit testing finds the wide link at its document position");
    SkiaSharp.SKColor WidePixel(double scrollX, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, 0);
        wideView.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, 0, (float)scrollX + 800, 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var wideAt0 = WidePixel(0, 300, 80);
    Check(!(wideAt0.Red >= 180 && wideAt0.Green <= 60),
        "109: the wide link is not painted in the unscrolled band");
    var wideAt1600 = WidePixel(1600, 300, 80);
    Check(wideAt1600.Red >= 180 && wideAt1600.Green <= 60,
        "109: after a 1600px horizontal scroll the wide link paints at the shifted position (pixel-verified)");
    // Ink overflow must NOT enlarge the scroll range: a 700px box
    // with a 300px-offset shadow on an 800px viewport.
    using var inkView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await inkView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:700px;height:40px;background:#eeeeee;box-shadow:300px 0 0 #000000\"></div>"));
    await inkView.RunScriptsAsync();
    var inkLayout = inkView.Relayout(800, 600)!;
    Check(inkLayout.ScrollableOverflow.Width <= 801,
        $"109: box-shadow ink overflow does not enlarge the scrollable overflow ({inkLayout.ScrollableOverflow.Width:0} <= viewport)");
    Console.WriteLine("hsl + horizontal checks passed");
}
else Console.WriteLine("109: skipped (no Lexbor/JSC)");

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

// ---- 111. Spatial index extended acceptance (scrolling programme,
// Report 6, WS4): pixel equality beyond section 108's plain bands -
// a shadow that lands in a band its caster does not occupy, a
// transformed element, a clipped child, a document-spanning element
// (always set), horizontal and diagonal cull rects - plus the
// always-set composition and the vertical-only candidate behaviour.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var idxView111 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var doc111 = new StringBuilder();
    doc111.Append("<style>.row{display:block}.cell{display:inline-block;width:120px}</style>");
    doc111.Append("<div style=\"width:200px;height:100px;background:#336699;box-shadow:0 900px 0 #cc0000\"></div>");
    doc111.Append("<div style=\"width:200px;height:200px;background:#00aa00;transform:translate(500px,3000px)\"></div>");
    doc111.Append("<div style=\"overflow:hidden;width:300px;height:150px\"><div style=\"width:900px;height:900px;background:#ff00ff\"></div></div>");
    for (int i = 0; i < 300; i++)
        doc111.Append($"<div class='row'><span class='cell'>Item {i}-1</span><span class='cell'>{(i * 37) % 997}</span><span class='cell'>tag{i % 7}</span></div>");
    doc111.Append("<div style=\"width:100px;height:20000px;background:#dddddd\"></div>");
    await idxView111.LoadBytesAsync(Encoding.UTF8.GetBytes(doc111.ToString()));
    await idxView111.RunScriptsAsync();
    var layout111 = idxView111.Relayout(1084, 768)!;
    var styles111 = idxView111.Styles!;
    var transforms111 = CssTransform.ComposeMap(idxView111.Document!, styles111, layout111);
    var shadows111 = FragmentPainter.ComputeShadowNodes(styles111);
    var index111 = FragmentBandIndex.Build(layout111, styles111, transforms111, shadows111);
    Check(shadows111.Count >= 1, $"111: the shadow caster is detected ({shadows111.Count} shadow node(s))");
    Check(index111.AlwaysCount >= shadows111.Count + 1,
        $"111: always set holds the shadow carrier(s) and the spanning element (always={index111.AlwaysCount}, shadows={shadows111.Count})");
    SkiaSharp.SKBitmap Paint111(SkiaSharp.SKRect cull, bool useIndex)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
        surface.Canvas.Translate(-cull.Left, -cull.Top);
        FragmentPainter.Paint(surface.Canvas, layout111, styles111, cullRect: cull, shadowNodes: shadows111, composedTransforms: transforms111, bandIndex: useIndex ? index111 : null);
        using var img = surface.Snapshot();
        return SkiaSharp.SKBitmap.FromImage(img);
    }
    bool Equal111(SkiaSharp.SKRect cull)
    {
        using var plain = Paint111(cull, false);
        using var indexed = Paint111(cull, true);
        if (plain.Width != indexed.Width || plain.Height != indexed.Height) return false;
        for (int y = 0; y < plain.Height; y++)
            for (int x = 0; x < plain.Width; x++)
                if (plain.GetPixel(x, y) != indexed.GetPixel(x, y)) return false;
        return true;
    }
    Check(Equal111(new SkiaSharp.SKRect(0, 0, 1084, 768)), "111: pixel-identical at the top band (shadow caster box)");
    Check(Equal111(new SkiaSharp.SKRect(0, 900, 1084, 1668)), "111: pixel-identical at the shadow-only band (the caster is an always-candidate)");
    Check(Equal111(new SkiaSharp.SKRect(0, 300, 1084, 1068)), "111: pixel-identical at the clipped-child band");
    Check(Equal111(new SkiaSharp.SKRect(0, 3100, 1084, 3868)), "111: pixel-identical at the transformed element's painted band");
    Check(Equal111(new SkiaSharp.SKRect(500, 3100, 1584, 3868)), "111: pixel-identical at a diagonal (x+y offset) cull rect");
    Check(Equal111(new SkiaSharp.SKRect(0, 15000, 1084, 15768)), "111: pixel-identical inside the spanning element");
    var candV111 = index111.Candidates(new SkiaSharp.SKRect(0, 900, 1084, 1668));
    var candH111 = index111.Candidates(new SkiaSharp.SKRect(4000, 900, 5084, 1668));
    Check(candV111.Count == candH111.Count,
        $"111: a purely horizontal cull shift changes no candidates (vertical banding; the painter culls horizontally per candidate): {candV111.Count} == {candH111.Count}");
    long TimePaint111(bool useIndex)
    {
        var times = new List<long>();
        var band = new SkiaSharp.SKRect(0, 900, 1084, 1668);
        for (int i = 0; i < 5; i++)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1084, 768));
            surface.Canvas.Translate(0, -900);
            var w = System.Diagnostics.Stopwatch.StartNew();
            FragmentPainter.Paint(surface.Canvas, layout111, styles111, cullRect: band, shadowNodes: shadows111, composedTransforms: transforms111, bandIndex: useIndex ? index111 : null);
            w.Stop();
            times.Add(w.ElapsedMilliseconds);
        }
        times.Sort();
        return times[2];
    }
    var traversalMs111 = TimePaint111(false);
    var indexedMs111 = TimePaint111(true);
    Check(indexedMs111 <= traversalMs111 + 2,
        $"111: indexed exclusive paint ({indexedMs111}ms) does not lose to traversal ({traversalMs111}ms) on the mixed fixture (2ms allowance: both figures are whole-millisecond medians - Report 9's 2ms-vs-1ms flake was timer resolution, not a performance signal)");
    Console.WriteLine($"111 measurements: fragments={layout111.Fragments.Count} always={index111.AlwaysCount} entries={index111.IndexedEntries} buildMs={index111.BuildMilliseconds} candidatesAt900={candV111.Count} traversalPaintMs={traversalMs111} indexedPaintMs={indexedMs111}");
    Console.WriteLine("Spatial index extended checks passed");
}
else Console.WriteLine("111: skipped (no Lexbor/JSC)");

// ---- 112. Horizontal scrolling extended correctness (scrolling
// programme, Report 6, WS5): both axes overflowing together,
// combined-offset paint and hit testing, content shrink and
// viewport expansion. The border-box union's known divergences
// from CSS scrollable overflow (transformed extent, clipped
// descendants, root overflow restrictions) are MEASURED and
// printed below, not asserted: they are recorded as explicit
// open items in the programme record.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var bothView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var bothDoc112 = new StringBuilder();
    bothDoc112.Append("<style>body{background:#ffffff}</style>");
    bothDoc112.Append("<div id='wide112' style=\"width:2400px;height:60px;background:#336699\"></div>");
    for (int i = 0; i < 50; i++) bothDoc112.Append("<div style=\"height:50px\">row</div>");
    bothDoc112.Append("<a href=\"https://example.com/both\" style=\"display:block;width:200px;height:50px;background:#cc0000;margin-left:1800px\">both link</a>");
    await bothView112.LoadBytesAsync(Encoding.UTF8.GetBytes(bothDoc112.ToString()));
    await bothView112.RunScriptsAsync();
    var bothLayout112 = bothView112.Relayout(800, 600)!;
    Check(bothLayout112.ScrollableOverflow.Width >= 2400 && bothLayout112.ScrollableOverflow.Height >= 2500,
        $"112: both axes overflow together (w={bothLayout112.ScrollableOverflow.Width:0} >= 2400, h={bothLayout112.ScrollableOverflow.Height:0} >= 2500)");
    Check(bothView112.HitTestLink(1900, 2580) == "https://example.com/both",
        "112: hit testing finds the link at a combined nonzero X and Y document position");
    SkiaSharp.SKColor BothPixel112(double scrollX, double scrollY, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, (float)-scrollY);
        bothView112.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, (float)scrollY, (float)scrollX + 800, (float)scrollY + 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var bothPx112 = BothPixel112(1600, 2400, 300, 180);
    Check(bothPx112.Red >= 180 && bothPx112.Green <= 60,
        "112: after a combined (1600, 2400) scroll the link paints at the shifted position (pixel-verified)");
    bothView112.Evaluate("document.getElementById('wide112').remove(); 'removed'");
    var shrunk112 = bothView112.Relayout(800, 600)!;
    Check(shrunk112.ScrollableOverflow.Width >= 2000 && shrunk112.ScrollableOverflow.Width < 2400,
        $"112: after the wide bar is removed the horizontal range shrinks to the link's extent ({shrunk112.ScrollableOverflow.Width:0} in [2000, 2400))");
    using var expandView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await expandView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:2400px;height:60px;background:#336699\"></div>"));
    await expandView112.RunScriptsAsync();
    var expandLayout112 = expandView112.Relayout(2600, 600)!;
    Check(expandLayout112.ScrollableOverflow.Width >= 2400 && expandLayout112.ScrollableOverflow.Width <= 2600,
        $"112: at a 2600px viewport the 2400px content fits (overflow width {expandLayout112.ScrollableOverflow.Width:0} <= viewport, so no horizontal range)");
    // The three Report 6 divergences, corrected in Report 7 (WS3)
    // and asserted from here on.
    using var xfView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await xfView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"width:400px;height:60px;background:#336699;transform:translateX(2000px)\"></div>"));
    await xfView112.RunScriptsAsync();
    var xfLayout112 = xfView112.Relayout(800, 600)!;
    Check(xfLayout112.ScrollableOverflow.Width >= 2400,
        $"112: D1 transformed content is scroll-reachable (overflow width {xfLayout112.ScrollableOverflow.Width:0} >= the transformed extent 2400)");
    using var clipView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await clipView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div style=\"overflow:hidden;width:300px;height:100px\"><div style=\"width:2000px;height:50px;background:#336699\"></div></div>"));
    await clipView112.RunScriptsAsync();
    var clipLayout112 = clipView112.Relayout(800, 600)!;
    Check(clipLayout112.ScrollableOverflow.Width <= 800,
        $"112: D2 overflow trapped by clipping does not inflate the root range (overflow width {clipLayout112.ScrollableOverflow.Width:0} leaves no horizontal range at an 800 viewport; the pre-correction union reported 2008)");
    var clipNarrow112 = clipView112.Relayout(250, 600)!;
    Check(clipNarrow112.ScrollableOverflow.Width > 300 && clipNarrow112.ScrollableOverflow.Width < 400,
        $"112: D2 at a 250 viewport the range ends at the clipping parent's extent ({clipNarrow112.ScrollableOverflow.Width:0} in (300, 400)), not the child's 2000");
    using var rootView112 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await rootView112.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>html{overflow-x:hidden}</style><div style=\"width:2400px;height:60px;background:#336699\"></div>"));
    await rootView112.RunScriptsAsync();
    var rootLayout112 = rootView112.Relayout(800, 600)!;
    Check(rootLayout112.ScrollableOverflow.Width <= 800 && rootLayout112.UnrestrictedScrollableOverflow.Width >= 2400,
        $"112: D3 root overflow-x:hidden clamps the user range to the viewport ({rootLayout112.ScrollableOverflow.Width:0} <= 800) while the unrestricted extent keeps the content ({rootLayout112.UnrestrictedScrollableOverflow.Width:0} >= 2400)");
    // D3's programmatic half: painting at a programmatic offset
    // outside the clamped user range still presents the content
    // there - the view's paint path never clamps offsets; the user
    // range lives in ScrollableOverflow and the shell's extent.
    SkiaSharp.SKColor RootPixel112(double scrollX, int x, int y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 400));
        surface.Canvas.Translate((float)-scrollX, 0);
        rootView112.Paint(surface.Canvas, 800, new SkiaSharp.SKRect((float)scrollX, 0, (float)scrollX + 800, 400));
        using var img = surface.Snapshot();
        using var bmp = SkiaSharp.SKBitmap.FromImage(img);
        return bmp.GetPixel(x, y);
    }
    var rootPx112 = RootPixel112(1600, 100, 30);
    Check(rootPx112.Red is >= 0x30 and <= 0x36 && rootPx112.Green is >= 0x63 and <= 0x69 && rootPx112.Blue is >= 0x96 and <= 0x9c,
        $"112: D3 a programmatic paint at offset 1600 (outside the clamped user range) still presents the wide bar (got {rootPx112})");
    Console.WriteLine("Horizontal extended checks passed");
}
else Console.WriteLine("112: skipped (no Lexbor/JSC)");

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

// ---- 114. Owner-queue input dispatch (scrolling programme,
// Report 7, WS2): the prototype's acceptance section. The Report 6
// audit measured the synchronous path's failure exactly: a click
// during an 8 s page callback took 14,907 ms end-to-end - the UI
// thread waited ~6.5 s for the engine gate, then executed the
// page's handler itself for the handler's own 8 s. The queued path
// separates the two latencies the audit could not: the UI's
// acknowledgement (the post) and the page callback's completion
// (on the owner). Part A proves the engine contract directly (host
// work runs on the claimed owner thread, and only there); Part B
// drives the view: queueing, event/default-action correctness,
// promise checkpoints between queued items, focus and typing
// semantics preserved, the busy-owner experiment in miniature, and
// retired-document discard.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    // Part A: the engine contract.
    {
        var eng114 = new JavaScriptCoreEngine();
        var retired114 = false;
        using var owner114 = new JsExecutionOwner(eng114, () => retired114);
        owner114.Start();
        owner114.TransferToSettled();
        for (var i = 0; i < 200 && !eng114.OwnershipClaimed; i++) await Task.Delay(5);
        Check(eng114.OwnershipClaimed, "114: the owner claims the engine for the host-work contract");
        var itemThread114 = 0;
        var itemRan114 = new System.Threading.ManualResetEventSlim();
        owner114.PostHostWork(() => { itemThread114 = Environment.CurrentManagedThreadId; itemRan114.Set(); });
        Check(itemRan114.Wait(TimeSpan.FromSeconds(10)), "114: posted host work executes");
        Check(itemThread114 == eng114.OwnerThreadId && itemThread114 != Environment.CurrentManagedThreadId,
            $"114: host work ran on the owner thread (item={itemThread114}, owner={eng114.OwnerThreadId}, poster={Environment.CurrentManagedThreadId})");
        Check(owner114.HostItemsRun >= 1, "114: the owner counts the host work it ran");
        var threw114 = false;
        try { eng114.RunOwnedHostWork(() => { }); }
        catch (InvalidOperationException) { threw114 = true; }
        Check(threw114, "114: RunOwnedHostWork from a non-owner thread throws - input cannot be processed off the owner");
        retired114 = true;
        owner114.Stop();
        eng114.Dispose();
    }

    // Part B: the view-level prototype.
    var savedOwner114 = BrowserPageView.OwnerPumpEnabled;
    var savedInput114 = BrowserPageView.OwnerInputEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    BrowserPageView.OwnerInputEnabled = true;
    try
    {
        using var view114 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        string? nav114 = null;
        view114.LinkNavigationRequested += link => nav114 = link;
        await view114.LoadBytesAsync(Encoding.UTF8.GetBytes("""
            <script>
            window.__log = [];
            document.addEventListener('DOMContentLoaded', () => {
              document.getElementById('cb').addEventListener('click', e => {
                window.__log.push('cb-click checked=' + e.target.checked);
                Promise.resolve().then(() => window.__log.push('cb-promise'));
              });
              document.getElementById('cb').addEventListener('input', () => window.__log.push('cb-input'));
              document.getElementById('cb').addEventListener('change', () => window.__log.push('cb-change'));
              document.getElementById('lnk').addEventListener('click', () => window.__log.push('lnk-click'));
              document.getElementById('plnk').addEventListener('click', e => { e.preventDefault(); window.__log.push('plnk-click'); });
              document.getElementById('txt').addEventListener('input', () => window.__log.push('txt-input'));
            });
            </script>
            <input type='checkbox' id='cb'>
            <input type='text' id='txt' value=''>
            <a id='lnk' href='https://example.com/target'>go</a>
            <a id='plnk' href='https://example.com/nope'>stop</a>
            """));
        await view114.RunScriptsAsync();
        view114.Relayout(800, 600);
        // Wait until the owner has claimed: probe clicks queue only
        // in that state (a probe at (1,1) hits nothing and is
        // otherwise inert).
        var claimed114 = false;
        for (var i = 0; i < 200 && !claimed114; i++)
        {
            view114.DispatchClick(1, 1);
            claimed114 = view114.DispatchClickWasQueued;
            if (!claimed114) await Task.Delay(10);
        }
        Check(claimed114, "114: clicks queue once the owner has claimed the document");
        (double X, double Y) CentreOf114(string id) => (
            (double)view114.Evaluate($"document.getElementById('{id}').getBoundingClientRect().x") + 6,
            (double)view114.Evaluate($"document.getElementById('{id}').getBoundingClientRect().y") + 6);
        async Task<bool> WaitProcessed114(long target)
        {
            var poll114 = Task.Run(async () =>
            {
                while (view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded < target) await Task.Delay(10);
                return true;
            });
            var done114 = await Task.WhenAny(poll114, Task.Delay(TimeSpan.FromSeconds(15)));
            return done114 == poll114 && poll114.Result;
        }
        var baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;

        // B1: checkbox activation, event order, promise checkpoint.
        var (cbX114, cbY114) = CentreOf114("cb");
        var ackWatch114 = System.Diagnostics.Stopwatch.StartNew();
        view114.DispatchClick(cbX114, cbY114);
        ackWatch114.Stop();
        Check(view114.DispatchClickWasQueued && ackWatch114.ElapsedMilliseconds < 1000,
            $"114: the UI acknowledgement is the post, not the processing ({ackWatch114.ElapsedMilliseconds}ms)");
        Check(await WaitProcessed114(baseline114 + 1), "114: the owner processed the queued checkbox click");
        var log114 = (string?)view114.Evaluate("__log.join(',')") ?? "";
        Check(log114.Contains("cb-click checked=true") && log114.Contains("cb-input") && log114.Contains("cb-change")
            && log114.IndexOf("cb-click", StringComparison.Ordinal) < log114.IndexOf("cb-input", StringComparison.Ordinal)
            && log114.IndexOf("cb-input", StringComparison.Ordinal) < log114.IndexOf("cb-change", StringComparison.Ordinal),
            $"114: activation, click, input, change in browser order on the owner (log: {log114})");
        Check(view114.LastQueuedInputThreadId != 0 && view114.LastQueuedInputThreadId != Environment.CurrentManagedThreadId,
            $"114: the click was processed off the calling thread (thread {view114.LastQueuedInputThreadId} vs caller {Environment.CurrentManagedThreadId})");

        // B2: link default actions are decided after the handlers.
        baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;
        var (lnkX114, lnkY114) = CentreOf114("lnk");
        view114.DispatchClick(lnkX114, lnkY114);
        Check(await WaitProcessed114(baseline114 + 1), "114: the owner processed the queued link click");
        Check(nav114 == "https://example.com/target",
            $"114: an unprevented link click raises the navigation event with the resolved target (got: {nav114})");
        baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;
        var (plnkX114, plnkY114) = CentreOf114("plnk");
        view114.DispatchClick(plnkX114, plnkY114);
        Check(await WaitProcessed114(baseline114 + 1), "114: the owner processed the queued prevented-link click");
        Check(nav114 == "https://example.com/target",
            "114: a prevented link click raises no navigation event");

        // B3: the promise checkpoint between queued items - the
        // first click's promise reaction completes before the second
        // queued click's handler runs.
        view114.Evaluate("__log.length = 0; 'ok'");
        baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;
        view114.DispatchClick(cbX114, cbY114);
        view114.DispatchClick(lnkX114, lnkY114);
        Check(await WaitProcessed114(baseline114 + 2), "114: both queued clicks processed");
        log114 = (string?)view114.Evaluate("__log.join(',')") ?? "";
        Check(log114.IndexOf("cb-promise", StringComparison.Ordinal) >= 0
            && log114.IndexOf("cb-promise", StringComparison.Ordinal) < log114.IndexOf("lnk-click", StringComparison.Ordinal),
            $"114: the first click's promise reaction ran before the second click's handler - checkpoint semantics preserved (log: {log114})");

        // B4: focus + the Report 6 typing semantics, through the
        // queued path.
        baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;
        var (txtX114, txtY114) = CentreOf114("txt");
        view114.DispatchClick(txtX114, txtY114);
        Check(await WaitProcessed114(baseline114 + 1), "114: the owner processed the queued text-input click");
        Check(view114.FocusedControlId is not null, "114: the queued click focused the text input");
        view114.Evaluate("__log.length = 0; 'ok'");
        view114.InsertText("hi");
        log114 = (string?)view114.Evaluate("__log.join(',')") ?? "";
        Check(log114.Split(',').Count(e => e == "txt-input") == 1 && (string?)view114.Evaluate("document.getElementById('txt').value") == "hi",
            $"114: typing after a queued focus fires exactly one input event and lands the text (log: {log114})");
        view114.SendKey("Backspace");
        Check((string?)view114.Evaluate("document.getElementById('txt').value") == "h",
            "114: Backspace edits the value after a queued focus (Report 6 semantics preserved)");

        // B5: the busy-owner experiment in miniature - the Report 6
        // long-click, with the two latencies separated. A 2,500 ms
        // busy timer owns the owner; a click posted into it must
        // acknowledge immediately and complete only after the busy
        // callback finishes.
        view114.Evaluate("setTimeout(() => { const t = Date.now(); while (Date.now() - t < 2500); window.__busyDone = 1; }, 300); 'ok'");
        await Task.Delay(700); // the owner is inside the busy callback by construction: it is the only due work
        baseline114 = view114.QueuedInputsProcessed + view114.QueuedInputsDiscarded;
        ackWatch114.Restart();
        view114.DispatchClick(cbX114, cbY114);
        ackWatch114.Stop();
        Check(view114.DispatchClickWasQueued && ackWatch114.ElapsedMilliseconds < 500,
            $"114: UI acknowledgement during a busy callback is the post ({ackWatch114.ElapsedMilliseconds}ms; Report 6 synchronous equivalent: ~6,500 ms of gate wait alone)");
        var completionWatch114 = System.Diagnostics.Stopwatch.StartNew();
        Check(await WaitProcessed114(baseline114 + 1), "114: the busy-owner click eventually processed");
        completionWatch114.Stop();
        Check(completionWatch114.ElapsedMilliseconds >= 1200,
            $"114: callback completion waited for the busy callback to finish ({completionWatch114.ElapsedMilliseconds}ms) - acknowledgement and completion are separate latencies, and the page's work was not pre-empted or duplicated");

        // B6: retired-document input is discarded, by identity.
        using var view114b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await view114b.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<script>window.__page = 'a';</script><p>page a</p>"));
        await view114b.RunScriptsAsync();
        view114b.Relayout(800, 600);
        var claimed114b = false;
        for (var i = 0; i < 200 && !claimed114b; i++)
        {
            view114b.DispatchClick(1, 1);
            claimed114b = view114b.DispatchClickWasQueued;
            if (!claimed114b) await Task.Delay(10);
        }
        Check(claimed114b, "114: the second fixture's clicks queue after its owner claims");
        view114b.Evaluate("setTimeout(() => { const t = Date.now(); while (Date.now() - t < 2000); }, 300); 'ok'");
        await Task.Delay(700); // owner busy
        view114b.DispatchClick(20, 20);
        Check(view114b.DispatchClickWasQueued, "114: a click queued behind the busy callback");
        await view114b.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<script>window.__page = 'b';</script><p>page b</p>"));
        await view114b.RunScriptsAsync();
        var discarded114 = false;
        for (var i = 0; i < 300 && !discarded114; i++)
        {
            discarded114 = view114b.QueuedInputsDiscarded >= 1;
            if (!discarded114) await Task.Delay(20);
        }
        Check(discarded114, "114: input queued for a retired document was discarded, not executed against the new one");
        Check((string?)view114b.Evaluate("window.__page") == "b", "114: the new document is live after the discard");
        Console.WriteLine("Owner-queue input checks passed");
    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner114; BrowserPageView.OwnerInputEnabled = savedInput114; }
}
else Console.WriteLine("114: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("before section 115");

// ---- 115. File-picker marshalling (scrolling programme, Report 9,
// Gate C): the correction for the Report 7/8 open item "the
// file-picker follow-up is not marshalled". A queued click that
// activates a file control records the intent on the owner thread
// (FilePickerRequested) and returns - the owner never shows or
// waits for the native picker; the shell shows it on the UI
// thread; the result is posted back as host work
// (SetControlFileFromPicker) and its input/change events run on
// the owner thread, in click -> input -> change order. Outside
// owner-input mode the delivery is the direct synchronous call.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedOwner115 = BrowserPageView.OwnerPumpEnabled;
    var savedInput115 = BrowserPageView.OwnerInputEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    BrowserPageView.OwnerInputEnabled = true;
    try
    {
        using var view115 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        string? pickerNode115 = null;
        var pickerEventThread115 = 0;
        var pickerEvents115 = 0;
        view115.FilePickerRequested += nodeId =>
        {
            pickerNode115 = nodeId;
            pickerEventThread115 = Environment.CurrentManagedThreadId;
            System.Threading.Interlocked.Increment(ref pickerEvents115);
        };
        await view115.LoadBytesAsync(Encoding.UTF8.GetBytes("""
            <script>
            window.__log = [];
            document.addEventListener('DOMContentLoaded', () => {
              var up = document.getElementById('up');
              up.addEventListener('click', () => window.__log.push('up-click'));
              up.addEventListener('input', () => window.__log.push('up-input'));
              up.addEventListener('change', () => window.__log.push('up-change'));
            });
            </script>
            <input type='file' id='up'>
            """));
        await view115.RunScriptsAsync();
        view115.Relayout(800, 600);
        var claimed115 = false;
        for (var i = 0; i < 200 && !claimed115; i++)
        {
            view115.DispatchClick(1, 1);
            claimed115 = view115.DispatchClickWasQueued;
            if (!claimed115) await Task.Delay(10);
        }
        Check(claimed115, "115: clicks queue once the owner has claimed the document");
        var fileControl115 = view115.GetControls().Single(c => c.Kind == "File");
        (double X, double Y) CentreOf115(string id) => (
            (double)view115.Evaluate($"document.getElementById('{id}').getBoundingClientRect().x") + 6,
            (double)view115.Evaluate($"document.getElementById('{id}').getBoundingClientRect().y") + 6);
        async Task<bool> WaitProcessed115(long target)
        {
            var poll115 = Task.Run(async () =>
            {
                while (view115.QueuedInputsProcessed + view115.QueuedInputsDiscarded < target) await Task.Delay(10);
                return true;
            });
            var done115 = await Task.WhenAny(poll115, Task.Delay(TimeSpan.FromSeconds(15)));
            return done115 == poll115 && poll115.Result;
        }
        var baseline115 = view115.QueuedInputsProcessed + view115.QueuedInputsDiscarded;
        var (upX115, upY115) = CentreOf115("up");
        var ack115 = System.Diagnostics.Stopwatch.StartNew();
        view115.DispatchClick(upX115, upY115);
        ack115.Stop();
        Check(view115.DispatchClickWasQueued && ack115.ElapsedMilliseconds < 1000,
            $"115: the file click's acknowledgement is the post ({ack115.ElapsedMilliseconds}ms)");
        Check(await WaitProcessed115(baseline115 + 1), "115: the owner processed the queued file click");
        Check(pickerEvents115 == 1 && pickerNode115 == fileControl115.NodeId,
            $"115: the picker intent was recorded exactly once, for the file control (events={pickerEvents115}, node={pickerNode115})");
        Check(pickerEventThread115 != 0 && pickerEventThread115 == view115.LastQueuedInputThreadId && pickerEventThread115 != Environment.CurrentManagedThreadId,
            $"115: the intent was recorded on the owner thread (event={pickerEventThread115}, owner={view115.LastQueuedInputThreadId}, caller={Environment.CurrentManagedThreadId}) - the owner did not show or wait for UI");
        Check(view115.FilePickerRequests == 1, "115: the view counts the recorded intent");
        var log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click",
            $"115: no input/change before a result exists - a cancelled picker would end here (log: {log115})");
        // Deliver a result the way the shell does after the picker
        // closes: from a non-owner (UI) thread. The call must post,
        // not apply.
        var post115 = System.Diagnostics.Stopwatch.StartNew();
        var posted115 = view115.SetControlFileFromPicker(fileControl115.NodeId, "notes.txt", Encoding.UTF8.GetBytes("hello"), "text/plain");
        post115.Stop();
        Check(posted115 && post115.ElapsedMilliseconds < 1000,
            $"115: the result delivery is a post, not a wait ({post115.ElapsedMilliseconds}ms)");
        var delivered115 = false;
        for (var i = 0; i < 300 && !delivered115; i++)
        {
            delivered115 = view115.FilePickerResultsProcessed >= 1;
            if (!delivered115) await Task.Delay(10);
        }
        Check(delivered115, "115: the posted result was applied by the owner");
        Check(view115.LastFilePickerResultThreadId == view115.LastQueuedInputThreadId && view115.LastFilePickerResultThreadId != Environment.CurrentManagedThreadId,
            $"115: the result was applied on the owner thread (result={view115.LastFilePickerResultThreadId}, owner={view115.LastQueuedInputThreadId})");
        log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click,up-input,up-change",
            $"115: click -> input -> change in browser order, all on the owner (log: {log115})");
        Check((string?)view115.Evaluate("document.getElementById('up').value") == "C:\\fakepath\\notes.txt",
            "115: the control carries the chosen file (fakepath value)");
        // Delivery during a busy callback: the post returns at
        // once and the result waits for the callback - no UI block,
        // no pre-emption, no circular wait.
        view115.Evaluate("setTimeout(() => { const t = Date.now(); while (Date.now() - t < 2500); window.__busyDone115 = 1; }, 300); 'ok'");
        await Task.Delay(700);
        var busyPost115 = System.Diagnostics.Stopwatch.StartNew();
        view115.SetControlFileFromPicker(fileControl115.NodeId, "busy.txt");
        busyPost115.Stop();
        Check(busyPost115.ElapsedMilliseconds < 500,
            $"115: a result posted during a busy callback returns immediately ({busyPost115.ElapsedMilliseconds}ms) - the UI never blocks on the owner");
        var busyDelivered115 = false;
        var busyWait115 = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 400 && !busyDelivered115; i++)
        {
            busyDelivered115 = view115.FilePickerResultsProcessed >= 2;
            if (!busyDelivered115) await Task.Delay(10);
        }
        busyWait115.Stop();
        Check(busyDelivered115 && busyWait115.ElapsedMilliseconds >= 1000,
            $"115: the busy-window result applied only after the callback finished ({busyWait115.ElapsedMilliseconds}ms) - acknowledgement and completion stay separate");
        log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click,up-input,up-change,up-input,up-change",
            $"115: the second delivery repeats input -> change in order (log: {log115})");
        Console.WriteLine("File-picker marshalling checks passed");
    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner115; BrowserPageView.OwnerInputEnabled = savedInput115; }
    // Owner mode off: the delivery is the direct synchronous call -
    // the pre-Gate-C behaviour, unchanged. The off configuration is
    // established explicitly here (it must not be inherited from the
    // finally above, which restores the incoming regime) and the
    // incoming regime is restored again afterwards.
    var savedOwner115b = BrowserPageView.OwnerPumpEnabled;
    var savedInput115b = BrowserPageView.OwnerInputEnabled;
    BrowserPageView.OwnerPumpEnabled = false;
    BrowserPageView.OwnerInputEnabled = false;
    using var view115b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view115b.LoadBytesAsync(Encoding.UTF8.GetBytes("<input type='file' id='up2'>"));
    await view115b.RunScriptsAsync();
    view115b.Relayout(800, 600);
    var fileControl115b = view115b.GetControls().Single(c => c.Kind == "File");
    Check(view115b.SetControlFileFromPicker(fileControl115b.NodeId, "direct.txt"),
        "115: with owner-input off, the delivery applies directly (no queueing)");
    Check(view115b.GetControls().Single(c => c.Kind == "File").Value == "C:\\fakepath\\direct.txt",
        "115: with owner-input off, the chosen file is visible immediately after the call");
    BrowserPageView.OwnerPumpEnabled = savedOwner115b;
    BrowserPageView.OwnerInputEnabled = savedInput115b;
}
else Console.WriteLine("115: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("after section 115");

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

// ---- 134. Realm acceptance (YouTube parity programme,
// reintegration stage 8; Agenda A, A2 acceptance, asserted against
// the Option E realm): the construction-returned prototypes are
// authoritative, a script's save/patch/restore cycle on
// EventTarget.prototype affects lookup for existing wrappers,
// future wrappers and the window receiver (the ShadyDOM installer's
// Gb() read-back and patch pattern), the saved original stays
// callable, brand validation rejects invalid receivers, and the
// global's [[Prototype]] stays immutable. The patch assertions are
// the audit strengthening in lookup-effect form: where earlier
// sections asserted a patch is STORED on a prototype, these assert
// the patch is what a member lookup on an instance RESOLVES to.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view134 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view134.LoadBytesAsync(Encoding.UTF8.GetBytes("<div id='d'></div>"));
    await view134.RunScriptsAsync();
    string S134Ev(string s) => view134.Evaluate(s) as string ?? "";
    bool S134B(string s) => S134Ev(s) == "yes";
    Check(S134B("Object.getPrototypeOf(window) === Window.prototype && Object.getPrototypeOf(Window.prototype) === EventTarget.prototype ? 'yes' : 'no'"),
        "134: the global's chain is window -> Window.prototype -> EventTarget.prototype (the construction-returned objects)");
    Check(S134B("(Object.getPrototypeOf(Node.prototype) === EventTarget.prototype && Object.getPrototypeOf(Node.prototype) === Object.getPrototypeOf(Window.prototype) && (function(){ var o = document; for (var i = 0; i < 12 && o; i++) { if (o === EventTarget.prototype) return true; o = Object.getPrototypeOf(o); } return false; })()) ? 'yes' : 'no'"),
        "134: the node chain and the window chain reach the SAME construction-returned EventTarget.prototype; the document's chain reaches it too");
    Check(S134B("(function(){ window.__el134 = document.getElementById('d'); window.__orig134 = EventTarget.prototype.addEventListener; window.__hits134 = 0; EventTarget.prototype.addEventListener = function (t, f, o) { window.__hits134++; return window.__orig134.call(this, t, f, o); }; var fired = 0; window.__el134.addEventListener('x', function () { fired++; }); window.__el134.dispatchEvent(new Event('x')); return (window.__hits134 === 1 && fired === 1) ? 'yes' : 'no'; })()"),
        "134: a patch on EventTarget.prototype is what an EXISTING wrapper's addEventListener lookup resolves to (and the wrapped original still registers)");
    Check(S134B("(function(){ var el = document.createElement('div'); var before = window.__hits134; el.addEventListener('x', function () {}); return window.__hits134 === before + 1 ? 'yes' : 'no'; })()"),
        "134: the patch also governs FUTURE wrappers created after it was installed");
    Check(S134B("(function(){ var before = window.__hits134; window.addEventListener('x', function () {}); return window.__hits134 === before + 1 ? 'yes' : 'no'; })()"),
        "134: the window receiver's addEventListener lookup resolves through the same patched prototype");
    Check(S134B("(function(){ EventTarget.prototype.addEventListener = window.__orig134; return EventTarget.prototype.addEventListener === window.__orig134 ? 'yes' : 'no'; })()"),
        "134: restoring the saved original restores lookup (the installer's save/patch/restore cycle completes)");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; window.__orig134.apply(el, ['x', function () { n++; }]); el.dispatchEvent(new Event('x')); return n === 1 ? 'yes' : 'no'; })()"),
        "134: the saved original is callable via apply on another receiver and registers a working listener");
    Check(S134B("(function(){ try { EventTarget.prototype.addEventListener.call({}, 'x', function () {}); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "134: an invalid receiver is rejected with a TypeError (brand validation)");
    Check(S134B("(function(){ var t = new EventTarget(); var n = 0; t.addEventListener('x', function () { n++; }); t.dispatchEvent(new Event('x')); return (n === 1 && (t instanceof EventTarget) && Object.getPrototypeOf(t) !== null) ? 'yes' : 'no'; })()"),
        "134: new EventTarget() constructs a functional standalone target");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; el.addEventListener = function () { n = 99; }; el.addEventListener('x', function () { n = 1; }); var shadowed = n === 99; delete el.addEventListener; el.addEventListener('x', function () { n = 2; }); el.dispatchEvent(new Event('x')); return (shadowed && n === 2) ? 'yes' : 'no'; })()"),
        "134: an own property shadows the prototype member for that instance only; deleting it restores prototype lookup");
    Check(S134B("(function(){ var el = document.createElement('div'); var n = 0; var f = function () { n++; }; el.addEventListener('x', f); el.removeEventListener('x', f); el.dispatchEvent(new Event('x')); return n === 0 ? 'yes' : 'no'; })()"),
        "134: removeEventListener unregisters (dispatch after removal fires nothing)");
    Check(S134B("(function(){ var p = document.createElement('div'); var c = document.createElement('span'); p.appendChild(c); document.body.appendChild(p); var order = []; p.addEventListener('x', function () { order.push('p'); }); c.addEventListener('x', function () { order.push('c'); }); c.dispatchEvent(new Event('x', { bubbles: true })); var bubbled = order.join(',') === 'c,p'; var order2 = []; p.addEventListener('y', function () { order2.push('p'); }); c.addEventListener('y', function (e) { order2.push('c'); e.stopPropagation(); }); c.dispatchEvent(new Event('y', { bubbles: true })); var stopped = order2.join(',') === 'c'; var el = document.createElement('div'); el.addEventListener('z', function (e) { e.preventDefault(); }); var ev = new Event('z', { cancelable: true }); var r = el.dispatchEvent(ev); return (bubbled && stopped && r === false && ev.defaultPrevented === true) ? 'yes' : 'no'; })()"),
        "134: dispatch propagates child -> parent, stopPropagation halts it, preventDefault makes dispatch return false and sets defaultPrevented");
    Check(S134B("(function(){ var before = Object.getPrototypeOf(window); var r = Reflect.setPrototypeOf(window, {}); return (r === false && Object.getPrototypeOf(window) === before && before === Window.prototype) ? 'yes' : 'no'; })()"),
        "134: the global's [[Prototype]] is immutable (Reflect.setPrototypeOf reports false; the chain is unchanged)");
    Check(S134B("(function(){ class MyT extends EventTarget {} var m = new MyT(); var n = 0; m.addEventListener('x', function () { n++; }); m.dispatchEvent(new Event('x')); return ((m instanceof EventTarget) && n === 1 && Object.getPrototypeOf(m) === MyT.prototype) ? 'yes' : 'no'; })()"),
        "134: a JS subclass of EventTarget constructs instances that resolve as EventTarget with working listeners");
    using var view134b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view134b.LoadBytesAsync(Encoding.UTF8.GetBytes("<div id='d'></div>"));
    await view134b.RunScriptsAsync();
    Check((view134b.Evaluate("(function(){ var el = document.getElementById('d'); var n = 0; el.addEventListener('x', function () { n++; }); el.dispatchEvent(new Event('x')); return (typeof window.__hits134 === 'undefined' && n === 1 && EventTarget.prototype.addEventListener !== window.__orig134) ? 'yes' : 'no'; })()") as string) == "yes",
        "134: realm separation - a second realm's EventTarget.prototype is a different object, untouched by the first realm's patch");
    var probe134 = S134Ev("(function(){ window.__pctor134 = 'unset'; class ProbeEl extends HTMLElement { constructor() { super(); window.__pctor134 = (Object.getPrototypeOf(this) === ProbeEl.prototype) ? 'ctor-visible' : 'ctor-not-visible'; } } customElements.define('x-probe134', ProbeEl); var el = document.createElement('x-probe134'); return window.__pctor134 + '/' + (Object.getPrototypeOf(el) === ProbeEl.prototype ? 'after-proto' : 'after-other'); })()");
    Check(probe134 == "ctor-visible/after-proto",
        $"134: ProbeElement: the class prototype is established at construction entry (visible inside the constructor immediately after super()) and kept after return = {probe134}");
    Console.WriteLine("Browser realm-acceptance checks passed");
}
else Console.WriteLine("134: skipped (no Lexbor/JSC)");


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

// ---- 137. document.scripts + lifecycle surface (YouTube parity
// programme, A3.1): document.scripts is a live HTMLCollection of
// the document's script elements in tree order -- the surface the
// base build's module loader scans (Array.from(document.scripts))
// to locate its late chunks, whose absence was the base build's
// proven first blocker. The checks pin: tree order, the exact
// Array.from locator pattern, stable identity, indexed / item /
// namedItem access, insertion and removal liveness, no shadow-tree
// or template-content leakage (and appearance once stamped into
// the light tree), and wrapper identity with the other DOM APIs.
// The lifecycle companions are recorded as unindicted
// completeness, not blocker fixes: readyState transitions
// loading -> interactive (at DOMContentLoaded) -> complete (at
// load), visibilityState, hasFocus.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var scripts137Fetch = new Scripts137Fetcher();
    using var view137 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), scripts137Fetch), scripts137Fetch, networkGrant);
    await view137.NavigateAsync(new Uri("https://scripts137.test/"));
    await view137.RunScriptsAsync();
    string S137(string s) => view137.Evaluate(s) as string ?? "";
    bool B137(string s) => S137(s) == "yes";
    Check(B137("typeof document.scripts === 'object' && document.scripts !== null ? 'yes' : 'no'"),
        "137: document.scripts exists and is an object");
    Check(B137("document.scripts.length === 4 ? 'yes' : 'no'"),
        "137: the collection counts the document's four light-tree scripts (the template-content script is not counted)");
    Check(B137("Array.from(document.scripts).map(function (s) { return s.id; }).join(',') === 's1,s2,s3,s4' ? 'yes' : 'no'"),
        "137: Array.from(document.scripts) yields the script elements in tree order (the base build's locator pattern, no throw)");
    Check(B137("(function(){ var hits = Array.from(document.scripts).filter(function (s) { return (s.getAttribute('src') || '').indexOf('/b.js') >= 0; }); window.__gate137 = hits.length === 1 && hits[0] === document.getElementById('s3'); return window.__gate137 ? 'yes' : 'no'; })()"),
        "137: the locator selects the intended script by its src and the gate proceeds");
    Check(B137("document.scripts === document.scripts && (document.scripts instanceof HTMLCollection) ? 'yes' : 'no'"),
        "137: the collection object is stable across reads and is an HTMLCollection");
    Check(B137("document.scripts[0] === document.getElementById('s1') && document.scripts[2] === document.querySelector('#s3') ? 'yes' : 'no'"),
        "137: collection entries are the same wrappers the other DOM APIs hand out");
    Check(B137("document.scripts.item(0).id === 's1' && document.scripts.item(99) === null && document.scripts.namedItem('named3').id === 's3' && document.scripts.namedItem('s2').id === 's2' && document.scripts.namedItem('nope') === null ? 'yes' : 'no'"),
        "137: item() and namedItem() (by name and by id) resolve; misses read null");
    Check(B137("(function(){ var s = document.createElement('script'); s.id = 's5'; document.body.appendChild(s); var grew = document.scripts.length === 5 && document.scripts[4] === s; var h = document.createElement('script'); h.id = 's0'; document.head.insertBefore(h, document.getElementById('s1')); var ordered = document.scripts.length === 6 && document.scripts[0] === h; document.body.removeChild(s); document.head.removeChild(h); var shrank = document.scripts.length === 4 && document.scripts[0].id === 's1'; return (grew && ordered && shrank) ? 'yes' : 'no'; })()"),
        "137: insertion and removal are live, and order follows the tree (head insertion lands first)");
    Check(B137("(function(){ var host = document.getElementById('host'); var root = host.attachShadow({ mode: 'open' }); var ss = document.createElement('script'); root.appendChild(ss); var noShadow = document.scripts.length === 4; document.body.appendChild(document.getElementById('tpl').content); var stamped = document.scripts.length === 5 && Array.from(document.scripts).some(function (s) { return s.id === 'tscript'; }); return (noShadow && stamped) ? 'yes' : 'no'; })()"),
        "137: shadow-tree scripts never leak in; template-content scripts appear only once stamped into the light tree");
    Check(B137("window.__rsDuring === 'loading' && window.__rsDcl === 'interactive' && window.__rsLoad === 'complete' && document.readyState === 'complete' ? 'yes' : 'no'"),
        "137: readyState reads loading during script execution, interactive inside DOMContentLoaded, complete inside load and after");
    Check(B137("document.visibilityState === 'visible' && typeof document.hasFocus === 'function' && document.hasFocus() === true ? 'yes' : 'no'"),
        "137: visibilityState reads 'visible' and hasFocus() reports true (unindicted completeness)");
    Check(B137("(function(){ var before = document.scripts.length; var d = document.implementation.createHTMLDocument('t'); var empty = d.scripts.length === 0 && d.readyState === 'complete'; var sc = d.createElement('script'); d.body.appendChild(sc); var live = d.scripts.length === 1 && d.scripts[0] === sc; return (empty && live && document.scripts.length === before) ? 'yes' : 'no'; })()"),
        "137: a detached document has its own live scripts collection and a complete readyState; the page's collection is unaffected");
    Console.WriteLine("Browser document-scripts checks passed");
}
else Console.WriteLine("137: skipped (no Lexbor/JSC)");

// ---- 138. Constructor-time prototype visibility (YouTube parity
// programme, A3.2): the advisor's construction boundary -- the
// host HTMLElement bridge validates the construction state and
// establishes the custom prototype on the wrapper BEFORE the
// constructor body executes. The fixtures are the acceptance
// list: ProbeElement correctness immediately after super(), a
// Polymer-shaped constructor calling inherited init methods,
// multilevel subclassing, native method invocation and
// getter/setter inheritance during construction, upgrade
// identity, nested construction without identity crossing,
// constructor failure semantics (failed state, no lifecycle),
// repeated-construction rejection, template inertness, the
// autonomous-construction ban, and the legacy function
// constructor path.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher138 = new CE138Fetcher();
    using var view138 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher138), fetcher138);
    await view138.NavigateAsync(new Uri("https://ce138.test/"));
    await view138.RunScriptsAsync();
    string S138(string s) => view138.Evaluate(s) as string ?? "";
    bool B138(string s) => S138(s) == "yes";
    Check(B138("(function(){ window.__r138 = {}; class Probe extends HTMLElement { constructor() { super(); var r = window.__r138; r.inst = (this instanceof Probe); r.proto = (Object.getPrototypeOf(this) === Probe.prototype); r.method = (typeof this.initThing === 'function') ? this.initThing() : 'missing'; this.appendChild(document.createTextNode('t')); r.native = (this.childNodes.length === 1); } initThing() { return 'init-ok'; } } customElements.define('x-probe138', Probe); var el = document.createElement('x-probe138'); var r = window.__r138; return (r.inst && r.proto && r.method === 'init-ok' && r.native && el instanceof Probe) ? 'yes' : 'no'; })()"),
        "138: immediately after super() the wrapper is instanceof the class, carries the class prototype, resolves class-prototype methods, and native methods (appendChild) work during construction");
    Check(B138("(function(){ window.__poly138 = {}; class Poly extends HTMLElement { constructor() { super(); this._initializeProperties(); } _initializeProperties() { this._props = { a: 1 }; this.attachShadow({ mode: 'open' }); } connectedCallback() { window.__poly138.connected = (this._props && this._props.a === 1); } } customElements.define('x-poly138', Poly); var el = document.createElement('x-poly138'); document.getElementById('host').appendChild(el); return (window.__poly138.connected === true && el.shadowRoot !== null) ? 'yes' : 'no'; })()"),
        "138: a Polymer-shaped constructor calls an inherited init method that touches native state (attachShadow) during construction; connectedCallback then runs with the initialized state");
    Check(B138("(function(){ window.__ml138 = {}; class Mid extends HTMLElement { midMethod() { return 'mid'; } get value() { return this._v; } set value(v) { this._v = v; } } class Leaf extends Mid { constructor() { super(); this.value = 42; window.__ml138 = { m: this.midMethod(), v: this.value, backed: this._v === 42 }; } } customElements.define('x-leaf138', Leaf); var el = document.createElement('x-leaf138'); var r = window.__ml138; return (r.m === 'mid' && r.v === 42 && r.backed && el instanceof Leaf && el instanceof Mid && el instanceof HTMLElement && Object.getPrototypeOf(el) === Leaf.prototype) ? 'yes' : 'no'; })()"),
        "138: a multilevel subclass resolves through the full chain during construction, including an inherited getter/setter pair");
    Check(B138("(function(){ var before = document.getElementById('pre'); class Pre extends HTMLElement { constructor() { super(); window.__pre138 = this; } } customElements.define('x-pre', Pre); return (document.getElementById('pre') === before && window.__pre138 === before && before instanceof Pre) ? 'yes' : 'no'; })()"),
        "138: upgrade preserves the original wrapper identity (the constructor's this IS the pre-existing wrapper)");
    Check(B138("(function(){ window.__nest138 = {}; class Inner extends HTMLElement { constructor() { super(); window.__nest138.innerThis = this; window.__nest138.innerOk = (this instanceof Inner); } } class Outer extends HTMLElement { constructor() { super(); this.inner = document.createElement('x-inner138'); window.__nest138.outerOk = (this instanceof Outer) && (Object.getPrototypeOf(this) === Outer.prototype); } } customElements.define('x-inner138', Inner); customElements.define('x-outer138', Outer); var o = document.createElement('x-outer138'); var r = window.__nest138; return (r.outerOk && r.innerOk && r.innerThis === o.inner && o.inner instanceof Inner && !(o.inner instanceof Outer)) ? 'yes' : 'no'; })()"),
        "138: nested custom-element creation inside a constructor constructs the inner element with its own identity; the outer construction is undisturbed (construction-stack identities do not cross)");
    Check(B138("(function(){ window.__th138 = { connected: false }; class Th extends HTMLElement { constructor() { super(); throw new Error('boom138'); } connectedCallback() { window.__th138.connected = true; } } customElements.define('x-throw', Th); var el = document.getElementById('th'); document.getElementById('host').appendChild(el); return (!window.__th138.connected && !(el instanceof Th) && Object.getPrototypeOf(el) !== Th.prototype) ? 'yes' : 'no'; })()"),
        "138: a throwing constructor leaves the element in the failed state -- prototype rolled back (not instanceof), no lifecycle callbacks, and re-insertion does not retry the construction");
    Check(B138("(function(){ window.__sn138 = ''; class Sneaky extends HTMLElement { constructor() { super(); try { Reflect.construct(HTMLElement, [], Sneaky); window.__sn138 = 'no-throw'; } catch (e) { window.__sn138 = 'threw'; } } } customElements.define('x-sneaky138', Sneaky); var el = document.createElement('x-sneaky138'); return (window.__sn138 === 'threw' && el instanceof Sneaky) ? 'yes' : 'no'; })()"),
        "138: a repeated construction attempt for the element already under construction is rejected (bridge double-serve), and the outer construction still completes");
    Check(B138("(function(){ window.__in138 = 0; class Inert extends HTMLElement { constructor() { super(); window.__in138++; } } customElements.define('x-inert', Inert); var beforeCount = window.__in138; var tpl = document.getElementById('tpl'); var stamped = document.importNode(tpl.content, true); document.getElementById('host').appendChild(stamped); return (beforeCount === 0 && window.__in138 === 1) ? 'yes' : 'no'; })()"),
        "138: template-inert guarantees intact under the new construction path -- the template-content element is not constructed at define time and constructs exactly once when stamped into the light tree");
    Check(B138("(function(){ class Auto extends HTMLElement {} customElements.define('x-auto138', Auto); try { var a = new Auto(); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "138: autonomous construction outside an upgrade remains the illegal-constructor TypeError");
    Check(B138("(function(){ window.__leg138 = {}; function Legacy() { window.__leg138.thisOk = (this instanceof Legacy); window.__leg138.greetOk = (typeof this.greet === 'function') ? (this.greet() === 'hi') : false; } Legacy.prototype = Object.create(HTMLElement.prototype); Legacy.prototype.greet = function () { return 'hi'; }; Legacy.prototype.constructor = Legacy; customElements.define('x-legacy138', Legacy); var el = document.createElement('x-legacy138'); var r = window.__leg138; return (r.thisOk && r.greetOk && el instanceof Legacy && el.greet() === 'hi') ? 'yes' : 'no'; })()"),
        "138: a legacy function constructor is invoked with the wrapper as receiver AFTER the prototype relationship is established (instanceof and prototype methods resolve inside the call)");
    Console.WriteLine("Browser constructor-visibility checks passed");
}
else Console.WriteLine("138: skipped (no Lexbor/JSC)");

// ---- 139. A3.3 descriptor migration: the Node / Element /
// Document / DocumentFragment / HTMLElement / HTMLTemplateElement
// / ShadowRoot members of the ShadyDOM descriptor inventory are
// real own descriptors on their authoritative interface
// prototypes, dispatching through brand-validating adapters to
// the implementations that previously served them from the
// wrapper class tables (whose migrated names were removed in the
// same change -- a table name shadows the chain). The checks pin,
// per group: descriptor ownership and shape, actual inherited
// lookup (behaviour through the spliced wrapper chains),
// patch-and-restore in lookup-effect form, saved-native
// invocation, and invalid-receiver TypeErrors. The repair
// measurement (advisor finding C) pins that a customized element
// carries NO repaired own property for any migrated name while
// an unmigrated function still repairs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mig139Fetch = new Mig139Fetcher();
    using var view139 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mig139Fetch), mig139Fetch, networkGrant);
    await view139.NavigateAsync(new Uri("https://mig139.test/"));
    await view139.RunScriptsAsync();
    string S139(string s) => view139.Evaluate(s) as string ?? "";
    bool B139(string s) => S139(s) == "yes";
    Check(B139("(function(){ window.__m = { host: document.getElementById('host'), p1: document.getElementById('p1'), s1: document.getElementById('s1'), sib: document.getElementById('sib'), inp: document.getElementById('inp') }; return 'yes'; })()"),
        "139: fixture setup resolves");
    Check(B139("(function(){ var d = Object.getOwnPropertyDescriptor(Node.prototype, 'firstChild'); var d2 = Object.getOwnPropertyDescriptor(Node.prototype, 'textContent'); var d3 = Object.getOwnPropertyDescriptor(Node.prototype, 'isConnected'); return (d && typeof d.get === 'function' && d.set === undefined && d.configurable && d.enumerable && d2 && typeof d2.get === 'function' && typeof d2.set === 'function' && d3 && typeof d3.get === 'function') ? 'yes' : 'no'; })()"),
        "139: Node.prototype carries own accessor descriptors (firstChild get-only, textContent get+set, isConnected) with Web IDL attributes");
    Check(B139("(function(){ var a = Object.getOwnPropertyDescriptor(Node.prototype, 'appendChild'); var r = Object.getOwnPropertyDescriptor(Node.prototype, 'replaceChild'); var c = Object.getOwnPropertyDescriptor(Node.prototype, 'contains'); return (a && typeof a.value === 'function' && a.writable && a.enumerable && a.configurable && a.value.length === 1 && r && r.value.length === 2 && c && c.value.length === 1) ? 'yes' : 'no'; })()"),
        "139: Node.prototype carries own data descriptors for the mutation operations with Web IDL lengths");
    Check(B139("(function(){ var ch = Object.getOwnPropertyDescriptor(Element.prototype, 'children'); var ih = Object.getOwnPropertyDescriptor(Element.prototype, 'innerHTML'); var cn = Object.getOwnPropertyDescriptor(Element.prototype, 'className'); var fec = Object.getOwnPropertyDescriptor(Element.prototype, 'firstElementChild'); var sa = Object.getOwnPropertyDescriptor(Element.prototype, 'setAttribute'); var ta = Object.getOwnPropertyDescriptor(Element.prototype, 'toggleAttribute'); return (ch && typeof ch.get === 'function' && ih && typeof ih.get === 'function' && typeof ih.set === 'function' && cn && typeof cn.get === 'function' && typeof cn.set === 'function' && fec && typeof fec.get === 'function' && sa && sa.value.length === 2 && ta && typeof ta.value === 'function' && ta.value.length === 1) ? 'yes' : 'no'; })()"),
        "139: Element.prototype carries the traversal accessors, innerHTML, className and the attribute operations as own descriptors");
    Check(B139("(function(){ var ih = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'innerHTML'); var f = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'focus'); var c = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'contains'); var t = Object.getOwnPropertyDescriptor(HTMLTemplateElement.prototype, 'innerHTML'); return (ih && typeof ih.get === 'function' && f && typeof f.value === 'function' && c && typeof c.value === 'function' && t && typeof t.get === 'function') ? 'yes' : 'no'; })()"),
        "139: HTMLElement.prototype carries its own duplicate descriptors (innerHTML, focus, contains) and HTMLTemplateElement.prototype its innerHTML");
    Check(B139("(function(){ var ae = Object.getOwnPropertyDescriptor(Document.prototype, 'activeElement'); var im = Object.getOwnPropertyDescriptor(Document.prototype, 'importNode'); var ef = Object.getOwnPropertyDescriptor(Document.prototype, 'elementFromPoint'); var gi = Object.getOwnPropertyDescriptor(Document.prototype, 'getElementById'); var fc = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'children'); var qs = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'querySelector'); var rc = Object.getOwnPropertyDescriptor(DocumentFragment.prototype, 'replaceChildren'); var sr = Object.getOwnPropertyDescriptor(ShadowRoot.prototype, 'innerHTML'); return (ae && typeof ae.get === 'function' && im && im.value.length === 1 && ef && ef.value.length === 2 && gi && typeof gi.value === 'function' && fc && typeof fc.get === 'function' && qs && typeof qs.value === 'function' && rc && typeof rc.value === 'function' && sr && typeof sr.get === 'function' && typeof sr.set === 'function') ? 'yes' : 'no'; })()"),
        "139: Document.prototype, DocumentFragment.prototype and ShadowRoot.prototype carry their own descriptors");
    Check(B139("(function(){ var m = window.__m; return (!m.host.hasOwnProperty('firstChild') && !m.host.hasOwnProperty('appendChild') && !m.host.hasOwnProperty('innerHTML') && !m.host.hasOwnProperty('getAttribute') && !m.host.hasOwnProperty('textContent') && !document.hasOwnProperty('getElementById') && !document.hasOwnProperty('activeElement')) ? 'yes' : 'no'; })()"),
        "139: migrated names are not own properties of wrappers (no legacy per-instance exposure masks the prototypes)");
    Check(B139("(function(){ var m = window.__m; return (m.host.firstChild === m.p1 && m.host.lastChild === m.s1 && m.p1.nextSibling.nodeType === 3 && m.s1.previousSibling.nodeType === 3 && m.host.childNodes.length === 3 && m.host.parentNode === document.body && m.p1.parentElement === m.host && m.host.textContent === 'onemidtwo') ? 'yes' : 'no'; })()"),
        "139: Node traversal resolves through the spliced chain on real wrappers");
    Check(B139("(function(){ var m = window.__m; return (m.host.children.length === 2 && m.host.firstElementChild === m.p1 && m.host.lastElementChild === m.s1 && m.host.childElementCount === 2 && m.s1.previousElementSibling === m.p1 && m.p1.nextElementSibling === m.s1 && m.p1.previousElementSibling === null && m.s1.nextElementSibling === null) ? 'yes' : 'no'; })()"),
        "139: Element traversal accessors resolve through the chain");
    Check(B139("(function(){ return (document.firstElementChild === document.documentElement && document.lastElementChild === document.documentElement && document.children.length === 1 && document.childElementCount === 1) ? 'yes' : 'no'; })()"),
        "139: Document traversal accessors resolve through the document wrapper's spliced chain");
    Check(B139("(function(){ var m = window.__m; var r1 = m.host.isConnected === true; var fresh = document.createElement('div'); var r2 = fresh.isConnected === false; document.body.appendChild(fresh); var r3 = fresh.isConnected === true; document.body.removeChild(fresh); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: isConnected tracks the composed-tree relation");
    Check(B139("(function(){ var e = document.createElement('div'); e.textContent = 'abc'; var r1 = e.textContent === 'abc' && e.childNodes.length === 1 && e.firstChild.nodeType === 3; e.innerHTML = '<b id=\"inb\">x</b>'; var r2 = e.querySelector('b') !== null && e.innerHTML.indexOf('inb') >= 0; e.className = 'a b'; var r3 = e.getAttribute('class') === 'a b' && e.className === 'a b'; return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: textContent, innerHTML and className read/write through the migrated accessors");
    Check(B139("(function(){ var a = document.createElement('div'), b = document.createElement('span'), c = document.createElement('p'), d = document.createElement('em'); a.appendChild(b); var r1 = a.firstChild === b; a.insertBefore(c, b); var r2 = a.firstChild === c && a.lastChild === b; var ret = a.replaceChild(d, c); var r3 = ret === c && a.firstChild === d && a.childNodes.length === 2; var r4 = a.contains(b) && a.contains(a) && !a.contains(c) && a.contains(null) === false; var cl = a.cloneNode(true); var r5 = cl !== a && cl.childNodes.length === 2 && cl.firstChild.tagName === 'EM'; var rm = a.removeChild(b); var r6 = rm === b && a.childNodes.length === 1; return (r1 && r2 && r3 && r4 && r5 && r6) ? 'yes' : 'no'; })()"),
        "139: Node mutation operations behave through the migrated descriptors (appendChild, insertBefore, replaceChild returns the replaced node, contains incl. null, deep cloneNode, removeChild)");
    Check(B139("(function(){ var e = document.createElement('div'); e.setAttribute('data-x', '1'); var r1 = e.getAttribute('data-x') === '1' && e.hasAttribute('data-x'); var t1 = e.toggleAttribute('data-x'); var r2 = t1 === false && !e.hasAttribute('data-x'); var t2 = e.toggleAttribute('data-x'); var r3 = t2 === true && e.getAttribute('data-x') === ''; var t3 = e.toggleAttribute('data-x', true); var r4 = t3 === true && e.hasAttribute('data-x'); var t4 = e.toggleAttribute('data-x', false); var r5 = t4 === false && !e.hasAttribute('data-x'); e.setAttribute('data-y', 'z'); e.removeAttribute('data-y'); var r6 = e.getAttribute('data-y') === null; return (r1 && r2 && r3 && r4 && r5 && r6) ? 'yes' : 'no'; })()"),
        "139: the attribute operations behave through the migrated descriptors, toggleAttribute in both directions with force honoured");
    Check(B139("(function(){ var e = document.createElement('div'); var s = document.createElement('span'); e.append('a', s, 'b'); var r1 = e.childNodes.length === 3 && e.firstChild.nodeType === 3 && e.textContent === 'ab'; e.prepend('z'); var r2 = e.firstChild.textContent === 'z' && e.childNodes.length === 4; e.replaceChildren('only'); var r3 = e.childNodes.length === 1 && e.textContent === 'only'; e.replaceChildren(); var r4 = e.childNodes.length === 0; return (r1 && r2 && r3 && r4) ? 'yes' : 'no'; })()"),
        "139: ParentNode append/prepend/replaceChildren behave through the migrated descriptors with string conversion");
    Check(B139("(function(){ var m = window.__m; var r1 = m.host.querySelector('span') === m.s1 && m.host.querySelectorAll('p').length === 1 && m.host.querySelectorAll('span').length === 1; var frag = document.createDocumentFragment(); var fd = document.createElement('div'); frag.appendChild(fd); var r2 = frag.children.length === 1 && frag.firstElementChild === fd && frag.querySelector('div') === fd; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: querySelector/querySelectorAll and the fragment ParentNode surface behave through the migrated descriptors");
    Check(B139("(function(){ var host = document.getElementById('shadowhost'); var sr = host.attachShadow({ mode: 'open' }); sr.innerHTML = '<i id=\"in1\">x</i>'; var r1 = sr.querySelector('i') !== null && sr.children.length === 1 && sr.childElementCount === 1; var r2 = sr.textContent === 'x' && sr.firstChild !== null && sr.firstElementChild.tagName === 'I'; var extra = document.createElement('u'); sr.appendChild(extra); var r3 = sr.lastChild === extra && sr.contains(extra); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: the shadow root resolves the migrated Node, DocumentFragment and ShadowRoot members through its spliced chain");
    Check(B139("(function(){ var m = window.__m; var r1 = document.getElementById('sib') === m.sib; var imp = document.importNode(m.p1, true); var r2 = imp !== m.p1 && imp.tagName === 'P' && imp.isConnected === false && imp.textContent === 'one'; var one = document.elementFromPoint(5, 5); var all = document.elementsFromPoint(5, 5); var r3 = one !== null && all.length >= 1 && all[0] === one && document.elementFromPoint(100000, 100000) === null && document.elementsFromPoint(100000, 100000).length === 0; return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: Document operations behave through the migrated descriptors (getElementById, importNode deep clone, elementFromPoint/elementsFromPoint hit logic with an honest empty far away)");
    Check(B139("(function(){ var m = window.__m; m.inp.focus(); var r1 = document.activeElement === m.inp; m.inp.blur(); var r2 = document.activeElement === document.body; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: focus/blur behave through the migrated descriptors and document.activeElement follows");
    Check(B139("(function(){ var m = window.__m; window.__savedFC = Object.getOwnPropertyDescriptor(Node.prototype, 'firstChild').get; var marker = document.createElement('b'); window.__fcMarker = marker; Object.defineProperty(Node.prototype, 'firstChild', { get: function () { return marker; }, configurable: true, enumerable: true }); return (m.host.firstChild === marker) ? 'yes' : 'no'; })()"),
        "139: patching Node.prototype.firstChild governs instance lookup (lookup-effect form)");
    Check(B139("(function(){ var m = window.__m; Object.defineProperty(Node.prototype, 'firstChild', { get: window.__savedFC, configurable: true, enumerable: true }); return (m.host.firstChild === m.p1) ? 'yes' : 'no'; })()"),
        "139: restoring Node.prototype.firstChild restores native lookup");
    Check(B139("(function(){ var m = window.__m; var saved = Node.prototype.appendChild; var kid = document.createElement('u'); var calls = 0; Node.prototype.appendChild = function (n) { calls++; return n; }; var viaPatch = m.host.appendChild(kid); var r1 = calls === 1 && kid.parentNode === null; var savedRet = saved.call(m.host, kid); var r2 = savedRet === kid && kid.parentNode === m.host; m.host.removeChild(kid); Node.prototype.appendChild = saved; var kid2 = document.createElement('u'); m.host.appendChild(kid2); var r3 = kid2.parentNode === m.host; m.host.removeChild(kid2); return (r1 && r2 && r3) ? 'yes' : 'no'; })()"),
        "139: patching Node.prototype.appendChild governs lookup, the saved native still invokes against the real receiver, and restore reinstates it");
    Check(B139("(function(){ var m = window.__m; var saved = Object.getOwnPropertyDescriptor(Element.prototype, 'getAttribute') ? Element.prototype.getAttribute : null; var orig = Element.prototype.getAttribute; Element.prototype.getAttribute = function (n) { return 'patched'; }; var r1 = m.host.getAttribute('id') === 'patched'; Element.prototype.getAttribute = orig; var r2 = m.host.getAttribute('id') === 'host'; return (r1 && r2 && saved === orig) ? 'yes' : 'no'; })()"),
        "139: patching Element.prototype.getAttribute governs lookup and restore reinstates the native");
    Check(B139("(function(){ var m = window.__m; var orig = Document.prototype.getElementById; var marker = document.createElement('b'); Document.prototype.getElementById = function (id) { return marker; }; var r1 = document.getElementById('sib') === marker; Document.prototype.getElementById = orig; var r2 = document.getElementById('sib') === m.sib; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: patching Document.prototype.getElementById governs lookup and restore reinstates the native");
    Check(B139("(function(){ var host = document.getElementById('shadowhost'); var sr = host.shadowRoot; var orig = DocumentFragment.prototype.querySelector; var marker = document.createElement('b'); DocumentFragment.prototype.querySelector = function (s) { return marker; }; var r1 = sr.querySelector('i') === marker; DocumentFragment.prototype.querySelector = orig; var r2 = sr.querySelector('i') !== null && sr.querySelector('i').tagName === 'I'; return (r1 && r2) ? 'yes' : 'no'; })()"),
        "139: patching DocumentFragment.prototype.querySelector governs shadow-root lookup (the shadow chain genuinely traverses the fragment prototype) and restore reinstates it");
    Check(B139("(function(){ try { Node.prototype.appendChild.call({}, document.createElement('div')); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a migrated operation on a plain-object receiver throws TypeError (brand is private data, not the chain)");
    Check(B139("(function(){ var f = Object.create(Node.prototype); try { void f.firstChild; return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: reading a migrated accessor on a forged Object.create(Node.prototype) receiver throws TypeError");
    Check(B139("(function(){ try { Element.prototype.setAttribute.call({}, 'a', 'b'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a migrated Element operation on a plain-object receiver throws TypeError");
    Check(B139("(function(){ var m = window.__m; try { Document.prototype.getElementById.call(m.host, 'sib'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a Document operation invoked with an element receiver throws TypeError (the Document brand is the document node)");
    Check(B139("(function(){ var m = window.__m; try { DocumentFragment.prototype.querySelector.call(m.host, 'div'); return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: a DocumentFragment operation invoked with a plain element receiver throws TypeError (the Fragment brand is fragment-ness)");
    Check(B139("(function(){ var f = Object.create(Node.prototype); try { f.textContent = 'x'; return 'no-throw'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'wrong'; } })()"),
        "139: writing a migrated accessor on a forged receiver throws TypeError");
    Check(B139("(function(){ class XMig extends HTMLElement {} customElements.define('x-mig139', XMig); var el = document.createElement('x-mig139'); var migrated = ['appendChild', 'insertBefore', 'removeChild', 'replaceChild', 'cloneNode', 'contains', 'firstChild', 'lastChild', 'childNodes', 'textContent', 'innerHTML', 'children', 'getAttribute', 'setAttribute', 'querySelector', 'append', 'focus']; var own = migrated.filter(function (n) { return el.hasOwnProperty(n); }); return own.length === 0 ? 'yes' : 'no'; })()"),
        "139: repair measurement -- a customized element carries no repaired own property for any migrated name (the migration eliminates the group's dependence on repaired members)");
    Check(B139("(function(){ var el = document.createElement('x-mig139'); return (el.hasOwnProperty('getElementsByTagName') || el.hasOwnProperty('click')) ? 'yes' : 'no'; })()"),
        "139: repair contrast -- an unmigrated class-table function still repairs to an own property, so the measurement discriminates");
    Console.WriteLine("Descriptor-migration checks passed");
}
else Console.WriteLine("139: skipped (no Lexbor/JSC)");

// ---- 140. A3.3 advisor findings A and B, and the setter
// verification (finding C): prototype establishment failure is a
// failed construction (the constructor body never runs against
// the wrong prototype); a constructor returning a different
// object fails the construction (Chrome for Testing 158 measured
// at C:\dev\bprobe: no exception reaches page code, the element
// stays uncustomized, no lifecycle, no retry); a custom setter
// under a class-table attribute name runs on assignment.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ce140Fetch = new CE140Fetcher();
    using var view140 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ce140Fetch), ce140Fetch, networkGrant);
    await view140.NavigateAsync(new Uri("https://ce140.test/"));
    await view140.RunScriptsAsync();
    string S140(string s) => view140.Evaluate(s) as string ?? "";
    bool B140(string s) => S140(s) == "yes";
    Check(B140("(function(){ window.__fz = { body: 0, conn: 0 }; class XF extends HTMLElement { constructor() { super(); window.__fz.body++; } connectedCallback() { window.__fz.conn++; } } window.__XF = XF; Object.preventExtensions(document.getElementById('fz')); customElements.define('x-freeze', XF); var el = document.getElementById('fz'); return (window.__fz.body === 0 && window.__fz.conn === 0 && !(el instanceof XF) && Object.getPrototypeOf(el) !== XF.prototype) ? 'yes' : 'no'; })()"),
        "140: a failed prototype establishment (non-extensible element) is a failed construction -- the constructor body never runs, no lifecycle, prototype not adopted");
    Check(B140("(function(){ var ok = document.createElement('x-freeze'); return (window.__fz.body === 1 && ok instanceof window.__XF) ? 'yes' : 'no'; })()"),
        "140: the same class constructs normally on an extensible element (the failure was the establishment, not the class)");
    Check(B140("(function(){ window.__lf = { body: 0 }; function LegF() { window.__lf.body++; } LegF.prototype = Object.create(HTMLElement.prototype); LegF.prototype.constructor = LegF; window.__LegF = LegF; Object.preventExtensions(document.getElementById('lfz')); customElements.define('x-legfrz', LegF); var el = document.getElementById('lfz'); return (window.__lf.body === 0 && !(el instanceof LegF)) ? 'yes' : 'no'; })()"),
        "140: the legacy-constructor path also fails the construction on establishment failure (the constructor is never invoked)");
    Check(B140("(function(){ window.__xr = { conn: 0 }; class XR extends HTMLElement { constructor() { super(); return document.createElement('div'); } connectedCallback() { window.__xr.conn++; } } customElements.define('x-ret', XR); var el = document.getElementById('xr'); var created = document.createElement('x-ret'); document.getElementById('host140').appendChild(created); return (!(el instanceof XR) && !(created instanceof XR) && window.__xr.conn === 0 && el.tagName === 'X-RET' && created.tagName === 'X-RET') ? 'yes' : 'no'; })()"),
        "140: a constructor returning a different object fails the construction on both the parser and createElement paths (Chrome-measured outcome: uncustomized, no lifecycle, insertion does not retry)");
    Check(B140("(function(){ window.__xpConn = 0; class XP extends HTMLElement { constructor() { super(); return 42; } connectedCallback() { window.__xpConn++; } } customElements.define('x-prim140', XP); var el = document.createElement('x-prim140'); document.getElementById('host140').appendChild(el); return (!(el instanceof XP) && Object.getPrototypeOf(el) !== XP.prototype && window.__xpConn === 0) ? 'yes' : 'no'; })()"),
        "140: a primitive return also fails the construction (Chrome-matched: the JSC [[Construct]] result is an object other than the wrapper, so the return-identity guard catches both return kinds)");
    Check(B140("(function(){ window.__setId = []; class XS extends HTMLElement { set id(v) { window.__setId.push(v); } } customElements.define('x-set140', XS); var el = document.createElement('x-set140'); el.id = 'sentinel140'; return (window.__setId.length === 1 && window.__setId[0] === 'sentinel140' && el.getAttribute('id') === null) ? 'yes' : 'no'; })()"),
        "140: a custom setter under a class-table attribute name (id) runs on assignment and the table setter does not write the attribute");
    Console.WriteLine("Establishment/return-identity checks passed");
}
else Console.WriteLine("140: skipped (no Lexbor/JSC)");

// ---- 141. Element.attributes + NamedNodeMap (the kevlar
// ytd-app upgrade fix): NCT had get/setAttribute and
// getAttributeNode but no attributes property at all --
// el.attributes read undefined on every element. Polymer's
// template parse (_parseTemplateChildNodes in the served kevlar
// bundle) reads a nested template element's attributes.length
// unguarded while constructing against the PARSED element (its
// light DOM carries the template child), so the define-time
// upgrade died in the constructor with "undefined is not an
// object (evaluating 'N.attributes.length')" and the element was
// marked failed; a bare createElement product never runs that
// parse during construction, which is why fresh construction
// completed in A3.4. The fixture reproduces the discriminated
// condition (a parsed element, define-time upgrade, the parse in
// the constructor) plus the direct map surface. Diagnosis record:
// tasks-lists/youtube-capability-programme.md.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ce141Fetch = new CE141Fetcher();
    using var view141 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ce141Fetch), ce141Fetch, networkGrant);
    await view141.NavigateAsync(new Uri("https://ce141.test/"));
    await view141.RunScriptsAsync();
    string S141(string s) => view141.Evaluate(s) as string ?? "";
    bool B141(string s) => S141(s) == "yes";
    _ = S141("(function(){ window.__r141 = {}; try {"
        + " class XApp141 extends HTMLElement {"
        + "   constructor() { super();"
        + "     var tpl = this.querySelector('template');"
        + "     var content = tpl.content;"
        + "     for (var n = content.firstChild; n; n = n.nextSibling) {"
        + "       if (n.localName === 'template') {"
        + "         var is = n.getAttribute('is');"
        + "         if (is === 'dom-if' || is === 'dom-repeat') {"
        + "           window.__r141.count = n.attributes.length;"
        + "           var first = n.attributes[0];"
        + "           window.__r141.firstName = first && first.name; window.__r141.firstValue = first && first.value;"
        + "           window.__r141.fromNames = Array.from(n.attributes).map(function(a){ return a.name; }).join(',');"
        + "         }"
        + "       }"
        + "     }"
        + "     window.__r141.ctorDone = true;"
        + "   }"
        + "   connectedCallback() { window.__r141.connected = true; }"
        + " }"
        + " window.__XApp141 = XApp141;"
        + " customElements.define('x-app141', XApp141);"
        + " } catch (e) { window.__r141.error = e.name + ': ' + e.message; }"
        + " return 'done'; })()");
    Check(B141("(function(){ return (window.__r141.ctorDone === true && !window.__r141.error) ? 'yes' : 'no'; })()"),
        "141: define-time upgrade of a parsed element whose constructor performs the Polymer template-child attribute parse completes (the kevlar ytd-app failure shape)");
    Check(B141("(function(){ var r = window.__r141; return (r.count === 2 && r.firstName === 'is' && r.firstValue === 'dom-if' && r.fromNames === 'is,data-y') ? 'yes' : 'no'; })()"),
        "141: the constructor's attribute reads are correct -- length, indexed destructure of name/value, and Array.from over the map");
    Check(B141("(function(){ return (window.__r141.connected === true && document.getElementById('app') instanceof window.__XApp141) ? 'yes' : 'no'; })()"),
        "141: the upgraded parsed element is an instance of its class and its connectedCallback ran");
    Check(B141("(function(){ try { return (typeof document.getElementById('t').attributes === 'object' && document.getElementById('t').attributes.length === 1) ? 'yes' : 'no'; } catch (e) { return 'threw'; } })()"),
        "141: a parsed template element's attributes.length reads without throwing (the exact expression species that threw on kevlar)");
    Check(B141("(function(){ var e = document.getElementById('d'); return (typeof NamedNodeMap === 'function' && e.attributes === e.attributes && e.attributes instanceof NamedNodeMap) ? 'yes' : 'no'; })()"),
        "141: el.attributes is one stable object per element and an instance of the NamedNodeMap interface");
    Check(B141("(function(){ var m = document.getElementById('d').attributes; return (m.length === 3 && m[0].name === 'id' && m[1].name === 'class' && m[2].name === 'title' && m.item(1).name === 'class' && m.item(99) === null) ? 'yes' : 'no'; })()"),
        "141: the map enumerates the parsed attributes in order through indexed access and item(), with item() out of range returning null");
    Check(B141("(function(){ var m = document.getElementById('d').attributes; return (m['title'].value === 't' && m.getNamedItem('class').value === 'a' && m.getNamedItem('nope') === null) ? 'yes' : 'no'; })()"),
        "141: named access and getNamedItem resolve values; a missing name returns null");
    Check(B141("(function(){ var e = document.getElementById('d'); var m = e.attributes; e.setAttribute('data-z', '9'); var a = m.length; e.removeAttribute('data-z'); return (a === 4 && m.length === 3) ? 'yes' : 'no'; })()"),
        "141: the map is live -- setAttribute/removeAttribute move the same map object's length");
    Check(B141("(function(){ var e = document.getElementById('d'); var at = document.createAttribute('data-new'); at.value = 'v1'; var prev = e.attributes.setNamedItem(at); var got = e.getAttribute('data-new'); var rem = e.attributes.removeNamedItem('data-new'); var gone = e.getAttribute('data-new') === null && e.attributes.length === 3; var threw = 'no'; try { e.attributes.removeNamedItem('nope'); } catch (err) { threw = err.name; } return (prev === null && got === 'v1' && rem !== null && rem.name === 'data-new' && rem.value === 'v1' && gone && threw === 'NotFoundError') ? 'yes' : 'no'; })()"),
        "141: setNamedItem/removeNamedItem round-trip through document.createAttribute; removing a missing name throws NotFoundError");
    Check(B141("(function(){ var b = document.createElement('div'); var r1 = b.hasAttributes() === false; b.setAttribute('a', '1'); var r2 = b.hasAttributes() === true; b.removeAttribute('a'); var r3 = b.hasAttributes() === false; var r4 = document.getElementById('d').hasAttributes() === true; return (r1 && r2 && r3 && r4) ? 'yes' : 'no'; })()"),
        "141: hasAttributes tracks attribute presence (the guarded companion read in Polymer's template parse)");
    Check(B141("(function(){ window.__bare141 = {}; class XBare141 extends HTMLElement { constructor() { super(); window.__bare141.len = this.attributes.length; } } customElements.define('x-bare141', XBare141); var el = document.createElement('x-bare141'); return (window.__bare141.len === 0 && el instanceof XBare141) ? 'yes' : 'no'; })()"),
        "141: a bare createElement product's constructor reads this.attributes.length === 0 without throwing (the fresh-construction side)");
    Console.WriteLine("NamedNodeMap checks passed");
}
else Console.WriteLine("141: skipped (no Lexbor/JSC)");

// ---- 142. Iteration protocols I: DOMTokenList + NodeList.
// The kevlar ytd-app connectedCallback died on
// "TypeError: {} is not iterable" iterating
// for (let x of p.classList): DOMTokenList had no
// Symbol.iterator (and no length / item / indexed access at
// all). Chrome measurement (Chrome for Testing 158, fixtures
// recorded in tasks-lists/youtube-capability-programme.md):
// the collection prototypes hold the realm's OWN Array
// iteration functions by identity, so their iterators are
// genuine ArrayIterators over the list object -- index-based
// LIVE semantics (an appended item is visited; removing the
// visited item skips the next), forEach snapshots the length
// at entry, and receivers are generic (no brand check).
// NCT now captures the Array intrinsics at realm
// initialization and installs them on the genuine interface
// prototypes; DOMTokenList and childNodes became dedicated
// callback classes serving live length + indexed access from
// native storage, querySelectorAll NodeLists keep a static
// snapshot storage.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iter142Fetch = new Iter142Fetcher();
    using var view142 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iter142Fetch), iter142Fetch, networkGrant);
    await view142.NavigateAsync(new Uri("https://iter142.test/"));
    await view142.RunScriptsAsync();
    string S142(string s) => view142.Evaluate(s) as string ?? "";
    bool B142(string s) => S142(s) == "yes";
    Check(B142("(function(){ var cl = document.getElementById('host').classList; return (typeof DOMTokenList === 'function' && cl instanceof DOMTokenList && DOMTokenList.prototype.isPrototypeOf(cl)) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList interface exists; classList is an instance with the genuine prototype in its chain");
    Check(B142("(function(){ var P = DOMTokenList.prototype; return (P.values === Array.prototype.values && P[Symbol.iterator] === P.values && P.keys === Array.prototype.keys && P.entries === Array.prototype.entries && P.forEach === Array.prototype.forEach) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList.prototype holds the realm Array intrinsics by identity (Chrome-measured); Symbol.iterator === values");
    Check(B142("(function(){ var di = Object.getOwnPropertyDescriptor(DOMTokenList.prototype, Symbol.iterator); var dv = Object.getOwnPropertyDescriptor(DOMTokenList.prototype, 'values'); return (di.writable && !di.enumerable && di.configurable && dv.writable && dv.enumerable && dv.configurable) ? 'yes' : 'no'; })()"),
        "142: Symbol.iterator is a non-enumerable data property and values an enumerable one on DOMTokenList.prototype (Web IDL shapes)");
    Check(B142("Object.prototype.toString.call(document.getElementById('host').classList) === '[object DOMTokenList]' ? 'yes' : 'no'"),
        "142: Object.prototype.toString of a classList reads [object DOMTokenList]");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; return (cl.length === 3 && cl.item(0) === 'a' && cl.item(2) === 'c' && cl.item(3) === null && cl[0] === 'a' && cl[1] === 'b' && cl.value === 'a b c' && String(cl) === 'a b c') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList length / item / indexed access / value / stringifier over the class attribute");
    Check(B142("(function(){ var h = document.getElementById('host'); return (h.classList === h.classList) ? 'yes' : 'no'; })()"),
        "142: classList identity is stable across repeated access");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var out = []; for (var x of cl) out.push(x); return (out.join(',') === 'a,b,c' && [...cl].join(',') === 'a,b,c' && Array.from(cl).join(',') === 'a,b,c') ? 'yes' : 'no'; })()"),
        "142: for-of, spread and Array.from over classList all yield the token sequence (the kevlar iteration)");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var e = [...cl.entries()]; return (e.length === 3 && e[0][0] === 0 && e[0][1] === 'a' && e[2][1] === 'c' && [...cl.keys()].join(',') === '0,1,2') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList entries yield [index, token] pairs and keys yield indices");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var seen = []; var marker = {}; cl.forEach(function (v, i, l) { seen.push(v + i + (l === cl) + (this === marker)); }, marker); return (seen.join('|') === 'a0truetrue|b1truetrue|c2truetrue') ? 'yes' : 'no'; })()"),
        "142: DOMTokenList forEach passes (value, index, the list) and the thisArg as receiver");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var t = 'sentinel'; cl.forEach(function () { 'use strict'; if (t === 'sentinel') t = this; }); return (t === undefined) ? 'yes' : 'no'; })()"),
        "142: DOMTokenList forEach with no thisArg gives an undefined receiver in strict mode");
    Check(B142("(function(){ var e = document.createElement('div'); e.setAttribute('class', 'x x y'); return (e.classList.length === 2 && [...e.classList].join(',') === 'x,y' && e.classList[1] === 'y' && e.classList.item(1) === 'y') ? 'yes' : 'no'; })()"),
        "142: duplicate tokens collapse at parse (ordered set): class='x x y' has length 2");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.add('z'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,b,c,z') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- a token appended mid-iteration is visited (index-based live semantics, Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.remove('a'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,c') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- removing the visited token skips the next (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'a b c'; var it = e.classList[Symbol.iterator](); var out = [it.next().value]; e.classList.remove('b'); var s; while (!(s = it.next()).done) out.push(s.value); return (out.join(',') === 'a,c') ? 'yes' : 'no'; })()"),
        "142: mutation during iteration -- removing the next token means it is never yielded (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'p q r'; var out = []; e.classList.forEach(function (v) { out.push(v); e.classList.remove(v); }); return (out.join(',') === 'p,r' && e.classList.length === 1) ? 'yes' : 'no'; })()"),
        "142: forEach removing the current token visits p then r (Array forEach hole-skipping, Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); e.className = 'p q'; var out = []; e.classList.forEach(function (v) { out.push(v); e.classList.add('r'); }); return (out.join(',') === 'p,q') ? 'yes' : 'no'; })()"),
        "142: forEach snapshots the length at entry -- a token appended during forEach is not visited (Chrome-measured)");
    Check(B142("(function(){ var it = DOMTokenList.prototype.values.call({}); return (it.next().done === true) ? 'yes' : 'no'; })()"),
        "142: values on a plain-object receiver yields an immediately-done iterator (generic Array semantics, no brand check)");
    Check(B142("(function(){ try { DOMTokenList.prototype.values.call(null); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "142: values on a null receiver throws the Array TypeError (generic semantics, Chrome-measured)");
    Check(B142("(function(){ var out = []; var it = DOMTokenList.prototype.values.call({ length: 2, 0: 'x', 1: 'y' }); var s; while (!(s = it.next()).done) out.push(s.value); var seen = []; DOMTokenList.prototype.forEach.call({ length: 2, 0: 'x', 1: 'y' }, function (v, i) { seen.push(v + i); }); return (out.join(',') === 'x,y' && seen.join(',') === 'x0,y1') ? 'yes' : 'no'; })()"),
        "142: values / forEach on a plain array-like receiver iterate its length and indices (Chrome-measured)");
    Check(B142("(function(){ var e = document.createElement('div'); var n = 0; for (var x of e.classList) n++; e.classList.forEach(function () { n += 100; }); return (n === 0 && e.classList.length === 0) ? 'yes' : 'no'; })()"),
        "142: an empty classList iterates and forEach-es to completion with no yields");
    Check(B142("(function(){ var e = document.createElement('div'); e.classList.value = 'x y'; return (e.getAttribute('class') === 'x y' && e.classList.length === 2) ? 'yes' : 'no'; })()"),
        "142: the DOMTokenList value setter writes the class attribute");
    Check(B142("(function(){ var cl = document.getElementById('host').classList; var orig = Array.prototype.values; Array.prototype.values = function () { return 'patched'; }; try { return ([...cl].join(',') === 'a,b,c') ? 'yes' : 'no'; } finally { Array.prototype.values = orig; } })()"),
        "142: the installed iterator is the intrinsic captured at realm initialization -- patching Array.prototype.values afterwards does not reach it");
    Check(B142("(function(){ var P = NodeList.prototype; return (P.values === Array.prototype.values && P[Symbol.iterator] === P.values && P.forEach === Array.prototype.forEach && Object.prototype.toString.call(document.getElementById('host').childNodes) === '[object NodeList]') ? 'yes' : 'no'; })()"),
        "142: NodeList.prototype holds the realm Array intrinsics by identity; childNodes stringifies as [object NodeList]");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var ok = (cn instanceof NodeList) && NodeList.prototype.isPrototypeOf(cn) && (h.childNodes === cn) && cn.length === 3 && cn[0].textContent === '1' && cn.item(1).textContent === '2' && cn.item(9) === null; document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes is a genuine NodeList with stable identity, length / item / indexed access");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i>'; document.body.appendChild(h); var cn = h.childNodes; var b = cn.length; var el = document.createElement('i'); h.appendChild(el); var a = cn.length; h.removeChild(el); var ok = (b === 2 && a === 3 && cn.length === 2); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: a held childNodes reference is LIVE -- it reflects later appends and removals (was a per-access snapshot)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var it = cn[Symbol.iterator](); var out = [it.next().value.textContent]; var el = document.createElement('i'); el.textContent = '4'; h.appendChild(el); var s; while (!(s = it.next()).done) out.push(s.value.textContent); var ok = (out.join(',') === '1,2,3,4'); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes iteration is live -- a node appended mid-iteration is visited (Chrome-measured)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var cn = h.childNodes; var it = cn[Symbol.iterator](); var out = [it.next().value.textContent]; h.removeChild(h.firstChild); var s; while (!(s = it.next()).done) out.push(s.value.textContent); var ok = (out.join(',') === '1,3'); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes iteration -- removing the visited node skips the next (Chrome-measured)");
    Check(B142("(function(){ var h = document.createElement('div'); h.innerHTML = '<i>1</i><i>2</i><i>3</i>'; document.body.appendChild(h); var out = []; h.childNodes.forEach(function (n) { out.push(n.textContent); h.appendChild(document.createElement('i')); }); var ok = (out.join(',') === '1,2,3' && h.childNodes.length === 6); document.body.removeChild(h); return ok ? 'yes' : 'no'; })()"),
        "142: childNodes forEach snapshots the length at entry -- appended nodes are not visited (Chrome-measured)");
    Check(B142("(function(){ var h = document.getElementById('host'); var q = document.querySelectorAll('#host i'); var b = q.length; var el = document.createElement('i'); h.appendChild(el); var a = q.length; var out = []; for (var n of q) out.push(n.textContent); h.removeChild(el); return (q instanceof NodeList && b === 3 && a === 3 && out.join(',') === '1,2,3' && typeof q.forEach === 'function') ? 'yes' : 'no'; })()"),
        "142: querySelectorAll NodeList is STATIC -- a held reference and its iteration ignore later appends");
    Console.WriteLine("DOMTokenList + NodeList iteration checks passed");
}
else Console.WriteLine("142: skipped (no Lexbor/JSC)");

// ---- 143. Iteration protocols II: HTMLCollection + children
// + NamedNodeMap. Per Web IDL + Chrome these two classes get
// Symbol.iterator ONLY (no values / keys / entries / forEach);
// children becomes a genuine live HTMLCollection (it was a
// plain array snapshot). NamedNodeMap's iterator could live
// on the genuine prototype after all -- the A3.3 splice
// carries the dedicated class onto NamedNodeMap.prototype --
// so no per-instance install and no migration remainder here.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var iter143Fetch = new Iter143Fetcher();
    using var view143 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), iter143Fetch), iter143Fetch, networkGrant);
    await view143.NavigateAsync(new Uri("https://iter143.test/"));
    await view143.RunScriptsAsync();
    string S143(string s) => view143.Evaluate(s) as string ?? "";
    bool B143(string s) => S143(s) == "yes";
    Check(B143("(function(){ var c = document.getElementsByTagName('i'); return (c instanceof HTMLCollection && HTMLCollection.prototype.isPrototypeOf(c)) ? 'yes' : 'no'; })()"),
        "143: getElementsByTagName result is an HTMLCollection with the genuine prototype in its chain");
    Check(B143("(function(){ var c = document.getElementsByTagName('i'); return (c.values === undefined && c.keys === undefined && c.entries === undefined && c.forEach === undefined && HTMLCollection.prototype.values === undefined && typeof c[Symbol.iterator] === 'function') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection carries Symbol.iterator ONLY -- no values / keys / entries / forEach (advisor matrix, Chrome-measured)");
    Check(B143("(function(){ return (HTMLCollection.prototype[Symbol.iterator] === Array.prototype.values && Object.prototype.toString.call(document.getElementsByTagName('i')) === '[object HTMLCollection]') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection.prototype[Symbol.iterator] is the realm Array values intrinsic; stringifies as [object HTMLCollection]");
    Check(B143("(function(){ var scope = document.createElement('div'); scope.innerHTML = '<b>1</b><b>2</b><b>3</b>'; document.body.appendChild(scope); var c = scope.getElementsByTagName('b'); var it = c[Symbol.iterator](); var out = [it.next().value.textContent]; var el = document.createElement('b'); el.textContent = '4'; scope.appendChild(el); var s; while (!(s = it.next()).done) out.push(s.value.textContent); document.body.removeChild(scope); return (out.join(',') === '1,2,3,4') ? 'yes' : 'no'; })()"),
        "143: HTMLCollection iteration is live -- an element appended mid-iteration is visited (Chrome-measured)");
    Check(B143("(function(){ var ss = [...document.scripts]; return (ss.length === 1 && ss[0].tagName === 'SCRIPT') ? 'yes' : 'no'; })()"),
        "143: document.scripts (an HTMLCollection) spreads to its script element");
    Check(B143("(function(){ return (document.getElementById('host').children instanceof HTMLCollection) ? 'yes' : 'no'; })()"),
        "143: children is a genuine HTMLCollection (was a plain array snapshot)");
    Check(B143("(function(){ var h = document.getElementById('host'); var kids = h.children; var same = (h.children === kids); var b = kids.length; var el = document.createElement('i'); h.appendChild(el); var a = kids.length; h.removeChild(el); return (same && b === 3 && a === 4 && kids.length === 3) ? 'yes' : 'no'; })()"),
        "143: children identity is stable and a held reference is live");
    Check(B143("(function(){ return ([...document.getElementById('host').children].map(function (e) { return e.textContent; }).join(',') === '1,2,3') ? 'yes' : 'no'; })()"),
        "143: children spreads to the element children in order");
    Check(B143("(function(){ var m = document.getElementById('attrs').attributes; return (m instanceof NamedNodeMap && NamedNodeMap.prototype.isPrototypeOf(m)) ? 'yes' : 'no'; })()"),
        "143: attributes is a NamedNodeMap with the genuine prototype in its chain (the dedicated class, spliced)");
    Check(B143("(function(){ var m = document.getElementById('attrs').attributes; return (m.values === undefined && m.keys === undefined && m.entries === undefined && m.forEach === undefined && typeof m[Symbol.iterator] === 'function') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap carries Symbol.iterator ONLY -- no values / keys / entries / forEach (advisor matrix, Chrome-measured)");
    Check(B143("(function(){ return (NamedNodeMap.prototype[Symbol.iterator] === Array.prototype.values && Object.prototype.toString.call(document.getElementById('attrs').attributes) === '[object NamedNodeMap]') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap.prototype[Symbol.iterator] is the realm Array values intrinsic; stringifies as [object NamedNodeMap]");
    Check(B143("(function(){ return ([...document.getElementById('attrs').attributes].map(function (a) { return a.name; }).join(',') === 'id,class,data-x,title') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap for-of yields the Attr objects in attribute order");
    Check(B143("(function(){ var e = document.getElementById('attrs'); var m = e.attributes; var it = m[Symbol.iterator](); var out = [it.next().value.name]; e.setAttribute('data-y', '2'); var s; while (!(s = it.next()).done) out.push(s.value.name); e.removeAttribute('data-y'); return (out.join(',') === 'id,class,data-x,title,data-y') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap iteration is live -- an attribute set mid-iteration is visited at the end (Chrome-measured)");
    Check(B143("(function(){ var e = document.getElementById('attrs'); var m = e.attributes; var it = m[Symbol.iterator](); var out = [it.next().value.name]; e.removeAttribute('id'); var s; while (!(s = it.next()).done) out.push(s.value.name); return (out.join(',') === 'id,data-x,title') ? 'yes' : 'no'; })()"),
        "143: NamedNodeMap iteration -- removing the visited attribute skips the next (Chrome-measured)");
    Console.WriteLine("HTMLCollection + NamedNodeMap iteration checks passed");
}
else Console.WriteLine("143: skipped (no Lexbor/JSC)");

// ---- 144. Collection iteration survives garbage collection.
// The kevlar "{} is not iterable" mechanism, reduced by the
// operand diagnosis (tasks-lists/youtube-capability-programme.md):
// a class's prototype object is materialized per context by JSC
// and is NOT rooted by the class definition. InstallCollection-
// Iteration splices the collection classes' prototypes onto the
// genuine interface prototypes; a garbage collection that runs
// while no instance of a collection class is alive reclaims the
// spliced prototype object, and the next instance materializes
// with a fresh prototype whose [[Prototype]] is the default --
// the splice silently gone, while the interface prototypes
// (reachable from the global constructors) survive and look
// installed. YouTube's boot allocates heavily before its
// components iterate classList / attributes, which is why the
// app realm threw while every lightly-allocating harness realm
// iterated correctly. The fix roots the spliced class
// prototypes for the bindings' lifetime (DomBindings). This
// section applies heavy allocation pressure BEFORE any
// collection is created in the realm, then checks all four
// collection classes -- and the EventTarget splice beneath every
// element -- still work.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var gc144Fetch = new GC144Fetcher();
    using var view144 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gc144Fetch), gc144Fetch, networkGrant);
    await view144.NavigateAsync(new Uri("https://gc144.test/"));
    await view144.RunScriptsAsync();
    string S144(string s) => view144.Evaluate(s) as string ?? "";
    bool B144(string s) => S144(s) == "yes";
    Check(B144("(function(){ var n = 0; for (var i = 0; i < 80; i++) { var a = []; for (var j = 0; j < 200000; j++) a.push({ x: j, s: 'v' + j }); n += a.length; a = null; } return n > 0 ? 'yes' : 'no'; })()"),
        "144: allocation pressure applied (16M transient objects) before any collection exists in the realm");
    Check(B144("(function(){ try { var out = []; for (var t of document.getElementById('host').classList) out.push(t); return out.join(',') === 'a,b' ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: DOMTokenList still iterates after GC pressure with no prior live instance (the kevlar classList throw site)");
    Check(B144("(function(){ try { return ([...document.getElementById('host').attributes].map(function (a) { return a.name; }).join(',') === 'id,class,title') ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: NamedNodeMap still iterates after GC pressure (the kevlar attributes throw site)");
    Check(B144("(function(){ try { var n = 0; for (var s of document.scripts) n++; return n === 1 ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: HTMLCollection (document.scripts) still iterates after GC pressure");
    Check(B144("(function(){ try { var n = 0; for (var c of document.getElementById('host').childNodes) n++; return n === 1 ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "144: NodeList (childNodes) still iterates after GC pressure");
    Check(B144("(function(){ var el = document.createElement('div'); return (typeof el.addEventListener === 'function' && typeof el.appendChild === 'function') ? 'yes' : 'no'; })()"),
        "144: the EventTarget class-prototype splice beneath every element also survives GC pressure");
    Console.WriteLine("GC-survival iteration checks passed");
}
else Console.WriteLine("144: skipped (no Lexbor/JSC)");

// ---- 145. Node constants and Element.matches.
// The kevlar "Illegal invocation" mechanism, reduced by the QS
// diagnosis (tasks-lists/youtube-capability-programme.md): the
// webcomponents bundle classifies every node with
// node.nodeType === Node.ELEMENT_NODE and matches candidates with
// a matcher captured at load from Element.prototype.matches. NCT
// had neither surface: the Node constants were undefined (so every
// element failed the === test, the polyfill's composed-tree
// querySelector search found nothing, the first scoped query in
// yt-icon-button's onPressedChanged_ returned null, and the chain
// _.iB(null).querySelector threw Illegal invocation on a
// null-this receiver JSC presented as the global object), and
// Element.matches did not exist at all (the composed search threw
// "na.call" once the constants were fixed). The emulated
// shadow-root stamp also threw inside the bundle: its scope guard
// nodeType !== Node.ELEMENT_NODE passed the polyfill's own root
// object (whose nodeType is likewise undefined) into a getAttribute
// call. This section pins both surfaces and the reduced lifecycle
// shape: a template-clone stamp followed by a composed walk in the
// bundle's own form (nodeType-constant gate + matches).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nc145Fetch = new NC145Fetcher();
    using var view145 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nc145Fetch), nc145Fetch, networkGrant);
    await view145.NavigateAsync(new Uri("https://nc145.test/"));
    await view145.RunScriptsAsync();
    string S145(string s) => view145.Evaluate(s) as string ?? "";
    bool B145(string s) => S145(s) == "yes";
    Check(B145("(function(){ var names = ['ELEMENT_NODE','ATTRIBUTE_NODE','TEXT_NODE','CDATA_SECTION_NODE','ENTITY_REFERENCE_NODE','ENTITY_NODE','PROCESSING_INSTRUCTION_NODE','COMMENT_NODE','DOCUMENT_NODE','DOCUMENT_TYPE_NODE','DOCUMENT_FRAGMENT_NODE','NOTATION_NODE']; var values = [1,2,3,4,5,6,7,8,9,10,11,12]; for (var i = 0; i < names.length; i++) if (Node[names[i]] !== values[i]) return 'no'; return 'yes'; })()"),
        "145: Node carries all twelve WebIDL nodeType constants with their standard values");
    Check(B145("(function(){ var d = Object.getOwnPropertyDescriptor(Node, 'ELEMENT_NODE'); return (d && d.value === 1 && d.writable === false && d.enumerable === true && d.configurable === false) ? 'yes' : 'no'; })()"),
        "145: a Node constant has the WebIDL constant descriptor (read-only, enumerable, non-configurable)");
    Check(B145("(function(){ var el = document.createElement('div'); return (Node.prototype.ELEMENT_NODE === 1 && el.ELEMENT_NODE === 1 && el.DOCUMENT_FRAGMENT_NODE === 11) ? 'yes' : 'no'; })()"),
        "145: the constants are on Node.prototype and read through to instances");
    Check(B145("(function(){ var b = document.getElementById('button'); var f = document.createDocumentFragment(); var t = document.createTextNode('x'); return (b.nodeType === Node.ELEMENT_NODE && f.nodeType === Node.DOCUMENT_FRAGMENT_NODE && t.nodeType === Node.TEXT_NODE && document.nodeType === Node.DOCUMENT_NODE) ? 'yes' : 'no'; })()"),
        "145: nodeType values cohere with the constants (the polyfill's classification comparisons)");
    Check(B145("(function(){ return (typeof Element.prototype.matches === 'function' && document.getElementById('button').matches === Element.prototype.matches) ? 'yes' : 'no'; })()"),
        "145: Element.prototype.matches exists and is the function instances dispatch to (the bundle captures it from the prototype)");
    Check(B145("(function(){ var b = document.getElementById('button'); return (b.matches('button') && b.matches('#button') && b.matches('.style-scope') && b.matches('button.style-scope.yt-icon-button')) ? 'yes' : 'no'; })()"),
        "145: matches() accepts tag, id, class and compound selectors");
    Check(B145("(function(){ var b = document.getElementById('button'); try { return (b.matches('#outer #button') && b.matches('div.wrap > button') && !b.matches('a') && !b.matches('#ic')) ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "145: matches() honours ancestor context and non-matches");
    Check(B145("(function(){ var b = document.getElementById('button'); var m = 'no', q = 'no'; try { b.matches('span, button'); } catch (e) { m = 'yes'; } try { document.querySelector('span, button'); } catch (e) { q = 'yes'; } return (m === 'yes' && q === 'yes') ? 'yes' : 'no'; })()"),
        "145: a selector LIST throws from matches() exactly as from querySelector -- BrowserSelector has no list support (pre-existing engine gap, recorded in the ledger; not a matches divergence");
    Check(B145("(function(){ var el = document.createElement('yt-icon-button'); el.setAttribute('class', 'style-scope'); return (el.matches('yt-icon-button.style-scope') && !el.matches('#button')) ? 'yes' : 'no'; })()"),
        "145: matches() works on a detached element");
    Check(B145("(function(){ try { Element.prototype.matches.call(document, 'div'); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "145: matches() on a foreign receiver throws Illegal invocation (the registered brand check)");
    Check(B145("(function(){ try { Element.prototype.matches.call(document.getElementById('tpl').content, 'div'); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "145: matches() on a template-content fragment receiver also throws -- matches carries the strict Element brand, excluding NCT's fragment/shadow-root nodes, which the engine models as Element-kind (the rest of the Element surface keeps the Node brand -- Polymer's template walk calls hasAttributes() on comment nodes and NCT serves it");
    Check(B145("(function(){ var host = document.getElementById('host'); var tpl = document.getElementById('tpl'); host.appendChild(tpl.content.cloneNode(true)); function walk(n) { for (var c = n.firstChild; c; c = c.nextSibling) { if (c.nodeType === Node.ELEMENT_NODE && c.matches('#stamped')) return c; var r = walk(c); if (r) return r; } return null; } var found = walk(host); return (found && found.id === 'stamped') ? 'yes' : 'no'; })()"),
        "145: the reduced kevlar shape -- a template-clone stamp, then a composed walk gated on Node.ELEMENT_NODE testing matches('#stamped'), finds the stamped button");
    Console.WriteLine("Node constants + Element.matches checks passed");
}
else Console.WriteLine("145: skipped (no Lexbor/JSC)");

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
        "146: a dynamic module script is classified and deferred in DS1 (not executed; DS3 owns module preparation)");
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
    Check(!ds146Fetch.Requested.Exists(u => u.Contains("dynamic-ext")),
        "146: DS1 does not fetch dynamic external scripts (preparation is recorded; fetching is DS2's)");
    Console.WriteLine("Dynamic scripts DS1 checks passed");
}
else Console.WriteLine("146: skipped (no Lexbor/JSC)");












// Regime-aware input settle (Gate D completion, Report 9): in
// owner-input mode a dispatched click is QUEUED - its effects land
// when the document's owner processes it, and the product publishes
// the click's full outcome before the processed counter moves, so
// waiting on that counter observes settled state. Outside that mode
// the dispatch was synchronous and this returns at once. Bounded:
// on timeout the caller's own assertion on the click's effect fails
// on its own terms.
static async Task<bool> InputSettled(BrowserPageView view, long baseline)
{
    if (!view.DispatchClickWasQueued) return true;
    for (var i = 0; i < 300; i++)
    {
        if (view.QueuedInputsProcessed + view.QueuedInputsDiscarded > baseline) return true;
        await Task.Delay(10);
    }
    return view.QueuedInputsProcessed + view.QueuedInputsDiscarded > baseline;
}

static bool Throws<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (T) { return true; }
    catch { return false; }
}

/// <summary>A one-request-per-connection loopback HTTP responder on
/// an ephemeral port, scripted by path. Records every request's path,
/// Cookie and Origin headers. The Gated response waits for ReleaseGate.</summary>
sealed class MiniHttpServer : IDisposable
{
    public static readonly (int Status, string Headers, string Body) Gated = (-1, "", "");
    private readonly TcpListener listener;
    private readonly Func<string, (int Status, string Headers, string Body)> responder;
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(string Path, string? Cookie, string? Origin, string? ContentType, byte[]? Body, string Method, IReadOnlyDictionary<string, string> Headers)> requests = new();
    private string? rootHtml;

    public MiniHttpServer(Func<string, (int Status, string Headers, string Body)> responder)
    {
        this.responder = responder;
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    /// <summary>An optional method-aware responder (path, method),
    /// consulted before the path responder; return null to fall
    /// through. Preflight fixtures answer OPTIONS here.</summary>
    public Func<string, string, (int Status, string Headers, string Body)?>? MethodResponder { get; set; }

    public int Port { get; }
    public List<(string Path, string? Cookie, string? Origin, string? ContentType, byte[]? Body, string Method, IReadOnlyDictionary<string, string> Headers)> Requests { get { lock (requests) return new(requests); } }
    public void SetRoot(string html) => rootHtml = html;
    public void ReleaseGate() => gate.TrySetResult();

    private async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop.Token); }
            catch { return; }
            _ = Serve(client);
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                // A peer that opens with something that is not HTTP
                // (a TLS ClientHello) sends a few hundred bytes then
                // waits for a reply that is not HTTP either: bound
                // the header read so the fixture closes instead of
                // deadlocking both sides.
                using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                headerTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                var headerBytes = new List<byte>();
                var one = new byte[1];
                while (headerBytes.Count < 16384)
                {
                    if (await stream.ReadAsync(one, headerTimeout.Token) == 0) return;
                    headerBytes.Add(one[0]);
                    int n = headerBytes.Count;
                    if (n >= 4 && headerBytes[n - 4] == '\r' && headerBytes[n - 3] == '\n' && headerBytes[n - 2] == '\r' && headerBytes[n - 1] == '\n') break;
                }
                var text = Encoding.ASCII.GetString(headerBytes.ToArray());
                var lines = text.Split("\r\n");
                // Not an HTTP request line (a TLS ClientHello from
                // an https-to-http probe looks like this): close, so
                // the peer's handshake fails fast instead of both
                // sides waiting on each other forever.
                if (!lines[0].StartsWith("GET ") && !lines[0].StartsWith("POST ") && !lines[0].StartsWith("HEAD ")
                    && !lines[0].StartsWith("OPTIONS ") && !lines[0].StartsWith("PUT ") && !lines[0].StartsWith("DELETE ")) return;
                var method = lines[0].Split(' ')[0];
                var path = lines[0].Split(' ')[1].Split('?')[0];
                string? cookie = null;
                string? origin = null;
                string? contentType = null;
                int contentLength = 0;
                var allHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines)
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0) allHeaders[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                    if (line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) cookie = line[7..].Trim();
                    if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = line[7..].Trim();
                    if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)) contentType = line[13..].Trim();
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line[15..].Trim(), out contentLength);
                }
                byte[]? requestBody = null;
                if (contentLength > 0)
                {
                    requestBody = new byte[contentLength];
                    int read = 0;
                    while (read < contentLength)
                    {
                        int n = await stream.ReadAsync(requestBody.AsMemory(read), headerTimeout.Token);
                        if (n == 0) break;
                        read += n;
                    }
                    if (read < contentLength) requestBody = requestBody[..read];
                }
                lock (requests) requests.Add((path, cookie, origin, contentType, requestBody, method, allHeaders));
                var (status, headers, body) = MethodResponder?.Invoke(path, method) is { } byMethod ? byMethod
                    : path == "/" && rootHtml is not null ? (200, "Content-Type: text/html", rootHtml) : responder(path);
                if (status == Gated.Status) { await gate.Task.WaitAsync(stop.Token); (status, headers, body) = (200, "Content-Type: text/plain", "late"); }
                var bodyBytes = Encoding.UTF8.GetBytes(body);
                var head = $"HTTP/1.1 {status} X\r\n{headers}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(bodyBytes);
            }
            catch { /* the client went away (cancellation looks like this) */ }
        }
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); stop.Dispose(); }
}

/// <summary>Serves the section-50 fixture: an auto-height column
/// flex container whose first item grows, over fixed-height items,
/// followed by a plain block.</summary>
sealed class FlexColumnFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + ".col { display: flex; flex-direction: column; }"
        + ".grow { flex-grow: 1; height: 30px; }"
        + ".fixed { height: 50px; }"
        + "</style></head><body>"
        + "<div class=\"col\"><div class=\"grow\">first</div><div class=\"fixed\">second</div></div>"
        + "<div>after</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-117 fixture: one box per CSS Color
/// 4/5 form, each a distinct saturated colour.</summary>
/// <summary>Serves the section-118 fixture: a parser-created custom
/// element (upgraded at define), a closed host, and light controls
/// proving document rules still apply to light content.</summary>
/// <summary>Serves the section-137 fixture: a page whose head and
/// body carry four light-tree scripts (two external, two inline --
/// the inline pair also records the readyState sequence), a
/// template holding a fifth script in its content, and a host div
/// for the shadow-leakage check. Non-page fetches return an empty
/// script body.</summary>
sealed class Scripts137Fetcher : PageFetcher
{
    private const string Html = "<html><head>"
        + "<script id=\"s1\" src=\"https://scripts137.test/a.js\"></script>"
        + "<script id=\"s2\">window.__order = [];</script>"
        + "</head><body>"
        + "<div id=\"host\"></div>"
        + "<template id=\"tpl\"><script id=\"tscript\"></script></template>"
        + "<script id=\"s3\" name=\"named3\" src=\"https://scripts137.test/b.js\"></script>"
        + "<script id=\"s4\">window.__rsDuring = document.readyState; document.addEventListener('DOMContentLoaded', function(){ window.__rsDcl = document.readyState; }); window.addEventListener('load', function(){ window.__rsLoad = document.readyState; });</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath == "/"
            ? new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html))
            : new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("")));
}

sealed class ShadowDomFetcher : PageFetcher

{
    private const string Html = "<html><head><style>"
        + ".tint { color: #0000ff; }"
        + "</style></head><body>"
        + "<x-panel id=\"p1\" data-level=\"3\"><span id=\"light1\">light</span></x-panel>"
        + "<x-closed id=\"c1\"></x-closed>"
        + "<span class=\"tint\" id=\"lighttint\">light-tint</span>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-121 fixture: one box per visual
/// effect — nine filters, three clip-path shapes, hidden/auto
/// content-visibility, link-under-overlay hit-test pairs, two
/// gradient masks, and a visibility:hidden no-regress box.</summary>
/// <summary>Serves the phase-8 (sections 122-125) fixture: a
/// small known tree - a root div holding a paragraph with mixed
/// inline content, a comment, a second paragraph and an empty
/// span - used by the rAF, traversal, timing and channel
/// checks.</summary>
sealed class Dom8Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"root\"><p id=\"a\">one<b id=\"b\">bold</b>two</p><!--note--><p id=\"c\">three</p><span id=\"d\"></span></div>"
        + "<div id=\"second\">x</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}
/// <summary>Section 132's fetcher: an inline SVG sprite (a defs
/// rect and a parsed use) plus a plain HTML div, for the
/// namespace attribute surface checks.</summary>
sealed class Svg132Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<svg id=\"s\" width=\"120\" height=\"120\"><defs><rect id=\"shape\" width=\"30\" height=\"40\"/></defs><use id=\"u\" href=\"#shape\"/></svg>"
        + "<div id=\"plain\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 133's fetcher: one element per interface
/// family the tranche-4 census exposed, plus a named slot and
/// a fencedframe (an unknown element to this engine).</summary>
sealed class Iface133Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<slot id=\"sl\" name=\"hdr\">fallback</slot>"
        + "<div id=\"d\"></div><video id=\"v\"></video><audio id=\"au\"></audio>"
        + "<img id=\"im\"><input id=\"in\"><h1 id=\"h\">t</h1>"
        + "<table id=\"t\"><tr><td id=\"td\">c</td></tr></table>"
        + "<iframe id=\"fr\"></iframe><fencedframe id=\"ff\"></fencedframe>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 126's fetcher: a page whose stylesheet declares
/// WOFF2-only @font-face rules (Ahem + Roboto latin), TTF twins of
/// the same fonts, a mislabelled WOFF2 source (declared format
/// 'truetype' - signature detection must still decode it) and a
/// truncated WOFF2; the font bytes come from the Checks project's
/// Fonts folder (copied to the output directory by the csproj).
/// Script fetch() of the same paths serves the Font Loading API
/// checks.</summary>
sealed class Woff2126Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'AhemW2'; src: url('ahem.woff2') format('woff2'); }"
        + "@font-face { font-family: 'AhemTtf'; src: url('ahem.ttf') format('truetype'); }"
        + "@font-face { font-family: 'RobotoW2'; src: url('roboto.woff2') format('woff2'); }"
        + "@font-face { font-family: 'RobotoTtf'; src: url('roboto.ttf') format('truetype'); }"
        + "@font-face { font-family: 'MisW2'; src: url('roboto.woff2') format('truetype'); }"
        + "@font-face { font-family: 'BrokenW2'; src: url('corrupt.woff2') format('woff2'); }"
        + "p { font-size: 16px; margin: 0; } .a2 { font-family: 'AhemW2'; } .at { font-family: 'AhemTtf'; } .r2 { font-family: 'RobotoW2'; } .rt { font-family: 'RobotoTtf'; }"
        + "</style></head><body>"
        + "<p class=\"a2\">XX</p><p class=\"at\">XX</p><p class=\"r2\">QQQ</p><p class=\"rt\">QQQ</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    private static FetchedPage Serve(Uri uri)
    {
        switch (uri.AbsolutePath)
        {
            case "/ahem.woff2": return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
            case "/ahem.woff": return new FetchedPage(uri, 200, "font/woff", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff")));
            case "/ahem.ttf": return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.ttf")));
            case "/roboto.woff2": return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "roboto-latin.woff2")));
            case "/roboto.ttf": return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(Path.Combine(FontsDir, "roboto-400.ttf")));
            case "/corrupt.woff2":
                var full = File.ReadAllBytes(Path.Combine(FontsDir, "roboto-latin.woff2"));
                return new FetchedPage(uri, 200, "font/woff2", null, full[..(full.Length * 3 / 5)]);
            default: return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
        }
    }
}

sealed class VisualEffects121Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "html, body { margin: 0; padding: 0; background: #ffffff; }"
        + "div { width: 100px; height: 40px; }"
        + "a { display: block; width: 100px; height: 40px; }"
        + "#bright { filter: brightness(0); background-color: #ff0000; }"
        + "#invert { filter: invert(100%); background-color: #336699; }"
        + "#gray { filter: grayscale(100%); background-color: #ff0000; }"
        + "#fop { filter: opacity(50%); background-color: #ff0000; }"
        + "#hue { filter: hue-rotate(180deg); background-color: #ff0000; }"
        + "#sepia { filter: sepia(100%); background-color: #ff0000; }"
        + "#contrast { filter: contrast(0); background-color: #ff0000; }"
        + "#drop { filter: drop-shadow(10px 0px 0px #00ff00); background-color: #ff0000; }"
        + "#blur { filter: blur(2px); background-color: #ff0000; }"
        + "#clip25 { clip-path: inset(25%); background-color: #00aa00; }"
        + "#clip50 { clip-path: inset(50%); background-color: #00aa00; }"
        + "#poly { clip-path: polygon(0 0, 100px 0, 0 40px); background-color: #0000ff; }"
        + "#cvhidden { content-visibility: hidden; background-color: #ff00ff; }"
        + "#cvauto { content-visibility: auto; background-color: #123456; }"
        + "#cliphit { clip-path: inset(0 50% 0 0); background-color: #00aa00; margin-top: -40px; }"
        + "#cvhithide { content-visibility: hidden; background-color: #ff00ff; margin-top: -40px; }"
        + "#flink { filter: brightness(1.5); }"
        + "#maskbox { mask-image: linear-gradient(to right, black, transparent); background-color: #ff0000; }"
        + "#masklum { mask-mode: luminance; mask-image: linear-gradient(to right, white, black); background-color: #ff0000; }"
        + "#vishide { visibility: hidden; background-color: #ff0000; }"
        + "</style></head><body>"
        + "<div id=\"bright\"></div><div id=\"invert\"></div><div id=\"gray\"></div>"
        + "<div id=\"fop\"></div><div id=\"hue\"></div><div id=\"sepia\"></div>"
        + "<div id=\"contrast\"></div><div id=\"drop\"></div><div id=\"blur\"></div>"
        + "<div id=\"clip25\"></div><div id=\"clip50\"></div><div id=\"poly\"></div>"
        + "<div id=\"cvhidden\"></div><div id=\"cvauto\"></div>"
        + "<a id=\"under\" href=\"/under\"></a><div id=\"cliphit\"></div>"
        + "<a id=\"under2\" href=\"/under2\"></a><div id=\"cvhithide\"></div>"
        + "<a id=\"flink\" href=\"/flink\"></a>"
        + "<div id=\"maskbox\"></div><div id=\"masklum\"></div><div id=\"vishide\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class ColorFormsFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "div { width: 90px; height: 40px; }"
        + "#hslbox { background-color: hsl(120, 100%, 50%); }"
        + "#modernbox { background-color: hsl(240 100% 50%); }"
        + "#alphabox { background-color: hsla(0, 100%, 50%, 0.5); }"
        + "#mixbox { background-color: color-mix(in srgb, red, blue); }"
        + "#okbox { background-color: oklch(100% 0 0); }"
        + "#shortbox { background: hsl(60, 100%, 50%); }"
        + "</style></head><body>"
        + "<div id=\"hslbox\"></div><div id=\"modernbox\"></div><div id=\"alphabox\"></div>"
        + "<div id=\"mixbox\"></div><div id=\"okbox\"></div><div id=\"shortbox\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-51 fixture: two paragraphs whose
/// data-kind values exercise every attribute operator, styled by
/// ~= rules.</summary>
sealed class AttrSelectorFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "p { color: #111111; }"
        + "p[data-kind~=beta] { color: #222222; }"
        + "p[data-kind~=delta] { color: #333333; }"
        + "</style></head><body>"
        + "<p data-kind=\"alpha beta\">one</p>"
        + "<p data-kind=\"alphabet\">two</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-52 fixture: a host div with two
/// paragraphs and a span sharing classes.</summary>
sealed class LiveCollectionFetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" data-source=\"wire\" data-long-name=\"x\"><p class=\"a\">1</p><p class=\"a b\">2</p><span class=\"a\">3</span></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Simulates a redirect: /start answers with a different
/// final URI, the way a redirect-following fetcher reports it.</summary>
sealed class RedirectStubFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri.AbsolutePath == "/start")
            return Task.FromResult(new FetchedPage(new Uri("https://docurl.test/landing?from=start"), 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:other")));
    }

    // Script-initiated navigation rides the checked transport
    // (section 66): the stub serves it from the same canned web.
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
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

/// <summary>Serves the section-55 page (@font-face registering
/// 'TestFace' from a font URL) and the font itself — a system
/// font's bytes as the stand-in test font — through the checked
/// fetch path.</summary>
sealed class FontFaceFetcher(string fontFile) : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'TestFace'; src: url('https://fontface.test/testface.ttf') format('truetype'); }"
        + "p { font-size: 32px; } .web { font-family: 'TestFace'; } .sys { font-family: Arial; } .tnr { font-family: 'Times New Roman'; }"
        + "</style></head><body>"
        + "<p class=\"web\">QQ</p><p class=\"sys\">QQ</p><p class=\"tnr\">QQ</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        if (uri.AbsolutePath == "/testface.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile)));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()));
    }
}

/// <summary>Section 119: the Font Loading page — one @font-face
/// rule plus an inline script that captures document.fonts.ready
/// before the font lands (gating) and records when it fires. The
/// @font-face bytes are delayed 300ms so the pending-then-settled
/// order is deterministic; script-driven URLs serve immediately.</summary>
sealed class FontFace119Fetcher(string fontFile) : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'TestFace110'; src: url('https://font110.test/testface.ttf') format('truetype'); }"
        + "p { font-size: 32px; } .web { font-family: 'TestFace110'; } .sys { font-family: Arial; } .buf { font-family: 'BufFace110'; }"
        + "</style></head><body>"
        + "<p class=\"web\">QQ</p><p class=\"sys\">QQ</p><p class=\"buf\">QQ</p>"
        + "<script>window.__readyFired = false; window.__readyEarly = 'unknown'; document.fonts.ready.then(function(){ window.__readyFired = true; }); window.__readyEarly = window.__readyFired;</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Serve(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Serve(uri, cancellationToken);
    }

    public List<string> Requests { get; } = [];

    private async Task<FetchedPage> Serve(Uri uri, CancellationToken cancellationToken)
    {
        lock (Requests) Requests.Add(uri.AbsolutePath);
        if (uri.AbsolutePath == "/testface.ttf")
        {
            await Task.Delay(300, cancellationToken);
            return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile));
        }
        if (uri.AbsolutePath == "/bufsrc.ttf")
            return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile));
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
    }
}

/// <summary>Section 106e: like FontFaceFetcher but registers the
/// family 'SwapFace106' at font106.test, so two contexts can hold
/// the same family name from different bytes at once.</summary>
sealed class FontFace106Fetcher(string fontFile) : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'SwapFace106'; src: url('https://font106.test/swapface.ttf') format('truetype'); }"
        + "p { font-size: 32px; } .web { font-family: 'SwapFace106'; } .sys { font-family: Arial; } .tnr { font-family: 'Times New Roman'; }"
        + "</style></head><body>"
        + "<p class=\"web\">QQ</p><p class=\"sys\">QQ</p><p class=\"tnr\">QQ</p>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        if (uri.AbsolutePath == "/swapface.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile)));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()));
    }
}

/// <summary>Serves the section-79 responsiveness page: a slow
/// stylesheet (300ms) declaring two @font-face faces whose font
/// downloads each take 1200ms, an inline script, and a data: URL
/// image (a 4x4 red PNG encoded at construction).</summary>
sealed class ResponsivenessFetcher(string fontFile) : PageFetcher
{
    private readonly string dataPng = MakeRedPngBase64();

    private static string MakeRedPngBase64()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(4, 4));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        surface.Canvas.Flush();
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    private string Html => "<html><head><link rel=\"stylesheet\" href=\"https://resp.test/slow.css\"></head><body>"
        + "<p>responsiveness</p>"
        + $"<img src=\"data:image/png;base64,{dataPng}\" width=\"8\" height=\"8\">"
        + "<script>document.title = 'resp';</script>"
        + "</body></html>";

    private const string Css = "@font-face { font-family: 'SlowFaceA'; src: url('https://resp.test/a.ttf') format('truetype'); }"
        + "@font-face { font-family: 'SlowFaceB'; src: url('https://resp.test/b.ttf') format('truetype'); }"
        + "p { font-family: 'SlowFaceA'; }";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        if (uri.AbsolutePath == "/slow.css")
        {
            await Task.Delay(300, cancellationToken);
            return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(Css));
        }
        if (uri.AbsolutePath is "/a.ttf" or "/b.ttf")
        {
            await Task.Delay(1200, cancellationToken);
            return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile));
        }
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
    }
}

/// <summary>Serves the section-56 calc() page.</summary>
sealed class CalcFetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "#a { width: calc(50% - 10px); height: calc(20px * 2 + 5px); margin-left: calc(1em + 4px); }"
        + "#b { width: calc(10px + 5); height: 30px; }"
        + "#c { font-size: calc(10px + 6px); width: calc((100% - 40px) / 2); }"
        + "</style></head><body>"
        + "<div id=\"a\"></div><div id=\"b\"></div><div id=\"c\">Q</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-57 table-fixup page: one table in
/// the exact Slashdot shape (whitespace text directly under the
/// table, only a row group beside it) and one with a caption whose
/// script inserts a misplaced div and a form into the table.</summary>
sealed class TableFixupFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<table id=\"t1\">\n  <tbody><tr><td>FirstText</td></tr></tbody>\n</table>"
        + "<table id=\"t2\"><caption>CapText</caption><tbody><tr><td>CellText</td></tr></tbody></table>"
        + "<script>"
        + "var d = document.createElement('div'); d.textContent = 'MisText';"
        + "document.getElementById('t2').appendChild(d);"
        + "var f = document.createElement('form'); f.id = 'frm';"
        + "f.appendChild(document.createElement('input'));"
        + "document.getElementById('t2').appendChild(f);"
        + "</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-58 srcset page and a 1x1 PNG for
/// every image URL, recording the image requests so the test can
/// assert which candidate each img actually loaded.</summary>
sealed class SrcsetFetcher : PageFetcher
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    private const string Html = "<html><body>"
        + "<img src=\"d0.png\" srcset=\"d1.png 1x, d2.png 2x\">"
        + "<img srcset=\"w400.png 400w, w800.png 800w, w1600.png 1600w\" sizes=\"(max-width: 1200px) 50vw, 300px\">"
        + "<picture><source media=\"(max-width: 1200px)\" srcset=\"pic-small.png\"><source media=\"(min-width: 2000px)\" srcset=\"pic-big.png\"><img src=\"pic-own.png\"></picture>"
        + "<picture><source type=\"image/x-future-format\" srcset=\"future.png\"><img src=\"img4.png\"></picture>"
        + "<img srcset=\"bad.png 0w, good.png 600w\">"
        + "<img src=\"fallback.png\" srcset=\"only.png 300w\" sizes=\"300px\">"
        + "<img src=\"img7.png\">"
        + "</body></html>";

    // Image fetches run in parallel on scheduler threads; a plain
    // List.Add race here lost entries intermittently and made this
    // section flaky (a fetch landed but its record vanished — the
    // 2026-12-02 §58 flake, a harness bug, not a pipeline bug).
    private readonly object requestsGate = new();
    private readonly List<string> imageRequests = [];
    public List<string> ImageRequests { get { lock (requestsGate) return [.. imageRequests]; } }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (requestsGate) imageRequests.Add(uri.OriginalString);
        return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, Png));
    }
}

/// <summary>Serves a minimal page for any URL (including
/// about:blank, whose returned page keeps the opaque URL as its
/// final address) for the section-59 storage checks.</summary>
sealed class StorageFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<html><body>storage</body></html>")));
}

/// <summary>Section 69's fetcher: a small structured page for the
/// MutationObserver checks.</summary>
sealed class MutationFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("<html><body><div id=\"root\"><p id=\"a\">one</p><p id=\"b\">two</p></div></body></html>")));
}

/// <summary>Section 70's fetcher: a page exercising the module
/// graph shapes (dependency order, namespace import, diamond,
/// re-exports, a cycle, dynamic import, a wrong-MIME module) plus
/// two cross-origin module hosts — one CORS-granted, one not.
/// Same-origin module fetches ride the checked path, cross-origin
/// ones the script transport; both are served here by path.</summary>


/// <summary>Section 81's page: stacked blocks over ~2,800px — a
/// shadow caster whose shadow lands two bands below its box, and a
/// transformed block painting far from its layout box.</summary>

/// <summary>Section 82's page: an interval mutates the DOM on
/// every tick (append + remove), counting its own runs.</summary>

/// <summary>Section 83's page: a div with a child, an svg subtree
/// and a paragraph.</summary>

/// <summary>Section 85's pages: every path serves the same page,
/// whose script records popstate state and hashchange URLs into
/// localStorage — the store outlives document replacement in the
/// view, so the checks can observe events in a reloaded document.</summary>

/// <summary>Section 87's transport: serves the page, a JSON
/// document with a marker header, an echo endpoint, a failing
/// URL, and a slow URL whose gate never opens (abort fixture).
/// Records every request for body/content-type assertions.</summary>

/// <summary>Section 88's page: a visible box, a tall spacer, a
/// below-fold box and a display:none box, all with exact sizes.</summary>
sealed class GeometryFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><style>
        html, body { margin: 0; padding: 0; }
        #vis { width: 120px; height: 40px; }
        #spacer { height: 2000px; }
        #far { width: 100px; height: 100px; }
        #hidden { display: none; width: 50px; height: 50px; }
        </style></head><body>
        <div id="vis"></div><div id="spacer"></div><div id="far"></div><div id="hidden"></div>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

sealed class XhrFetcher : PageFetcher
{
    public List<(string Url, string Method, string BodyText, string? ContentType)> Requests { get; } = [];

    private const string Html = "<!DOCTYPE html><html><body><h1>xhr</h1></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));

    // Script requests take the full-request transport entry point:
    // the base PageFetcher implementation is the real HTTP loop
    // and never delegates to FetchAsync.
    public override async Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest request, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        var uri = request.Uri;
        var method = request.Method;
        var body = request.Body;
        var contentType = request.ContentType;
        check(uri);
        Requests.Add((uri.ToString(), method, body is null ? "" : System.Text.Encoding.UTF8.GetString(body), contentType));
        switch (uri.AbsolutePath)
        {
            case "/data":
                return new FetchedPage(uri, 200, "application/json", "utf-8", System.Text.Encoding.UTF8.GetBytes("{\"a\":1}"))
                { Headers = [new KeyValuePair<string, string>("X-Mark", "yes"), new KeyValuePair<string, string>("Content-Length", "7")] };
            case "/boom":
                throw new HttpRequestException("boom");
            case "/slow":
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new OperationCanceledException();
            default:
                return new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html));
        }
    }
}

sealed class HistFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><body><h1>hist</h1><script>
        window.addEventListener('popstate', e => localStorage.setItem('hist-pop', JSON.stringify(e.state)));
        window.addEventListener('hashchange', e => localStorage.setItem('hist-hash', e.newURL));
        </script></body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 93's shell-history web: linkable pages, a gated
/// slow page, a failing page, a bad image, script pages and a
/// popstate-recording stateful page. FetchCheckedAsync applies the
/// policy check then serves the same canned web, so script
/// navigation to these same-origin targets is allowed.</summary>
sealed class NavHistFetcher : PageFetcher
{
    private readonly TaskCompletionSource slowGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource slowArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task SlowArrived => slowArrived.Task;
    public void ReleaseSlow() => slowGate.TrySetResult();

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = (string body) => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(body));
        switch (uri.AbsolutePath)
        {
            case "/start": return Task.FromResult(html("<!DOCTYPE html><html><body>page one <a href=\"/page2\">go</a></body></html>"));
            case "/page2": return Task.FromResult(html("<!DOCTYPE html><html><body>page two <a href=\"/start\">back</a></body></html>"));
            case "/page3": return Task.FromResult(html("<!DOCTYPE html><html><body>page three</body></html>"));
            case "/first": return Task.FromResult(html("<!DOCTYPE html><html><body>page first</body></html>"));
            case "/fast": return Task.FromResult(html("<!DOCTYPE html><html><body>page fast</body></html>"));
            case "/slow":
                slowArrived.TrySetResult();
                return SlowAsync();
            case "/boom": throw new HttpRequestException("navhist-boom");
            case "/badimg": return Task.FromResult(html("<!DOCTYPE html><html><body>bad image page <img src=\"/bad.png\"></body></html>"));
            case "/bad.png": return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, Encoding.UTF8.GetBytes("this is not an image")));
            case "/scripthome": return Task.FromResult(html("<!DOCTYPE html><html><body>page script home</body></html>"));
            case "/scripted": return Task.FromResult(html("<!DOCTYPE html><html><body>page scripted</body></html>"));
            case "/guarded": return Task.FromResult(html("<!DOCTYPE html><html><body>page guarded <a href=\"/page2\">go</a><script>document.querySelector('a').addEventListener('click', function (e) { e.preventDefault(); });</script></body></html>"));
            case "/stateful": return Task.FromResult(html("<!DOCTYPE html><html><body>page stateful<script>window.addEventListener('popstate', function (e) { localStorage.setItem('nav93-pop', JSON.stringify(e.state)); });</script></body></html>"));
            case "/thrower": return Task.FromResult(html("<!DOCTYPE html><html><body>page thrower<script>throw new Error('post-pub-boom');</script></body></html>"));
            default: throw new HttpRequestException($"no navhist handler for {uri.AbsolutePath}");
        }

        async Task<FetchedPage> SlowAsync()
        {
            await slowGate.Task.WaitAsync(cancellationToken);
            return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>page slow</body></html>"));
        }
    }
}

/// <summary>Section 93's denied-script-navigation fixture: serves the
/// public page over the plain transport only. The loopback target
/// rides the REAL checked transport (no override here), so the
/// private-network gate denies it before any request is sent.</summary>
sealed class DenyNavFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = (string body) => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(body));
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/home" => html("<!DOCTYPE html><html><body>page pub home</body></html>"),
            "/unreachable" => html("<!DOCTYPE html><html><body>page loopback target</body></html>"),
            _ => throw new HttpRequestException($"no denynav handler for {uri.AbsolutePath}"),
        });
    }
}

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

sealed class ApiFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><body>
        <div id="x"><span id="y">text</span></div>
        <svg><circle id="c" r="5"></circle></svg>
        <p id="z">para</p>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 91's fetcher: a headed page for the live-site
/// API surface checks.</summary>
sealed class LiveFixFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><title>live</title></head><body>
        <div id="x"><span id="y">text</span></div>
        <p id="z">para</p>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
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

sealed class StressFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><body><div id="root"></div>
        <script>
        window.__mutations = 0;
        setInterval(() => {
            const d = document.createElement('div');
            d.textContent = 'node ' + window.__mutations;
            document.body.appendChild(d);
            if (document.body.children.length > 40) document.body.removeChild(document.body.children[0]);
            window.__mutations++;
        }, 0);
        </script></body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

sealed class CullFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><style>
        body { margin: 0; }
        .a { height: 100px; background: rgb(255,0,0); }
        .spacer { height: 800px; }
        .caster { height: 100px; background: rgb(0,0,0); box-shadow: 0 400px 0 0 rgb(0,0,255); }
        .moved { height: 100px; background: rgb(0,200,0); transform: translateY(1500px); }
        .spacer2 { height: 1300px; }
        .tail { height: 100px; background: rgb(255,200,0); }
        p { font-size: 20px; margin: 0; }
        </style></head><body>
        <div class="a"></div><div class="spacer"></div><div class="caster"></div>
        <p>band text sample for glyph overhang</p>
        <div class="moved"></div><div class="spacer2"></div><div class="tail"></div>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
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


/// <summary>Section 74's fetcher: the Tom's-shaped layer fixture —
/// a nav carrying a utility class whose display:none lives inside
/// @layer, plus an unlayered height rule that must not resurrect
/// it.</summary>
sealed class LayerFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><head><style>"
            + "@layer reset, tw-utilities;"
            + "@layer tw-utilities { .hidden { display: none } }"
            + ".meganav-mobile { height: 500px }"
            + "</style></head><body>"
            + "<div class=\"meganav-mobile hidden\" id=\"nav\"><p>menu</p></div>"
            + "<div id=\"after\">after</div>"
            + "</body></html>")));
}

/// <summary>Section 78's fetcher: a parent page with one
/// same-origin iframe (a styled child document) and one
/// cross-origin iframe. The child rides the checked path.</summary>
sealed class FrameFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body>"
            + "<iframe id=\"fr\" src=\"/child.html\" width=\"200\" height=\"100\"></iframe>"
            + "<iframe id=\"xo\" src=\"https://other.test/kid.html\" width=\"200\" height=\"100\"></iframe>"
            + "</body></html>")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/child.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
                "<html><head><style>body { margin: 0 } .box { background-color: rgb(0, 200, 0); height: 40px }</style></head>"
                + "<body><div class=\"box\"></div><p>child text</p></body></html>")),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>Section 77's fetcher: a canvas whose script fills
/// the left half with a fillRect and the right half with a path
/// fill, recording its fillStyle for the round-trip check.</summary>
sealed class CanvasFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body><canvas id=\"cv\" width=\"100\" height=\"50\"></canvas>"
            + "<script>"
            + "var ctx = document.getElementById('cv').getContext('2d');"
            + "ctx.fillStyle = '#ff0000'; ctx.fillRect(0, 0, 50, 50);"
            + "window.__fillStyle = ctx.fillStyle;"
            + "ctx.beginPath(); ctx.moveTo(50, 0); ctx.lineTo(100, 0); ctx.lineTo(100, 50); ctx.lineTo(50, 50); ctx.closePath();"
            + "ctx.fillStyle = 'rgb(0, 0, 255)'; ctx.fill();"
            + "window.__drawn = true;"
            + "</script></body></html>")));
}

/// <summary>Section 75's fetcher: one flex item whose min-width
/// exceeds its percentage max-width at the check's viewport.</summary>
sealed class FlexClampFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body><div style=\"display:flex\"><div id=\"it\" style=\"min-width:595px;max-width:50%;height:10px\"></div></div></body></html>")));
}

/// <summary>Section 72's fetcher: a page with two images (one
/// whose src the check rewrites, one left alone) and solid-color
/// PNGs behind the checked path, counting requests per path.</summary>
sealed class ImageSwapFetcher : PageFetcher
{
    private readonly Dictionary<string, int> counts = new();
    private static readonly byte[] Red = SolidPng(SkiaSharp.SKColors.Red);
    private static readonly byte[] Blue = SolidPng(SkiaSharp.SKColors.Blue);
    private static readonly byte[] Green = SolidPng(SkiaSharp.SKColors.Green);

    private static byte[] SolidPng(SkiaSharp.SKColor color)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(20, 20));
        surface.Canvas.Clear(color);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public int Count(string path) { lock (counts) return counts.GetValueOrDefault(path); }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("<html><body><img id=\"swap\" src=\"one.png\"><img id=\"still\" src=\"still.png\"></body></html>")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (counts) counts[uri.AbsolutePath] = counts.GetValueOrDefault(uri.AbsolutePath) + 1;
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/one.png" => new FetchedPage(uri, 200, "image/png", null, Red),
            "/two.png" => new FetchedPage(uri, 200, "image/png", null, Blue),
            "/still.png" => new FetchedPage(uri, 200, "image/png", null, Green),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>Section 66's fetcher: serves one page (for the public
/// test origin) whose inline script assigns location to the given
/// target. Only FetchAsync is faked — the script-initiated
/// navigation under test rides the REAL checked transport, so the
/// gate verdict is the product's, not the fixture's.</summary>
sealed class ScriptNavFetcher(string target) : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes($"<html><body><script>location.href = \"{target}\";</script>pub</body></html>")));
}

/// <summary>Serves a minimal real-HTML page for any URL, so the
/// URL checks navigate (the document URL is the implicit base).</summary>
sealed class UrlTestFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<html><body>url</body></html>")));
}

/// <summary>Section 65's fetcher: a page with two SVG-file images
/// (one attribute-sized, one viewBox-only) and one undecodable
/// resource.</summary>
sealed class SvgImgFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<img src=\"icon.svg\">"
        + "<img src=\"ratio.svg\">"
        + "<img src=\"bad.png\">"
        + "</body></html>";
    private const string IconSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\"><rect width=\"40\" height=\"20\" fill=\"#ff0000\"/></svg>";
    private const string RatioSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><rect width=\"100\" height=\"100\" fill=\"#00ff00\"/></svg>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/icon.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(IconSvg)),
            "/ratio.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(RatioSvg)),
            _ => new FetchedPage(uri, 200, "image/png", null, Encoding.UTF8.GetBytes("this is not an image")),
        });
    }
}

/// <summary>A fetcher whose responses are scripted per URL. Gated URLs
/// signal their arrival, then wait for Release (or cancellation).</summary>
sealed class ManualClock : TimeProvider
{
    private long ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public void Advance(TimeSpan amount) => ticks += amount.Ticks;
}

sealed class ResourceHandler : HttpMessageHandler
{
    public string? Method;
    public string? ContentType;
    public byte[] Body = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Method = request.Method.Method;
        ContentType = request.Content?.Headers.ContentType?.MediaType;
        Body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(token);
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.Created)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://final.test/"),
            Content = new ByteArrayContent([1, 2, 3])
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain") { CharSet = "utf-8" };
        return response;
    }
}

sealed class RedirectHandler : HttpMessageHandler
{
    public int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Requests++;
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.Redirect);
        response.Headers.Location = new Uri("http://insecure.test/");
        return Task.FromResult(response);
    }
}

sealed class PostRedirectHandler(int status) : HttpMessageHandler
{
    public List<(string Method, string Body)> Seen { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Seen.Add((request.Method.Method, request.Content is null ? "" : await request.Content.ReadAsStringAsync(token)));
        if (Seen.Count != 1) return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("ok") };
        var response = new HttpResponseMessage((System.Net.HttpStatusCode)status);
        response.Headers.Location = new Uri("/next", UriKind.Relative);
        return response;
    }
}

sealed class FakeFetcher : PageFetcher
{
    public TaskCompletionSource ImageCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
    private readonly Dictionary<string, TaskCompletionSource> gates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource> arrivals = new(StringComparer.Ordinal);

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    private TaskCompletionSource Gate(string url) =>
        gates.TryGetValue(url, out var gate) ? gate : gates[url] = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Arrived(string url) =>
        (arrivals.TryGetValue(url, out var arrival) ? arrival : arrivals[url] = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public void Release(string url) => Gate(url).TrySetResult();

    private async Task<FetchedPage> Gated(string url, string body, CancellationToken cancellationToken)
    {
        (arrivals.TryGetValue(url, out var arrival) ? arrival : arrivals[url] = new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        await Gate(url).Task.WaitAsync(cancellationToken);
        return new(new Uri(url), 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(body));
    }

    public override async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var url = uri.ToString();
        (arrivals.TryGetValue(url, out var arrival) ? arrival : arrivals[url] = new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        switch (url)
        {
            case "https://a.test/": return await Gated(url, "text:page A", cancellationToken);
            case "https://b.test/": return Page(url, "text:page B");
            case "https://lifecycle.test/": return Page(url, "script:document.addEventListener('DOMContentLoaded', function() { var img = document.createElement('img'); img.setAttribute('src', 'https://e.test/e.png'); document.body.appendChild(img); });\ntext:lifecycle");
            case "https://mixed.test/": return Page(url, "link:http://insecure.test/style.css\ntext:mixed");
            case "https://c.test/": return Page(url, "link:c.css\ntext:page C");
            case "https://c.test/c.css": return await Gated(url, "p { color: rgb(1, 2, 3) }", cancellationToken);
            case "https://d.test/": return Page(url, "text:page D");
            case "https://e.test/": return Page(url, "img:e.png\ntext:page E");
            case "https://e.test/e.png":
                try { await Gate(url).Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) { ImageCancelled.TrySetResult(); throw; }
                return new(new Uri(url), 200, "image/png", null, Png);
            case "https://f.test/": return Page(url, "text:page F");
            case "https://g.test/": throw new HttpRequestException("boom");
            default: throw new HttpRequestException($"no fake handler for {url}");
        }
    }

    private static FetchedPage Page(string url, string body) =>
        new(new Uri(url), 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(body));
}

/// <summary>A parser for the fake line format: text:X, link:href, img:src —
/// enough tree to exercise the document, stylesheet and image stages.</summary>
/// <summary>Records every request and answers with a one-line page,
/// so submission checks can assert the exact URL, method and body.</summary>
sealed class RecordingFetcher : PageFetcher
{
    public List<(string Url, string Method, string? Body, string? ContentType)> Requests { get; } = [];

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, method, body, contentType, cancellationToken);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, "GET", null, null));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, method, body is null ? null : Encoding.UTF8.GetString(body), contentType));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }
}

sealed class FakeParser : IHtmlByteParser
{
    public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        var bodyChildren = new List<ImportedHtmlNode>();
        List<ImportedHtmlNode>? formChildren = null;
        ImportedHtmlAttribute[] formAttrs = [];
        void Add(ImportedHtmlNode node) => (formChildren ?? bodyChildren).Add(node);
        foreach (var line in Encoding.UTF8.GetString(bytes.Span).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("form:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[5..])];
                continue;
            }
            if (line.StartsWith("formpost:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[9..]), new("method", "post")];
                continue;
            }
            if (line.StartsWith("formid:", StringComparison.Ordinal))
            {
                var rest = line[7..];
                int cut = rest.LastIndexOf(':');
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", rest[..cut]), new("id", rest[(cut + 1)..])];
                continue;
            }
            if (line.StartsWith("formmulti:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[10..]), new("method", "post"), new("enctype", "multipart/form-data")];
                continue;
            }
            if (line.StartsWith("formplain:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[10..]), new("method", "post"), new("enctype", "text/plain")];
                continue;
            }
            if (line.StartsWith("xinput:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 3);
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("form", parts[0]), new("name", parts.Length > 1 ? parts[1] : ""), new("value", parts.Length > 2 ? parts[2] : "")]));
                continue;
            }
            if (line.StartsWith("week:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "week"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("month:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "month"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("time:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "time"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("dtl:", StringComparison.Ordinal))
            {
                var parts = line[4..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "datetime-local"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line == "endform")
            {
                bodyChildren.Add(new(ImportedHtmlKind.Element, "form", Attributes: formAttrs, Children: (formChildren ?? []).ToArray()));
                formChildren = null;
                continue;
            }
            if (line.StartsWith("range:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':');
                var attrs = new List<ImportedHtmlAttribute> { new("type", "range"), new("name", parts[0]), new("min", parts[1]), new("max", parts[2]) };
                if (parts.Length > 3 && parts[3].Length > 0) attrs.Add(new("value", parts[3]));
                Add(new(ImportedHtmlKind.Element, "input", Attributes: attrs.ToArray()));
                continue;
            }
            if (line.StartsWith("color:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "color"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("file:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "file"), new("name", line[5..])]));
                continue;
            }
            if (line.StartsWith("hidden:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "hidden"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("date:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "date"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("ninput:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("nreq:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", line[5..]), new("required", "")]));
                continue;
            }
            if (line.StartsWith("nemail:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", parts[0]), new("type", "email"), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("ncheck:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':');
                var attrs = new List<ImportedHtmlAttribute> { new("type", "checkbox"), new("name", parts[0]) };
                if (parts.Length > 1 && parts[1] == "1") attrs.Add(new("checked", ""));
                Add(new(ImportedHtmlKind.Element, "input", Attributes: attrs.ToArray()));
                continue;
            }
            if (line.StartsWith("nsubmit:", StringComparison.Ordinal))
            {
                var parts = line[8..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "submit"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("nreset:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "button", Attributes: [new("type", "reset")], Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
                continue;
            }
            if (line.StartsWith("text:", StringComparison.Ordinal))
                Add(new(ImportedHtmlKind.Element, "p", Children: [new(ImportedHtmlKind.Text, Text: line[5..])]));
            else if (line.StartsWith("link:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "link", Attributes: [new("rel", "stylesheet"), new("href", line[5..])]));
            else if (line.StartsWith("script:", StringComparison.Ordinal))
                Add(new(ImportedHtmlKind.Element, "script", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
            else if (line.StartsWith("img:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "img", Attributes: [new("src", line[4..])]));
            else if (line.StartsWith("css:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "style", Children: [new(ImportedHtmlKind.Text, Text: line[4..])]));
            else if (line.StartsWith("box:", StringComparison.Ordinal))
            {
                var boxParts = line[4..].Split(':', 2);
                var boxAttrs = boxParts.Length > 1 && boxParts[0].Length > 0 ? [new ImportedHtmlAttribute("id", boxParts[0])] : Array.Empty<ImportedHtmlAttribute>();
                bodyChildren.Add(new(ImportedHtmlKind.Element, "div", Attributes: boxAttrs, Children: [new(ImportedHtmlKind.Text, Text: boxParts.Length > 1 ? boxParts[1] : "")]));
            }
            else if (line.StartsWith("input:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("value", line[6..])]));
            else if (line.StartsWith("button:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "button", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
            else if (line.StartsWith("checkbox:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: line[9..] == "1"
                    ? [new("type", "checkbox"), new("checked", "")]
                    : [new("type", "checkbox")]));
            else if (line.StartsWith("radio:", StringComparison.Ordinal))
            {
                var radioParts = line[6..].Split(':');
                var radioAttrs = new List<ImportedHtmlAttribute> { new("type", "radio"), new("name", radioParts[0]) };
                if (radioParts.Length > 1 && radioParts[1] == "1") radioAttrs.Add(new("checked", ""));
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: radioAttrs.ToArray()));
            }
            else if (line.StartsWith("textarea:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "textarea", Children: [new(ImportedHtmlKind.Text, Text: line[9..])]));
            else if (line.StartsWith("select:", StringComparison.Ordinal))
            {
                var selectParts = line[7..].Split(':');
                int selectedIndex = int.Parse(selectParts[0]);
                var optionNodes = selectParts[1].Split(',').Select((label, i) => new ImportedHtmlNode(ImportedHtmlKind.Element, "option",
                    Attributes: i == selectedIndex ? [new("selected", "")] : [],
                    Children: [new(ImportedHtmlKind.Text, Text: label)])).ToArray();
                bodyChildren.Add(new(ImportedHtmlKind.Element, "select", Children: optionNodes));
            }
        }
        var html = new ImportedHtmlNode(ImportedHtmlKind.Element, "html", Children:
        [
            new(ImportedHtmlKind.Element, "body", Children: bodyChildren.ToArray()),
        ]);
        return new([html], []);
    }
}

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

/// <summary>Documents over the plain path; the stylesheet over the
/// checked path is held at a gate until the check releases it.</summary>
sealed class GatedStyleFetcher : PageFetcher
{
    private readonly TaskCompletionSource styleGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource StyleRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void ReleaseStyle() => styleGate.TrySetResult();

    public override async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        string html = uri.AbsolutePath == "/a"
            ? "<html><head><link rel=stylesheet href=\"https://late.test/slow.css\"></head><body><p>page-a</p></body></html>"
            : "<html><body><p>page-b</p></body></html>";
        return new(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        StyleRequested.TrySetResult();
        await styleGate.Task;
        return new(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("p { color: #010203; }"));
    }
}

/// <summary>A checked fetcher held at a gate: records request URLs
/// and answers a one-line landing page once released.</summary>
sealed class GatedSubmitFetcher : PageFetcher
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public List<string> Requests { get; } = [];
    public void Release() => gate.TrySetResult();

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        Requests.Add(uri.OriginalString);
        await gate.Task;
        return new(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed"));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        Requests.Add(uri.OriginalString);
        await gate.Task;
        return new(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed"));
    }
}

/// <summary>Two stylesheets: the first in document order responds
/// only after the second has been requested, so sequential fetching
/// would deadlock; both set the same property, so the winner proves
/// application follows document order, not completion order.</summary>
sealed class OrderFetcher : PageFetcher
{
    private readonly TaskCompletionSource secondRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("link:a.css\nlink:b.css\ntext:styled")));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        var url = uri.ToString();
        if (url.EndsWith("b.css")) { secondRequested.TrySetResult(); return Sheet(url, "p { color: #020202 }"); }
        await secondRequested.Task.WaitAsync(cancellationToken);
        return Sheet(url, "p { color: #010101 }");
    }

    private static FetchedPage Sheet(string url, string css) => new(new Uri(url), 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(css));
}

/// <summary>Seven image elements over six unique URLs (one URL
/// duplicated). The first URL's response waits until the second has
/// been requested; every fetch tracks peak concurrency.</summary>
sealed class ConcurrencyFetcher : PageFetcher
{
    private readonly TaskCompletionSource secondRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, int> requests = new(StringComparer.Ordinal);
    private readonly object sync = new();
    private int inFlight;
    public int Peak;

    public int Requests(string url) { lock (sync) return requests.TryGetValue(url, out var n) ? n : 0; }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("img:one.png\nimg:two.png\nimg:one.png\nimg:three.png\nimg:four.png\nimg:five.png\nimg:six.png\ntext:after")));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        var url = uri.ToString();
        lock (sync) requests[url] = requests.TryGetValue(url, out var n) ? n + 1 : 1;
        var now = Interlocked.Increment(ref inFlight);
        lock (sync) Peak = Math.Max(Peak, now);
        try
        {
            if (url.EndsWith("two.png")) secondRequested.TrySetResult();
            if (url.EndsWith("one.png")) await secondRequested.Task.WaitAsync(cancellationToken);
            await Task.Delay(60, cancellationToken);
            var png = Convert.FromBase64String(url.EndsWith("two.png")
                ? "iVBORw0KGgoAAAANSUhEUgAAAAoAAAAKCAIAAAACUFjqAAAAEUlEQVR4nGNgOMGAD41KY0MAUVdOIQXjDqAAAAAASUVORK5CYII="
                : "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
            return new FetchedPage(uri, 200, "image/png", null, png);
        }
        finally { Interlocked.Decrement(ref inFlight); }
    }
}

/// <summary>A fetcher whose image responses wait at a gate: the
/// document answers immediately, the checked image fetch completes
/// only when released, with a real 40x20 PNG.</summary>
sealed class GatedImageFetcher : PageFetcher
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Release() => gate.TrySetResult();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("img:pic.png\ntext:after image")));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        await gate.Task;
        // A real 40x20 PNG (solid red), inlined: the Checks project
        // has no SkiaSharp reference of its own to generate one.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
        return new FetchedPage(uri, 200, "image/png", null, png);
    }
}

/// <summary>Section 105b: serves one HTML page whose &lt;img&gt; bytes
/// can be swapped mid-test (red PNG, then a blue PNG at a cache-busted
/// URL), for image-replacement-against-a-snapshot evidence.</summary>
sealed class SwappableImageFetcher : PageFetcher
{
    private static readonly byte[] RedPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
    private static readonly byte[] BluePng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAI0lEQVR4nGNgMD4zMGjU4lGLRy0etXjU4lGLRy0etXjkWAwA40AdDozVSBMAAAAASUVORK5CYII=");
    private volatile byte[] current = RedPng;
    public void SwapToBlue() => current = BluePng;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("<style>body{background:#ffffff}</style><img src='https://img2.test/pic.png' width='40' height='20'>")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, current));
    }
}

/// <summary>Serves two six-image pages; image fetches park on a
/// gate and track how many run at once (section 44's shared-limit
/// evidence). The document path answers immediately.</summary>
sealed class SharedLimitFetcher : PageFetcher
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object sync = new();
    public int Started;
    public int Peak;
    private int running;
    public void Release() => gate.TrySetResult();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var page = uri.Host.StartsWith("a.") ? "a" : "b";
        var lines = string.Join("\n", Enumerable.Range(1, 6).Select(i => $"img:{page}{i}.png"));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(lines)));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (sync) { Started++; running++; Peak = Math.Max(Peak, running); }
        try
        {
            await gate.Task;
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
            return new FetchedPage(uri, 200, "image/png", null, png);
        }
        finally { lock (sync) running--; }
    }
}

/// <summary>Answers every navigation with a one-line FakeParser page.</summary>
internal sealed class NavStubFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:landed")));

    // Script-initiated navigation rides the checked transport
    // (section 66): the stub serves it from the same canned web.
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Serves one page naming N distinct images; every
/// checked fetch delays by the given milliseconds and tracks
/// the combined concurrency peak (section 49's bench).</summary>
sealed class DelayedImageFetcher : PageFetcher
{
    private readonly int count;
    private readonly int delayMs;
    private readonly object sync = new();
    private int running;
    public int Peak;
    public DelayedImageFetcher(int count, int delayMs) { this.count = count; this.delayMs = delayMs; }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var lines = string.Join("\n", Enumerable.Range(0, count).Select(i => $"img:d{i}.png"));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(lines)));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (sync) { running++; Peak = Math.Max(Peak, running); }
        try
        {
            await Task.Delay(delayMs, cancellationToken);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
            return new FetchedPage(uri, 200, "image/png", null, png);
        }
        finally { lock (sync) running--; }
    }
}

/// <summary>Serves one page naming N linked stylesheets over a
/// paragraph. Sheet i colors the paragraph with gray (i+1)*10
/// and its response waits until sheet i+1 has been requested, so
/// fetches complete in reverse document order (section 48).</summary>
sealed class ManyStylesFetcher : PageFetcher
{
    private readonly int count;
    private readonly TaskCompletionSource[] requested;
    public ManyStylesFetcher(int count)
    {
        this.count = count;
        requested = Enumerable.Range(0, count).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var lines = string.Join("\n", Enumerable.Range(0, count).Select(i => $"link:s{i}.css")) + "\ntext:styled";
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(lines)));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        var name = uri.Segments[^1]; // s{i}.css
        var index = int.Parse(name[1..^4]);
        requested[index].TrySetResult();
        if (index < count - 1) await requested[index + 1].Task.WaitAsync(cancellationToken);
        var v = (index + 1) * 10;
        var css = $"p {{ color: #{v:x2}{v:x2}{v:x2} }}";
        return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(css));
    }
}

/// <summary>Serves one page naming N distinct images, and the
/// image bytes for every other URL (section 47's oversized
/// pass).</summary>
sealed class ManyImageFetcher : PageFetcher
{
    private readonly int count;
    public ManyImageFetcher(int count) => this.count = count;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri.AbsolutePath == "/")
        {
            var lines = string.Join("\n", Enumerable.Range(0, count).Select(i => $"img:m{i}.png"));
            return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(lines)));
        }
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
        return Task.FromResult(new FetchedPage(uri, 200, "image/png", null, png));
    }

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>All text under a document, space-joined (check helper).</summary>
internal static class FlightCheckHelpers
{
    public static string TextOfDoc(Nct.Layout.Browser.BrowserDocument document) =>
        string.Join(" ", document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == Nct.Layout.Browser.BrowserNodeKind.Text)
            .Select(n => n.Text));
}

/// <summary>The form page over the plain path; the submission (checked
/// path) lands on a page whose script rewrites its paragraph.</summary>
internal sealed class FormScriptFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("form:https://fs.test/land\nninput:q:v\nnsubmit:go:Go\nendform")));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes("text:before\nscript:document.querySelector('p').textContent = 'script ran'")));
    }
}

/// <summary>A manually advanced clock for the scheduler checks:
/// aging must be testable without waiting.</summary>
sealed class FakeClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan by) => now += by;
}

/// <summary>Collects scheduler trace events for assertions.</summary>
sealed class ListSink : IWorkTraceSink
{
    public List<WorkTraceEvent> Events { get; } = [];
    public void OnWorkEvent(WorkTraceEvent e) { lock (Events) Events.Add(e); }
}

/// <summary>Section 129's fetcher: a page with two templates -
/// one holding a span, a script and a custom element, one holding
/// a paragraph - plus ordinary siblings to stamp into and
/// compare against.</summary>
sealed class Tpl129Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"></div>"
        + "<template id=\"tpl\"><span class=\"in\">hello</span><script>window.__tplScriptRan = (window.__tplScriptRan || 0) + 1;</script><x-tpl id=\"xt\">T</x-tpl></template>"
        + "<template id=\"tpl2\"><p id=\"p2\">second</p></template>"
        + "<div id=\"after\">after</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}
/// <summary>Serves the section-138 constructor-visibility page:
/// a pre-existing element to upgrade, a pre-existing element
/// whose constructor will throw, a template holding an inert
/// custom element, and a host div.</summary>
/// <summary>Serves the section-139 fixture: a host div with mixed
/// content (element, text, element), a sibling, a text input and
/// a shadow host.</summary>
sealed class Mig139Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"><p id=\"p1\">one</p>mid<span id=\"s1\">two</span></div>"
        + "<div id=\"sib\"></div>"
        + "<input id=\"inp\" type=\"text\">"
        + "<div id=\"shadowhost\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section-141 fixture: a parsed custom
/// element whose light DOM carries the Polymer template shape (a
/// template child holding a nested template is="dom-if"), and a
/// plain attributed div for the direct map surface.</summary>
sealed class Iter142Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" class=\"a b c\"><i>1</i><i>2</i><i>3</i></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class Iter143Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\"><i>1</i><i>2</i><i>3</i></div>"
        + "<div id=\"attrs\" class=\"k\" data-x=\"1\" title=\"t\"></div>"
        + "<script>var one = 1;</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class CE141Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-app141 id=\"app\"><template id=\"t\"><template is=\"dom-if\" data-y=\"2\"></template><span>x</span></template></x-app141>"
        + "<div id=\"d\" class=\"a\" title=\"t\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}


/// <summary>Serves the section-140 fixture: pre-existing elements
/// for the establishment-failure and return-identity upgrades, and
/// a host div.</summary>
sealed class CE140Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-freeze id=\"fz\"></x-freeze>"
        + "<x-ret id=\"xr\"></x-ret>"
        + "<x-legfrz id=\"lfz\"></x-legfrz>"
        + "<div id=\"host140\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class CE138Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<x-pre id=\"pre\"></x-pre>"
        + "<x-throw id=\"th\"></x-throw>"
        + "<template id=\"tpl\"><x-inert id=\"inert1\"></x-inert></template>"
        + "<div id=\"host\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }
}

sealed class NC145Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"outer\" class=\"wrap\"><button id=\"button\" class=\"style-scope yt-icon-button\"><span id=\"ic\"></span></button></div>"
        + "<template id=\"tpl\"><button id=\"stamped\" class=\"style-scope yt-icon-button\"></button></template>"
        + "<div id=\"host\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class GC144Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"host\" class=\"a b\" title=\"t\">x</div>"
        + "<script>var one = 1;</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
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
