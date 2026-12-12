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

sealed class KC151Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body><div id=\"host\"></div><script>"
        + "window.__frames = []; window.__gen = 0;"
        + "function step(t) {"
        + " window.__frames.push(window.__gen + '@' + Math.round(t));"
        + " window.__gen++;"
        + " if (window.__gen === 3) { var d = document.createElement('div'); d.id = 'frame-built'; d.textContent = 'built'; document.getElementById('host').appendChild(d); }"
        + " if (window.__gen < 6) requestAnimationFrame(step);"
        + "}"
        + "requestAnimationFrame(step);"
        + "</" + "script></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 7. The JS scheduling contract (needs the real engine).
    internal static async Task Section007()
    {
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
    }

    // ---- 19. Scheduling gaps: exception isolation and nested scheduling.
    internal static Task Section019()
    {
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
        return Task.CompletedTask;
    }

    // ---- 19b. Scheduling at the JS level: an exception in one timer
    internal static async Task Section019b()
    {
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
    }
    }

    // ---- 20b. Teardown: a replaced page's pending timer never fires.
    internal static async Task Section020b()
    {
    if (JavaScriptCoreEngine.IsAvailable)
    {
    // ---- 20b. Teardown: a replaced page's pending timer never fires.
    using var tView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await tView.NavigateAsync(new Uri("https://f.test/"));
    await tView.RunScriptsAsync();
    tView.Evaluate("window.__fired = false; setTimeout(() => { window.__fired = true; }, 10);");
    await tView.NavigateAsync(new Uri("https://f.test/"));
    await tView.RunScriptsAsync();
    tView.PumpScriptTasks();
    Check(Equals(tView.Evaluate("typeof window.__fired"), "undefined"), "t: replaced page's timer and globals are gone with its context");
    }
    }

    // ---- 29. Concurrent resource work: fetches overlap with bounded
    internal static async Task Section029()
    {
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
    }

    // ---- 30. Snapshot coherence: work landing while a snapshot exists
    internal static async Task Section030()
    {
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
    }

    // ---- 43. The bounded work scheduler: budgets, urgency, aging,
    internal static async Task Section043()
    {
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
    }

    // ---- 44. The pilot's shared limits: two pages' image passes
    internal static async Task Section044()
    {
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
    }

    // ---- 45. Section 5's switches: the legacy image path (the A/B
    internal static async Task Section045()
    {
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
    }

    // ---- 46. The budget's TOTAL is process-wide (lifecycle fix 3):
    internal static async Task Section046()
    {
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
    }

    // ---- 47. Incremental admission (lifecycle fix 5): a page with
    internal static async Task Section047()
    {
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
    }

    // ---- 48. Stylesheet fetches through the scheduler: application
    internal static async Task Section048()
    {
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
    }

    // ---- 49. Contended multi-view BENCH (timed; prints its numbers
    internal static async Task Section049()
    {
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
    }

    // ---- 72. Image source changes (P3 resource lifecycle): a
    internal static async Task Section072()
    {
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
    }

    // 90: task and microtask ordering (web-platform API programme,
    internal static async Task Section090()
    {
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
    }

    // ---- 98. webappapis timers and primitives (Tier-2 slice; was section 95 on the integration branch): the nesting
    internal static async Task Section098()
    {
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
    }

    // ---- 114. Owner-queue input dispatch (scrolling programme,
    internal static async Task Section114()
    {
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
    }

    // ---- 151. Animation frames under the task pump (kevlar
    internal static async Task Section151()
    {
// ---- 151. Animation frames under the task pump (kevlar
// construction diagnosis). The presentation pulse fired only
// from inside a layout run (and from explicit host pulses), so
// a clean document in headless operation received NO frames:
// frame-scheduled work starved while timers and observers ran
// (the kevlar app's post-boot initialization never ran; its
// ytd-app.data was never assigned and the browse tree never
// stamped). The pump now turns the pulse when a frame callback
// is pending. These checks drive the page with PumpScriptTasks
// ALONE - no PulseAnimationFrame, no Relayout - the exact
// driving the headless settle performs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher151 = new KC151Fetcher();
    using var view151 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher151), fetcher151, networkGrant);
    string S151(string expr) => view151.Evaluate(expr)?.ToString() ?? "";
    bool B151(string expr) => S151(expr) == "yes";
    async Task<bool> Wait151(string expr, int timeoutMs = 15000)
    {
        var sw151 = System.Diagnostics.Stopwatch.StartNew();
        while (sw151.ElapsedMilliseconds < timeoutMs)
        {
            view151.PumpScriptTasks();
            if (B151(expr)) return true;
            await Task.Delay(15);
        }
        return B151(expr);
    }
    await view151.NavigateAsync(new Uri("https://kc151.test/"));
    await view151.RunScriptsAsync();
    Check(B151("typeof window.__frames !== 'undefined' && window.__frames.length === 0 ? 'yes' : 'no'"),
        "151: a registered rAF callback has not run before the first pump turn (no synchronous delivery)");
    Check(await Wait151("window.__frames.length >= 3 ? 'yes' : 'no'"),
        "151: rAF callbacks are delivered by PumpScriptTasks alone (no explicit pulse, no relayout)");
    Check(B151("window.__frames.slice(0, 3).map(function (f) { return parseInt(f.split('@')[0], 10); }).join(',') === '0,1,2' ? 'yes' : 'no'"),
        "151: frame generations run in registration order, one generation per frame");
    Check(B151("(function () { var ts = window.__frames.map(function (f) { return parseInt(f.split('@')[1], 10); }); for (var i = 1; i < ts.length; i++) if (ts[i] < ts[i - 1]) return 'no'; return 'yes'; })()"),
        "151: frame timestamps are non-decreasing under pump driving");
    Check(await Wait151("!!document.getElementById('frame-built') ? 'yes' : 'no'"),
        "151: frame-gated DOM construction completes under pump driving (the kevlar starvation shape)");
    // Cancellation through the pump path.
    view151.Evaluate("window.__cx151 = []; window.__cxId151 = requestAnimationFrame(function () { window.__cx151.push('x'); }); cancelAnimationFrame(window.__cxId151); requestAnimationFrame(function () { window.__cx151.push('y'); }); 'ok'");
    Check(await Wait151("window.__cx151.length >= 1 ? 'yes' : 'no'") && B151("window.__cx151.join(',') === 'y' ? 'yes' : 'no'"),
        "151: a cancelled callback never runs under pump driving; its successor does");
    Console.WriteLine("Animation-frame pump checks passed");
}
else Console.WriteLine("151: skipped (no Lexbor/JSC)");
    }
}
