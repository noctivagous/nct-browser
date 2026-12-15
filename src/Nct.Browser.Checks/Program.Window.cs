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

internal partial class Program
{

    // ---- 21. AbortController / AbortSignal (the Web IDL pilot).
    internal static async Task Section021()
    {
    if (JavaScriptCoreEngine.IsAvailable)
    {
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
    // Read in the creating script turn: with the owner pump enabled a
    // zero-delay timer may run between two separate Evaluate calls.
    Check(Equals(aView.Evaluate("window.__ts = AbortSignal.timeout(0); window.__ts.aborted"), false), "a: timeout signal is not aborted synchronously");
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
    }
    }

    // ---- 63. navigator.userAgent (Slashdot bundle trace): the bundle
    internal static async Task Section063()
    {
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
    }

    // 83: window platform surface, slice 1 (web-platform API
    internal static async Task Section083()
    {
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
    }

    // ---- 116. CSS animations and transitions (Tier-3 rendering slice).
    internal static async Task Section116()
    {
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
        AnimationDirection.Normal, AnimationFillMode.Both, TimingFunction.Identity, false,
        TimeSpan.Zero, 0, "linear");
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
        AnimationDirection.Alternate, AnimationFillMode.None, TimingFunction.Identity, false,
        TimeSpan.Zero, 0, "linear");
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(5)) is { Phase: AnimationPhase.Active, Progress: 0.5 },
        "116: the first alternate iteration runs forwards");
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(15)) is { Phase: AnimationPhase.Active, Progress: 0.5 },
        "116: the second alternate iteration runs backwards");
    Check(AnimationClock.Sample(alternate, TimeSpan.FromSeconds(20)).Phase == AnimationPhase.None,
        "116: after the last iteration a non-filling animation has no effect");
    var zeroDur = new AnimationSpec("s", TimeSpan.Zero, TimeSpan.Zero, 1,
        AnimationDirection.Normal, AnimationFillMode.Forwards, TimingFunction.Identity, false,
        TimeSpan.Zero, 0, "linear");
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
    }

    // ---- 122. requestAnimationFrame / cancelAnimationFrame
    internal static async Task Section122()
    {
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
    }

    // ---- 131. window.matchMedia (tranche 3, item 2). One media
    internal static async Task Section131()
    {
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
    }
}
