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

    // ---- 59. localStorage (Slashdot task; design in
    internal static async Task Section059()
    {
// ---- 59. localStorage (Slashdot task; design in
// docs/page-network-access.md): origin-scoped areas, the Storage
// surface (methods, length, key order, named properties), string
// coercion, persistence across navigations, views and — through a
// file-backed store — browser restarts; isolation between origins
// and between http/https; the quota error; and the opaque-origin
// error. Slashdot's script 32 threw ReferenceError for the missing
// global before this slice.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var storageFetch = new StorageFetcher();
    using var s59View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59View.NavigateAsync(new Uri("https://storage.test/"));
    object? Ev(string script) => s59View.Evaluate(script);
    Check((string?)Ev("localStorage.setItem('a', '1'); localStorage.getItem('a')") == "1", "storage: set/get roundtrip");
    Check((double?)Ev("localStorage.length") == 1, "storage: length counts the area's keys");
    Check((string?)Ev("localStorage.setItem('n', 42); localStorage.getItem('n')") == "42", "storage: values are coerced to strings");
    Check((string?)Ev("localStorage.key(0) + '|' + localStorage.key(1)") == "a|n", "storage: key(n) reports insertion order");
    Check((bool?)Ev("localStorage.key(9) === null && localStorage.getItem('absent') === null") == true, "storage: absent keys and indexes read as null");
    Check((string?)Ev("localStorage.named = 'via-prop'; localStorage.getItem('named') + '|' + localStorage.named") == "via-prop|via-prop", "storage: named properties are the keys, both ways");
    Check((string?)Ev("Object.keys(localStorage).join(',')") == "a,n,named", "storage: enumeration reports the keys in order");
    Check((bool?)Ev("localStorage.getItem === localStorage.getItem") == true, "storage: method identity is stable");
    Check((string?)Ev("localStorage.removeItem('a'); localStorage.length + '|' + (localStorage.getItem('a') === null)") == "2|true", "storage: removeItem shrinks the area");
    await s59View.NavigateAsync(new Uri("https://storage.test/other"));
    Check((string?)Ev("localStorage.getItem('n')") == "42", "storage: the area survives navigation within the origin");
    using var s59Second = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Second.NavigateAsync(new Uri("https://storage.test/elsewhere"));
    Check((string?)s59Second.Evaluate("localStorage.getItem('named')") == "via-prop", "storage: a second view of the session shares the origin's area");
    using var s59Other = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Other.NavigateAsync(new Uri("https://other.test/"));
    Check((bool?)s59Other.Evaluate("localStorage.getItem('n') === null && localStorage.length === 0") == true, "storage: another origin's area is empty (isolation)");
    await s59Other.NavigateAsync(new Uri("http://storage.test/"));
    Check((bool?)s59Other.Evaluate("localStorage.getItem('n') === null") == true, "storage: http and https areas of one host are distinct");
    Check((double?)Ev("localStorage.setItem('long', 'y'.repeat(100000)); localStorage.getItem('long').length") == 100000, "storage: a 100k value round-trips at full length (the JS-to-managed string path does not truncate)");
    Check((string?)Ev("localStorage.removeItem('long'); var fill = 'x'.repeat(1000000); for (var i = 0; i < 5; i++) localStorage.setItem('fill' + i, fill); 'filled'") == "filled", "storage: five 1M values fit under the quota");
    Check((string?)Ev("try { localStorage.setItem('one-more', 'x'.repeat(300000)); 'no-throw' } catch (e) { e.name }") == "QuotaExceededError", "storage: a setItem past the quota throws QuotaExceededError");
    Check((bool?)Ev("localStorage.getItem('one-more') === null") == true, "storage: the failed setItem stored nothing");
    Check((string?)Ev("try { localStorage.setItem('fill0', 'y'.repeat(2000000)); 'no-throw' } catch (e) { e.name }") == "QuotaExceededError", "storage: an over-quota overwrite also throws QuotaExceededError");
    Check((string?)Ev("localStorage.getItem('fill0').length + '|' + localStorage.getItem('fill0')[0] + '|' + localStorage.length + '|' + Object.keys(localStorage).join(',')") == "1000000|x|7|n,named,fill0,fill1,fill2,fill3,fill4", "storage: a rejected write leaves the previous value, the reported length and the key order unchanged");
    Check((string?)Ev("localStorage.clear(); localStorage.length + '|' + (localStorage.getItem('n') === null)") == "0|true", "storage: clear empties the area");
    // Persistence across a restart: a fresh store instance over the
    // same file sees what a previous instance wrote.
    var storageDir = Path.Combine(Path.GetTempPath(), "nct-checks-storage-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(storageDir);
    var storagePath = Path.Combine(storageDir, "storage.json");
    var fileFetch1 = new StorageFetcher { Storage = new WebStorage(storagePath) };
    using (var fileView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fileFetch1), fileFetch1, networkGrant))
    {
        await fileView.NavigateAsync(new Uri("https://persist.test/"));
        fileView.Evaluate("localStorage.setItem('kept', 'across-restarts')");
    }
    var fileFetch2 = new StorageFetcher { Storage = new WebStorage(storagePath) };
    using var fileView2 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fileFetch2), fileFetch2, networkGrant);
    await fileView2.NavigateAsync(new Uri("https://persist.test/"));
    Check((string?)fileView2.Evaluate("localStorage.getItem('kept')") == "across-restarts", "storage: a file-backed store survives a new store instance (restart)");
    Directory.Delete(storageDir, recursive: true);
    // An opaque origin has no area: operations throw SecurityError.
    using var s59Opaque = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), storageFetch), storageFetch, networkGrant);
    await s59Opaque.NavigateAsync(new Uri("about:blank"));
    Check((string?)s59Opaque.Evaluate("try { localStorage.getItem('x'); 'no-throw' } catch (e) { e.name }") == "SecurityError", "storage: an opaque origin's operations throw SecurityError");
    Console.WriteLine("Browser storage checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - storage checks not run");
    }

    // ---- 67. Cookie SameSite on the checked transport (P1). The
    internal static async Task Section067()
    {
// ---- 67. Cookie SameSite on the checked transport (P1). The
// checked handlers now run with handler cookies OFF; the fetch
// loops compose the Cookie header and store Set-Cookie manually
// through CookieJar, which enforces SameSite against the
// initiator's schemeful site: Strict never crosses sites, Lax
// (and the Lax default for attribute-less cookies) crosses only
// on top-level safe-method requests, None requires Secure and is
// storage-rejected without it. Jar level first (including the
// read-back that the container preserves the parsed SameSite
// value the filter relies on), then the real transport between
// two loopback sites (127.0.0.1 vs localhost: different sites).
{
    var jar = new CookieJar();
    var shop = new Uri("https://shop.example.com/");
    jar.SetCheckedCookies(shop, "strict=1; SameSite=Strict; Domain=example.com");
    jar.SetCheckedCookies(shop, "lax=1; SameSite=Lax; Domain=example.com");
    jar.SetCheckedCookies(shop, "plain=1; Domain=example.com");
    jar.SetCheckedCookies(shop, "noneok=1; SameSite=None; Secure; Domain=example.com");
    jar.SetCheckedCookies(shop, "nonebad=1; SameSite=None; Domain=example.com");
    var stored = jar.Container.GetCookies(shop).Cast<Cookie>().ToList();
    Check(stored.Any(c => c.Name == "strict" && jar.SameSiteOf(c) == CookieSameSite.Strict),
        "samesite: the jar records the SameSite=Strict mode at storage");
    Check(stored.Any(c => c.Name == "lax" && jar.SameSiteOf(c) == CookieSameSite.Lax),
        "samesite: the jar records the SameSite=Lax mode at storage");
    Check(!stored.Any(c => c.Name == "nonebad"),
        "samesite: SameSite=None without Secure is rejected at storage");

    // SameSite bites on requests TO the cookie's own domain from a
    // cross-site initiator (the domain match is the container's;
    // the site match is the filter's).
    var crossTarget = new Uri("https://shop.example.com/track");
    var crossInitiator = new Uri("https://news.other.com/article");
    var sub = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.Subresource, "GET");
    Check(sub.Contains("noneok=1") && !sub.Contains("strict=1") && !sub.Contains("lax=1") && !sub.Contains("plain=1"),
        "samesite: a cross-site subresource request carries only the None+Secure cookie");
    var topGet = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.TopLevel, "GET");
    Check(topGet.Contains("lax=1") && topGet.Contains("plain=1") && topGet.Contains("noneok=1") && !topGet.Contains("strict=1"),
        "samesite: a cross-site top-level GET carries Lax, Lax-default and None cookies, not Strict");
    var topPost = jar.GetCheckedCookieHeader(crossTarget, crossInitiator, CookieJar.RequestKind.TopLevel, "POST");
    Check(topPost.Contains("noneok=1") && !topPost.Contains("lax=1") && !topPost.Contains("plain=1"),
        "samesite: a cross-site top-level POST carries no Lax cookies");
    var sameSite = jar.GetCheckedCookieHeader(new Uri("https://cdn.example.com/x"), new Uri("https://blog.example.com/"), CookieJar.RequestKind.Subresource, "GET");
    Check(sameSite.Contains("strict=1") && sameSite.Contains("lax=1") && sameSite.Contains("plain=1") && sameSite.Contains("noneok=1"),
        "samesite: a same-site (cross-origin) subresource request carries every cookie");
    Check(CookieJar.SiteOf(new Uri("https://a.b.example.com/")) == "https://example.com"
        && CookieJar.SiteOf(new Uri("http://a.b.example.com/")) != CookieJar.SiteOf(new Uri("https://a.b.example.com/"))
        && CookieJar.SiteOf(new Uri("http://127.0.0.1:9000/")) == "http://127.0.0.1",
        "samesite: sites are schemeful, collapse subdomains, and treat an IP literal as its own site");

    using var cookieServer = new MiniHttpServer(path => path switch
    {
        "/set-strict" => (200, "Content-Type: text/plain\r\nSet-Cookie: tstrict=1; SameSite=Strict", "ok"),
        "/set-lax" => (200, "Content-Type: text/plain\r\nSet-Cookie: tlax=1; SameSite=Lax", "ok"),
        _ => (200, "Content-Type: text/plain", "ok"),
    });
    // The cookies live on the localhost domain; the requests go to
    // that same domain (so the container matches them) from an
    // initiator on 127.0.0.1 — a different SITE, so SameSite is
    // what decides, not domain matching.
    var cookieFetcher = new PageFetcher();
    var loopPage = new Uri($"http://127.0.0.1:{cookieServer.Port}/page");
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/set-strict"), _ => { });
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/set-lax"), _ => { });
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/echo"), _ => { },
        cookieInitiator: loopPage, cookieKind: CookieJar.RequestKind.Subresource);
    var echoSub = cookieServer.Requests[^1].Cookie ?? "";
    Check(!echoSub.Contains("tstrict=1") && !echoSub.Contains("tlax=1"),
        "samesite: the real transport sends neither Strict nor Lax cookies on a cross-site subresource request");
    await cookieFetcher.FetchCheckedAsync(new Uri($"http://localhost:{cookieServer.Port}/echo2"), _ => { },
        cookieInitiator: loopPage, cookieKind: CookieJar.RequestKind.TopLevel);
    var echoTop = cookieServer.Requests[^1].Cookie ?? "";
    Check(echoTop.Contains("tlax=1") && !echoTop.Contains("tstrict=1"),
        "samesite: the real transport sends the Lax cookie (not Strict) on a cross-site top-level GET");
    Console.WriteLine("Browser SameSite cookie checks passed");
}
    }

    // ---- 76. sessionStorage and storage events (P6): the session
    internal static async Task Section076()
    {
// ---- 76. sessionStorage and storage events (P6): the session
// store is per-view (per tab) and in-memory; the local store is
// the fetcher's, shared across views. A mutation in one document
// raises a storage event in the OTHER documents sharing the
// store and origin — never in the document that made it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var sharedStore = new StorageFetcher();
    using var storeA = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sharedStore), pageCapabilities: networkGrant);
    using var storeB = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sharedStore), pageCapabilities: networkGrant);
    await storeA.NavigateAsync(new Uri("https://store.test/"));
    await storeB.NavigateAsync(new Uri("https://store.test/"));
    await storeA.RunScriptsAsync();
    await storeB.RunScriptsAsync();
    const string listen = "window.__ev = []; window.addEventListener('storage', e => __ev.push([e.key, e.oldValue, e.newValue, e.url, e.storageArea === localStorage, e.storageArea === sessionStorage]));";
    storeA.Evaluate(listen);
    storeB.Evaluate(listen);
    storeA.Evaluate("localStorage.setItem('k', 'v1')");
    Check((double?)storeB.Evaluate("__ev.length") == 1, "storage-events: the other document receives the set event");
    Check((bool?)storeB.Evaluate("__ev[0][0] === 'k' && __ev[0][1] === null && __ev[0][2] === 'v1' && __ev[0][3] === 'https://store.test/' && __ev[0][4] === true && __ev[0][5] === false") == true,
        "storage-events: the event carries key, old/new values, the mutating document's URL and the local storageArea");
    Check((double?)storeA.Evaluate("__ev.length") == 0, "storage-events: the mutating document never receives its own event");
    storeA.Evaluate("localStorage.setItem('k', 'v2')");
    Check((bool?)storeB.Evaluate("__ev.length === 2 && __ev[1][1] === 'v1' && __ev[1][2] === 'v2'") == true,
        "storage-events: an overwrite reports the previous value as oldValue");
    storeA.Evaluate("localStorage.removeItem('k')");
    Check((bool?)storeB.Evaluate("__ev.length === 3 && __ev[2][0] === 'k' && __ev[2][2] === null") == true,
        "storage-events: a removal reports a null newValue");
    storeA.Evaluate("localStorage.setItem('z', '1'); localStorage.clear()");
    Check((bool?)storeB.Evaluate("__ev.length === 5 && __ev[4][0] === null && __ev[4][1] === null && __ev[4][2] === null") == true,
        "storage-events: a clear reports a null key and null values");
    storeA.Evaluate("sessionStorage.setItem('s', 'x')");
    Check((string?)storeA.Evaluate("sessionStorage.getItem('s')") == "x" && storeB.Evaluate("sessionStorage.getItem('s')") is null,
        "session-storage: the session store is per-view — the other view (tab) sees nothing");
    Check((bool?)storeB.Evaluate("__ev.length === 5") == true,
        "session-storage: a session mutation in another tab raises no event here (the stores are not shared)");
    await storeA.NavigateAsync(new Uri("https://store.test/again"));
    await storeA.RunScriptsAsync();
    Check((string?)storeA.Evaluate("sessionStorage.getItem('s')") == "x",
        "session-storage: the session store survives a same-tab navigation (new context, same view)");
    Console.WriteLine("Browser session-storage checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - session-storage checks not run");
    }

    // 272: the Web Storage interface surface (localStorage tranche,
    internal static async Task Section272()
    {
// 272: the Web Storage interface surface (localStorage tranche,
// register WPA-23). Section 59 pinned the area behaviour and
// section 76 the events as delivered; the census behind this
// section measured the interface shape against Chrome 158 and
// found it absent: no window.Storage / window.StorageEvent
// constructors, instances reading [object NctStorage], no brand
// checks (an extracted method silently served the local store),
// arity and Symbol conversion left to the string path (a missing
// removeItem argument was a silent no-op; a Symbol key was
// stringified and stored), key() truncating through a raw int
// cast instead of the WebIDL unsigned-long conversion, quota and
// SecurityError as plain Errors instead of DOMExceptions, and
// window.onstorage inert. The bindings now carry a real Storage
// interface (illegal constructor; the five operations and a
// brand-checked length accessor on the prototype; instances
// adopted onto it), a constructible StorageEvent, DOMException
// storage errors, and the onstorage handler property. Two
// measured residuals stay open in the register: the named-
// property descriptor JavaScriptCore synthesizes for class-
// callback objects ({writable:false, enumerable:false} against
// Chrome's {writable:true, enumerable:true} -- the C API has no
// descriptor callback), and dispatched storage events reporting
// the document as target like every window event in this codebase
// (Chrome: the window). The full census is the ledger entry for
// this section.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s272Fetch = new StorageFetcher();
    using var s272A = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s272Fetch), s272Fetch, networkGrant);
    using var s272B = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s272Fetch), s272Fetch, networkGrant);
    await s272A.NavigateAsync(new Uri("https://storage.test/"));
    await s272B.NavigateAsync(new Uri("https://storage.test/other"));
    object? EvA(string script) => s272A.Evaluate(script);
    Check((bool?)EvA("typeof Storage === 'function' && Storage.name === 'Storage' && Storage.length === 0") == true,
        "272: window.Storage is a function named Storage of length 0");
    Check((string?)EvA("try { new Storage(); 'no-throw' } catch (e) { e.name }") == "TypeError",
        "272: the Storage constructor is illegal");
    Check((bool?)EvA("localStorage instanceof Storage && sessionStorage instanceof Storage") == true,
        "272: both storage objects are Storage instances");
    Check((bool?)EvA("Object.getPrototypeOf(localStorage) === Storage.prototype && Object.getPrototypeOf(sessionStorage) === Storage.prototype") == true,
        "272: the instance prototype is Storage.prototype for both areas");
    Check((string?)EvA("Object.prototype.toString.call(localStorage)") == "[object Storage]",
        "272: a storage object stringifies as [object Storage]");
    Check((bool?)EvA("localStorage.constructor === Storage && typeof localStorage.hasOwnProperty === 'function'") == true,
        "272: property reads fall through to the prototype chain (constructor, Object.prototype members)");
    Check((bool?)EvA("localStorage.getItem === Storage.prototype.getItem && localStorage.setItem === Storage.prototype.setItem && localStorage.length === 0") == true,
        "272: the prototype's operations are the instance's own method objects");
    Check((bool?)EvA("var d = Object.getOwnPropertyDescriptor(Storage.prototype, 'getItem'); var l = Object.getOwnPropertyDescriptor(Storage.prototype, 'length'); d.writable && d.enumerable && d.configurable && typeof l.get === 'function' && l.enumerable && l.configurable") == true,
        "272: prototype members carry the WebIDL descriptor shape (data writable/enumerable/configurable; length an enumerable accessor)");
    Check((string?)EvA("try { Storage.prototype.length; 'no-throw' } catch (e) { e.name }") == "TypeError",
        "272: the length getter brand-checks its receiver (Storage.prototype itself throws)");
    Check((string?)EvA("try { Object.getOwnPropertyDescriptor(Storage.prototype, 'length').get.call(Object.getPrototypeOf(localStorage)); 'no-throw' } catch (e) { e.name }") == "TypeError",
        "272: the length getter rejects the class prototype object as receiver (the private-slot bits there are not a handle; the lookup fails soft, no host crash)");
    Check((bool?)EvA("typeof StorageEvent === 'function' && Object.getPrototypeOf(StorageEvent.prototype) === Event.prototype") == true,
        "272: window.StorageEvent is a function whose prototype chains to Event.prototype");
    Check((bool?)EvA("var e = new StorageEvent('storage', {key: 'k', oldValue: 'o', newValue: 'n', url: 'https://x/', storageArea: localStorage}); e.type === 'storage' && e.key === 'k' && e.oldValue === 'o' && e.newValue === 'n' && e.url === 'https://x/' && e.storageArea === localStorage && e instanceof StorageEvent && e instanceof Event") == true,
        "272: a constructed StorageEvent carries the init dictionary's fields and identity");
    Check((bool?)EvA("var e2 = new StorageEvent('storage'); e2.key === null && e2.oldValue === null && e2.newValue === null && e2.url === '' && e2.storageArea === null") == true,
        "272: a StorageEvent without init defaults to null fields and an empty url");
    Check((bool?)EvA("try { localStorage.removeItem(); false } catch (e) { e.name === 'TypeError' && e.message.indexOf('1 argument required, but only 0 present') >= 0 }") == true,
        "272: removeItem with no argument throws the WebIDL arity TypeError");
    Check((string?)EvA("try { localStorage.setItem('k'); 'no-throw' } catch (e) { e.name }") == "TypeError",
        "272: setItem with one argument throws TypeError");
    Check((bool?)EvA("(function(){ try { localStorage.setItem(Symbol('s'), 'v'); return false; } catch (e) { return e.name === 'TypeError'; } })() && localStorage.getItem('Symbol(s)') === null && (function(){ try { localStorage.getItem(Symbol('s')); return false; } catch (e) { return e.name === 'TypeError'; } })()") == true,
        "272: a Symbol key throws TypeError and stores nothing (no silent stringification)");
    EvA("localStorage.clear(); localStorage.setItem('a', '1'); localStorage.setItem('b', '2'); localStorage.setItem('c', '3')");
    Check((bool?)EvA("localStorage.key(4294967297) === localStorage.key(1) && localStorage.key(1.9) === localStorage.key(1) && localStorage.key(-1) === null") == true,
        "272: key() converts its argument as a WebIDL unsigned long (wrap past 2^32, truncate fractions, negatives read out of range)");
    Check((bool?)EvA("(function(){ var g = localStorage.getItem; try { g('a'); return false; } catch (e) { return e.name === 'TypeError'; } })() && (function(){ try { localStorage.getItem.call({}); return false; } catch (e) { return e.name === 'TypeError'; } })()") == true,
        "272: an extracted or foreign-receiver method call throws Illegal invocation instead of serving the local store");
    Check((string?)EvA("sessionStorage.setItem('x', 'sess'); localStorage.getItem.call(sessionStorage, 'x')") == "sess",
        "272: a method called with the other area as receiver serves that area");
    Check((bool?)EvA("try { localStorage.setItem('big', 'x'.repeat(5300000)); false } catch (e) { e instanceof DOMException && e.name === 'QuotaExceededError' && e.code === 22 }") == true,
        "272: the quota error is a DOMException named QuotaExceededError with legacy code 22");
    Check((bool?)EvA("localStorage.clear(); localStorage.setItem('length', 'L'); localStorage.getItem('length') === 'L' && localStorage.length === 1 && Object.keys(localStorage).indexOf('length') === -1") == true,
        "272: a key named 'length' stores and counts but stays out of the own-key enumeration (the interface attribute shadows it)");
    Check((bool?)EvA("localStorage.clear(); localStorage.length = 'zzz'; localStorage.getItem('length') === null && localStorage.length === 0") == true,
        "272: assigning to localStorage.length stores nothing");
    Check((bool?)EvA("window.onstorage === null") == true,
        "272: window.onstorage starts null");
    s272B.Evaluate("window.__bIsSE = null; window.addEventListener('storage', function(e) { window.__bIsSE = e instanceof StorageEvent; });");
    EvA("window.__hits = 0; window.__se = false; window.__k = null; window.onstorage = function(e) { window.__hits++; window.__se = e instanceof StorageEvent; window.__k = e.key; }; 'set'");
    s272B.Evaluate("localStorage.setItem('from-b', '1')");
    Check((bool?)EvA("window.__hits === 1 && window.__se === true && window.__k === 'from-b'") == true,
        "272: window.onstorage fires for another document's mutation, with a StorageEvent");
    EvA("localStorage.setItem('from-a', '2')");
    Check((bool?)s272B.Evaluate("window.__bIsSE === true") == true,
        "272: a dispatched storage event is an instance of StorageEvent in the receiving document");
    using var s272Opaque = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s272Fetch), s272Fetch, networkGrant);
    await s272Opaque.NavigateAsync(new Uri("about:blank"));
    Check((bool?)s272Opaque.Evaluate("try { localStorage.getItem('x'); false } catch (e) { e instanceof DOMException && e.name === 'SecurityError' && e.code === 18 }") == true,
        "272: the opaque-origin error is a DOMException named SecurityError with legacy code 18");
    Console.WriteLine("Browser storage-interface checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - storage-interface checks not run");
    }
}
