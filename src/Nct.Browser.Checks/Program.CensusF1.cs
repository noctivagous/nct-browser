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
    // ---- 362. URL parse-failure surface + anchor base resolution (F1) ----
    // Transcribed from url/failure.html (parse-failure consistency:
    // invalid input must fail and the href setter must be atomic),
    // url/a-element(.xhtml) (anchor href resolution against the
    // base element) and url/a-element-origin(.xhtml). Each pin
    // names the WPT subtest shape it pins.
    internal static async Task Section362()
    {
// ---- 362. URL parse-failure surface + anchor base resolution (F1)
    var fetch = new RecordingFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes("<html><head></head><body></body></html>"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("(function(){ try { new URL('about:blank', 'file://example:1/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: an invalid base makes the constructor throw even for absolute input (failure.html base-argument class)");
    Check(view.Evaluate("(function(){ try { new URL('about:blank', 'sc://a b/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: forbidden host code in the base fails the constructor");
    Check(view.Evaluate("(function(){ return new URL('page', 'http://example.org/d/').href === 'http://example.org/d/page' ? 'yes' : 'no'; })()") as string == "yes", "362: a valid base still resolves relative input");
    Check(view.Evaluate("(function(){ var u = new URL('http://user:pass@example.com:8080/path?query#fragment'); try { u.href = 'file://example:1/'; } catch (e) { } u.hash = 'changed'; return u.href === 'http://user:pass@example.com:8080/path?query#changed' ? 'yes' : 'no'; })()") as string == "yes", "362: a failed href set leaves the URL untouched and a bare query keeps no '=' (failure.html href class)");
    Check(view.Evaluate("(function(){ var u = new URL('http://example.com/?q=1'); try { u.href = 'sc://a b/'; return 'no'; } catch (e) { return (e.name === 'TypeError' && u.href === 'http://example.com/?q=1') ? 'yes' : 'no'; } })()") as string == "yes", "362: the href setter throws TypeError and is atomic on forbidden hosts");
    Check(view.Evaluate("(function(){ try { new URL('data://:443'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: an empty host with a port fails (data://:443)");
    Check(view.Evaluate("(function(){ try { new URL('http://foo.0x'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: a bare-0x numeric tail fails the IPv4 check (http://foo.0x)");
    Check(view.Evaluate("(function(){ try { new URL('https://0x100000000/test'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: an overflowing hex tail fails (https://0x100000000/test)");
    Check(view.Evaluate("(function(){ try { new URL('http://[::%31]/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: a zone marker fails bracketed IPv6 (no zone IDs per the URL Standard)");
    Check(view.Evaluate("(function(){ try { new URL('http:'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: a bare special scheme never parses (a-element <http:> class)");
    Check(view.Evaluate("(function(){ try { new URL('http://example.com／foo/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: a fullwidth solidus fails the domain (IDNA-mapped form is not a clean domain)");
    Check(view.Evaluate("(function(){ try { new URL('http://www.lookout.net：80/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: a fullwidth colon never splits a port (the whole authority fails IDNA)");
    Check(view.Evaluate("(function(){ try { new URL('file://example:1/'); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()") as string == "yes", "362: file: URLs carry no port");
    Check(view.Evaluate("(function(){ return new URL('file://localhost/').href === 'file:///' ? 'yes' : 'no'; })()") as string == "yes", "362: file://localhost/ empties the host");
    Check(view.Evaluate("(function(){ return new URL('file:///C:/').href === 'file:///C:/' ? 'yes' : 'no'; })()") as string == "yes", "362: an empty file host serializes with three slashes");
    Check(view.Evaluate("(function(){ return new URL('ftp:/example.com/').href === 'ftp://example.com/' ? 'yes' : 'no'; })()") as string == "yes", "362: a single slash without a same-scheme base is an authority");
    Check(view.Evaluate("(function(){ return new URL('http:/example.com/', 'http://example.org/foo/bar').href === 'http://example.org/example.com/' ? 'yes' : 'no'; })()") as string == "yes", "362: a single slash under a same-scheme base resolves relatively");
    Check(view.Evaluate("(function(){ return new URL('non-special:opaque  #hi').href === 'non-special:opaque %20#hi' ? 'yes' : 'no'; })()") as string == "yes", "362: an opaque-path space before '#' encodes, earlier spaces stay raw");
    Check(view.Evaluate("(function(){ return new URL('non-special:opaque  x#hi').href === 'non-special:opaque  x#hi' ? 'yes' : 'no'; })()") as string == "yes", "362: opaque-path spaces stay raw away from the terminator");
    Check(view.Evaluate("(function(){ var u = new URL('http://[::127.0.0.1]/'); return (u.host === '[::7f00:1]' && u.href === 'http://[::7f00:1]/') ? 'yes' : 'no'; })()") as string == "yes", "362: IPv6 serializes compressed lowercase, never the dotted tail");
    Check(view.Evaluate("(function(){ var u = new URL('http://example.com/x'); u.search = '?'; return u.href === 'http://example.com/x?' ? 'yes' : 'no'; })()") as string == "yes", "362: a bare '?' search setter leaves the query present-but-empty");
    Check(view.Evaluate("(function(){ var u = new URL('http://example.com/?query'); u.searchParams.append('a', 'b'); return u.href === 'http://example.com/?query=&a=b' ? 'yes' : 'no'; })()") as string == "yes", "362: searchParams mutations write the raw query back");
    Check(view.Evaluate("(function(){ try { new XMLHttpRequest().open('GET', 'sc://a b/'); return 'no'; } catch (e) { return (e.name === 'SyntaxError' && e.code === 12) ? 'yes' : 'no'; } })()") as string == "yes", "362: XHR open throws a coded SyntaxError on invalid URLs (failure.html XHR class)");
    Check(view.Evaluate("(function(){ var b = document.createElement('base'); b.href = 'http://example.org/foo/bar'; (document.head || document.documentElement).appendChild(b); var a = document.createElement('a'); a.setAttribute('href', 'foo.com'); return a.href === 'http://example.org/foo/foo.com' ? 'yes' : 'no'; })()") as string == "yes", "362: anchors resolve against the base element, not the document URL (a-element class)");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'sc://a b/'); return (a.protocol === ':' && a.href === 'sc://a b/') ? 'yes' : 'no'; })()") as string == "yes", "362: an unresolvable anchor href keeps the failure shape and passes the input through");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://www.example.com/test.txt'); return a.origin === 'http://www.example.com' ? 'yes' : 'no'; })()") as string == "yes", "362: absolute anchor hrefs carry their own origin (a-element-origin class)");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'ftp:/example.com/'); return a.href === 'ftp://example.com/' ? 'yes' : 'no'; })()") as string == "yes", "362: a cross-scheme single slash on an anchor is an authority");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', '/test.txt'); (document.querySelector('base') || document.createElement('base')).href = 'http://www.example.com/dir/page'; return a.href === 'http://www.example.com/test.txt' ? 'yes' : 'no'; })()") as string == "yes", "362: the base element is re-read per resolution");
    Check(view.Evaluate("(function(){ var ok = (URL.canParse('sc://a b/') === false) && (URL.canParse('http://example.com/') === true); var p = URL.parse('sc://a b/'); return (ok && p === null) ? 'yes' : 'no'; })()") as string == "yes", "362: canParse/parse share the failure surface");
    Console.WriteLine("Browser F1 URL failure-surface checks passed");
    }
}
