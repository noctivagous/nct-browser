using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 337. postMessage dispatch typing (A2) ----
    // postMessage-created message events are genuine MessageEvent
    // objects (constructor-shaped state on the dedicated class),
    // not base events with own-props. Shapes mirror the T6 334
    // pins plus the spec init defaults; WPT origin (shapes
    // transcribed, never vendored): html/webmessaging/ (message
    // event interface and postMessage delivery).
    internal static async Task Section337()
    {
        var fetch = new A2Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a2.test/"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        Check(view.Evaluate("(function(){ window.__a2 = null; window.onmessage = function(e){ window.__a2 = (e instanceof MessageEvent) + '/' + (e instanceof Event) + '/' + e.type; }; window.postMessage('t'); return 'armed'; })()") as string == "armed", "337: postMessage arm");
        var got = "";
        for (var i = 0; i < 100 && got == ""; i++) { view.PumpScriptTasks(); got = view.Evaluate("window.__a2") as string ?? ""; }
        Check(got == "true/true/message", "337: dispatched postMessage event is a genuine MessageEvent");
        Check(view.Evaluate("(function(){ window.__a2s = null; window.onmessage = function(e){ window.__a2s = [typeof e.data, e.origin, (e.ports instanceof Array), e.lastEventId, (e.source === window)]; }; window.postMessage({ x: 1 }); return 'armed'; })()") as string == "armed", "337: dispatched shape arm");
        var shape = "";
        for (var i = 0; i < 100 && shape == ""; i++) { view.PumpScriptTasks(); shape = view.Evaluate("window.__a2s === null ? '' : String(window.__a2s)") as string ?? ""; }
        Check(shape == "object,https://a2.test,true,,true", "337: dispatched shape carries data, origin, ports, id and window source");
        Check(view.Evaluate("(function(){ window.__a2c = null; window.onmessage = function(e){ window.__a2c = JSON.stringify(e.data); }; window.postMessage({ x: 1, y: [2] }); return 'armed'; })()") as string == "armed", "337: clone arm");
        var clone = "";
        for (var i = 0; i < 100 && clone == ""; i++) { view.PumpScriptTasks(); clone = view.Evaluate("window.__a2c") as string ?? ""; }
        Check(clone == "{\"x\":1,\"y\":[2]}", "337: structured-cloned data survives the state holder");
        Check(view.Evaluate("(function(){ window.__a2m = []; window.onmessage = function(e){ window.__a2m.push((e instanceof MessageEvent) + ':' + e.data); }; window.postMessage('one'); window.postMessage('two'); return 'armed'; })()") as string == "armed", "337: sequential arm");
        var multi = "";
        for (var i = 0; i < 200 && multi != "true:one,true:two"; i++) { view.PumpScriptTasks(); multi = view.Evaluate("String(window.__a2m)") as string ?? ""; }
        Check(multi == "true:one,true:two", "337: sequential messages each typed with no state bleed");
        Console.WriteLine("Browser postMessage dispatch checks passed");
    }

    sealed class A2Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>t</title></head><body>x</body></html>";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }
}
