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

/// <summary>Section 173's fetcher: a page linking a stylesheet
/// in a subdirectory (theme/css/main.css) whose @font-face source
/// is ../fonts/ahem.woff2 -- the kernel.org shape. The font bytes
/// (the Checks Fonts folder's Ahem WOFF2) are served ONLY at the
/// stylesheet-relative path /theme/fonts/ahem.woff2; the
/// document-relative resolution /fonts/ahem.woff2 is a 404, as is
/// anything unlisted. An inline &lt;style&gt; face with a
/// document-relative source is the control. Every checked fetch
/// path is recorded for the resolution assertions.</summary>
sealed class FontBase173Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    private const string Html = "<html><head>"
        + "<link rel=\"stylesheet\" href=\"theme/css/main.css\">"
        + "<style>@font-face { font-family: 'Inline173'; src: url('ahem-inline.woff2') format('woff2'); } .i { font-family: 'Inline173'; }</style>"
        + "</head><body><p class=\"k\">XX</p><p class=\"i\">XX</p></body></html>";
    private const string Css = "@font-face { font-family: 'Kern173'; src: url('../fonts/ahem.woff2') format('woff2'); }"
        + "p { font-size: 16px; margin: 0; } .k { font-family: 'Kern173'; }";
    public readonly List<string> RequestedPaths = new();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath == "/"
            ? new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html))
            : Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    private static FetchedPage Serve(Uri uri)
    {
        switch (uri.AbsolutePath)
        {
            case "/theme/css/main.css": return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(Css));
            case "/theme/fonts/ahem.woff2": return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
            case "/ahem-inline.woff2": return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
            default: return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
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

    // Surface 4: fonts ride the script transport (always-cors,
    // same-origin credentials) -- the stub serves it the way the
    // 119/276 stubs already do. Same-origin finals skip the grant
    // test, so no grant headers are needed here.
    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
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

internal partial class Program
{

    // ---- 55. @font-face (Slashdot task): the rule is parsed, the font
    internal static async Task Section055()
    {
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
    }

    // ---- 119. Font Loading API: FontFace + document.fonts. The
    internal static async Task Section119()
    {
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
    for (int i = 0; i < 100 && (f110View.GetSnapshot()?.StyleRevision ?? 0) < 2; i++) await Task.Delay(20);
    Check(f110View.GetSnapshot()!.StyleRevision >= 2,
        "relayout waste: a newly registered font advances the style revision");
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
    }

    // ---- 126. WOFF2 webfont decoding (YouTube parity programme,
    internal static async Task Section126()
    {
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
    }

    // ---- 173. @font-face sources resolve against the stylesheet
    internal static async Task Section173()
    {
// ---- 173. @font-face sources resolve against the stylesheet
// that declares them (simple-first geometry stage, step 2,
// cluster K2's proven sub-cause: webfont loads failing with a
// 404 because CollectFontFacesAsync resolved every source
// against the document URL). The kernel.org pattern: a sheet at
// /theme/css/main.css declares src url('../fonts/...'), which
// against the document names a path that does not exist, so the
// face 404s and the page silently falls back (the K2 height
// signature on kernel.org and arXiv: TD/A heights from fallback
// metrics). The fixture mirrors that shape exactly: the font
// exists ONLY at the stylesheet-relative path, the
// document-relative path is served a 404, and the fetcher
// records every requested path. The control pins the other
// half of the rule: an inline <style> face's relative source
// still resolves against the document.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var f173Fetch = new FontBase173Fetcher();
    using var f173View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), f173Fetch), f173Fetch, networkGrant);
    await f173View.NavigateAsync(new Uri("https://fontbase173.test/"));
    await f173View.RunScriptsAsync();
    async Task<bool> F173Until(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)f173View.Evaluate(expr) == true) return true; } catch { }
            f173View.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    var f173Landed = await F173Until("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['Kern173'] === 'loaded' && m['Inline173'] === 'loaded'; })()");
    Check(f173Landed,
        "173: the external-sheet @font-face reaches status loaded (source resolved against its stylesheet); the inline control loads too");
    Check(f173Fetch.RequestedPaths.Contains("/theme/fonts/ahem.woff2"),
        "173: the font was requested at the stylesheet-relative path /theme/fonts/ahem.woff2");
    Check(!f173Fetch.RequestedPaths.Contains("/fonts/ahem.woff2"),
        "173: the document-relative path /fonts/ahem.woff2 was never requested");
    Check(!f173View.StyleDiagnostics.Any(d => d.Contains("Kern173")),
        "173: no @font-face diagnostic for the stylesheet-declared face");
    var f173Layout = f173View.Relayout(600, 300)!;
    double F173Width(int idx)
    {
        var ps = f173View.Document!.Descendants(f173View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
        var tid = ps[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return f173Layout.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
    }
    Check(Math.Abs(F173Width(0) - 32) < 0.01, $"173: text in the stylesheet-loaded face measures with the face's own metric ('XX' at 16px = 32; got {F173Width(0)})");
    Check(Math.Abs(F173Width(0) - F173Width(1)) < 0.01, $"173: the stylesheet-loaded face and the inline control face measure identically ({F173Width(0)} vs {F173Width(1)})");
    Console.WriteLine("font-face stylesheet-base checks passed");
}
else Console.WriteLine("173: skipped (no Lexbor/JSC)");
    }

    // Section 278: the font-family decision block's three rulings
    internal static async Task Section278()
    {
// Section 278: the font-family decision block's three rulings
// (user, 2026-12-09). (1a) LED-123: PageFetcher sends a constant
// Accept-Language: en-US,en;q=0.9 on every client it composes --
// before, it composed User-Agent/Cookie/Origin but never
// Accept-Language, so bedrock (mozilla.org) answered the root URL
// with its 48,529-byte language-selection document instead of
// the 302 to the 113,342-byte /en-US/ homepage (section 270's
// evidence; the live re-verification is in this section's ledger
// entry). Pinned at the wire seam: MiniHttpServer records the
// headers of the requests each of the fetcher's three client
// instances makes. (3a) LED-54: the UA-monospace convention,
// measured on Chrome 158 (headless probes on this rig) before
// building -- the page below is the probe page: a bare <pre>
// computes monospace at 13px and stands 45 tall for three lines
// (section 205's control read: NCT 57, at the inherited 16px);
// code/kbd/samp/tt, xmp and listing compute the same 13px; an
// author monospace div computes 13px too -- the fixed default
// follows the generic family, not the element; a named first
// family ('Courier New', monospace) computes 16px, and so does
// ui-monospace; monospace inside a font-size:32px container
// computes 32px (an absolute supply anchors the size), inside a
// font-size:1em container 13px (a relative supply does not break
// the default chain), inside a 16px-length container 16px; an
// explicit font-size:medium monospace div computes 13px; a serif
// child of a default-chain monospace parent re-derives to 16px;
// ten 'm' glyphs in the generic family measure 71.484375 wide
// (a 0.5498em advance -- Consolas, the face the generic maps to;
// 'Courier New' measures 96.015625, 0.6em at 16px). NCT's side
// had two gaps: the generic already resolved to Consolas in the
// renderer, but no size rule existed (the cascade now re-derives
// a default-anchored size across the standard/fixed family
// boundary -- engine, this section), and the UA sheet carried no
// font-family rule for code/kbd/samp/tt at all (added, engine).
// One boundary recorded, not fixed: Chrome's absolute-keyword
// table reads small as 12px where NCT's CssFontSize table reads
// 13px -- a pre-existing table delta, untouched here. (2c)
// LED-135 is disposition-only and carries no code: the user
// accepts the bounded ink-weight delta for now (ink -6..-8%
// Arial-class, ~-16% Times, at identical geometry); its register
// row stays OPEN with section 276's assessment standing.
{
    using var server278 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok278"));
    var fetcher278 = new PageFetcher();
    var uri278 = new Uri($"http://127.0.0.1:{server278.Port}/");
    await fetcher278.FetchAsync(uri278);
    Check(server278.Requests.Count >= 1 && server278.Requests[^1].Headers.TryGetValue("Accept-Language", out var alMain278) && alMain278 == "en-US,en;q=0.9",
        "278: the document client sends the constant Accept-Language: en-US,en;q=0.9 (LED-123)");
    await fetcher278.FetchCheckedAsync(uri278, _ => { });
    Check(server278.Requests.Count >= 2 && server278.Requests[^1].Headers.TryGetValue("Accept-Language", out var alChecked278) && alChecked278 == "en-US,en;q=0.9",
        "278: the checked subresource client sends the constant Accept-Language (LED-123)");
    await fetcher278.FetchPreflightAsync(uri278, "GET", Array.Empty<string>(), null, _ => { });
    Check(server278.Requests.Count >= 3 && server278.Requests[^1].Headers.TryGetValue("Accept-Language", out var alPreflight278) && alPreflight278 == "en-US,en;q=0.9",
        "278: the preflight client sends the constant Accept-Language (LED-123)");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    bool Near278(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    async Task<BrowserPageView> Load278(string page)
    {
        var fetch = new StorageFetcher();
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, networkGrant);
        await view.LoadBytesAsync(Encoding.UTF8.GetBytes(page));
        view.Relayout(1280, 800);
        return view;
    }
    var mono278Page = """
        <!DOCTYPE html><html><head><meta charset="utf-8"></head><body>
        <pre id="pa">alpha beta
        gamma delta
        epsilon zeta</pre>
        <div id="pe" style="white-space:pre;font-family:monospace">alpha beta
        gamma delta
        epsilon zeta</div>
        <p><code id="cd">code</code> <kbd id="kb">kbd</kbd> <samp id="sm2">samp</samp> <tt id="tt">tt</tt></p>
        <xmp id="xm">x</xmp>
        <listing id="li">l</listing>
        <div style="font-size:32px"><pre id="pb">x</pre><code id="cb">c</code></div>
        <pre id="pc" style="font-size:20px">x</pre>
        <div id="pd" style="font-family:monospace">plain</div>
        <div id="monowrap" style="font-family:monospace">wrap <span id="serifchild" style="font-family:serif">serif</span></div>
        <div style="font-size:1em"><pre id="emp">x</pre></div>
        <div id="med" style="font-size:medium;font-family:monospace">med</div>
        <div style="font-size:16px"><pre id="a1p">x</pre></div>
        <pre id="a3" style="font-size:16px">x</pre>
        <p><span id="mw" style="font-family:monospace">mmmmmmmmmm</span> <span id="pfm" style="font-family:'Courier New', monospace">mmmmmmmmmm</span></p>
        </body></html>
        """;
    using var mono278View = await Load278(mono278Page);
    string Fs278(string id) => (string)mono278View.Evaluate($"getComputedStyle(document.getElementById('{id}')).fontSize");
    double H278(string id) => double.Parse((string)mono278View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double W278(string id) => double.Parse((string)mono278View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(Fs278("pa") == "13px" && Fs278("pe") == "13px",
        $"278: a bare <pre> and an author monospace div compute the fixed 13px (Chrome 13px; got pre {Fs278("pa")}, div {Fs278("pe")})");
    Check(Near278(H278("pa"), 45) && Near278(H278("pe"), 45),
        $"278: the three-line pre stands at Chrome's 45 (NCT read 57 before; got pre {H278("pa")}, div {H278("pe")})");
    Check(Fs278("cd") == "13px" && Fs278("kb") == "13px" && Fs278("sm2") == "13px" && Fs278("tt") == "13px",
        $"278: code/kbd/samp/tt compute the fixed 13px (Chrome 13px; got {Fs278("cd")}/{Fs278("kb")}/{Fs278("sm2")}/{Fs278("tt")})");
    Check(Fs278("xm") == "13px" && Fs278("li") == "13px",
        $"278: xmp and listing compute the fixed 13px (Chrome 13px; got {Fs278("xm")}/{Fs278("li")})");
    Check(Fs278("pb") == "32px" && Fs278("cb") == "32px",
        $"278: monospace inside a 32px container inherits the anchored 32px (Chrome 32px; got {Fs278("pb")}/{Fs278("cb")})");
    Check(Fs278("pc") == "20px",
        $"278: a pre with its own font-size:20px computes 20px (Chrome 20px; got {Fs278("pc")})");
    Check(Fs278("pd") == "13px",
        $"278: a plain monospace div computes the fixed 13px -- the rule follows the family, not the element (Chrome 13px; got {Fs278("pd")})");
    Check(Near278(W278("pfm"), 96.015625),
        $"278: a named first family ('Courier New', monospace) stays at the standard size -- ten m glyphs measure 96.02 (0.6em at 16px; got {W278("pfm")})");
    Check(Fs278("monowrap") == "13px" && Fs278("serifchild") == "16px",
        $"278: a serif child of a default-chain monospace parent re-derives to 16px (Chrome 16px; got parent {Fs278("monowrap")}, child {Fs278("serifchild")})");
    Check(Fs278("emp") == "13px",
        $"278: a relative (1em) ancestor does not break the default chain -- the pre computes 13px (Chrome 13px; got {Fs278("emp")})");
    Check(Fs278("med") == "13px",
        $"278: an explicit font-size:medium monospace div takes the fixed default 13px (Chrome 13px; got {Fs278("med")})");
    Check(Fs278("a1p") == "16px" && Fs278("a3") == "16px",
        $"278: an absolute 16px supply anchors the size -- the pre below it and a pre sized 16px compute 16px (Chrome 16px; got {Fs278("a1p")}/{Fs278("a3")})");
    Check(Near278(W278("mw"), 71.484375),
        $"278: ten m glyphs in the generic family measure Consolas' 0.5498em advance at 13px (71.48; got {W278("mw")})");
}
else Console.WriteLine("278: skipped (native engines unavailable)");
    }

    internal static async Task Section322b()
    {
// ---- 310. Glyph raster through the GPU surface (G1 text requirement):
// shaped runs (PaintShapedRun) render through the GPU surface with
// layout-identical advances: the GPU readback matches the CPU rung
// within the recorded band and carries the same glyph ink.
if (LexborHtmlParser.IsAvailable)
{
    var fontPage = """
        <html><head><style>
        body { margin: 0; background-color: rgb(255,255,255); }
        p { font-size: 24px; color: rgb(10,10,10); }
        </style></head><body>
        <p>Shaped glyph runs on the GPU rung</p>
        <p>Second line of text for coverage</p>
        </body></html>
        """;
    var fontFetch = new StorageFetcher();
    using var fontView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fontFetch), fontFetch, networkGrant);
    await fontView.LoadBytesAsync(Encoding.UTF8.GetBytes(fontPage));
    fontView.Relayout(800, 600);
    using var fontCpu = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 300));
    fontView.Paint(fontCpu.Canvas, 800);
    fontCpu.Canvas.Flush();
    using var fontCpuBmp = SkiaSharp.SKBitmap.FromImage(fontCpu.Snapshot());
    using var fontGl = new Nct.Browser.Rendering.AngleGlBridge();
    if (!Nct.Browser.Rendering.GpuSurface.TryCreate(800, 300, fontGl, out var fontGpu, out var fontGpuError) || fontGpu is null)
    {
        Check(false, "322: GPU surface creates for the glyph pin (" + fontGpuError + ")");
        return;
    }
    using (fontGpu)
    {
        fontView.Paint(fontGpu, 800);
        using var fontGpuBmp = fontGpu.Readback();
        Check(fontGpuBmp is not null, "322: glyph fixture reads back from the GPU rung");
        if (fontGpuBmp is null) return;
        var cpuInk = 0;
        var gpuInk = 0;
        var maxDiff = 0;
        for (var y = 0; y < 300; y += 2)
            for (var x = 0; x < 800; x += 2)
            {
                var a = fontCpuBmp.GetPixel(x, y);
                var b = fontGpuBmp.GetPixel(x, y);
                if (a.Red < 128 || a.Green < 128 || a.Blue < 128) cpuInk++;
                if (b.Red < 128 || b.Green < 128 || b.Blue < 128) gpuInk++;
                maxDiff = Math.Max(maxDiff, Math.Abs(a.Red - b.Red));
                maxDiff = Math.Max(maxDiff, Math.Abs(a.Green - b.Green));
                maxDiff = Math.Max(maxDiff, Math.Abs(a.Blue - b.Blue));
            }
        Check(maxDiff <= 8, $"322: shaped runs match across rungs within the band (form {fontGpu.Kind}, max channel diff {maxDiff}, band 8)");
        Check(gpuInk > 100 && Math.Abs(gpuInk - cpuInk) * 20 < cpuInk + 1,
            $"322: GPU ink covers the shaped runs like CPU ink (cpu {cpuInk}, gpu {gpuInk})");
    }
    Console.WriteLine("Browser GPU glyph checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - GPU glyph checks not run");
    }

