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

    // Surface 4: fonts ride the script transport (always-cors,
    // same-origin credentials) -- the stub serves it with the
    // same delays. Same-origin finals skip the grant test.
    public override async Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        if (uri.AbsolutePath is "/a.ttf" or "/b.ttf")
        {
            await Task.Delay(1200, cancellationToken);
            return new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(fontFile));
        }
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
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

internal partial class Program
{

    // ---- 1. Document stage: slow A, fast B. B publishes; A unwinds cancelled.
    internal static async Task Section001()
    {
// ---- 1. Document stage: slow A, fast B. B publishes; A unwinds cancelled.
var navA = view.NavigateAsync(new Uri("https://a.test/"));
await fetcher.Arrived("https://a.test/");
await view.NavigateAsync(new Uri("https://b.test/"));
Check(PageText(view) == "page B", "fast navigation B published");
Check(view.CurrentUri?.Host == "b.test", "current URI is B");
fetcher.Release("https://a.test/");
Check(await ThrowsAsync<OperationCanceledException>(navA), "superseded document fetch unwinds as cancelled");
Check(PageText(view) == "page B" && view.CurrentGeneration == 2, "A did not overwrite B after release");
    }

    // ---- 2. Stylesheet stage: C's document lands, its sheet fetch is gated;
    internal static async Task Section002()
    {
// ---- 2. Stylesheet stage: C's document lands, its sheet fetch is gated;
// D publishes meanwhile; C must not publish or add its sheet afterwards.
var navC = view.NavigateAsync(new Uri("https://c.test/"));
await fetcher.Arrived("https://c.test/c.css");
await view.NavigateAsync(new Uri("https://d.test/"));
Check(PageText(view) == "page D", "navigation D published while C collected styles");
fetcher.Release("https://c.test/c.css");
Check(await ThrowsAsync<OperationCanceledException>(navC), "superseded stylesheet stage unwinds as cancelled");
Check(PageText(view) == "page D" && view.AuthorSheetCount == 0, "C's stylesheet never reached the published page");
    }

    // ---- 3. Image stage: E's document lands and E publishes with its
    internal static async Task Section003()
    {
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
    }

    // ---- 4. Failure policy: a failed navigation keeps the last displayed page.
    internal static async Task Section004()
    {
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
generationBefore = view.CurrentGeneration;
Check(await ThrowsAsync<HttpRequestException>(view.NavigateAsync(new Uri("https://g.test/"))), "failed navigation surfaces its exception");
Check(PageText(view) == "page F" && view.CurrentGeneration == generationBefore, "failed navigation left the displayed page live");
Check(view.LastNavigationError?.Contains("boom") == true, "failure recorded in LastNavigationError");
    }

    // ---- 5. LoadBytes publishes through the same boundary.
    internal static async Task Section005()
    {
// ---- 5. LoadBytes publishes through the same boundary.
await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page L"));
Check(PageText(view) == "page L" && view.CurrentGeneration == generationBefore + 2, "LoadBytes published a new context");
Check(view.LastNavigationError is null, "successful navigation clears LastNavigationError");
    }

    // ---- 6. The layout snapshot identifies its context, version and viewport.
    internal static Task Section006()
    {
// ---- 6. The layout snapshot identifies its context, version and viewport.
layout = view.Relayout(800, 600);
Check(layout is not null && view.LayoutSnapshotInfo.Contains($"gen {view.CurrentGeneration}") && view.LayoutSnapshotInfo.Contains("800x600"),
    "layout snapshot identifies generation, document version and viewport");
        return Task.CompletedTask;
    }

    // ---- 20c. A late stylesheet from a superseded navigation never
    internal static async Task Section020c()
    {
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
    }

    // ---- 66. Script-initiated navigation and the private-network
    internal static async Task Section066()
    {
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
    // Step 4 timing: the boundary script navigates away mid-parse,
    // so the /start load aborts as superseded (per HTML: parser
    // aborted by the script navigation). The pre-Step-4 flow ran
    // the script post-publish and the /start load completed; the
    // assertions below are unchanged, only the /start await may
    // now unwind. [Step 4 decision: abort-on-script-nav retained;
    // ratification pending in the stop-report.]
    try { await allowedNavView.NavigateAsync(new Uri($"http://127.0.0.1:{navServer.Port}/start")); }
    catch (OperationCanceledException) { }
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
    }

    // ---- 68. window.location assignment (P2's first reduced issue,
    internal static async Task Section068()
    {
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
    }

    // ---- 79. Responsiveness programme: navigation progress reports
    internal static async Task Section079()
    {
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
    }

