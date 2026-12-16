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
    // ---- 331. Anchor/area hyperlink decomposition (T3) ----
    // WHATWG HTML 4.8: HTMLHyperlinkElementUtils. Transcribed from
    // url/a-element.html and url/a-element-origin.html: the census
    // cluster was origin/protocol undefined plus href mismatch on
    // anchors (the surface was entirely absent).
    internal static async Task Section331()
    {
// ---- 331. Anchor/area hyperlink decomposition (T3)
// WHATWG HTML 4.8: HTMLHyperlinkElementUtils.
    var fetch = new RecordingFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); var r = document.createElement('area'); return (typeof a.href === 'string' && typeof a.origin === 'string' && typeof a.protocol === 'string' && typeof a.hostname === 'string' && typeof a.host === 'string' && typeof r.origin === 'string' && typeof r.protocol === 'string') ? 'yes' : 'no'; })()") as string == "yes", "331: the hyperlink surface is installed on anchors and areas");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://example.com:8080/p?q=1#h'); return (a.protocol === 'http:' && a.host === 'example.com:8080' && a.hostname === 'example.com' && a.port === '8080' && a.pathname === '/p' && a.search === '?q=1' && a.hash === '#h' && a.origin === 'http://example.com:8080') ? 'yes' : 'no'; })()") as string == "yes", "331: absolute decomposition reads every component");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://user:pass@example.com/x'); return (a.username === 'user' && a.password === 'pass' && a.origin === 'http://example.com') ? 'yes' : 'no'; })()") as string == "yes", "331: userinfo decomposes and the origin drops it");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://example.com:80/x'); return (a.host === 'example.com' && a.port === '' && a.href === 'http://example.com/x') ? 'yes' : 'no'; })()") as string == "yes", "331: the default port elides from host, port and href");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'https://example.com/'); return (a.origin === 'https://example.com' && a.protocol === 'https:' && a.port === '') ? 'yes' : 'no'; })()") as string == "yes", "331: https origin carries no port");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'mailto:someone@example.com'); return (a.origin === 'null' && a.protocol === 'mailto:' && a.href === 'mailto:someone@example.com') ? 'yes' : 'no'; })()") as string == "yes", "331: non-special schemes read an opaque origin");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); return (a.href === '' && a.origin === '' && a.protocol === ':' && a.host === '' && a.pathname === '') ? 'yes' : 'no'; })()") as string == "yes", "331: a missing href reads the absent shape (A5 correction: origin is \"\" on failure, measured on Chrome 158 -- the T3 \"null\" holds only for a parsed opaque origin)");

    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'page2.html'); return (a.href === 'page2.html' && a.protocol === ':') ? 'yes' : 'no'; })()") as string == "yes", "331: an unresolvable relative href passes through");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://example.com/x'); a.protocol = 'https:'; return a.href === 'https://example.com/x' ? 'yes' : 'no'; })()") as string == "yes", "331: the protocol setter rewrites the scheme");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://example.com/x'); a.hostname = 'example.org'; a.port = '8443'; return (a.host === 'example.org:8443' && a.href === 'http://example.org:8443/x') ? 'yes' : 'no'; })()") as string == "yes", "331: hostname and port setters rewrite the authority");
    Check(view.Evaluate("(function(){ var a = document.createElement('a'); a.setAttribute('href', 'http://example.com/'); a.pathname = 'p'; a.search = 'q=1'; a.hash = 'h'; return a.href === 'http://example.com/p?q=1#h' ? 'yes' : 'no'; })()") as string == "yes", "331: pathname, search and hash setters rewrite the URL");
    Check(view.Evaluate("(function(){ var r = document.createElement('area'); r.setAttribute('href', 'http://example.com:8080/p'); return (r.origin === 'http://example.com:8080' && r.protocol === 'http:' && r.hostname === 'example.com') ? 'yes' : 'no'; })()") as string == "yes", "331: areas decompose like anchors");
    Console.WriteLine("Browser hyperlink checks passed");
    }
}
