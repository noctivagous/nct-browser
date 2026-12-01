using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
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

var fetcher = new FakeFetcher();
var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);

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

Console.WriteLine("Browser page-context checks passed");

/// <summary>A fetcher whose responses are scripted per URL. Gated URLs
/// signal their arrival, then wait for Release (or cancellation).</summary>
sealed class FakeFetcher : PageFetcher
{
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
sealed class FakeParser : IHtmlByteParser
{
    public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        var bodyChildren = new List<ImportedHtmlNode>();
        foreach (var line in Encoding.UTF8.GetString(bytes.Span).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("text:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "p", Children: [new(ImportedHtmlKind.Text, Text: line[5..])]));
            else if (line.StartsWith("link:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "link", Attributes: [new("rel", "stylesheet"), new("href", line[5..])]));
            else if (line.StartsWith("script:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "script", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
            else if (line.StartsWith("img:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "img", Attributes: [new("src", line[4..])]));
            else if (line.StartsWith("input:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("value", line[6..])]));
            else if (line.StartsWith("button:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "button", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
        }
        var html = new ImportedHtmlNode(ImportedHtmlKind.Element, "html", Children:
        [
            new(ImportedHtmlKind.Element, "body", Children: bodyChildren.ToArray()),
        ]);
        return new([html], []);
    }
}