    // 85: session history (web-platform API programme, slice 3): the
    internal static async Task Section085()
    {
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
    }

    // ---- 93. Shell navigation history (second-flight section 5's
    internal static async Task Section093()
    {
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
    }

    // 93b: the script side of the same history — preventDefault links,
    internal static async Task Section093b()
    {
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
    }

    // ---- 166. Crash regression (front-info capture crashes,
    internal static async Task Section166()
    {
// ---- 166. Crash regression (front-info capture crashes,
// 2026-12-06): an immediate JSValue (null, undefined, a boolean, a
// number) must never reach a JSObjectRef-expecting JavaScriptCore
// entry point. JSObjectIsFunction / JSObjectCallAsFunction on an
// immediate dereference an invalid address inside JavaScriptCore
// and the process dies with 0xC0000005 -- no exception, no
// diagnostic. The live shape: nasa.gov and nps.gov pages assign a
// non-function to an XMLHttpRequest on* handler from inside an XHR
// event callback during completion dispatch (SetXhrHandler <-
// FireXhrEvent <- CompleteXhr), and en.cppreference.com died the
// same way in the owner loop. DomBindings now asks IsFunctionValue
// (JSValueIsObject first) at every function test, and listener
// storage (generic, XHR, XHR upload) drops non-object listeners
// instead of storing an immediate for dispatch to call. These
// checks are the fixture form of the crash: on the pre-fix code
// the Checks process itself access-violates at the first one.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher166 = new XhrFetcher();
    var view166 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher166), fetcher166, pageCapabilities: networkGrant);
    await view166.NavigateAsync(new Uri("https://xhr166.test/"));
    string S166(string s) => view166.Evaluate(s) as string ?? "";
    bool B166(string s) => S166(s) == "yes";
    async Task<bool> Until166(string expr)
    {
        for (int i = 0; i < 100 && S166(expr) != "yes"; i++) { view166.PumpScriptTasks(); await Task.Delay(15); }
        return S166(expr) == "yes";
    }

    Check(B166("(function(){ var x = new XMLHttpRequest(); x.onerror = null; x.onload = undefined; x.onreadystatechange = 42; x.onprogress = true; var ok = x.onerror === null && x.onload === null && x.onreadystatechange === null; x.onerror = function () {}; ok = ok && typeof x.onerror === 'function'; x.onerror = null; return ok && x.onerror === null ? 'yes' : 'no'; })()"),
        "166: assigning null/undefined/number/boolean to XHR on* handlers clears instead of faulting; a real function still registers and clears");
    Check(B166("(function(){ var x = new XMLHttpRequest(); x.upload.onerror = null; x.upload.onload = 42; x.upload.onprogress = undefined; return x.upload.onerror === null && x.upload.onload === null ? 'yes' : 'no'; })()"),
        "166: assigning immediates to XHR upload on* handlers clears instead of faulting");
    Check(B166("(function(){ var x = new XMLHttpRequest(); x.onerror = 'text'; x.onload = {}; return x.onerror === null && x.onload === null ? 'yes' : 'no'; })()"),
        "166: assigning a string or a plain object to an XHR on* handler is not stored as a handler");

    view166.Evaluate("window.__d166 = ''; var x = new XMLHttpRequest(); x.onload = function () { var y = new XMLHttpRequest(); y.onerror = null; y.onload = 42; window.__d166 = 'assigned'; }; x.open('GET', '/data'); x.send(); window.__x166 = x;");
    Check(await Until166("window.__x166.readyState === 4 ? 'yes' : 'no'") && S166("window.__d166") == "assigned",
        "166: the nasa/nps shape -- assigning immediates to XHR handlers from inside a load handler during completion dispatch -- completes");
    view166.Evaluate("window.__e166 = ''; var e = new XMLHttpRequest(); e.onerror = function () { var y = new XMLHttpRequest(); y.onerror = undefined; window.__e166 = 'assigned'; }; e.open('GET', '/boom'); e.send(); window.__xe166 = e;");
    Check(await Until166("window.__xe166.readyState === 4 ? 'yes' : 'no'") && S166("window.__e166") == "assigned",
        "166: the same assignment inside an error handler (the failure completion path) completes");

    view166.Evaluate("window.__l166 = ''; var z = new XMLHttpRequest(); z.addEventListener('load', null); z.addEventListener('load', 42); z.addEventListener('load', function () { window.__l166 = 'loaded'; }); z.open('GET', '/data'); z.send(); window.__z166 = z;");
    Check(await Until166("window.__z166.readyState === 4 ? 'yes' : 'no'") && S166("window.__l166") == "loaded",
        "166: XHR addEventListener with null/number listeners is ignored; the real listener still fires at completion");
    Check(B166("(function(){ var el = document.createElement('div'); var hit = ''; el.addEventListener('click', null); el.addEventListener('click', 42); el.addEventListener('click', function () { hit = 'hit'; }); el.click(); return hit === 'hit' ? 'yes' : 'no'; })()"),
        "166: element addEventListener with null/number listeners is ignored; click dispatch reaches the real listener");
    Check(B166("(function(){ var a = setTimeout(null, 1); var b = setTimeout(42, 1); var c = setInterval(undefined, 1000); clearInterval(c); return a === 0 && b === 0 ? 'yes' : 'no'; })()"),
        "166: setTimeout/setInterval with a non-function callback return 0 instead of faulting");
    Check(B166("(function(){ try { new MutationObserver(null); } catch (e) {} try { new IntersectionObserver(42); } catch (e) {} try { new ResizeObserver(undefined); } catch (e) {} return 'yes'; })()"),
        "166: observer constructors with a non-function callback do not fault");

    // The weather.gov shape, in the same section: a float whose
    // margin box is negative (width 60px, margin-left -636px, the
    // .header-noaa rule) made FloatFormatting.Place throw
    // ArgumentException "Invalid float." and killed the whole
    // capture (exit 2, "layout compare incomplete"). The engine
    // now clamps the margin box at the float call site; the border
    // box keeps its real size and negative-margin position.
    using var server166 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok166"));
    server166.SetRoot("""
        <html><head><title>166</title><style>.neg { float: left; width: 60px; height: 60px; margin-left: -636px; }</style></head>
        <body><div id="wrap166"><div class="neg" id="neg166"></div></div></body></html>
        """);
    var fetcher166b = new PageFetcher();
    using var view166b = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher166b), fetcher166b, networkGrant);
    await view166b.NavigateAsync(new Uri($"http://127.0.0.1:{server166.Port}/"));
    view166b.Relayout(1280, 800);
    string S166b(string s2) => view166b.Evaluate(s2) as string ?? "";
    Check(S166b("(function(){ var r = document.getElementById('neg166').getBoundingClientRect(); return r.width === 60 && r.height === 60 && r.left < -600 ? 'yes' : 'no:' + r.left + ',' + r.width + 'x' + r.height; })()") == "yes",
        "166: a float with a negative margin box (weather.gov .header-noaa shape) lays out instead of throwing 'Invalid float.'");

    Console.WriteLine("immediate-value JSObjectRef crash checks passed");
    view166.Dispose();
}
else Console.WriteLine("166: skipped (no Lexbor/JSC)");
    }

    // ---- 171. Full-page screenshot encode (front-info capture
    internal static async Task Section171()
    {
// ---- 171. Full-page screenshot encode (front-info capture
// diagnosis, 2026-12-06): the headless screenshot rasterizes the
// page at its full content height, and the still-image encoders
// have hard dimension limits -- libwebp returns null for any
// dimension above 16383, so nasa.gov (33,551px tall in this
// engine) made the encode throw "Could not encode Webp image."
// and the capture failed outright (exit 1, no screenshot, no
// report). PageScreenshot.EncodeFullPage caps the raster at the
// format's limit and reports the truncation, so the capture
// survives with the truncation recorded. These checks pin the
// cap, the truncation signal and the uncapped formats against a
// local page taller than the WebP limit.
if (LexborHtmlParser.IsAvailable)
{
    using var server171 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok171"));
    server171.SetRoot("""
        <html><head><title>171</title></head>
        <body><div style="height: 20000px; background: #336699"></div><p id="tail171">tail</p></body></html>
        """);
    var fetcher171 = new PageFetcher();
    using var view171 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher171), fetcher171, networkGrant);
    await view171.NavigateAsync(new Uri($"http://127.0.0.1:{server171.Port}/"));
    using var picture171 = view171.RecordPicture(1280);
    int height171 = Math.Max(1, (int)Math.Ceiling(Math.Max(view171.Layout!.ContentHeight, view171.LastViewportHeight)));
    Check(height171 > PageScreenshot.MaxDimension(SkiaSharp.SKEncodedImageFormat.Webp),
        "171: the fixture page is taller than the WebP dimension limit (height " + height171 + ")");
    var webp171 = PageScreenshot.EncodeFullPage(picture171, 1280, height171, SkiaSharp.SKEncodedImageFormat.Webp, 90);
    Check(webp171.Truncated && webp171.EncodedHeight == PageScreenshot.MaxDimension(SkiaSharp.SKEncodedImageFormat.Webp) && webp171.Data.Length > 0,
        "171: a page taller than the WebP limit still encodes, capped at the limit, with the truncation reported");
    using (var decoded171 = SkiaSharp.SKImage.FromEncodedData(webp171.Data))
        Check(decoded171 is not null && decoded171.Width == 1280 && decoded171.Height == webp171.EncodedHeight,
            "171: the capped WebP decodes at the capped height");
    var png171 = PageScreenshot.EncodeFullPage(picture171, 1280, height171, SkiaSharp.SKEncodedImageFormat.Png, 100);
    Check(!png171.Truncated && png171.EncodedHeight == height171 && png171.Data.Length > 0,
        "171: PNG (no dimension cap at page sizes) encodes the same page at full height");
    Console.WriteLine("full-page screenshot encode checks passed");
}
else Console.WriteLine("171: skipped (no Lexbor)");
    }

    // ---- 172. Screenshot mode (corrective sequence stage B,
    internal static async Task Section172()
    {
// ---- 172. Screenshot mode (corrective sequence stage B,
// 2026-12-06): the headless screenshot gains a viewport mode so
// the front-info comparison captures the region a user sees on
// load, matching Chrome's viewport-only front-info shots.
// ScreenshotMode defaults to FullDocument -- the historical
// behaviour of every existing caller, pinned here -- and
// --screenshot-mode parses through PageScreenshot.ParseMode
// (both names accepted; garbage is an ArgumentException, never
// a silent default). EncodeViewport rasterizes exactly the
// layout viewport from the recorded picture: the raster is
// viewport-sized, not a crop of a full-document raster. These
// checks pin the default, the parse, and both modes' output
// dimensions on one fixture page taller than the viewport.
if (LexborHtmlParser.IsAvailable)
{
    Check(default(ScreenshotMode) == ScreenshotMode.FullDocument,
        "172: ScreenshotMode defaults to FullDocument (the historical full-page capture)");
    Check(PageScreenshot.ParseMode("viewport") == ScreenshotMode.Viewport
        && PageScreenshot.ParseMode("full-document") == ScreenshotMode.FullDocument,
        "172: ParseMode accepts viewport and full-document");
    Check(Throws<ArgumentException>(() => PageScreenshot.ParseMode("window")),
        "172: ParseMode rejects an unknown mode instead of defaulting silently");

    using var server172 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok172"));
    server172.SetRoot("""
        <html><head><title>172</title></head>
        <body style="margin: 0"><div style="height: 3000px; background: #336699"></div><p id="tail172">tail</p></body></html>
        """);
    var fetcher172 = new PageFetcher();
    using var view172 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher172), fetcher172, networkGrant);
    await view172.NavigateAsync(new Uri($"http://127.0.0.1:{server172.Port}/"));
    using var picture172 = view172.RecordPicture(1280);
    int height172 = Math.Max(1, (int)Math.Ceiling(Math.Max(view172.Layout!.ContentHeight, view172.LastViewportHeight)));
    Check(height172 > 800, "172: the fixture page is taller than the 800px viewport (height " + height172 + ")");
    var viewportPng172 = PageScreenshot.EncodeViewport(picture172, 1280, 800, SkiaSharp.SKEncodedImageFormat.Png, 100);
    using (var decoded172 = SkiaSharp.SKImage.FromEncodedData(viewportPng172))
        Check(decoded172 is not null && decoded172.Width == 1280 && decoded172.Height == 800,
            "172: viewport mode yields exactly the viewport dimensions (1280x800) on a taller page");
    using (var bitmap172 = SkiaSharp.SKBitmap.Decode(viewportPng172))
        Check(bitmap172 is not null && bitmap172.GetPixel(640, 400) == new SkiaSharp.SKColor(0x33, 0x66, 0x99),
            "172: the viewport image shows the top of the page (the first band fills the viewport)");
    var viewportWebp172 = PageScreenshot.EncodeViewport(picture172, 1280, 800, SkiaSharp.SKEncodedImageFormat.Webp, 90);
    using (var decoded172 = SkiaSharp.SKImage.FromEncodedData(viewportWebp172))
        Check(decoded172 is not null && decoded172.Width == 1280 && decoded172.Height == 800,
            "172: viewport mode yields exactly 1280x800 as WebP (the front-info format)");
    var fullPng172 = PageScreenshot.EncodeFullPage(picture172, 1280, height172, SkiaSharp.SKEncodedImageFormat.Png, 100);
    Check(!fullPng172.Truncated && fullPng172.EncodedHeight == height172,
        "172: full-document mode on the same page still yields the full content height");
    Console.WriteLine("screenshot mode checks passed");
}
else Console.WriteLine("172: skipped (no Lexbor)");
    }
}
