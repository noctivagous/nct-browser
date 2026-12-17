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
    // ---- 367. insertAdjacentText (F6) ----
    // The cssom lane's 24-file bootstrap stall: testharness.js
    // renders its "No asserts ran" fallback through
    // summary.insertAdjacentText("afterend", ...). The method
    // was absent, so the completion callback threw on every
    // file whose tests recorded no asserts, aborting result
    // delivery (no title marker, no wpt-out, zero subtests)
    // while the tests themselves ran and the harness completed
    // in-page. Pins cover the four positions (the harness's
    // afterend shape first), case-insensitivity, literal text
    // (no parse), the parentless no-op, and the two spec
    // errors by exact name (SyntaxError, HierarchyRequestError).
    internal static async Task Section367()
    {
        async Task<BrowserPageView> TextView()
        {
            var fetch = new RecordingScriptFetcher();
            var v = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
            await v.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
            await v.RunScriptsAsync();
            v.Relayout(400, 300);
            return v;
        }

        using var view = await TextView();
        string Raw(string expr) => view.Evaluate(expr) as string ?? "null";
        Check(Raw("(function(){ return typeof document.createElement('div').insertAdjacentText; })()") == "function",
            "367: insertAdjacentText exists on elements");
        Check(Raw("(function(){ var d = document.createElement('div'); d.innerHTML = '<summary>s</summary>';"
            + " var s = d.firstChild; s.insertAdjacentText('afterend', 'No asserts ran'); return d.textContent; })()") == "sNo asserts ran",
            "367: afterend inserts text after (harness reporter shape)");
        Check(Raw("(function(){ var d = document.createElement('div'); d.innerHTML = '<i>a</i>';"
            + " d.firstChild.insertAdjacentText('beforebegin', '>'); return d.textContent; })()") == ">a",
            "367: beforebegin inserts text before");
        Check(Raw("(function(){ var d = document.createElement('div'); d.insertAdjacentText('afterbegin', 'A');"
            + " d.insertAdjacentText('beforeend', 'Z'); return d.textContent; })()") == "AZ",
            "367: afterbegin prepends, beforeend appends");
        Check(Raw("(function(){ var d = document.createElement('div'); d.innerHTML = '<b>x</b>';"
            + " d.firstChild.insertAdjacentText('AfterEnd', 'y'); return d.textContent; })()") == "xy",
            "367: position matches ASCII case-insensitively");
        Check(Raw("(function(){ var d = document.createElement('div'); d.insertAdjacentText('beforeend', '<b>hi</b>');"
            + " return d.getElementsByTagName('b').length + '|' + d.textContent; })()") == "0|<b>hi</b>",
            "367: markup stays literal text, nothing parsed");
        Check(Raw("(function(){ var s = document.createElement('summary'); s.textContent = 's';"
            + " try { s.insertAdjacentText('beforebegin', 'x'); return 'ok:' + s.textContent; }"
            + " catch (e) { return 'threw'; } })()") == "ok:s",
            "367: parentless beforebegin is a no-op, no throw");
        Check(Raw("(function(){ var d = document.createElement('div'); var name = 'nothing';"
            + " try { d.insertAdjacentText('middle', 'x'); } catch (e) { name = e.name; }"
            + " return name === 'SyntaxError' ? 'yes' : 'no:' + name; })()") == "yes",
            "367: bad position throws SyntaxError");
        Check(Raw("(function(){ var name = 'nothing';"
            + " try { document.documentElement.insertAdjacentText('beforebegin', 'x'); } catch (e) { name = e.name; }"
            + " return name === 'HierarchyRequestError' ? 'yes' : 'no:' + name; })()") == "yes",
            "367: document-parent beforebegin throws HierarchyRequestError");
        Check(Raw("(function(){ var d = document.createElement('div');"
            + " return d.insertAdjacentText('beforeend', 'q') === undefined ? 'yes' : 'no'; })()") == "yes",
            "367: insertAdjacentText returns undefined");
    }
}
