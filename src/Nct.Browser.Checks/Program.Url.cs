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

    // ---- 35. URL / origin audit against the URL Standard. Each case
    internal static async Task Section035()
    {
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
    }

    // ---- 64. URL / URLSearchParams / Image (Slashdot follow-on):
    internal static async Task Section064()
    {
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
    }

    // ---- 99. URL Tier-2: WHATWG parse/serialize/components/setters.
    internal static async Task Section099()
    {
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
    // G1 URL remainder pins, transcribed from urltestdata cases
    // (round-4 oracle: 228 exposing entries, all green). Each
    // names the exposing input shape.
    Check((string?)U94("new URL('sc:///pa/pa').href") == "sc:///pa/pa", "g1: a non-special // URL keeps its slashes");
    Check((string?)U94("new URL('../i', 'sc:///pa/pa').href") == "sc:///i", "g1: relative resolution keeps a non-special base's slashes");
    Check((string?)U94("new URL('?q', 'sc:///pa/pa').href") == "sc:///pa/pa?q", "g1: a query inherits a non-special path");
    Check((string?)U94("new URL('#f', 'sc:///pa/pa').href") == "sc:///pa/pa#f", "g1: a fragment inherits a non-special base");
    Check((string?)U94("new URL('i', 'sc:/pa/pa').href") == "sc:/pa/i", "g1: merging into a slash-led opaque-stored base");
    Check(Probe94("new URL('i', 'sc:sd')") == "ERR:TypeError", "g1: a relative ref against an opaque base fails");
    Check((string?)U94("new URL('non-spec:/.//path').pathname") == "//path", "g1: a slash-led path shortens its dot");
    Check((string?)U94("new URL('foo://').href") == "foo://", "g1: a non-special empty path takes no slash");
    Check((string?)U94("new URL('file:').href") == "file:///", "g1: a bare file: parses to the empty host root");
    Check((string?)U94("new URL('file:///c:/foo/bar').href") == "file:///c:/foo/bar", "g1: a file drive path round-trips");
    Check((string?)U94("new URL('file://localhost/p').href") == "file:///p", "g1: a file localhost host empties");
    Check((string?)U94("new URL('file:C:/x', 'file://host/d/').href") == "file://host/C:/x", "g1: a file drive keeps its base host");
    Check((string?)U94("new URL('..', 'file:///C:/').href") == "file:///C:/", "g1: '..' never pops a file drive");
    Check((string?)U94("new URL('/', 'file:///C:/a/b').href") == "file:///C:/", "g1: a root replacement keeps the base drive");
    Check((string?)U94("new URL('file://C|/').href") == "file:///C:/", "g1: a pipe drive normalizes to a colon");
    Check((string?)U94("new URL('', 'file:///t?x#f').href") == "file:///t?x", "g1: an empty input inherits minus the fragment");
    Check((string?)U94("new URL('http://::@c@d:2/').href") == "http://:%3A%40c@d:2/", "g1: userinfo splits at the first raw colon");
    Check((string?)U94("new URL('http://&a:foo(b]c@d:2/').username + '|' + new URL('http://&a:foo(b]c@d:2/').password") == "&a|foo(b%5Dc", "g1: the separator colon is never encoded into the parts");
    Check((string?)U94("new URL('https://0x.0x.0').hostname") == "0.0.0.0", "g1: a bare 0x part means zero in IPv4");
    Check((string?)U94("new URL('http://../').host") == "..", "g1: a dot host is kept raw");
    Check((string?)U94("new URL('ftp://%e2%98%83/').hostname") == "xn--n3h", "g1: a percent-encoded host decodes before IDN");
    Check((string?)U94("new URL('http:a:b@www.example.com').href") == "http://a:b@www.example.com/", "g1: userinfo keeps its separator");
    Check((string?)U94("var u = new URL('#\\\\', 'http://example.org/foo/bar'); u.hash") == "#\\", "g1: a raw backslash survives in the fragment");
    Check((string?)U94("new URL(\"http://example.org/test?'\").search") == "?%27", "g1: a special query encodes the quote");
    Check((string?)U94("new URL('http://example.com/foo%').pathname") == "/foo%", "g1: a bare percent stays raw in the path");
    Check((string?)U94("new URL('http://example.com/%2e./x').pathname") == "/x", "g1: an escaped dot-dot still pops");
    Check((string?)U94("new URL('http://example.com/%2e.bar').pathname") == "/%2e.bar", "g1: an escaped non-dot stays raw");
    Check((string?)U94("new URL('http:', 'http://h/p').href") == "http://h/p", "g1: a bare scheme resolves to its same-scheme base");
    Check((string?)U94("new URL('git://host?q#h').href") == "git://host?q#h", "g1: a non-special empty path takes no slash even with a query");
    Check((string?)U94("new URL('#x', 'mailto:x@x.com').href") == "mailto:x@x.com#x", "g1: a fragment inherits an opaque base");
    Check(Probe94("new URL('data://[:1]')") == "ERR:TypeError", "g1: an unparseable non-special authority still fails");
    Check((string?)U94("new URL('data:text/plain,hi').pathname") == "text/plain,hi", "99: an opaque path is preserved");
    Check((string?)U94("new URL('data:text/plain,hi').origin") == "null", "99: a data URL has an opaque origin");
    Check((string?)U94("new URL('file:///p').protocol") == "file:", "99: a file URL keeps its scheme");
    Check((string?)U94("new URL('file:///p').origin") == "null", "99: a file URL has an opaque origin");
    Check((double?)U94("URL.length") == 1, "99: the URL constructor takes one required argument");
    Console.WriteLine("Browser URL Tier-2 checks passed");
}
else Console.WriteLine("99: skipped (no Lexbor/JSC)");
    }
}
