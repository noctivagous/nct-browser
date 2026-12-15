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
    // ---- 334. MessageEvent and event-handler IDL attributes (T6) ----
    // MessageEvent: the constructor with its init dictionary and
    // attribute reads, plus constructed-event dispatch. Handlers:
    // node onclick (fires through click, resets, treats
    // non-objects as null, runs on bubble) and window
    // onmessage/onmessageerror (round-trip plus postMessage
    // delivery for onmessage). Content attributes
    // (onclick="...") are parked, not pinned (see the T6 report).
    internal static async Task Section334()
    {
// ---- 334. MessageEvent and event-handler IDL attributes (T6)
// new MessageEvent plus node/window handler IDL surface.
    var fetch = new RecordingFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);
    Check(view.Evaluate("typeof MessageEvent === 'function' ? 'yes' : 'no'") as string == "yes", "334: MessageEvent is installed as a global constructor");
    Check(view.Evaluate("(function(){ var m = new MessageEvent('m'); return (m.type === 'm' && m.data === null && m.origin === '' && m.lastEventId === '' && m.source === null && m.ports instanceof Array && m.ports.length === 0 && m instanceof MessageEvent && m instanceof Event) ? 'yes' : 'no'; })()") as string == "yes", "334: constructed MessageEvent carries the spec defaults");
    Check(view.Evaluate("(function(){ var src = { id: 1 }; var p = []; var m = new MessageEvent('m', { bubbles: true, data: 42, origin: 'https://x', lastEventId: '7', source: src, ports: p }); return (m.bubbles === true && m.data === 42 && m.origin === 'https://x' && m.lastEventId === '7' && m.source === src && m.ports === p) ? 'yes' : 'no'; })()") as string == "yes", "334: MessageEvent init round-trips data, origin, id, source and ports");
    Check(view.Evaluate("(function(){ var o = {}; var m = new MessageEvent('m', { data: o }); return m.data === o ? 'yes' : 'no'; })()") as string == "yes", "334: MessageEvent data keeps object identity");
    Check(view.Evaluate("(function(){ var d = document.createElement('div'); var seen = null; d.addEventListener('x', function(e) { seen = e; }); d.dispatchEvent(new MessageEvent('x', { data: 'd' })); return (seen !== null && seen.data === 'd' && seen instanceof MessageEvent) ? 'yes' : 'no'; })()") as string == "yes", "334: constructed MessageEvent dispatches with its payload");
    Check(view.Evaluate("(function(){ var d = document.createElement('div'); if (d.onclick !== null) return 'no:init'; var desc = Object.getOwnPropertyDescriptor(Element.prototype, 'onclick'); if (!desc || typeof desc.get !== 'function' || typeof desc.set !== 'function') return 'no:desc'; return 'yes'; })()") as string == "yes", "334: node onclick starts null as an Element.prototype accessor");
    Check(view.Evaluate("(function(){ var d = document.createElement('div'); document.body.appendChild(d); var log = []; d.onclick = function(e) { log.push(e.type + ':' + (e.target === d)); }; d.click(); return (d.onclick !== null && log.length === 1 && log[0] === 'click:true') ? 'yes' : 'no:' + log.join(','); })()") as string == "yes", "334: node onclick fires through click with the node as target");
    Check(view.Evaluate("(function(){ var d = document.createElement('div'); var n = 0; d.onclick = function() { n++; }; d.onclick = null; if (d.onclick !== null) return 'no:get'; d.click(); return n === 0 ? 'yes' : 'no:fire'; })()") as string == "yes", "334: node onclick null removes the handler");
    Check(view.Evaluate("(function(){ var d = document.createElement('div'); d.onclick = 5; if (d.onclick !== null) return 'no:num'; d.onclick = 'x'; if (d.onclick !== null) return 'no:str'; return 'yes'; })()") as string == "yes", "334: node onclick treats non-objects as null");
    Check(view.Evaluate("(function(){ var p = document.createElement('div'); var c = document.createElement('div'); p.appendChild(c); document.body.appendChild(p); var log = []; p.onclick = function(e) { log.push(e.target === c); }; c.click(); return (log.length === 1 && log[0] === true) ? 'yes' : 'no:' + log.join(','); })()") as string == "yes", "334: node onclick runs on bubble at the ancestor");
    Check(view.Evaluate("(function(){ if (window.onmessage !== null || window.onmessageerror !== null) return 'no:init'; function f(e) {} window.onmessage = f; if (window.onmessage !== f) return 'no:set'; window.onmessage = null; if (window.onmessage !== null) return 'no:null'; window.onmessage = 5; if (window.onmessage !== null) return 'no:num'; window.onmessageerror = f; if (window.onmessageerror !== f) return 'no:errset'; window.onmessageerror = null; return 'yes'; })()") as string == "yes", "334: window onmessage and onmessageerror round-trip, reset and drop non-objects");
    Check(view.Evaluate("(function(){ window.__t6msg = null; window.onmessage = function(e) { window.__t6msg = e.data; }; window.postMessage('hi'); return 'armed'; })()") as string == "armed", "334: window onmessage postMessage arm");
    var msg = "";
    for (var i = 0; i < 100 && msg == ""; i++) { view.PumpScriptTasks(); msg = view.Evaluate("window.__t6msg") as string ?? ""; }
    Check(msg == "hi", "334: window onmessage fires through postMessage delivery");
    Console.WriteLine("Browser message and handler checks passed");
    }
}
