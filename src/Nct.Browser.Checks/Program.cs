using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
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

// ---- 3. Image stage: E's document lands, its image fetch is gated;
// F publishes meanwhile; E must not publish or add its image afterwards.
var navE = view.NavigateAsync(new Uri("https://e.test/"));
await fetcher.Arrived("https://e.test/e.png");
await view.NavigateAsync(new Uri("https://f.test/"));
Check(PageText(view) == "page F", "navigation F published while E collected images");
fetcher.Release("https://e.test/e.png");
Check(await ThrowsAsync<OperationCanceledException>(navE), "superseded image stage unwinds as cancelled");
Check(PageText(view) == "page F" && view.ImageCount == 0, "E's image never reached the published page");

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
if (JavaScriptCoreEngine.IsAvailable)
{
    var scriptView = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);
    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__log = []; setTimeout(() => __log.push('t1'), 0); Promise.resolve().then(() => __log.push('m1')); setTimeout(() => __log.push('t2'), 0); __log.push('sync');" +
        "\ntext:scripted"));
    await scriptView.RunScriptsAsync();
    Check((string?)scriptView.Evaluate("__log.join(',')") == "sync,m1", "microtask checkpoint drains after the script task; timers not yet run");
    Check(scriptView.PumpScriptTasks() == 2, "pump runs both due timers");
    Check((string?)scriptView.Evaluate("__log.join(',')") == "sync,m1,t1,t2", "timers ran in due order after the checkpoint");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__x = 0; const id = setTimeout(() => { __x = 1; }, 0); clearTimeout(id); setTimeout(() => { __x = 2; }, 0);"));
    await scriptView.RunScriptsAsync();
    scriptView.PumpScriptTasks();
    Check((double?)scriptView.Evaluate("__x") == 2, "clearTimeout cancels; the surviving timer fires");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:setTimeout(() => { Promise.resolve().then(() => { globalThis.__y = 'done'; }); }, 0);"));
    await scriptView.RunScriptsAsync();
    scriptView.PumpScriptTasks();
    Check((string?)scriptView.Evaluate("__y") == "done", "microtask checkpoint after a timer task");

    Check((bool?)scriptView.Evaluate("typeof window === 'object' && window === globalThis && typeof queueMicrotask === 'function'") == true,
        "window self-reference and queueMicrotask installed");
    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__o = []; queueMicrotask(() => __o.push('q')); Promise.resolve().then(() => __o.push('p'));"));
    await scriptView.RunScriptsAsync();
    Check((string?)scriptView.Evaluate("__o.join(',')") == "q,p", "queueMicrotask orders with promise continuations");

    await scriptView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "script:globalThis.__n = 0; const iv = setInterval(() => { __n++; if (__n === 3) clearInterval(iv); }, 1);"));
    await scriptView.RunScriptsAsync();
    for (var i = 0; i < 100 && (double?)scriptView.Evaluate("__n") < 3; i++) { scriptView.PumpScriptTasks(); await Task.Delay(5); }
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
    cView.DispatchClick(cInBox.X + cInBox.Width / 2, cInBox.Y + cInBox.Height / 2);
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
    cView.DispatchClick(cBtnBox.X + cBtnBox.Width / 2, cBtnBox.Y + cBtnBox.Height / 2);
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
    void Click(ControlInfo c) { var b = c.Box!.Value; fView.DispatchClick(b.X + b.Width / 2, b.Y + b.Height / 2); }
    Click(fCheck);
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == true, "families: clicking a checkbox toggles it");
    Check(fView.Evaluate("document.querySelectorAll('input')[0].checked") as bool? == true, "families: script reads the toggled state through .checked");
    Click(fRadios[1]);
    var fRadiosAfter = fView.GetControls().Where(c => c.Kind == "Radio").ToArray();
    Check(fRadiosAfter[1].Checked == true && fRadiosAfter[0].Checked == false, "families: checking a radio unchecks its group");
    fView.Evaluate("document.querySelectorAll('input')[0].checked = false;");
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == false, "families: script writes .checked into the state");
    Click(fArea);
    Check(fView.InsertText("!"), "families: the textarea takes inserted text");
    Check(fView.SendKey("Enter"), "families: Enter inserts a newline in a textarea");
    Check(fView.Evaluate("document.querySelector('textarea').value") as string == "note!\n", "families: the textarea value carries the edit and the newline");
    Click(fSelect);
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
    gView.DispatchClick(gBox.X + gBox.Width / 2, gBox.Y + gBox.Height / 2);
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
    vView.DispatchClick(vBox.X + vBox.Width / 2, vBox.Y + vBox.Height / 2);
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
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    Check(pView.LastSubmissionTask is null && pFetch.Requests.Count == 0, "submit: a prevented submit event stops the submission");
    pView.Evaluate("armed = false;");
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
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
    iView.DispatchClick(iBox.X + iBox.Width / 2, iBox.Y + iBox.Height / 2);
    Check(iView.SendKey("Enter"), "submit: Enter in a lone text control submits implicitly");
    await iView.LastSubmissionTask!;
    Check(iFetch.Requests.Count == 1 && iFetch.Requests[0].Url == "https://example.test:443/one?only=solo", "submit: the implicit submission carried the field");

    // Reset restores the document defaults.
    using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), new RecordingFetcher()), pageCapabilities: networkGrant);
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/r\nninput:name:default\nnreset:Reset\nendform\ntext:x"));
    rView.Relayout(400, 300);
    var rInput = rView.GetControls().Single(c => c.Kind == "TextInput");
    var rBox = rInput.Box!.Value;
    rView.DispatchClick(rBox.X + rBox.Width / 2, rBox.Y + rBox.Height / 2);
    rView.InsertText("!");
    Check(rView.GetControls().Single(c => c.Kind == "TextInput").Value == "default!", "reset: the field was edited");
    var rReset = rView.GetControls().Single(c => c.Kind == "Button");
    var rResetBox = rReset.Box!.Value;
    rView.DispatchClick(rResetBox.X + rResetBox.Width / 2, rResetBox.Y + rResetBox.Height / 2);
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
    tView.DispatchClick(tRangeBox.X + tRangeBox.Width - 1, tRangeBox.Y + tRangeBox.Height / 2);
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: clicking a range's right end sets it to max");
    Check(tView.SendKey("ArrowLeft"), "types: ArrowLeft steps a focused range down");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "9", "types: the step landed");
    tView.Evaluate("document.querySelectorAll('input')[0].value = '999';");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: a script-set range value is clamped");
    var tColorBox = tColor.Box!.Value;
    tView.DispatchClick(tColorBox.X + tColorBox.Width / 2, tColorBox.Y + tColorBox.Height / 2);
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
    hView.DispatchClick(hBox.X + hBox.Width / 2, hBox.Y + hBox.Height / 2);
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
    sView.DispatchClick(sBox.X + sBox.Width / 2, sBox.Y + sBox.Height / 2);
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
    sView.DispatchClick(sAreaBox.X + sAreaBox.Width / 2, sAreaBox.Y + sAreaBox.Height / 2);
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
    mView.DispatchClick(mBox.X + mBox.Width / 2, mBox.Y + mBox.Height / 2);
    mView.Evaluate("document.querySelector('input').setSelectionRange(1, 3);");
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

Console.WriteLine("Browser page-context checks passed");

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
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default)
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
            case "https://mixed.test/": return Page(url, "link:http://insecure.test/style.css\ntext:mixed");
            case "https://c.test/": return Page(url, "link:c.css\ntext:page C");
            case "https://c.test/c.css": return await Gated(url, "p { color: rgb(1, 2, 3) }", cancellationToken);
            case "https://d.test/": return Page(url, "text:page D");
            case "https://e.test/": return Page(url, "img:e.png\ntext:page E");
            case "https://e.test/e.png":
                await Gate(url).Task.WaitAsync(cancellationToken);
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
    public List<(string Url, string Method, string? Body)> Requests { get; } = [];

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return FetchAsync(uri, method, body, contentType, cancellationToken);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, "GET", null));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, method, body is null ? null : Encoding.UTF8.GetString(body)));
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
