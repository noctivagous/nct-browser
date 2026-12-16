using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 336. Event-handler content attributes (A1) ----
    // onclick="..." compiles into a callable with the spec scope chain
    // (element, form owner, document) and `event` binding, matching the
    // IDL-assigned behaviour T6 shipped. Origins (shapes transcribed,
    // never vendored): html/webappapis/scripting/events/
    // compile-event-handler-lexical-scopes.html (scopes + event arg),
    // compile-event-handler-settings-objects.html (error path),
    // event-handler-processing-algorithm-non-booleans.html (IDL
    // override), dom/events/Body-FrameSet-Event-Handlers.html
    // (attribute reflection headline).
    internal static async Task Section336()
    {
        var fetch = new A1Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a1.test/"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        Check(view.Evaluate("(function(){ var d = document.getElementById('t'); return typeof d.onclick; })()") as string == "function", "336: parsed inline onclick compiles to a function getter");
        Check(view.Evaluate("(function(){ window.__a1 = null; var d = document.getElementById('t'); d.click(); return window.__a1; })()") as string == "DIV/DIV/click/object", "336: inline handler fires on click with element scope, this and event");
        Check(view.Evaluate("(function(){ window.__a1 = null; var d = document.getElementById('u'); d.click(); return String(window.__a1).indexOf('a1.test') >= 0 ? 'yes' : 'no:' + window.__a1; })()") as string == "yes", "336: document scope resolves through the chain");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', \"window.__a1set='s';\"); var g = typeof d.onclick; window.__a1set = null; d.click(); return g + '/' + window.__a1set; })()") as string == "function/s", "336: setAttribute compiles and fires");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', \"window.__a1r='r';\"); d.removeAttribute('onclick'); var g = String(d.onclick); window.__a1r = null; d.click(); return g + '/' + String(window.__a1r); })()") as string == "null/null", "336: removeAttribute deactivates the handler");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', '{{{'); var g = String(d.onclick); window.__a1e = null; d.click(); return g + '/' + String(window.__a1e); })()") as string == "null/null", "336: syntax-error body leaves getter null and never fires");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', ''); var g = String(d.onclick); window.__a1z = null; d.click(); return g + '/' + String(window.__a1z); })()") as string == "null/null", "336: empty body deactivates the handler");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', \"window.__a1n='a';\"); d.onclick = null; var g = String(d.onclick); window.__a1n = null; d.click(); var f1 = String(window.__a1n); d.setAttribute('onclick', \"window.__a1n='a';\"); d.click(); return g + '/' + f1 + '/' + String(window.__a1n); })()") as string == "null/null/a", "336: IDL null suppresses despite the attribute; re-set re-arms");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('onclick', \"window.__a1o='o';\"); d.onclick = function(){ window.__a1o='idl'; }; window.__a1o = null; d.click(); return String(window.__a1o); })()") as string == "idl", "336: IDL function overrides the compiled attribute body");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('data-code', 'window.__a1d=1;'); var g = String(d.onclick); window.__a1d = null; d.click(); return g + '/' + String(window.__a1d); })()") as string == "null/null", "336: non-handler attributes stay inert");
        Check(view.Evaluate("(function(){ window.__a1b = null; var c = document.getElementById('c'); c.click(); return window.__a1b; })()") as string == "p/DIV", "336: ancestor content handler fires on bubble with ancestor this");
        Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); d.setAttribute('OnClick', \"window.__a1c='c';\"); window.__a1c = null; d.click(); return String(window.__a1c); })()") as string == "c", "336: attribute name matches ASCII case-insensitively");
        Console.WriteLine("Browser content-attribute handler checks passed");
    }

    sealed class A1Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>t</title></head><body>"
            + "<div id=\"t\" onclick=\"window.__a1=this.tagName+'/'+tagName+'/'+event.type+'/'+typeof event;\">x</div>"
            + "<div id=\"u\" onclick=\"window.__a1=URL;\">u</div>"
            + "<div id=\"p\" onclick=\"window.__a1b=this.id+'/'+this.tagName;\"><span id=\"c\">x</span></div>"
            + "</body></html>";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }
}
