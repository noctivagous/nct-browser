using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

internal partial class Program
{

    // ---- 369. Constructor-function shape (T3 duckduckgo follow-on):
    internal static async Task Section369()
    {
// ---- 369. Constructor-function shape (T3 duckduckgo follow-on):
// JSObjectMakeConstructor objects report typeof 'object' on this
// JavaScriptCore build (measured in section 83), so transpiled
// bundles die in their isNative / wrapNativeSuper helpers before
// any page code runs (duckduckgo's missing subtree). The affected
// globals are evaluated factory functions now (the Event/Blob
// shape): typeof 'function', the spec name and length, a
// new.target guard for bare calls, and the host-built instance
// re-homed onto new.target.prototype. These pins lock that shape
// for every migrated constructor, plus the throw-behavior of the
// required-argument and illegal-constructor edges.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var ctorFetcher = new ApiFetcher();
    using var ctorView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), ctorFetcher), ctorFetcher, pageCapabilities: networkGrant);
    await ctorView.NavigateAsync(new Uri("https://api.test/"));
    string CEv(string script) => ctorView.Evaluate(script) as string ?? "";
    bool CB(string script) => CEv(script) == "yes";

    Check(CB("typeof URL === 'function' && typeof URLSearchParams === 'function' ? 'yes' : 'no'"), "369: URL and URLSearchParams are functions");
    Check(CB("typeof Headers === 'function' && typeof Request === 'function' && typeof Response === 'function' ? 'yes' : 'no'"), "369: Headers, Request and Response are functions");
    Check(CB("typeof AbortController === 'function' && typeof AbortSignal === 'function' ? 'yes' : 'no'"), "369: AbortController and AbortSignal are functions");
    Check(CB("typeof MutationObserver === 'function' && typeof FontFace === 'function' && typeof Image === 'function' ? 'yes' : 'no'"), "369: MutationObserver, FontFace and Image are functions");
    Check(CB("typeof KeyframeEffect === 'function' && typeof GroupEffect === 'function' && typeof SequenceEffect === 'function' && typeof Animation === 'function' && typeof DocumentTimeline === 'function' ? 'yes' : 'no'"), "369: the animation constructors are functions");
    Check(CB("typeof Worker === 'function' && typeof Cache === 'function' && typeof CacheStorage === 'function' ? 'yes' : 'no'"), "369: Worker, Cache and CacheStorage are functions");
    Check(CB("Function.prototype.toString.call(URL).indexOf('function URL(') === 0 && Function.prototype.toString.call(Headers).indexOf('function Headers(') === 0 && Function.prototype.toString.call(MutationObserver).indexOf('function MutationObserver(') === 0 && Function.prototype.toString.call(Animation).indexOf('function Animation(') === 0 ? 'yes' : 'no'"), "369: Function.prototype.toString renders the constructors (the isNative/wrapNativeSuper boot shape)");
    Check(CB("Object.getPrototypeOf(URL) === Function.prototype && Object.getPrototypeOf(new URL('https://x.test/')) === URL.prototype ? 'yes' : 'no'"), "369: constructors chain to Function.prototype and instances to the interface prototype");
    Check(CB("URL.length === 1 && Request.length === 1 && Headers.length === 0 && Response.length === 0 && MutationObserver.length === 1 ? 'yes' : 'no'"), "369: constructor lengths match the IDL signatures");
    Check(CB("var u = new URL('https://example.com/a'); var h = new Headers({'x-a': '1'}); var r = new Request('https://example.com/', {method: 'POST'}); var rs = new Response('hi', {status: 201}); u instanceof URL && h instanceof Headers && r instanceof Request && rs instanceof Response && u.host === 'example.com' && h.get('x-a') === '1' && r.method === 'POST' && rs.status === 201 ? 'yes' : 'no'"), "369: constructed URL-family instances carry their state");
    Check(CB("var mo = new MutationObserver(function () {}); var ke = new KeyframeEffect(null, [{opacity: 0}], {duration: 100}); var an = new Animation(ke); var dt = new DocumentTimeline(); mo instanceof MutationObserver && ke instanceof KeyframeEffect && an instanceof Animation && dt instanceof DocumentTimeline ? 'yes' : 'no'"), "369: constructed observer and animation instances join their interfaces");
    Check(CB("var c = new AbortController(); c instanceof AbortController && c.signal instanceof AbortSignal && AbortSignal.abort() instanceof AbortSignal ? 'yes' : 'no'"), "369: AbortController constructs and AbortSignal.abort() answers an instance");
    Check(CB("var f = new FontFace('PinFace', 'url(pin.woff2)'); var im = new Image(); f instanceof FontFace && im instanceof Image ? 'yes' : 'no'"), "369: FontFace and Image construct in a page view");
    Check(CB("(function () { try { new Request(); return 'no-throw'; } catch (e) { return e.name; } })() === 'TypeError' ? 'yes' : 'no'"), "369: a missing Request input throws TypeError, never a native crash");
    Check(CB("(function () { try { new URL(); return 'no-throw'; } catch (e) { return e.name; } })() === 'TypeError' ? 'yes' : 'no'"), "369: a missing URL input throws TypeError");
    Check(CB("(function () { try { new MutationObserver(); return 'no-throw'; } catch (e) { return e.name; } })() === 'TypeError' ? 'yes' : 'no'"), "369: a missing MutationObserver callback throws TypeError");
    Check(CB("(function () { try { new Cache(); return 'no-throw'; } catch (e) { return e.name; } })() === 'TypeError' ? 'yes' : 'no'"), "369: the illegal Cache constructor throws TypeError");
    Check(CB("(function () { try { URL('https://example.com/'); return 'no-throw'; } catch (e) { return e.name; } })() === 'TypeError' ? 'yes' : 'no'"), "369: a bare constructor call throws on the new.target guard");
    Check(CB("function MyURL(u, b) { return Reflect.construct(URL, [u, b], new.target); } MyURL.prototype = Object.create(URL.prototype); var m = new MyURL('https://sub.example/'); (m instanceof MyURL) && (m instanceof URL) && m.host === 'sub.example' ? 'yes' : 'no'"), "369: subclassing through Reflect.construct re-homes the host instance");
    Console.WriteLine("Browser constructor-function checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - constructor-function checks not run");
    }
}
