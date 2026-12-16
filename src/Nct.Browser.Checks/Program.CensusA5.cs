using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 341. lookupPrefix creation arm + parsed-declaration
    // invisibility + no-base href shape (A5) ----
    // T3 left three items: lookupPrefix had no creation-record arm
    // (reverse xmlns walk only); parsed documents' prefixed names
    // and declarations relied on that walk; and the no-base
    // relative href shape needed its spec clause. All pin
    // expectations below were measured against Chrome 158
    // (headless --dump-dom ground-truth pages); the spec clauses
    // are DOM locate-a-namespace(-prefix) and HTML
    // HTMLHyperlinkElementUtils.
    internal static async Task Section341()
    {
        var fetch = new A341Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a5.test/"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        Check(view.Evaluate("(function(){ var e = document.createElementNS('urn:x', 'p:foo'); return e.lookupPrefix('urn:x') === 'p' ? 'yes' : 'no'; })()") as string == "yes",
            "341: a detached script element resolves its own recorded prefix (the creation-record arm)");
        Check(view.Evaluate("(function(){ var r = document.createElementNS('urn:x', 'q:root'); r.setAttribute('xmlns:p', 'urn:y'); var c = document.createElementNS('urn:x', 'q:child'); r.appendChild(c); return (c.lookupNamespaceURI('p') === null && c.lookupPrefix('urn:y') === null && r.lookupNamespaceURI('p') === null && r.lookupPrefix('urn:y') === null) ? 'yes' : 'no'; })()") as string == "yes",
            "341: script-set prefixed declarations answer neither lookup (no attribute namespace in HTML)");
        Check(view.Evaluate("(function(){ var n = document.createElementNS('urn:x', 'foo'); var e = document.createElementNS('urn:x', 'p:foo'); return (n.lookupPrefix('urn:x') === null && e.lookupPrefix(null) === null) ? 'yes' : 'no'; })()") as string == "yes",
            "341: unprefixed elements and null namespaces answer null");
        Check(view.Evaluate("(function(){ var e = document.createElementNS('urn:x', 'p:foo'); return e.lookupNamespaceURI('p') === 'urn:x' ? 'yes' : 'no'; })()") as string == "yes",
            "341: a detached script element resolves its own namespace from its recorded prefix");
        Check(view.Evaluate("document.getElementById('pa341').tagName") as string == "P:FOO",
            "341: parsed prefixed tag names keep the colon (prefix itself stays null)");
        Check(view.Evaluate("(function(){ var pa = document.getElementById('pa341'); return (pa.lookupPrefix('http://www.w3.org/1999/xhtml') === null && pa.lookupNamespaceURI('p') === null) ? 'yes' : 'no'; })()") as string == "yes",
            "341: parsed prefixed elements answer null (HTML prefix is null, no usable declaration)");
        Check(view.Evaluate("(function(){ var pd = document.getElementById('pd341'); var pb = document.getElementById('pb341'); return (pd.lookupNamespaceURI('p') === null && pb.lookupPrefix('urn:x') === null) ? 'yes' : 'no'; })()") as string == "yes",
            "341: parsed xmlns:p declarations are invisible to both lookups");
        Check(view.Evaluate("(function(){ var d = document.implementation.createHTMLDocument('t'); var a = d.createElement('a'); a.setAttribute('href', 'rel/path'); d.body.appendChild(a); return (a.href === 'rel/path' && a.origin === '' && a.protocol === ':' && a.host === '' && a.pathname === '') ? 'yes' : 'no'; })()") as string == "yes",
            "341: a no-base relative href passes through with the empty failure shape");
        Check(view.Evaluate("(function(){ var d = document.implementation.createHTMLDocument('t'); var a = d.createElement('a'); a.setAttribute('href', 'rel/path'); d.body.appendChild(a); a.protocol = 'https:'; return a.href === 'rel/path' ? 'yes' : 'no'; })()") as string == "yes",
            "341: part setters no-op when the href cannot resolve");
        Console.WriteLine("A5 namespace and no-base href checks passed");
    }

    sealed class A341Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>t</title></head><body>"
            + "<p:foo id=\"pa341\">x</p:foo>"
            + "<div xmlns:p=\"urn:x\" id=\"pd341\"><p:bar id=\"pb341\">y</p:bar></div>"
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