/// <summary>Section 380's fetcher: one family with two weight
/// descriptors (700 and 400) over the SAME variable subset file,
/// the nasa.gov shape - Google Fonts serves Inter/Roboto as
/// variable subsets (wght 100..900, default 400) even for a
/// single-weight css2 request. The committed roboto-latin.woff2
/// fixture is such a file (verified variable, default 400).</summary>
sealed class VariableFont380Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'VarW'; font-weight: 700; src: url('roboto.woff2') format('woff2'); }"
        + "@font-face { font-family: 'VarW'; font-weight: 400; src: url('roboto.woff2') format('woff2'); }"
        + "p { font-size: 64px; margin: 0; } .b { font-family: 'VarW'; font-weight: 700; } .r { font-family: 'VarW'; font-weight: 400; }"
        + "</style></head><body>"
        + "<p class=\"b\">AVATAR</p><p class=\"r\">AVATAR</p>"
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
            case "/roboto.woff2": return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "roboto-latin.woff2")));
            default: return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
        }
    }
}

    internal static async Task Section380()
    {
// ---- 380. Variable webfont instancing at the used weight
// (nasa.gov bold). The @font-face files behind a single-weight
// css2 request are VARIABLE subsets (wght 100..900, default
// 400); this Skia build cannot instantiate variations
// (sk_typeface_make_clone is not exported), so the unpinned
// face always drew its default 400 instance and every weight-
// 700 element rendered regular while Chrome (which instances
// at the requested weight) is bold. The fix pins the requested
// weight through hb-subset at resolve time, so the returned
// face is a static instance of the used design: shaping,
// measuring and drawing all see the same outlines.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var vFetch = new VariableFont380Fetcher();
    using var vView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), vFetch), vFetch, networkGrant);
    await vView.NavigateAsync(new Uri("https://varfont380.test/"));
    await vView.RunScriptsAsync();
    async Task<bool> VUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)vView.Evaluate(expr) == true) return true; } catch { }
            vView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    var vLanded = await VUntil("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family + ':' + f.weight] = f.status; }); return m['VarW:700'] === 'loaded' && m['VarW:400'] === 'loaded'; })()");
    Check(vLanded, "380: both variable @font-face descriptors reach status loaded");
    var vLayout = vView.Relayout(600, 300)!;
    var vParas = vView.Document!.Descendants(vView.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.Name == "p").ToArray();
    double VWidth(int idx)
    {
        var tid = vParas[idx].Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
        return vLayout.Fragments.First(f => f.SourceNodeId == tid).BorderBox.Width;
    }
    // The mechanism pin: the resolved faces must BE the used
    // designs (unpinned, this Skia build reports weight 100 for
    // the variable file and draws its default 400 instance).
    var vBold = FontResolver.Resolve("VarW", 700, false, "AVATAR");
    Check(vBold is not null && (int)vBold.FontStyle.Weight == 700,
        $"380: resolving the variable face at 700 returns a static 700 instance (got {(vBold is null ? "null" : ((int)vBold.FontStyle.Weight).ToString())})");
    var vReg = FontResolver.Resolve("VarW", 400, false, "AVATAR");
    Check(vReg is not null && (int)vReg.FontStyle.Weight == 400,
        $"380: resolving the same file at 400 returns a static 400 instance (got {(vReg is null ? "null" : ((int)vReg.FontStyle.Weight).ToString())})");
    // The outlines pin, not just the metadata: AVATAR at 64px
    // is ~8px wider instanced at 700 than at 400 (Roboto
    // hmtx deltas via fontTools instancing).
    Check(VWidth(0) - VWidth(1) > 3.0, $"380: the 700 paragraph measures wider than the 400 paragraph (700 {VWidth(0)} vs 400 {VWidth(1)})");
    Check(!vView.StyleDiagnostics.Any(d => d.Contains("@font-face") && d.Contains("VarW")),
        "380: no @font-face diagnostics for the variable faces");
}
else Console.WriteLine("380: skipped (no Lexbor/JSC)");
    }
}
