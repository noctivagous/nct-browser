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

    // ---- 26. innerHTML: the setter parses through the same Lexbor
    internal static async Task Section026()
    {
// ---- 26. innerHTML: the setter parses through the same Lexbor
// fragment path as insertAdjacentHTML, so the new children are
// ordinary document nodes that lay out; the getter serializes the
// live subtree. (Before this, innerHTML was not wired at all: setting
// it was an expando no-op and the element stayed empty - height 0,
// no child fragments.)
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var hView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"host\"></div>" +
        "<script>document.getElementById('host').innerHTML = '<span id=\"kid\" style=\"font-size: 20px;\">Hello</span> world';</script>"));
    await hView.RunScriptsAsync();
    Check(hView.Evaluate("document.getElementById('host').children.length") as double? == 1,
        "innerHTML: the parsed element child lands in the document");
    Check(hView.Evaluate("document.getElementById('kid').textContent") as string == "Hello",
        "innerHTML: the fragment's elements are addressable and carry their content");
    Check(hView.Evaluate("document.getElementById('host').textContent") as string == "Hello world",
        "innerHTML: element and text children both arrive");
    hView.Relayout(1024);
    Check((hView.Evaluate("document.getElementById('host').offsetHeight") as double? ?? 0) >= 20,
        "innerHTML: the set children lay out (the host has the 20px line's height, not 0)");
    Check((hView.Evaluate("document.getElementById('host').innerHTML") as string ?? "").Contains("id=\"kid\""),
        "innerHTML: the getter serializes the live subtree, attributes included");
    hView.Evaluate("document.getElementById('host').innerHTML = '<b>New</b>';");
    Check(hView.Evaluate("document.getElementById('host').textContent") as string == "New",
        "innerHTML: setting again replaces the previous children");
    hView.Evaluate("document.getElementById('host').innerHTML = '';");
    hView.Relayout(1024);
    Check(hView.Evaluate("document.getElementById('host').offsetHeight") as double? == 0,
        "innerHTML: setting the empty string clears the children and the height");
    Console.WriteLine("Browser innerHTML checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - innerHTML checks not run");
    }

    // Section 286: HTML named character references (HTML Standard section 13.5;
    internal static Task Section286()
    {
// Section 286: HTML named character references (HTML Standard section 13.5;
// the WHATWG entities table, entities.json, fetched 2026-12-09,
// SHA-256 D741D877AC77C4194C4AD526B5B4A19AEF8DFE411AB840A466891CDBB9F362E6
// -- provenance: the fetch checklist (checklist-entities.md, candidate/html-entities worktree)
// is archived with the section 286 ledger entry: 2,231 entries,
// 106 semicolon-less legacy entries, 93 multi-codepoint entries).
// Census verdict: NCT keeps no managed entity table. Document parsing
// (LexborHtmlParser.Parse), fragment parsing (ParseFragment, behind
// insertAdjacentHTML and the innerHTML setter) and attribute values
// all arrive already expanded from lexbor's tokenizer; the shim
// (nct_lexbor_shim.c) only walks the native tree. No XML product
// path exists (System.Xml appears nowhere in product code) and the
// only &-aware managed code is the innerHTML getter's serializer
// escaping (DomBindings, &-escaping on the way out, not expansion).
// So the deliverable for every path is verification: this section
// walks the whole table data-driven (entities.json ships as a data
// file in the Checks project; nothing is fetched at test time).
if (LexborHtmlParser.IsAvailable)
{
    string entitiesPath286 = Path.Combine(AppContext.BaseDirectory, "entities.json");
    Check(File.Exists(entitiesPath286), "286: the entities.json data file ships beside the Checks binary");
    if (File.Exists(entitiesPath286))
    {
        using var table286 = System.Text.Json.JsonDocument.Parse(File.ReadAllText(entitiesPath286));
        var entries286 = table286.RootElement.EnumerateObject().ToArray();
        Check(entries286.Length == 2231, $"286: the table carries all 2,231 entries (n={entries286.Length})");
        var parser286 = new LexborHtmlParser();
        string Text286(string html)
        {
            var parsed = parser286.Parse(Encoding.UTF8.GetBytes(html), null);
            var sb = new StringBuilder();
            void Walk(ImportedHtmlNode n)
            {
                if (n.Kind == ImportedHtmlKind.Text) sb.Append(n.Text);
                foreach (var c in n.Children ?? []) Walk(c);
            }
            foreach (var n in parsed.Nodes) Walk(n);
            return sb.ToString();
        }
        string Frag286(string html)
        {
            var sb = new StringBuilder();
            foreach (var n in parser286.ParseFragment(html, "div").Nodes)
                if (n.Kind == ImportedHtmlKind.Text) sb.Append(n.Text);
            return sb.ToString();
        }
        string Attr286(string html)
        {
            var parsed = parser286.Parse(Encoding.UTF8.GetBytes(html), null);
            string found = "";
            void Walk(ImportedHtmlNode n)
            {
                foreach (var a in n.Attributes ?? []) if (a.Name == "title") found = a.Value;
                foreach (var c in n.Children ?? []) Walk(c);
            }
            foreach (var n in parsed.Nodes) Walk(n);
            return found;
        }
        static string Expansion286(System.Text.Json.JsonProperty entry) =>
            string.Concat(entry.Value.GetProperty("codepoints").EnumerateArray().Select(cp => char.ConvertFromUtf32(cp.GetInt32())));
        foreach (var entry in entries286)
            Check(Text286("<p>" + entry.Name + "</p>") == Expansion286(entry),
                $"286: text expands {entry.Name} to its codepoints");
        foreach (var entry in entries286.Where(e => !e.Name.EndsWith(';')))
        {
            string expected286 = Expansion286(entry);
            Check(Attr286("<div title=\"a " + entry.Name + " b\">x</div>") == "a " + expected286 + " b",
                $"286: attribute value expands legacy {entry.Name} before a space");
            Check(Attr286("<div title=\"" + entry.Name + "=\">x</div>") == entry.Name + "=",
                $"286: attribute value leaves legacy {entry.Name} literal before =");
        }
        foreach (var entry in entries286.Where(e => e.Value.GetProperty("codepoints").GetArrayLength() > 1))
            Check(Attr286("<div title=\"" + entry.Name + "\">x</div>") == Expansion286(entry),
                $"286: attribute value expands multi-codepoint {entry.Name}");
        foreach (var entry in entries286.Where(e => !e.Name.EndsWith(';') || e.Value.GetProperty("codepoints").GetArrayLength() > 1))
            Check(Frag286(entry.Name) == Expansion286(entry),
                $"286: fragment parse expands {entry.Name}");
        Check(Attr286("<div title=\"&ampx\">x</div>") == "&ampx", "286: attribute value leaves &ampx literal (alphanumeric follows)");
        Check(Attr286("<div title=\"&AMP1\">x</div>") == "&AMP1", "286: attribute value leaves &AMP1 literal (alphanumeric follows)");
        Check(Attr286("<div title=\"&copy2\">x</div>") == "&copy2", "286: attribute value leaves &copy2 literal (alphanumeric follows)");
        Check(Attr286("<div title=\"&gt0\">x</div>") == "&gt0", "286: attribute value leaves &gt0 literal (digit follows)");
        Check(Attr286("<div title=\"&lt3\">x</div>") == "&lt3", "286: attribute value leaves &lt3 literal (digit follows)");
        Check(Attr286("<div title=\"&quot9\">x</div>") == "&quot9", "286: attribute value leaves &quot9 literal (digit follows)");
        Check(Attr286("<div title=\"&amp;=x\">x</div>") == "&=x", "286: attribute value still expands ;-terminated &amp; before =");
        Check(Attr286("<div title=\"&lt;1\">x</div>") == "<1", "286: attribute value still expands ;-terminated &lt; before a digit");
        Check(Attr286("<div title=\"&gt;a\">x</div>") == ">a", "286: attribute value still expands ;-terminated &gt; before a letter");
        Check(Attr286("<div title=\"&quot;=\">x</div>") == "\"=", "286: attribute value still expands ;-terminated &quot; before =");
        Check(Attr286("<div title=\"&copy;x\">x</div>") == "\u00A9x", "286: attribute value still expands ;-terminated &copy; before a letter");
        Check(Attr286("<div title=\"&nbsp;=\">x</div>") == "\u00A0=", "286: attribute value still expands ;-terminated &nbsp; before =");
        Check(Attr286("<div title=\"&AMP;1\">x</div>") == "&1", "286: attribute value still expands ;-terminated &AMP; before a digit");
        Check(Attr286("<div title=\"&reg;z\">x</div>") == "\u00AEz", "286: attribute value still expands ;-terminated &reg; before a letter");
        Check(Text286("<p>&thisisnotanentity;</p>") == "&thisisnotanentity;", "286: an unknown ;-terminated reference stays literal in text");
        Check(Text286("<p>&ampx;</p>") == "&x;", "286: &ampx; in text expands the legacy &amp prefix and leaves x; literal");
        Check(Text286("<title>&amp;&copy;</title>") == "&\u00A9", "286: RCDATA title expands named references");
        Check(Text286("<textarea>&amp;</textarea>") == "&", "286: RCDATA textarea expands named references");
        Check(Text286("<script>&amp;</script>") == "&amp;", "286: script stays raw text (no named-reference expansion)");
        Check(Text286("<style>&amp;</style>") == "&amp;", "286: style stays raw text (no named-reference expansion)");
    }
}
else Console.WriteLine("286: skipped (native lexbor unavailable)");
        return Task.CompletedTask;
    }
}
