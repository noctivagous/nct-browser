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

sealed class Multicol265Fetcher : PageFetcher
{
    private const string Html = "<!doctype html><html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; } #a { width: 1124px; column-count: 4; column-gap: 32px; } #b { width: 1000px; column-width: 200px; column-gap: 16px; } #d { width: 1000px; column-width: 200px; column-count: 3; column-gap: 16px; } #e { width: 960px; columns: 3; column-gap: 0; } #f { width: 1000px; columns: 200px; column-gap: 16px; } #g { width: 500px; columns: auto; column-gap: 16px; } #h { width: 400px; column-count: 2; column-gap: 0; } #i { width: 400px; column-count: 2; column-gap: 0; } #j { width: 400px; column-count: 2; column-gap: 0; } #k { width: 400px; height: 50px; column-count: 2; column-gap: 0; } #l { width: 600px; height: 100px; column-count: 3; column-gap: 0; column-fill: auto; } #m { width: 600px; column-count: 3; column-gap: 0; column-fill: auto; } #n { width: 300px; column-count: 3; column-gap: 0; } #o { width: 800px; column-count: 2; column-gap: 10%; } #p { width: 400px; column-count: 2; column-gap: 0; } #q { width: 400px; column-count: 2; column-gap: 0; } #r { width: 300px; column-count: 5; column-gap: 0; } #s { width: 900px; column-width: 25%; column-gap: 0; }</style></head><body><div id=\"a\"></div><div id=\"b\"></div><div id=\"d\"></div><div id=\"e\"></div><div id=\"f\"></div><div id=\"g\"></div><div id=\"h\"></div><div id=\"i\"></div><div id=\"j\"><div id=\"ja\" style=\"height:50px\"></div><div id=\"jb\" style=\"height:50px;break-inside:avoid\"></div><div id=\"jd\" style=\"height:50px\"></div></div><div id=\"k\"></div><div id=\"l\"></div><div id=\"m\"></div><div id=\"n\"></div><div id=\"o\"></div><div id=\"p\"><div id=\"p0\" style=\"height:50px\"></div><div id=\"p1\" style=\"height:30px\"></div><div id=\"p2\" style=\"height:30px\"></div><div id=\"p3\" style=\"height:50px\"></div><div id=\"p4\" style=\"height:30px\"></div></div><div id=\"q\"><div id=\"q0\" style=\"height:100px\"></div><div id=\"q1\" style=\"height:20px\"></div><div id=\"q2\" style=\"height:20px\"></div></div><div id=\"r\"><div id=\"r0\" style=\"height:20px\"></div><div id=\"r1\" style=\"height:20px\"></div></div><div id=\"s\"></div><script>function fill(id, n, h, extra) { var c = document.getElementById(id); for (var i = 0; i < n; i++) { var d = document.createElement('div'); d.id = id + i; d.style.height = h + 'px'; if (extra) d.style.margin = extra; c.appendChild(d); } } fill('a', 20, 20); fill('b', 8, 10); fill('d', 6, 10); fill('e', 6, 10); fill('f', 8, 10); fill('g', 3, 10); fill('h', 4, 20, '10px 0'); fill('i', 4, 25, '10px 0'); fill('k', 8, 30); fill('l', 9, 30); fill('m', 9, 30); fill('o', 4, 10); fill('s', 8, 10); var t = document.getElementById('n'); for (var i = 0; i < 30; i++) { var sp = document.createElement('span'); sp.id = 'n' + i; sp.textContent = 'word' + i; t.appendChild(sp); t.appendChild(document.createTextNode(' ')); }</script></body></html>";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // 265: multicolumn layout (Group 2 item R1, register LED-68), measured
    internal static async Task Section265()
    {
// 265: multicolumn layout (Group 2 item R1, register LED-68), measured
// against Chrome 158 fixtures (the C:\dev\mc1 probe set). The engine
// lays a multicol container's children out once in a strip at the used
// column width, then slices the strip into columns: breaks snap back
// to line tops and to break-inside:avoid fragment boundaries, a split
// block's fragments clip per column (its getBoundingClientRect union
// spans the columns it touches), top margins truncate at a column
// break, and the balanced height starts at ceil(strip / N) and only
// grows when the segment walk cannot fit. column-fill:auto with an
// auto height is a single column; with a definite height it fills
// columns sequentially and overflows into further columns, as does
// balance against a definite height. The columns shorthand resolves
// count / width / both per the CSS Multicol pseudo-algorithm; a
// percentage column-width is invalid (the declaration drops, no
// multicol), a percentage column-gap resolves against the container's
// content width, and gap normal is 1em. column-span:all is NOT
// implemented (named remainder, register LED-68).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s265Fetcher = new Multicol265Fetcher();
    async Task<Dictionary<string, double[]>> M265(string[] ids)
    {
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s265Fetcher), s265Fetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://mc265.test/"));
        view.Relayout(1280, 1600);
        var idList = string.Join(",", ids.Select(id => $"\"{id}\""));
        var json = (string)view.Evaluate($"(()=>{{const ids=[{idList}];const o={{}};for(const id of ids){{const e=document.getElementById(id);if(!e){{o[id]=null;continue;}}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}}return JSON.stringify(o)}})()");
        var result = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            result[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
        return result;
    }
    var m265 = await M265(["a", "a0", "a5", "a10", "a15", "a19", "b", "b2", "b7", "d", "d2", "e", "e2", "f", "f2", "g", "g1", "g2", "h", "h0", "h2", "h3", "i", "i1", "i2", "i3", "j", "ja", "jb", "jd", "k", "k1", "k4", "k7", "l", "l3", "l4", "l7", "m", "m8", "n", "n0", "n13", "n14", "n23", "o", "o2", "p", "p2", "p3", "p4", "q", "q0", "q1", "q2", "r", "r0", "r1", "s", "s7"]);
    bool Near(double v, double want) => Math.Abs(v - want) < 0.6;
    bool At(string id, string c, double x, double y, double w, double h) =>
        Near(m265[id][0] - m265[c][0], x) && Near(m265[id][1] - m265[c][1], y) && Near(m265[id][2], w) && Near(m265[id][3], h);
    Check(Near(m265["a"][3], 100) && At("a0", "a", 0, 0, 257, 20) && At("a5", "a", 289, 0, 257, 20) && At("a10", "a", 578, 0, 257, 20) && At("a15", "a", 867, 0, 257, 20) && At("a19", "a", 867, 80, 257, 20),
        $"265: the contract fixture -- 1124px, count 4, gap 32 -- gives 257px columns at 289px steps and height 100 (a h {m265["a"][3]}, a5 x {m265["a5"][0] - m265["a"][0]}, a19 y {m265["a19"][1] - m265["a"][1]})");
    Check(Near(m265["b"][3], 20) && At("b2", "b", 254, 0, 238, 10) && At("b7", "b", 762, 10, 238, 10),
        $"265: column-width alone derives the count by floor((W+gap)/(cw+gap)) -- 4 columns of 238 at 254 steps (b2 x {m265["b2"][0] - m265["b"][0]}, w {m265["b2"][2]})");
    Check(Near(m265["d"][3], 20) && At("d2", "d", 338.67, 0, 322.67, 10),
        $"265: width and count together take the smaller count and re-derive the used width (d2 x {m265["d2"][0] - m265["d"][0]}, w {m265["d2"][2]}, want 338.67 / 322.67)");
    Check(Near(m265["e"][3], 20) && At("e2", "e", 320, 0, 320, 10),
        $"265: the columns shorthand with a bare count (e2 x {m265["e2"][0] - m265["e"][0]}, w {m265["e2"][2]}, want 320 / 320)");
    Check(At("f2", "f", 254, 0, 238, 10),
        $"265: the columns shorthand with a bare width behaves as column-width (f2 x {m265["f2"][0] - m265["f"][0]}, w {m265["f2"][2]}, want 254 / 238)");
    Check(Near(m265["g"][3], 30) && At("g1", "g", 0, 10, 500, 10) && At("g2", "g", 0, 20, 500, 10),
        $"265: columns:auto is not a multicol container -- items stack at full width (g h {m265["g"][3]}, g1 y {m265["g1"][1] - m265["g"][1]})");
    Check(Near(m265["h"][3], 65) && At("h0", "h", 0, 10, 200, 20) && At("h2", "h", 200, 0, 200, 20) && At("h3", "h", 200, 30, 200, 20),
        $"265: margins -- the first column keeps its top margin, the break truncates the next column's, and the strip's trailing margin counts in the balance (h {m265["h"][3]}, h2 y {m265["h2"][1] - m265["h"][1]}, want 65 / 0)");
    Check(Near(m265["i"][3], 75) && At("i1", "i", 0, 45, 200, 25) && At("i2", "i", 200, 0, 200, 25) && At("i3", "i", 200, 35, 200, 25),
        $"265: the balanced height starts at ceil(strip / N) even when a shorter feasible split exists (i h {m265["i"][3]}, want 75)");
    Check(Near(m265["j"][3], 100) && At("jb", "j", 0, 50, 200, 50) && At("jd", "j", 200, 0, 200, 50),
        $"265: break-inside:avoid moves the whole fragment past the break (jb y {m265["jb"][1] - m265["j"][1]}, jd x {m265["jd"][0] - m265["j"][0]}, want 50 / 200)");
    Check(Near(m265["k"][3], 50) && At("k1", "k", 0, 0, 400, 50) && At("k4", "k", 400, 20, 200, 30) && At("k7", "k", 800, 10, 200, 30),
        $"265: balance against a definite height slices at that height and overflows into further columns (k4 x {m265["k4"][0] - m265["k"][0]}, k7 x {m265["k7"][0] - m265["k"][0]}, want 400 / 800)");
    Check(Near(m265["l"][3], 100) && At("l3", "l", 0, 0, 400, 100) && At("l4", "l", 200, 20, 200, 30) && At("l7", "l", 400, 10, 200, 30),
        $"265: column-fill:auto with a definite height fills columns sequentially (l3 union w {m265["l3"][2]}, l4 y {m265["l4"][1] - m265["l"][1]}, l7 x {m265["l7"][0] - m265["l"][0]}, want 400 / 20 / 400)");
    Check(Near(m265["m"][3], 270) && At("m8", "m", 0, 240, 200, 30),
        $"265: column-fill:auto with an auto height is a single column (m h {m265["m"][3]}, m8 y {m265["m8"][1] - m265["m"][1]}, want 270 / 240)");
    Check(Near(m265["n"][3], 180) && At("n13", "n", 0, 161, 52.48, 17) && At("n14", "n", 100, 1, 52.48, 17) && At("n23", "n", 200, 1, 52.48, 17),
        $"265: text slices at line tops -- 25 strip lines over 3 columns (n h {m265["n"][3]}, n14 x {m265["n14"][0] - m265["n"][0]}, n23 x {m265["n23"][0] - m265["n"][0]}, want 180 / 100 / 200)");
    Check(Near(m265["o"][3], 20) && At("o2", "o", 440, 0, 360, 10),
        $"265: a percentage column-gap resolves against the container's content width (o2 x {m265["o2"][0] - m265["o"][0]}, w {m265["o2"][2]}, want 440 / 360)");
    Check(Near(m265["p"][3], 95) && At("p2", "p", 0, 0, 400, 95) && At("p3", "p", 200, 15, 200, 50) && At("p4", "p", 200, 65, 200, 30),
        $"265: a splittable block splits at the balance height and its union spans both columns (p h {m265["p"][3]}, p2 union {m265["p2"][2]} x {m265["p2"][3]}, p3 y {m265["p3"][1] - m265["p"][1]}, want 95 / 400 x 95 / 15)");
    Check(Near(m265["q"][3], 70) && At("q0", "q", 0, 0, 400, 70) && At("q1", "q", 200, 30, 200, 20) && At("q2", "q", 200, 50, 200, 20),
        $"265: an item taller than the ceil height forces the balance up until the walk fits (q h {m265["q"][3]}, want 70)");
    Check(Near(m265["r"][3], 8) && At("r0", "r", 0, 0, 180, 8) && At("r1", "r", 120, 0, 180, 8),
        $"265: more columns than the content needs -- the balance is still ceil(strip / N) and items slice thin (r h {m265["r"][3]}, r0 h {m265["r0"][3]}, want 8 / 8)");
    Check(Near(m265["s"][3], 80) && At("s7", "s", 0, 70, 900, 10),
        $"265: a percentage column-width is invalid -- no multicol, items stack at full width (s h {m265["s"][3]}, s7 y {m265["s7"][1] - m265["s"][1]}, want 80 / 70)");
}
else Console.WriteLine("265: skipped (no Lexbor/JSC)");


// ---------------------------------------------------------------------
    }
}
