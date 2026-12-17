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
    // ---- 366. Legacy encoders (F5) ----
    // Transcribed from encoding/big5-encoder.html (13 subtests)
    // and encoding/iso-2022-jp-encoder.html (12 subtests): both
    // files drive <a> query percent-encoding under a <meta
    // charset> page, so the pins build the same shape
    // (meta element + anchor, DOM-constructed; the harness
    // parser speaks only its line dialect) and read a.search.
    // Regression cover: the UTF-8 default path (ASCII
    // verbatim, space, non-ASCII, triplet preservation) plus
    // the documented boundaries (non-legacy label stays UTF-8,
    // detached trees stay UTF-8).
    internal static async Task Section366()
    {
        async Task<BrowserPageView> CharsetView()
        {
            var fetch = new RecordingScriptFetcher();
            var v = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
            await v.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
            await v.RunScriptsAsync();
            v.Relayout(400, 300);
            return v;
        }

        // ---- big5 (meta charset=big5) ----
        {
            using var view = await CharsetView();
            string Raw(string expr) => view.Evaluate(expr) as string ?? "null";
            Check(Raw("(function(){ var m = document.createElement('meta'); m.setAttribute('charset', 'big5'); document.documentElement.appendChild(m);"
                + " function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('ab'); })()") == "XabX",
                "366: big5 ASCII passes through");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u9EA6'); })()") == "X%26%2340614%3BX",
                "366: big5 highest-pointer BMP char excluded -> NCR");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\uD858\\uDE6B'); })()") == "X%26%23156267%3BX",
                "366: big5 highest-pointer astral char excluded -> NCR");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u3000'); })()") == "X%A1@X",
                "366: big5 lowest-pointer char encodes");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u20AC'); })()") == "X%A3%E1X",
                "366: big5 euro encodes before the unmapped range");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u4E00'); })()") == "X%A4@X",
                "366: big5 first char after the unmapped range encodes");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\uD85D\\uDE07'); })()") == "X%C8%A4X",
                "366: big5 highest char before the 41-unmapped range encodes");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\uFFE2'); })()") == "X%C8%CDX",
                "366: big5 lowest char after the 41-unmapped range encodes");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u79D4'); })()") == "X%FE%FEX",
                "366: big5 last index char encodes");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u2603'); })()") == "X%26%239731%3BX",
                "366: big5 unindexed BMP char -> NCR");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\uD83D\\uDCA9'); })()") == "X%26%23128169%3BX",
                "366: big5 unindexed astral char -> NCR");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\uD840\\uDFB5'); })()") == "X%FDjX",
                "366: big5 plane-2 char does not collide with the BMP low-bits entry");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?X' + i + 'X'; return a.search.substr(1); }"
                + " return e('\\u2550'); })()") == "X%F9%F9X",
                "366: big5 duplicate-mapped char prefers the highest pointer");
        }
        // ---- iso-2022-jp (meta charset=iso-2022-jp) ----
        {
            using var view = await CharsetView();
            string Raw(string expr) => view.Evaluate(expr) as string ?? "null";
            Check(Raw("(function(){ var m = document.createElement('meta'); m.setAttribute('charset', 'iso-2022-jp'); document.documentElement.appendChild(m);"
                + " function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('s'); })()") == "s",
                "366: iso-2022-jp ASCII passes through");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u00A5\\u203Es\\\\\\uFF90\\u4F69'); })()") == "%1B(J\\~s%1B(B\\%1B$B%_PP%1B(B",
                "366: iso-2022-jp basics (roman, ascii, jis0208 with state resets)");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\uFF61'); })()") == "%1B$B!%23%1B(B",
                "366: iso-2022-jp halfwidth katakana folds to jis0208");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u0393'); })()") == "%1B$B&%23%1B(B",
                "366: iso-2022-jp jis0208 encodes with enter/leave shifts");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\x0E\\x0F\\x1Bx'); })()") == "%26%2365533%3B%26%2365533%3B%26%2365533%3Bx",
                "366: iso-2022-jp SO/SI/ESC error as U+FFFD NCRs");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u203E\\x0E\\x0F\\x1Bx'); })()") == "%1B(J~%26%2365533%3B%26%2365533%3B%26%2365533%3Bx%1B(B",
                "366: iso-2022-jp roman errors keep roman state");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\uFF61\\x0E\\x0F\\x1Bx'); })()") == "%1B$B!%23%1B(B%26%2365533%3B%26%2365533%3B%26%2365533%3Bx",
                "366: iso-2022-jp jis0208 errors return to ASCII first");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u0393\\x0E\\x0F\\x1Bx'); })()") == "%1B$B&%23%1B(B%26%2365533%3B%26%2365533%3B%26%2365533%3Bx",
                "366: iso-2022-jp jis0208 SO/SI errors return to ASCII first");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\uFFFD'); })()") == "%26%2365533%3B",
                "366: iso-2022-jp U+FFFD itself errors as its own NCR");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u203E\\uFFFD'); })()") == "%1B(J~%26%2365533%3B%1B(B",
                "366: iso-2022-jp roman U+FFFD errors without leaving roman");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\uFF61\\uFFFD'); })()") == "%1B$B!%23%1B(B%26%2365533%3B",
                "366: iso-2022-jp katakana U+FFFD errors back to ASCII");
            Check(Raw("(function(){ function e(i){ var a = document.createElement('a'); a.href = 'https://example.com/?' + i; return a.search.substr(1); }"
                + " return e('\\u0393\\uFFFD'); })()") == "%1B$B&%23%1B(B%26%2365533%3B",
                "366: iso-2022-jp jis0208 U+FFFD errors back to ASCII");
        }
        // ---- default path and boundaries (regression cover) ----
        {
            using var view = await CharsetView();
            string Raw(string expr) => view.Evaluate(expr) as string ?? "null";
            Check(Raw("(function(){ var a = document.createElement('a'); a.href = 'https://example.com/?a=1&b=2';"
                + " return a.search; })()") == "?a=1&b=2",
                "366: utf-8 ASCII query stays verbatim");
            Check(Raw("(function(){ var a = document.createElement('a'); a.href = 'https://example.com/?a b';"
                + " return a.search; })()") == "?a%20b",
                "366: utf-8 space encodes as %20");
            Check(Raw("(function(){ var a = document.createElement('a'); a.href = 'https://example.com/?X\\u4E00X';"
                + " return a.search.substr(1); })()") == "X%E4%B8%80X",
                "366: utf-8 non-ASCII stays UTF-8 percent-encoded");
            Check(Raw("(function(){ var a = document.createElement('a'); a.href = 'https://example.com/?a%2Fb';"
                + " return a.search.substr(1); })()") == "a%2Fb",
                "366: utf-8 valid triplets are preserved");
            Check(Raw("(function(){ var m = document.createElement('meta'); m.setAttribute('charset', 'windows-1252'); document.documentElement.appendChild(m);"
                + " var a = document.createElement('a'); a.href = 'https://example.com/?X\\u4E00X';"
                + " return a.search.substr(1); })()") == "X%E4%B8%80X",
                "366: non-legacy labels keep the UTF-8 query");
            Check(Raw("(function(){ var m = document.createElement('meta'); m.setAttribute('charset', 'big5'); document.documentElement.appendChild(m);"
                + " var d = document.implementation.createHTMLDocument(''); var a = d.createElement('a');"
                + " a.href = 'https://example.com/?X\\u4E00X';"
                + " return a.search.substr(1); })()") == "X%E4%B8%80X",
                "366: detached trees keep the UTF-8 query");
        }
    }
}
