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

    // ---- 20. Decoding boundary (no JavaScriptCore needed): the declared
    internal static Task Section020()
    {
// ---- 20. Decoding boundary (no JavaScriptCore needed): the declared
// charset is honoured through the code-pages provider, a BOM never
// survives, and an unknown charset falls back to UTF-8.
Check(TextDecoding.DecodeBytes(new byte[] { 0x93, 0x94 }, "windows-1252") == "\u201C\u201D", "d: windows-1252 decodes through the provider");
Check(TextDecoding.DecodeBytes(new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }, "utf-8") == "A", "d: UTF-8 BOM stripped");
Check(TextDecoding.DecodeBytes(new byte[] { 0x41 }, "x-bogus-charset") == "A", "d: unknown charset falls back to UTF-8");
Check(TextDecoding.DecodeBytes(new byte[] { 0xFF, 0xFE, 0x41, 0x00 }, "utf-16") == "A", "d: UTF-16 charset decodes without a BOM");
        return Task.CompletedTask;
    }

    // 86: text encoding and Blob (web-platform API programme,
    internal static async Task Section086()
    {
// 86: text encoding and Blob (web-platform API programme,
// slice 4a): TextEncoder/TextDecoder (UTF-8 + Latin1 labels,
// fatal mode, BOM handling) and Blob construction, slicing and
// the promise readbacks — including the digest tie-in slice 1
// had to route around.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tbFetcher = new ApiFetcher();
    var tbView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tbFetcher), tbFetcher, pageCapabilities: networkGrant);
    await tbView.NavigateAsync(new Uri("https://api.test/"));
    string TEv(string script) => tbView.Evaluate(script) as string ?? "";
    bool TB(string script) => TEv(script) == "yes";
    string TProbe(string expr) => TEv($"(function(){{ try {{ return String({expr}); }} catch (e) {{ return 'ERR:' + e.name; }} }})()");

    Check(TB("typeof TextEncoder === 'function' && typeof TextDecoder === 'function' && typeof Blob === 'function' ? 'yes' : 'no'"), "86: the constructors exist as functions");
    Check(TB("(function(){ var b = new TextEncoder().encode('héllo'); return (b instanceof Uint8Array && b.length === 6 && b[1] === 195 && b[2] === 169 && new TextEncoder().encoding === 'utf-8') ? 'yes' : 'no'; })()"), "86: TextEncoder encodes UTF-8");
    Check(TB("new TextDecoder().decode(new TextEncoder().encode('héllo')) === 'héllo' ? 'yes' : 'no'"), "86: TextDecoder round-trips UTF-8");
    Check(TB("new TextDecoder().decode() === '' && new TextDecoder('utf8').encoding === 'utf-8' && new TextDecoder('latin1').encoding === 'windows-1252' ? 'yes' : 'no'"), "86: decoder labels normalize");
    Check(TProbe("new TextDecoder('bogus-label')") == "ERR:RangeError", "86: an unknown encoding label is a RangeError");
    Check(TProbe("new TextDecoder('utf-8', { fatal: true }).decode(new Uint8Array([0xff]))") == "ERR:TypeError", "86: a fatal decoder throws TypeError on invalid bytes");
    Check(TB("new TextDecoder().decode(new Uint8Array([0xef, 0xbb, 0xbf, 65])) === 'A' && new TextDecoder('utf-8', { ignoreBOM: true }).decode(new Uint8Array([0xef, 0xbb, 0xbf, 65])) === '\\uFEFFA' ? 'yes' : 'no'"), "86: the BOM is stripped unless ignoreBOM");

    tbView.Evaluate("crypto.subtle.digest('SHA-256', new TextEncoder().encode('abc')).then(ab => { window.__d2 = Array.from(new Uint8Array(ab)).map(b => b.toString(16).padStart(2, '0')).join(''); }, e => { window.__d2 = 'ERR:' + e.name; });");
    for (int i = 0; i < 50 && TEv("window.__d2 || ''") == ""; i++) { tbView.PumpScriptTasks(); await Task.Delay(10); }
    Check(TEv("window.__d2 || ''") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "86: subtle.digest over TextEncoder output matches the known vector");

    Check(TB("(function(){ var b = new Blob(['hé', new Uint8Array([108, 108]), 'o'], { type: 'TEXT/PLAIN' }); return (b.size === 6 && b.type === 'text/plain') ? 'yes' : 'no'; })()"), "86: a Blob assembles string and buffer parts; its type normalizes");
    tbView.Evaluate("window.__blob = new Blob(['hé', new Uint8Array([108, 108]), 'o']); window.__bt = 'pending'; window.__blob.text().then(t => window.__bt = t); window.__blob.arrayBuffer().then(ab => window.__ba = ab.byteLength); window.__blob.slice(1, 3).text().then(t => window.__bs = t);");
    for (int i = 0; i < 50 && TEv("window.__bt || ''") == "pending"; i++) { tbView.PumpScriptTasks(); await Task.Delay(10); }
    Check(TEv("window.__bt || ''") == "héllo", "86: Blob.text() resolves with the assembled string");
    Check(TB("window.__ba === 6 && window.__bs === 'é' ? 'yes' : 'no'"), "86: Blob.arrayBuffer() and slice() agree with the parts");
    Check(TB("(function(){ var b = new Blob(['ab']); return (new Blob([b, 'c']).size === 3) ? 'yes' : 'no'; })()"), "86: a Blob part contributes its bytes");
    tbView.Dispose();
}
else Console.WriteLine("86: skipped (no Lexbor/JSC)");
    }

    // ---- 100. TextEncoder/TextDecoder Tier-2: labels, fatal/streaming
    internal static async Task Section100()
    {
// ---- 100. TextEncoder/TextDecoder Tier-2: labels, fatal/streaming
// options and incremental decode. Labels resolve through the same
// WHATWG table the transport decodes through; UTF-8/16 decode with
// exact per-byte error behaviour; every other encoding decodes
// through its index or code page with fatal mapped to TypeError.
// Needs only the script engine (no parser).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var eView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
    await eView.NavigateAsync(new Uri("https://f.test/"));
    await eView.RunScriptsAsync();
    object? E95(string script) => eView.Evaluate(script);
    string Probe95(string expr) => (string?)E95("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()") ?? "";
    Check((string?)E95("new TextEncoder().encoding") == "utf-8", "100: the TextEncoder default encoding is utf-8");
    Check((string?)E95("new TextDecoder().encoding") == "utf-8", "100: the TextDecoder default encoding is utf-8");
    Check((bool?)E95("new TextDecoder().fatal") == false, "100: fatal defaults to false");
    Check((string?)E95("typeof new TextDecoder().ignoreBOM") == "boolean" && (bool?)E95("new TextDecoder().ignoreBOM") == false, "100: ignoreBOM is a boolean defaulting to false");
    Check((string?)E95("new TextEncoder('utf-16').encoding") == "utf-8", "100: the TextEncoder ignores its label");
    Check((string?)E95(@"var pairs = [['utf8','utf-8'],['unicode-1-1-utf-8','utf-8'],['UTF-8','utf-8'],[' latin1 ','windows-1252'],['ascii','windows-1252'],['us-ascii','windows-1252'],['iso-8859-1','windows-1252'],['windows-1252','windows-1252'],['utf-16','utf-16le'],['unicode','utf-16le'],['utf-16le','utf-16le'],['unicodefffe','utf-16be'],['utf-16be','utf-16be'],['shift_jis','shift_jis'],['SHIFT_JIS','shift_jis'],['ms932','shift_jis'],['windows-31j','shift_jis'],['sjis','shift_jis'],['euc-jp','euc-jp'],['euc-kr','euc-kr'],['windows-949','euc-kr'],['iso-2022-jp','iso-2022-jp'],['gbk','gbk'],['gb2312','gbk'],['gb18030','gb18030'],['big5','big5'],['ibm866','ibm866'],['koi8-r','koi8-r'],['koi8-u','koi8-u'],['macintosh','macintosh'],['mac','macintosh'],['x-mac-roman','macintosh'],['x-mac-cyrillic','x-mac-cyrillic'],['windows-874','windows-874'],['windows-1250','windows-1250'],['windows-1251','windows-1251'],['windows-1253','windows-1253'],['windows-1254','windows-1254'],['windows-1255','windows-1255'],['windows-1256','windows-1256'],['windows-1257','windows-1257'],['windows-1258','windows-1258'],['iso-8859-2','iso-8859-2'],['iso-8859-3','iso-8859-3'],['iso-8859-4','iso-8859-4'],['iso-8859-5','iso-8859-5'],['iso-8859-6','iso-8859-6'],['iso-8859-7','iso-8859-7'],['iso-8859-8','iso-8859-8'],['iso-8859-8-i','iso-8859-8-i'],['iso-8859-10','iso-8859-10'],['iso-8859-13','iso-8859-13'],['iso-8859-14','iso-8859-14'],['iso-8859-15','iso-8859-15'],['iso-8859-16','iso-8859-16'],['x-user-defined','x-user-defined'],['csiso2022kr','replacement'],['hz-gb-2312','replacement'],['iso-2022-cn','replacement']]; var bad = []; for (var i = 0; i < pairs.length; i++) { var got; try { got = new TextDecoder(pairs[i][0]).encoding; } catch (e) { bad.push(pairs[i][0] + '!THROW'); continue; } if (got !== pairs[i][1]) bad.push(pairs[i][0] + '->' + got); } bad.join(';')") == "", "100: every Tier-2 label resolves to its canonical name");
    Check(Probe95("new TextDecoder('invalid-label')") == "ERR:RangeError", "100: an unknown label is a RangeError");
    Check(Probe95("new TextDecoder('')") == "ERR:RangeError", "100: the empty label is a RangeError");
    Check((string?)E95("new TextDecoder('hz-gb-2312').decode(new Uint8Array([65, 66]))") == "\uFFFD", "100: a replacement label decodes to one replacement character");
    Check((string?)E95("new TextDecoder('replacement').decode(new Uint8Array([]))") == "", "100: replacement of empty input is empty");
    Check((string?)E95("new TextDecoder('windows-1252').decode(new Uint8Array([0x80, 0x41]))") == "\u20ACA", "100: windows-1252 maps its high bytes");
    Check((string?)E95("new TextDecoder('latin1').decode(new Uint8Array([0x81]))") == "\u0081", "100: latin1 is windows-1252 (0x81 is a control)");
    Check((string?)E95("new TextDecoder('shift_jis').decode(new Uint8Array([0x82, 0xA0]))") == "\u3042", "100: shift_jis decodes a double-byte character");
    Check((string?)E95("new TextDecoder('euc-jp').decode(new Uint8Array([0xA4, 0xA2]))") == "\u3042", "100: euc-jp decodes a double-byte character");
    Check((string?)E95("new TextDecoder('gbk').decode(new Uint8Array([0xD6, 0xD0]))") == "\u4E2D", "100: gbk decodes a double-byte character");
    Check((string?)E95("new TextDecoder('big5').decode(new Uint8Array([0xA4, 0xA4]))") == "\u4E2D", "100: big5 decodes a double-byte character");
    Check((string?)E95("new TextDecoder('euc-kr').decode(new Uint8Array([0xB0, 0xA1]))") == "\uAC00", "100: euc-kr decodes a double-byte character");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x41, 0x00]))") == "A", "100: utf-16le decodes units");
    Check((string?)E95("new TextDecoder('utf-16be').decode(new Uint8Array([0x00, 0x41]))") == "A", "100: utf-16be decodes units");
    Check((string?)E95("new TextDecoder('x-user-defined').decode(new Uint8Array([0x80, 0x41]))") == "\uF780A", "100: x-user-defined maps high bytes to the private use area");
    Check((string?)E95("new TextDecoder('koi8-u').decode(new Uint8Array([0xAE]))") == "\u045E", "100: koi8-u maps its Ukrainian letters");
    Check((string?)E95("new TextDecoder('macintosh').decode(new Uint8Array([0xBD]))") == "\u03A9", "100: macintosh maps its omega");
    Check((string?)E95("new TextDecoder().decode(new TextEncoder().encode('z\u00A2\u6C34\uD834\uDD1E'))") == "z\u00A2\u6C34\uD834\uDD1E", "100: utf-8 round-trips through encode");
    Check(Probe95("new TextDecoder('utf-8', {fatal: true}).decode(new Uint8Array([0xFF]))") == "ERR:TypeError", "100: fatal invalid utf-8 throws TypeError");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xFF]))") == "\uFFFD", "100: non-fatal invalid utf-8 is a replacement character");
    Check(Probe95("new TextDecoder('iso-8859-3', {fatal: true}).decode(new Uint8Array([0xA5]))") == "ERR:TypeError", "100: fatal unmapped single byte throws");
    Check((string?)E95("new TextDecoder('iso-8859-3').decode(new Uint8Array([0xE0]))") == "\u00E0", "100: a mapped single byte does not throw");
    Check(Probe95("new TextDecoder('utf-16le', {fatal: true}).decode(new Uint8Array([0x00]))") == "ERR:TypeError", "100: a fatal truncated unit throws");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x00, 0xD8]))") == "\uFFFD", "100: a lone surrogate is a replacement character");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0x00, 0xD8, 0x00, 0x00]))") == "\uFFFD\0", "100: an unmatched lead consumes only itself");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xEF, 0xBB, 0xBF, 0x41]))") == "A", "100: the utf-8 BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-16le').decode(new Uint8Array([0xFF, 0xFE, 0x41, 0x00]))") == "A", "100: the utf-16le BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-16be').decode(new Uint8Array([0xFE, 0xFF, 0x00, 0x41]))") == "A", "100: the utf-16be BOM is stripped");
    Check((string?)E95("new TextDecoder('utf-8').decode(new Uint8Array([0xFF, 0xFE, 0x41, 0x00]))") == "\uFFFD\uFFFDA\0", "100: a mismatching BOM decodes as data");
    Check((string?)E95("new TextDecoder('utf-8', {ignoreBOM: true}).decode(new Uint8Array([0xEF, 0xBB, 0xBF, 0x41]))") == "\uFEFFA", "100: ignoreBOM keeps the byte-order mark");
    Check((string?)E95("var d = new TextDecoder(); [d.decode(new Uint8Array([0xE2]), {stream: true}), d.decode(new Uint8Array([0x82, 0xAC])), d.decode()].join('|')") == "|\u20AC|", "100: a split sequence streams across chunks");
    Check((string?)E95("var d = new TextDecoder(); var o = []; var b = [0xF0, 0x9D, 0x84, 0x9E]; for (var i = 0; i < 4; i++) o.push(d.decode(new Uint8Array([b[i]]), {stream: true})); o.push(d.decode()); o.join('|')") == "|||\uD834\uDD1E|", "100: single-byte windows stream a four-byte character");
    Check((string?)E95("var d = new TextDecoder('utf-16le'); var o = []; var b = [0x41, 0x00, 0x7A, 0x00]; for (var i = 0; i < 4; i++) o.push(d.decode(new Uint8Array([b[i]]), {stream: true})); o.push(d.decode()); o.join('|')") == "|A||z|", "100: odd splits hold the half unit");
    Check(Probe95("(function(){ var d = new TextDecoder('utf-8', {fatal: true}); d.decode(new Uint8Array([0xC2]), {stream: true}); return d.decode(new Uint8Array([0x41]), {stream: true}); })()") == "ERR:TypeError", "100: a fatal error surfaces mid-stream");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xF0]))") == "\uFFFD", "100: a truncated tail flushes to a replacement character");
    Check((string?)E95("new TextDecoder().decode(new Uint8Array([0xF0, 0x9F, 0x41]))") == "\uFFFDA", "100: an error consumes one byte and continues");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(10); var r = e.encodeInto('A', d); [r.read, r.written, d[0]].join(',')") == "1,1,65", "100: encodeInto writes and reports");
    Check((string?)E95("var e = new TextEncoder(); var r = e.encodeInto('\uD834\uDD1EA', new Uint8Array(3)); [r.read, r.written].join(',')") == "0,0", "100: encodeInto stops before an overflowing character");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4); var r = e.encodeInto('A\uDF06', d); [r.read, r.written, d[0], d[1], d[2], d[3]].join(',')") == "2,4,65,239,191,189", "100: a lone surrogate encodes as a replacement character");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4).fill(0x80); var r = e.encodeInto('\u00A5\u00A5', d); [r.read, r.written, d[0], d[1], d[2], d[3]].join(',')") == "2,4,194,165,194,165", "100: encodeInto writes full multibyte characters");
    Check((string?)E95("var e = new TextEncoder(); var d = new Uint8Array(4).fill(0x80); var r = e.encodeInto('A', d); [r.read, r.written, d[1], d[2], d[3]].join(',')") == "1,1,128,128,128", "100: the destination tail is left unmodified");
    Check(Probe95("new TextEncoder().encodeInto('A', new Uint8ClampedArray(4))") == "ERR:TypeError", "100: encodeInto requires a Uint8Array destination");
    Console.WriteLine("Browser encoding Tier-2 checks passed");
}
else Console.WriteLine("100: skipped (no JSC)");
    }

    // ---- 101. Blob/File and object URLs (FileAPI Tier-2): construction
    internal static async Task Section101()
    {
// ---- 101. Blob/File and object URLs (FileAPI Tier-2): construction
// and slicing (parts sequences, endings, type normalization, the
// File name/lastModified surface) plus URL.createObjectURL /
// revokeObjectURL backed by page-scoped lifetimes tied to
// PageContext disposal. fetch() and XHR resolve blob: URLs against
// the same store. Classic script only.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var url96Fetch = new UrlTestFetcher();
    using var url96View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), url96Fetch), url96Fetch, networkGrant);
    await url96View.NavigateAsync(new Uri("https://url.test/"));
    object? U96(string script) => url96View.Evaluate(script);
    string Probe96(string expr) => (string?)U96("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()") ?? "";
    async Task<string> Pumped96(string setup)
    {
        url96View.Evaluate("window.__w96 = 'pending';" + setup);
        for (int i = 0; i < 100 && ((string?)url96View.Evaluate("window.__w96")) == "pending"; i++) { url96View.PumpScriptTasks(); await Task.Delay(15); }
        return (string?)url96View.Evaluate("window.__w96") ?? "";
    }
    Check((bool?)U96("new Blob() instanceof Blob") == true, "101: a Blob is a Blob instance");
    Check((double?)U96("new Blob().size") == 0 && (string?)U96("new Blob().type") == "", "101: an empty Blob has size 0 and an empty type");
    Check((string?)U96("Object.prototype.toString.call(new Blob())") == "[object Blob]", "101: a Blob carries its class string");
    Check((double?)U96("Blob.length") == 0, "101: the Blob constructor takes no required arguments");
    Check(Probe96("Blob()") == "ERR:TypeError", "101: calling Blob without new throws TypeError");
    Check(Probe96("new Blob('FAIL')") == "ERR:TypeError", "101: string parts throw TypeError");
    Check(Probe96("new Blob(7)") == "ERR:TypeError", "101: number parts throw TypeError");
    Check(Probe96("new Blob(null)") == "ERR:TypeError", "101: null parts throw TypeError");
    Check(Probe96("new Blob({})") == "ERR:TypeError", "101: parts without an iterator throw TypeError");
    Check((double?)U96("new Blob(['a', 'b']).size") == 2, "101: string parts encode as UTF-8");
    Check((double?)U96("new Blob([null, undefined, true, 0]).size") == 18, "101: parts stringify like ordinary values");
    Check((double?)U96("new Blob([new Uint8Array([65, 66])]).size") == 2, "101: a typed array part contributes raw bytes");
    Check((double?)U96("new Blob({[Symbol.iterator]: function*(){ yield 'ab'; yield 'cde'; }}).size") == 5, "101: a custom iterable is a parts sequence");
    Check((string?)U96("new Blob([], {type: 'TeXt/PlAiN'}).type") == "text/plain", "101: the type lowercases ASCII");
    Check((string?)U96("new Blob([], {type: 't\u00EBxt'}).type") == "", "101: a non-ASCII type is dropped");
    Check((string?)U96("new Blob([], {type: 'a\x7Fb'}).type") == "", "101: a non-printable type is dropped");
    Check((double?)U96("new Blob(['a\\nb'], {endings: 'native'}).size") == 4, "101: native endings rewrite newlines");
    Check((double?)U96("new Blob(['a\\nb']).size") == 3, "101: transparent endings keep newlines");
    Check(Probe96("new Blob([], {endings: 'x'})") == "ERR:TypeError", "101: an invalid endings value throws TypeError");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([], { get endings() { throw te; } }); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing endings getter propagates exactly");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([], { get type() { throw te; } }); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing type getter propagates exactly");
    Check(Probe96("(function(){ var te = {name: 't'}; try { new Blob([{ toString: function() { throw te; } }]); return 'no-throw'; } catch (e) { return e === te ? 'same' : 'other'; } })()") == "same", "101: a throwing part conversion propagates exactly");
    Check((bool?)U96("var __b96 = ''; for (var i = 0; i < 2000; i++) __b96 += 'A'; var __s96 = new Blob([__b96]); __s96.slice(-1, __s96.size).size === 1 && __s96.slice(__s96.size + 1, __s96.size).size === 0 && __s96.slice(__s96.size - 2, -1).size === 1 && __s96.slice(__s96.size - 2, __s96.size + 999).size === 2") == true, "101: slice clamps negative and overflowing bounds");
    Check((string?)U96("new Blob().slice(0, 0, 'TeXt/X').type") == "text/x", "101: slice normalizes its content type");
    Check((string?)U96("new Blob().slice(0, 0, null).type") == "null", "101: a null slice type stringifies");
    Check((string?)U96("new Blob().slice(0, 0, undefined).type") == "", "101: slice without a type is untyped");
    Check((bool?)U96("var __sl = new Blob(['abcd']).slice(1, 3); __sl instanceof Blob && !(__sl instanceof File)") == true, "101: a slice is a Blob, not a File");
    Check(await Pumped96("new Blob(['squiggle']).slice(1, -2).text().then(t => { window.__w96 = t; });") == "quigg", "101: slice keeps the selected bytes");
    Check((bool?)U96("var __f = new File(['bits'], 'world.txt'); __f instanceof File && __f instanceof Blob && __f.name === 'world.txt' && __f.size === 4 && __f.type === ''") == true, "101: a File is a Blob with a name and size");
    Check((string?)U96("Object.prototype.toString.call(new File([], 'n'))") == "[object File]", "101: a File carries its class string");
    Check((double?)U96("File.length") == 2, "101: the File constructor takes two required arguments");
    Check(Probe96("File(['x'], 'n')") == "ERR:TypeError", "101: calling File without new throws TypeError");
    Check(Probe96("new File()") == "ERR:TypeError", "101: File bits are required");
    Check(Probe96("new File([])") == "ERR:TypeError", "101: the File name is required");
    Check((string?)U96("new File(['a'], null).name") == "null", "101: a null File name stringifies");
    Check((bool?)U96("var __b = Date.now(), __fl = new File([], 'n'), __a = Date.now(); __fl.lastModified >= __b - 5000 && __fl.lastModified <= __a + 5000") == true, "101: lastModified defaults to the construction time");
    Check((double?)U96("new File([], 'n', {lastModified: 42}).lastModified") == 42, "101: lastModified takes the option");
    Check((string?)U96("new File(['a'], 'n', {type: 'X/Y'}).type") == "x/y", "101: the File type normalizes");
    Check((double?)U96("new File(['a\\nb'], 'n', {endings: 'native'}).size") == 4, "101: File honors the endings option");
    Check((double?)U96("new File([new ArrayBuffer(8)], 'n').size") == 8, "101: an ArrayBuffer part contributes raw bytes");
    Check((double?)U96("new File([12], 'n').size") == 2, "101: a number part stringifies");
    Check((double?)U96("new File([[1, 2, 3]], 'n').size") == 5, "101: an array part stringifies with commas");
    Check((double?)U96("new File([{}], 'n').size") == 15, "101: an object part stringifies to its class string");
    Check((string?)U96("var __bb = new Blob(['test blob contents'], {type: 'image/png'}); var __bu = URL.createObjectURL(__bb); [typeof __bu, __bu.startsWith('blob:'), new URL(__bu).protocol, new URL(__bu).origin === location.origin, /\\/[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(new URL(__bu).pathname), new URL(new URL(__bu).pathname).origin === location.origin].join('|')") == "string|true|blob:|true|true|true", "101: a blob URL carries the page origin and a UUID path");
    Check((bool?)U96("var __one = new Blob(['x']); URL.createObjectURL(__one) !== URL.createObjectURL(__one)") == true, "101: blob URLs are unique");
    Check((bool?)U96("new URL(URL.createObjectURL(new File(['x'], 'n'))).origin === location.origin") == true, "101: a File blob URL carries the page origin");
    Check(Probe96("URL.createObjectURL('x')") == "ERR:TypeError", "101: createObjectURL requires a Blob");
    Check(Probe96("URL.createObjectURL()") == "ERR:TypeError", "101: createObjectURL without an argument throws TypeError");
    Check(Probe96("URL.revokeObjectURL('blob:unknown')") == "undefined", "101: revoking an unknown URL is a no-op");
    Check(await Pumped96("var __bb2 = new Blob(['test blob contents']); fetch(URL.createObjectURL(__bb2)).then(r => r.text().then(t => { window.__w96 = r.status + '|' + t; })).catch(e => { window.__w96 = 'error:' + e.name; });") == "200|test blob contents", "101: fetch resolves a blob URL to its bytes");
    Check(await Pumped96("var __bb3 = new Blob(['x'], {type: 'image/png'}); fetch(URL.createObjectURL(__bb3)).then(r => { window.__w96 = String(r.headers.get('Content-Type')); });") == "image/png", "101: the blob type rides as the Content-Type");
    Check(await Pumped96("var __bb4 = new Blob(['gone']); var __bu4 = URL.createObjectURL(__bb4); URL.revokeObjectURL(__bu4); fetch(__bu4).then(r => r.text().then(t => { window.__w96 = t; })).catch(e => { window.__w96 = 'error:' + e.name; });") == "error:TypeError", "101: a revoked blob URL fails to fetch");
    Check(await Pumped96("var __x = new XMLHttpRequest(); __x.open('GET', URL.createObjectURL(new Blob(['xhr-blob']))); __x.addEventListener('load', () => { window.__w96 = __x.status + ':' + __x.responseText; }); __x.addEventListener('error', () => { window.__w96 = 'error'; }); __x.send();") == "200:xhr-blob", "101: XHR resolves a blob URL to its bytes");
    url96View.Evaluate("window.__gone = URL.createObjectURL(new Blob(['old']));");
    var goneUrl = (string?)url96View.Evaluate("window.__gone") ?? "";
    await url96View.NavigateAsync(new Uri("https://url.test/other"));
    Check(await Pumped96($"fetch('{goneUrl}').then(r => r.text().then(t => {{ window.__w96 = t; }})).catch(e => {{ window.__w96 = 'error:' + e.name; }});") == "error:TypeError", "101: a torn-down page's blob URL stops resolving");
    Console.WriteLine("Browser Blob/File checks passed");
}
else Console.WriteLine("101: skipped (no Lexbor/JSC)");
    }
}
